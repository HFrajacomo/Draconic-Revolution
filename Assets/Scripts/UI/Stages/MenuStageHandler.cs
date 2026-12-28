using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/*
Client only. Shows a stage behind the menu that is open: its chunks, the sky its biome has in game (see MenuStageSkybox) and its own view of the menu camera
(see Game Details/Menu_Stages.md). MenuManager calls Show with the stage of every menu it opens.

Stages are built the first time they're shown and kept until the Menu scene closes. Menus without a stage look as if stages didn't exist: the camera goes back
to its place in the scene, and the sky of the stage is turned off
*/
public class MenuStageHandler : MonoBehaviour{
	[SerializeField]
	private Camera menuCamera;
	[SerializeField]
	private ChunkRenderer chunkRenderer;
	[SerializeField]
	[Tooltip("Profile of the Game scene's Skybox. It's copied, never changed")]
	private VolumeProfile gameSkybox;
	[SerializeField]
	[Tooltip("Copy of the Game scene's Sun, with its lens flare")]
	private Light sun;
	[SerializeField]
	[Tooltip("Copy of the Game scene's Moon, with its lens flare")]
	private Light moon;

	private static readonly float ZOOM_SPEED = 7f; // How fast the camera goes to a view. Higher is faster
	private static readonly float ZOOM_END = 0.002f; // Blocks from the view where it stops
	private static readonly int MAX_LIGHT = 15; // Voxel light level of the open sky

	private Dictionary<string, MenuStage> stages = new Dictionary<string, MenuStage>();
	private MenuStage current;
	private string currentName = "";

	// Set by Init, the first time a stage is shown
	private bool initialized = false;
	private MenuStageSkybox skybox;
	private RealtimeLightHandler lightHandler; // Lights of torches. null until a stage has one

	// The camera as it is in the scene, for menus without a stage
	private Vector3 scenePosition;
	private Quaternion sceneRotation;
	private float sceneFieldOfView;
	private float framedAspect;

	// Where the camera is and where it's going to: the point it frames, and its distance to it
	private Vector3 focus;
	private Vector3 goalFocus;
	private float distance;
	private float goalDistance;


	// Shows a stage by its codename. An empty name shows none
	public void Show(string stageName){
		if(string.IsNullOrEmpty(stageName)){
			Hide();
			return;
		}

		if(this.current != null && this.currentName == stageName)
			return;

		if(!MenuStageLoader.Has(stageName)){
			Debug.LogError($"[Menu Stage {stageName}] isn't in STAGE_LIST");
			Hide();
			return;
		}

		if(!this.initialized)
			Init();

		if(this.current != null)
			this.current.SetActive(false);

		if(!this.stages.TryGetValue(stageName, out this.current)){
			this.current = new MenuStage(stageName, MenuStageLoader.Get(stageName), this.chunkRenderer, this.menuCamera, this.sun, this.moon);
			this.stages.Add(stageName, this.current);
		}

		this.currentName = stageName;
		this.current.SetActive(true);
		LightFlames();

		ShowSky();
		SetView("");
		this.focus = this.goalFocus;
		this.distance = this.goalDistance;
		FrameCamera();
	}

	/*
	Moves the camera to one of the stage's views, or to its normal place if the stage has no view with that name
		actorHeight is the height of the actor compared to the one the views were made for, so they also fit short races
	*/
	public void SetView(string viewName, float actorHeight=1f){
		MenuStageProfile profile;

		if(this.current == null)
			return;

		profile = this.current.GetProfile();
		this.goalFocus = this.current.ToScene(profile.camera.target);
		this.goalDistance = profile.camera.distance;

		if(profile.views == null)
			return;

		foreach(MenuStageView view in profile.views){
			if(view.name == viewName){
				this.goalFocus.y = this.current.ToScene(profile.actor).y + view.height * actorHeight;
				this.goalDistance = view.distance;
				return;
			}
		}
	}

	public void Hide(){
		if(this.current == null)
			return;

		this.current.SetActive(false);
		this.current = null;
		this.currentName = "";

		this.skybox.Hide();
		this.menuCamera.transform.SetPositionAndRotation(this.scenePosition, this.sceneRotation);
		this.menuCamera.fieldOfView = this.sceneFieldOfView;
	}

