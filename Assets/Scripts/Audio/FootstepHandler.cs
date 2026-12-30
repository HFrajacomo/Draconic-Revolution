using System.Collections.Generic;
using UnityEngine;

/*
Client only. Plays the steps of the local player, the remote players and the MOBs, with the walk sounds of the voxels they walk on (VoxelSoundPlayer)
	An entity makes a step every time it covers a stride on the ground, and when it lands
	What it walks on is read from the voxels at its feet, so the Server sends nothing for it. If its feet are inside a block it can walk through
	that has walk sounds (grass blades, leaves, water), only that block is heard. Otherwise, the voxel below it is
	Voxels wet from the rain use the wet walk sounds of their profile (see IsWet)
	The steps of the local player have no direction: a step stays where it was made, so moving sideways would leave it on the opposite side
	Entities the client stops showing are forgotten
*/
public class FootstepHandler{
	private ChunkLoader cl;
	private VoxelSoundSettings settings;
	private Walker localPlayer = new Walker();
	private Dictionary<ulong, Walker> players = new Dictionary<ulong, Walker>();
	private Dictionary<ulong, Walker> mobs = new Dictionary<ulong, Walker>();
	private List<ulong> cachedCodes = new List<ulong>();
	private float deltaTime;
	private float cleanupTimer;

	// Height of a human player, whose stride isn't scaled
	private static readonly float REFERENCE_HEIGHT = 1.71f;
	// Offsets from the feet to the voxel stood on and to the voxel walked through
	private static readonly float GROUND_OFFSET = -0.1f;
	private static readonly float BODY_OFFSET = 0.2f;
	// Wetness of the world (0 to 1) from which steps sound wet: when the ground looks half wet
	private static readonly float WET_THRESHOLD = 0.5f;
	// Movements longer than this in one frame are teleports or floating origin shifts, not walking
	private static readonly float MAX_FRAME_DISTANCE = 4f;
	// Seconds the speed takes to follow the real one
	private static readonly float SPEED_SMOOTHING_SECONDS = 0.1f;
	// Walkers that weren't updated for this long are forgotten when they come back, and removed every now and then
	private static readonly float FORGET_SECONDS = 0.5f;
	private static readonly float CLEANUP_SECONDS = 10f;

	private class Walker{
		public bool active;
		public Vector3 position;
		public float lastUpdate;
		public float lastStep;
		public float speed;
		// Part of the stride already covered (1: makes a step)
		public float stride;
		public float airTime;
		// Its last step that was heard, so it never makes the same one twice in a row
		public Sound lastSound;
	}


	public FootstepHandler(ChunkLoader cl){
		this.cl = cl;
		this.settings = AudioLoader.GetVoxelSoundSettings();
	}

	public void Update(float deltaTime){
		this.deltaTime = deltaTime;

		if(deltaTime <= 0f)
			return;

		UpdateLocalPlayer();
		this.cl.client.entityHandler.UpdateFootsteps(this);

		this.cleanupTimer += deltaTime;

		if(this.cleanupTimer >= CLEANUP_SECONDS){
			this.cleanupTimer = 0f;
			RemoveForgotten(this.players);
			RemoveForgotten(this.mobs);
		}
	}

	public void TickPlayer(ulong code, Vector3 feet, float height, float radius){
		Tick(GetWalker(this.players, code), feet, height, radius, true);
	}

	// grounded: whether the Server says it's on the ground
	public void TickMob(ulong code, Vector3 feet, float height, float radius, bool grounded){
		Tick(GetWalker(this.mobs, code), feet, height, radius, grounded);
	}

	private void UpdateLocalPlayer(){
		CharacterSheet sheet = this.cl.playerSheetController.GetSheet();
		Vector3 scale;

		// Flying around, or held still by a teleport
		if(this.cl.playerMovement.IsFreecam() || this.cl.playerMovement.IsFrozen()){
			this.localPlayer.active = false;
			return;
		}

		scale = PlayerHitbox.GetScale(sheet != null ? sheet.GetRace() : Race.HUMAN);
		Tick(this.localPlayer, this.cl.player.position, PlayerHitbox.GetHeight(scale), PlayerHitbox.GetRadius(scale), true);
	}

