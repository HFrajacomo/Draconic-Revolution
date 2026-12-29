using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/*
Client only. The local player's death and respawn. Added by ChunkLoader, driven by PLAYERDEATH and PLAYERRESPAWN from the Server
	Death (OnDeath):
		Every PlayerInput is deactivated (no movement, attacks, hotbar or inventory), open UIs close and the cursor is freed.
		The Admin Console still works: closing it gives the inputs back, so they're taken again every frame while dead
		PlayerActionController.EnterDeath blocks actions, then Death plays and Fallen once Death's clip ends. Both reach
		the other players through the usual animation relay. Gravity still moves the body, so a death in the air lands
		Death camera: MouseLook stops, the first-person arms are hidden (their FP-Character VFX by the camera's culling mask, their
		meshes by turning the FirstPersonOverlay off) and the third-person body is shown, and the camera eases back and up to look at
		the body. A ray against the terrain keeps it out of walls
		The DeathScreen (title, countdown, Quick Respawn) shows
	Quick Respawn sends RESPAWNREQUEST. The Server answers with PLAYERRESPAWN, as it does when the countdown ends
	Respawn (OnRespawn): the player is frozen and teleported to the spawn, and the floating origin moves there.
	The chunk window follows by itself (ChunkLoader.GetChunks), and once the chunk at the spawn is drawn and has colliders, everything is undone
*/
public class PlayerDeathHandler : MonoBehaviour{
	// Death camera, relative to the player's body
	private static readonly float CAMERA_BACK = 3.5f;
	private static readonly float CAMERA_UP = 2.5f;
	private static readonly float CAMERA_LOOK_UP = 0.4f;
	private static readonly float CAMERA_EASE_SECONDS = 2f;
	// Distance kept from terrain the camera cast hits, and the radius of that cast
	private static readonly float CAMERA_WALL_MARGIN = 0.3f;
	private static readonly float CAMERA_CAST_RADIUS = 0.2f;
	// The camera never gets closer to the body than this, so it always has a direction to look at it
	private static readonly float CAMERA_MIN_DISTANCE = 0.6f;
	// Blocks per second the camera moves back out once the terrain stops blocking it (it moves in at once)
	private static readonly float CAMERA_RETURN_SPEED = 2f;
	// Only the terrain blocks the camera (the chunks' main colliders, see Chunk). Rain, object and entity colliders don't
	private static readonly int TERRAIN_MASK = 1 << 8;
	// Fallen starts once Death's clip ends, or after this long if its state isn't found
	private static readonly float DEATH_CLIP_TIMEOUT = 5f;
	private static readonly float DEATH_CLIP_END = 0.98f;
	// Respawn height above the spawn the Server sent, like when joining
	private static readonly float SPAWN_LIFT = 0.8f;
	// The local third-person body and the first-person VFX and trails (see CharacterBuilder). The first-person meshes are drawn by the
	// FirstPersonOverlay, never by the camera itself
	private static readonly int THIRD_PERSON_LAYER = 9;
	private static readonly int FIRST_PERSON_LAYER = 12;
	private static readonly string DEATH_STATE = "Death";

	private ChunkLoader cl;
	private DeathScreen screen;
	private MouseLook mouseLook;
	private Camera playerCamera;

	private bool dead;
	private bool cameraActive;
	private bool fallenStarted;
	private float deathTime;
	private bool respawning;
	private ChunkPos respawnChunk;
	// The inputs are given back once the Admin Console closes, if it was open at the respawn
	private bool inputRestorePending;
	private List<PlayerInput> disabledInputs = new List<PlayerInput>();

	// Camera state before the death camera took it
	private Vector3 cameraLocalPosition;
	private Quaternion cameraLocalRotation;
	private int cameraCullingMask;
	private Vector3 cameraStartPosition;
	private Quaternion cameraStartRotation;
	// Distance from the body the camera is allowed to be at, smoothed when it grows
	private float cameraDistance;


	public static PlayerDeathHandler Create(ChunkLoader cl){
		PlayerDeathHandler handler = cl.gameObject.AddComponent<PlayerDeathHandler>();

		handler.cl = cl;
		handler.mouseLook = cl.cam.GetComponent<MouseLook>();
		handler.playerCamera = cl.cam.GetComponent<Camera>();
		if(cl.hotbarHandler != null)
			handler.screen = DeathScreen.Create(cl.hotbarHandler, handler.RequestRespawn);

		return handler;
	}