	// Where the feet of the character are in the scene, or the scene's origin without a stage
	public Vector3 GetActorPosition(){
		if(this.current == null)
			return Vector3.zero;

		return this.current.ToScene(this.current.GetProfile().actor);
	}

	// Voxel light where the character stands. Characters in a stage need it, or they'd be lit by the whole sky inside of caves (see EntityVoxelLight.SetFixedLight)
	public void GetActorLight(out float natural, out float extra){
		natural = 1f;
		extra = 0f;

		if(this.current != null)
			this.current.GetActorLight(this.current.GetProfile().actor, out natural, out extra);
	}

	// The camera goes to its view, and the window may be resized while a stage is shown
	void LateUpdate(){
		if(this.current == null)
			return;

		if(MoveToView() || this.menuCamera.aspect != this.framedAspect)
			FrameCamera();

		this.current.RenderFoliage();
	}

	// False if the camera is already there
	private bool MoveToView(){
		float step;

		if(this.focus == this.goalFocus && this.distance == this.goalDistance)
			return false;

		if((this.goalFocus - this.focus).magnitude + Mathf.Abs(this.goalDistance - this.distance) < ZOOM_END){
			this.focus = this.goalFocus;
			this.distance = this.goalDistance;
			return true;
		}

		step = 1f - Mathf.Exp(-ZOOM_SPEED * Time.unscaledDeltaTime);
		this.focus = Vector3.Lerp(this.focus, this.goalFocus, step);
		this.distance = Mathf.Lerp(this.distance, this.goalDistance, step);
		return true;
	}

	void OnDestroy(){
		foreach(MenuStage stage in this.stages.Values)
			stage.Destroy();

		this.stages.Clear();
		this.current = null;

		if(this.skybox != null)
			this.skybox.Destroy();
	}

	private void Init(){
		// A game that ended by an error may have left its floating origin
		WorldOrigin.Reset();
		ChunkBuildResources.Prepare();

		this.scenePosition = this.menuCamera.transform.position;
		this.sceneRotation = this.menuCamera.transform.rotation;
		this.sceneFieldOfView = this.menuCamera.fieldOfView;
		this.skybox = new MenuStageSkybox(this.transform, this.gameSkybox, this.menuCamera, this.sun, this.moon);
		this.initialized = true;
	}

	private void ShowSky(){
		MenuStageProfile profile = this.current.GetProfile();
		float natural, extra;

		this.current.GetActorLight(profile.actor, out natural, out extra);
		this.skybox.Show(profile, this.current.ToScene(profile.actor), Mathf.RoundToInt(natural * MAX_LIGHT));
	}

	// Torches have the same realtime lights as in a world, from the same handler
	private void LightFlames(){
		if(!this.current.HasFlames())
			return;

		if(this.lightHandler == null){
			this.lightHandler = this.gameObject.AddComponent<RealtimeLightHandler>();
			this.lightHandler.SetMenuCamera(this.menuCamera);
		}

		this.current.TurnOnFlames(this.lightHandler);
	}

	/*
	Places the camera so its focus is drawn at targetScreen, whatever the aspect ratio is. The camera is moved sideways instead of turned, so vertical lines
	stay vertical and the focus keeps the same distance and size
	*/
	private void FrameCamera(){
		MenuStageCamera view = this.current.GetProfile().camera;
		Quaternion rotation = Quaternion.Euler(view.pitch, view.yaw, 0f);
		float halfHeight = this.distance * Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad);
		float halfWidth = halfHeight * this.menuCamera.aspect;
		Vector3 offset = new Vector3((view.targetScreen[0] * 2f - 1f) * halfWidth, (view.targetScreen[1] * 2f - 1f) * halfHeight, this.distance);

		this.menuCamera.fieldOfView = view.fieldOfView;
		this.menuCamera.transform.SetPositionAndRotation(this.focus - rotation * offset, rotation);
		this.framedAspect = this.menuCamera.aspect;
	}
}