	private void Tick(Walker walker, Vector3 feet, float height, float radius, bool canBeGrounded){
		float now = Time.time;
		float dx = feet.x - walker.position.x;
		float dz = feet.z - walker.position.z;
		float distance = Mathf.Sqrt(dx*dx + dz*dz);
		float strideLength;
		bool landed;
		ushort ground = 0;
		CastCoord groundCoord = default(CastCoord);

		// First seen, back into view or teleported
		if(!walker.active || now - walker.lastUpdate > FORGET_SECONDS || distance > MAX_FRAME_DISTANCE){
			walker.active = true;
			walker.position = feet;
			walker.lastUpdate = now;
			walker.speed = 0f;
			walker.stride = 0.5f;
			walker.airTime = 0f;
			return;
		}

		walker.position = feet;
		walker.lastUpdate = now;
		walker.speed += (distance / this.deltaTime - walker.speed) * (1f - Mathf.Exp(-this.deltaTime / SPEED_SMOOTHING_SECONDS));

		if(!canBeGrounded || !FindGround(feet, radius, out ground, out groundCoord)){
			walker.airTime += this.deltaTime;
			return;
		}

		landed = walker.airTime >= this.settings.minAirSeconds;
		walker.airTime = 0f;

		if(landed){
			Step(walker, feet, ground, groundCoord, now);
			return;
		}

		// Standing still. The first step comes after half a stride
		if(walker.speed < this.settings.minSpeed){
			walker.stride = 0.5f;
			return;
		}

		strideLength = (this.settings.strideBase + this.settings.stridePerSpeed * walker.speed) * Mathf.Sqrt(Mathf.Max(height, 0.1f) / REFERENCE_HEIGHT);
		walker.stride += distance / strideLength;

		if(walker.stride >= 1f && now - walker.lastStep >= this.settings.minStepSeconds)
			Step(walker, feet, ground, groundCoord, now);
	}

	private void Step(Walker walker, Vector3 feet, ushort ground, CastCoord groundCoord, float now){
		CastCoord bodyCoord = WorldOrigin.ToCastCoord(feet + Vector3.up * BODY_OFFSET);
		ushort body = this.cl.GetBlock(bodyCoord, errorZero:true);
		VoxelSoundAction action;
		VoxelSoundProfile profile;
		Sound played;

		walker.stride = 0f;
		walker.lastStep = now;

		// Objects aren't walked through: a torch isn't heard when passing by it
		if(body != 0 && VoxelLoader.IsBlock(body) && !VoxelLoader.CheckCollidable(body)){
			profile = VoxelLoader.GetSoundProfile(body);

			if(profile != null && profile.HasSound(VoxelSoundAction.WALK)){
				ground = body;
				groundCoord = bodyCoord;
			}
		}

		action = IsWet(groundCoord) ? VoxelSoundAction.WET_WALK : VoxelSoundAction.WALK;
		played = this.cl.voxelSounds.Play(ground, action, feet, walker.lastSound, directional:walker != this.localPlayer);

		if(played != null)
			walker.lastSound = played;
	}

	/*
	Whether a voxel is wet from the rain or snow, with the data the terrain is drawn wet with (see BuildChunkJob): the world is wet, the biome of
	its chunk has natural dampness and no voxel above it in its column blocks light. Leaves don't, so the ground under a tree gets wet.
	Unlike BuildChunkJob, the top light-blocking voxel of the column (dirt, stone...) counts as wet too, since the rain falls on it
	*/
	private bool IsWet(CastCoord coord){
		ChunkPos pos = coord.GetChunkPos();
		Chunk chunk;

		if(this.cl.ambientHandler == null || this.cl.ambientHandler.GetWetness() < WET_THRESHOLD || !this.cl.Contains(pos))
			return false;

		chunk = this.cl.Get(pos);

		if(!BiomeLoader.IsDamp(chunk.biome))
			return false;

		chunk.data.EnsureHeightMaps();

		return coord.blockY >= chunk.data.GetHeight((byte)coord.blockX, (byte)coord.blockZ);
	}

	// Voxel an entity stands on: the one below the middle of its feet or, when it stands on an edge, below one of its sides
	private bool FindGround(Vector3 feet, float radius, out ushort ground, out CastCoord coord){
		feet.y += GROUND_OFFSET;

		return IsGround(feet, out ground, out coord) ||
			IsGround(new Vector3(feet.x + radius, feet.y, feet.z), out ground, out coord) ||
			IsGround(new Vector3(feet.x - radius, feet.y, feet.z), out ground, out coord) ||
			IsGround(new Vector3(feet.x, feet.y, feet.z + radius), out ground, out coord) ||
			IsGround(new Vector3(feet.x, feet.y, feet.z - radius), out ground, out coord);
	}

	private bool IsGround(Vector3 position, out ushort voxel, out CastCoord coord){
		coord = WorldOrigin.ToCastCoord(position);
		voxel = this.cl.GetBlock(coord, errorZero:true);
		return voxel != 0 && VoxelLoader.CheckAddsToCollider(voxel);
	}

	private Walker GetWalker(Dictionary<ulong, Walker> walkers, ulong code){
		Walker walker;

		if(!walkers.TryGetValue(code, out walker)){
			walker = new Walker();
			walkers.Add(code, walker);
		}

		return walker;
	}

	private void RemoveForgotten(Dictionary<ulong, Walker> walkers){
		this.cachedCodes.Clear();

		foreach(KeyValuePair<ulong, Walker> pair in walkers){
			if(Time.time - pair.Value.lastUpdate > FORGET_SECONDS)
				this.cachedCodes.Add(pair.Key);
		}

		for(int i=0; i < this.cachedCodes.Count; i++)
			walkers.Remove(this.cachedCodes[i]);
	}
}