	public bool IsDead(){return this.dead;}

	// The language changed
	public void RefreshTexts(){
		if(this.screen != null)
			this.screen.RefreshTexts();
	}

	// PLAYERDEATH: the player died and respawns by itself in seconds
	public void OnDeath(float seconds){
		if(this.dead)
			return;

		this.dead = true;
		this.respawning = false;
		this.fallenStarted = false;
		this.deathTime = Time.time;

		CloseUI();
		DisableInputs();
		MouseLook.ToggleMouseCursor(true);

		this.cl.playerActionController.EnterDeath();
		this.cl.playerActionController.PlayDeathState(fallen:false);

		StartDeathCamera();

		if(this.screen != null)
			this.screen.Show(seconds);
	}

	/*
	PLAYERRESPAWN: the player is moved to the spawn (absolute position) and held there until the ground has colliders
		The Server ignores positions until one comes from near the spawn, so the old ones sent meanwhile don't matter
	*/
	public void OnRespawn(Vector3 position, float yaw){
		Vector3 unity = WorldOrigin.ToUnity(position.x, position.y + SPAWN_LIFT, position.z);

		if(this.screen != null)
			this.screen.ShowRespawning();

		// Back in first person at the spawn, behind the screen while the ground loads
		StopDeathCamera();
		this.cl.playerMovement.Freeze();
		this.cl.player.position = unity;
		this.cl.playerCharacter.transform.position = unity;
		this.cl.player.eulerAngles = new Vector3(0f, yaw, 0f);

		// Moves the world so the player is near the Unity origin again, then the chunk window follows the new position
		this.cl.RebaseOrigin();
		this.cl.playerPositionHandler.Activate();
		this.cl.playerPositionHandler.SetChunkLoaderChunkPos();

		this.respawnChunk = new CastCoord(position.x, position.y, position.z).GetChunkPos();
		this.respawning = true;

		// A respawn the Server did without a death on this client (it can't happen, but it must not leave the player frozen)
		if(!this.dead)
			this.dead = true;
	}

	void Update(){
		if(!this.dead)
			return;

		// The Admin Console gives the inputs back when it closes
		if(!AdminConsole.IsOpen()){
			DisableInputs();

			if(Cursor.lockState != CursorLockMode.None)
				MouseLook.ToggleMouseCursor(true);
		}

		if(!this.fallenStarted && !this.respawning)
			UpdateDeathAnimation();

		if(this.respawning && this.cl.HasColliders(this.respawnChunk))
			FinishRespawn();
	}

	void LateUpdate(){
		if(this.inputRestorePending && !AdminConsole.IsOpen())
			RestoreInputs();

		if(this.cameraActive)
			UpdateDeathCamera();
	}

	void OnDestroy(){
		this.cl = null;
		this.screen = null;
	}

	private void RequestRespawn(){
		if(!this.dead || this.respawning || this.cl.client == null)
			return;

		NetMessage message = new NetMessage(NetCode.RESPAWNREQUEST);
		message.RespawnRequest();
		this.cl.client.Send(message);
	}

	// Death holds its last frame until Fallen takes over
	private void UpdateDeathAnimation(){
		AnimationHandler animations = this.cl.playerModelHandler.GetAnimationHandler();
		float time = animations != null ? animations.GetAnimationTime(DEATH_STATE) : -1f;

		if(time < DEATH_CLIP_END && Time.time - this.deathTime < DEATH_CLIP_TIMEOUT)
			return;

		this.fallenStarted = true;
		this.cl.playerActionController.PlayDeathState(fallen:true);
	}

	// The ground at the spawn has colliders: the player stands there and gets control back
	private void FinishRespawn(){
		this.respawning = false;
		this.dead = false;

		this.cl.playerMovement.Unfreeze();
		StopDeathCamera();
		this.cl.playerActionController.ExitDeath();

		if(this.screen != null)
			this.screen.Hide();

		if(AdminConsole.IsOpen())
			this.inputRestorePending = true;
		else
			RestoreInputs();
	}

	// Death camera ----------------------------------------

	private void StartDeathCamera(){
		Transform cam = this.cl.cam;

		if(this.cameraActive)
			return;

		this.cameraActive = true;
		this.cameraLocalPosition = cam.localPosition;
		this.cameraLocalRotation = cam.localRotation;
		this.cameraStartPosition = cam.position;
		this.cameraStartRotation = cam.rotation;
		this.cameraDistance = new Vector2(CAMERA_BACK, CAMERA_UP).magnitude;

		if(this.mouseLook != null)
			this.mouseLook.enabled = false;

		if(this.playerCamera != null){
			this.cameraCullingMask = this.playerCamera.cullingMask;
			this.playerCamera.cullingMask = (this.cameraCullingMask | (1 << THIRD_PERSON_LAYER)) & ~(1 << FIRST_PERSON_LAYER);
		}
		if(this.cl.firstPersonOverlay != null)
			this.cl.firstPersonOverlay.SetVisible(false);
	}

	private void StopDeathCamera(){
		Transform cam = this.cl.cam;

		if(!this.cameraActive)
			return;

		this.cameraActive = false;

		cam.localPosition = this.cameraLocalPosition;
		cam.localRotation = this.cameraLocalRotation;

		if(this.playerCamera != null)
			this.playerCamera.cullingMask = this.cameraCullingMask;
		if(this.cl.firstPersonOverlay != null)
			this.cl.firstPersonOverlay.SetVisible(true);
		if(this.mouseLook != null)
			this.mouseLook.enabled = true;
	}

	/*
	Eases from where the eyes were to a spot behind and above the body, kept out of the terrain
		Only the terrain is cast against, so nothing near the camera (its own rig, drops, rain) can flip it between two spots
		When the terrain blocks it, it moves in at once. When it stops blocking, it moves back out slowly
	*/
	private void UpdateDeathCamera(){
		Transform cam = this.cl.cam;
		Transform body = this.cl.player;
		Vector3 forward = Vector3.ProjectOnPlane(body.forward, Vector3.up);
		Vector3 focus = body.position + Vector3.up * CAMERA_LOOK_UP;
		Vector3 offset, direction, target, look;
		float fullDistance, allowed, t;
		RaycastHit hit;

		if(forward.sqrMagnitude < 0.0001f)
			forward = Vector3.forward;

		offset = -forward.normalized * CAMERA_BACK + Vector3.up * CAMERA_UP;
		fullDistance = offset.magnitude;
		direction = offset / fullDistance;
		allowed = fullDistance;

		if(Physics.SphereCast(focus, CAMERA_CAST_RADIUS, direction, out hit, fullDistance, TERRAIN_MASK, QueryTriggerInteraction.Ignore))
			allowed = hit.distance - CAMERA_WALL_MARGIN;

		allowed = Mathf.Clamp(allowed, CAMERA_MIN_DISTANCE, fullDistance);

		if(allowed < this.cameraDistance)
			this.cameraDistance = allowed;
		else
			this.cameraDistance = Mathf.MoveTowards(this.cameraDistance, allowed, CAMERA_RETURN_SPEED * Time.deltaTime);

		target = focus + direction * this.cameraDistance;
		t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Time.time - this.deathTime) / CAMERA_EASE_SECONDS));

		cam.position = Vector3.Lerp(this.cameraStartPosition, target, t);
		look = focus - cam.position;

		if(look.sqrMagnitude > 0.0001f)
			cam.rotation = Quaternion.Slerp(this.cameraStartRotation, Quaternion.LookRotation(look), t);
	}

	// Input -----------------------------------------------

	private void CloseUI(){
		MainControllerManager controls = this.cl.mainControllerManager != null ? this.cl.mainControllerManager.GetComponent<MainControllerManager>() : null;

		if(controls == null)
			return;

		this.cl.gameMenu.Close();
		controls.CloseUI();
		controls.ReleaseHeldInputs();
		// The death screen is in the HUD's Canvas
		controls.ShowHUD();
	}

	private void DisableInputs(){
		foreach(PlayerInput playerInput in PlayerInput.all){
			if(!playerInput.inputIsActive)
				continue;

			playerInput.DeactivateInput();

			if(!this.disabledInputs.Contains(playerInput))
				this.disabledInputs.Add(playerInput);
		}
	}

	private void RestoreInputs(){
		this.inputRestorePending = false;

		for(int i=0; i < this.disabledInputs.Count; i++){
			if(this.disabledInputs[i] != null && this.disabledInputs[i].isActiveAndEnabled)
				this.disabledInputs[i].ActivateInput();
		}

		this.disabledInputs.Clear();
		// The menu of Esc may have been opened while dead
		MouseLook.ToggleMouseCursor(MainControllerManager.InUI);
	}
}
