using System.Collections.Generic;
using UnityEngine;

/*
Client only. Plays the ambient sounds around the player: caves, rain, underwater, wind, lava, leaves, seawater and water (see Game Details/Ambient_Sounds.md)
	Every SAMPLE_INTERVAL it measures where the player is (SampleSurroundings). Every frame it turns that, the weather and the wind into
	the target of each AmbientSoundChannel, which fades by itself
	Lava, leaves, seawater and water follow the amount of their voxels around the camera, measured by the AnchorHandler
	Its settings are in Resources/Audio/AMBIENT_SOUNDS.json. Owned by the ChunkLoader
*/
public class AmbientSoundHandler{
	private static readonly float SAMPLE_INTERVAL = 0.25f;
	private static readonly string WATER_BLOCK = "BASE_Water";
	// Below this strength the wind has no clear direction, and the last one is kept
	private static readonly float MIN_WIND = 0.01f;
	// Seconds the rain takes to sound muffled, or clear again
	private static readonly float MUFFLE_SECONDS = 0.5f;

	// Logs what was measured, once per sample
	public static bool showDebug = false;

	private ChunkLoader cl;
	private AmbientSoundSettings settings;
	private GameObject root;

	private AmbientSoundChannel cave;
	private AmbientSoundChannel rain;
	private AmbientSoundChannel underwater;
	private AmbientSoundChannel wind;
	private AnchorSound lava;
	private AnchorSound leaves;
	private AnchorSound seawater;
	private AnchorSound water;

	// Biomes where water sounds like the sea, indexed by biome code
	private bool[] oceanBiomes;

	// Blocks caves are made of, indexed by block code
	private bool[] naturalBlocks;
	private ushort waterCode;

	// Measured by SampleSurroundings
	private float sampleTimer = 0f;
	private float outside = 0f;        // 0: enclosed, 1: outside
	private float darkness = 0f;       // 0: lit by the sky, 1: dark
	private float caveness = 0f;       // How much this is a natural cave, from 0 to 1
	private float skyDistance = 0f;    // Blocks to the closest place under the open sky

	private float rainMuffling = 0f;   // 0: clear, 1: fully muffled


	public AmbientSoundHandler(ChunkLoader cl){
		this.cl = cl;
		this.settings = AudioLoader.GetAmbientSoundSettings();
		this.root = new GameObject("----- AmbientSounds -----");
		this.waterCode = VoxelLoader.GetBlockID(WATER_BLOCK);

		this.cave = new AmbientSoundChannel(cl.audioManager, this.settings.cave, this.root.transform);
		this.rain = new AmbientSoundChannel(cl.audioManager, this.settings.rain, this.root.transform);
		this.underwater = new AmbientSoundChannel(cl.audioManager, this.settings.underwater, this.root.transform);
		this.wind = new AmbientSoundChannel(cl.audioManager, this.settings.wind, this.root.transform, spread:this.settings.windBehaviour.spread);

		this.lava = new AnchorSound(cl.audioManager, this.settings.lava, "lava", this.root.transform);
		this.leaves = new AnchorSound(cl.audioManager, this.settings.leaves, "leaves", this.root.transform);
		this.seawater = new AnchorSound(cl.audioManager, this.settings.seawater, "seawater", this.root.transform);
		this.water = new AnchorSound(cl.audioManager, this.settings.water, "water", this.root.transform);

		BuildNaturalBlocks();
		BuildOceanBiomes();
	}

	public void Update(float deltaTime){
		Vector3 listener;

		// Destroyed with the scene
		if(this.root == null || this.cl.ambientHandler == null || this.cl.anchors == null)
			return;

		listener = this.cl.audioListenerObject.transform.position;
		this.sampleTimer -= deltaTime;

		if(this.sampleTimer <= 0f){
			this.sampleTimer = SAMPLE_INTERVAL;
			SampleSurroundings(listener);
		}

		// First, since it muffles the others
		this.underwater.target = this.cl.playerPositionHandler.GetHeadVoxel() == this.waterCode ? 1f : 0f;
		this.underwater.Update(deltaTime, listener);

		UpdateCave();
		UpdateRain(deltaTime);
		UpdateWind();

		this.cave.Update(deltaTime, listener);
		this.rain.Update(deltaTime, listener);
		this.wind.Update(deltaTime, listener);

		UpdateAnchorSounds(deltaTime, listener);
	}

	public void Dispose(){
		if(this.root != null)
			Object.Destroy(this.root);

		this.root = null;
	}

	private void UpdateCave(){
		this.cave.target = this.caveness;
		this.cave.gain = GetUnderwaterGain();
		this.cave.cutoff = GetCutoff(0f, AmbientSoundChannel.OPEN_CUTOFF);
	}

	private void UpdateRain(float deltaTime){
		RainCoverSettings cover = this.settings.rainCover;
		float strength = this.cl.ambientHandler.IsSnowInstead() ? 0f : this.cl.ambientHandler.GetSurfaceRainStrength();

		this.rainMuffling = Mathf.MoveTowards(this.rainMuffling, Mathf.Clamp01(this.skyDistance / cover.muffleDistance), deltaTime / MUFFLE_SECONDS);

		this.rain.target = strength * (1f - Mathf.Clamp01(this.skyDistance / cover.maxDistance));
		this.rain.gain = GetUnderwaterGain();
		this.rain.cutoff = GetCutoff(this.rainMuffling, cover.muffledCutoff);
	}

	// The strength changes the gain instead of the target, so gusts aren't slowed down by the fades
	private void UpdateWind(){
		WindSoundSettings behaviour = this.settings.windBehaviour;
		Vector2 windVector = this.cl.ambientHandler.GetNormalizedWind();
		float strength = windVector.magnitude;

		this.wind.target = this.cl.ambientHandler.IsSurfaceAmbience() ? this.outside : 0f;
		this.wind.gain = Mathf.Lerp(behaviour.calmVolume, 1f, strength) * GetUnderwaterGain();
		this.wind.pitch = Mathf.Lerp(behaviour.calmPitch, behaviour.strongPitch, strength);
		this.wind.cutoff = GetCutoff(0f, AmbientSoundChannel.OPEN_CUTOFF);

		// The vector points where the wind blows to, and it's heard from where it comes
		if(strength > MIN_WIND)
			this.wind.direction = new Vector3(-windVector.x, 0f, -windVector.y) / strength;
	}

	private void UpdateAnchorSounds(float deltaTime, Vector3 listener){
		bool inOcean = this.oceanBiomes[this.cl.playerPositionHandler.GetCurrentBiomeCode()];
		float windStrength = this.cl.ambientHandler.IsSurfaceAmbience() ? this.cl.ambientHandler.GetNormalizedWind().magnitude : 0f;

		UpdateAnchorSound(this.lava, true, 1f, deltaTime, listener);
		// Like the wind, its strength changes the gain so gusts aren't slowed down by the fades
		UpdateAnchorSound(this.leaves, true, Mathf.Lerp(this.settings.anchorBehaviour.leavesCalmVolume, 1f, windStrength), deltaTime, listener);
		UpdateAnchorSound(this.seawater, inOcean, 1f, deltaTime, listener);
		UpdateAnchorSound(this.water, !inOcean, 1f, deltaTime, listener);
	}

	/*
	Turns the voxels of the Anchors of a sound into its volume, direction and width. It needs minAmount voxels in range to start, and keeps
	playing until there are less than keepShare of them. canPlay: whether it can be heard in this place at all
	*/
	private void UpdateAnchorSound(AnchorSound sound, bool canPlay, float gain, float deltaTime, Vector3 listener){
		AnchorSoundSettings behaviour = this.settings.anchorBehaviour;
		Vector3 direction = Vector3.zero;
		float amount = 0f;
		float closeness = 0f;
		float length;

		foreach(int anchor in sound.anchors){
			amount += this.cl.anchors.GetEstimate(anchor);
			closeness += this.cl.anchors.GetCloseness(anchor);
			direction += this.cl.anchors.GetDirection(anchor);
		}

		sound.amount = amount;
		sound.closeness = closeness;
		sound.hasEnough = amount >= sound.entry.minAmount * (sound.hasEnough ? behaviour.keepShare : 1f);

		sound.channel.target = canPlay && sound.hasEnough ? Mathf.Clamp01(closeness / sound.entry.fullAmount) : 0f;
		sound.channel.gain = gain * GetUnderwaterGain();
		sound.channel.cutoff = GetCutoff(0f, AmbientSoundChannel.OPEN_CUTOFF);

		// With nothing in range the last direction is kept while it fades out
		if(closeness > 0f){
			length = direction.magnitude;
			// Voxels all around cancel each other, voxels on one side add up
			sound.channel.spread = Mathf.Lerp(behaviour.wideSpread, behaviour.narrowSpread, length / closeness / behaviour.narrowOneSidedness);

			if(length > 0f)
				sound.channel.direction = direction / length;
		}

		sound.channel.Update(deltaTime, listener);
	}

	// Part of their volume the other sounds keep, from how underwater the player is
	private float GetUnderwaterGain(){
		return Mathf.Lerp(1f, this.settings.underwaterMuffling.volume, this.underwater.GetLevel());
	}

	// Cutoff of a sound that is muffled (0 to 1) down to mufflingCutoff, and also by being underwater. Blended in octaves, like the ear hears it
	private float GetCutoff(float muffling, float mufflingCutoff){
		float open = AmbientSoundChannel.OPEN_CUTOFF;
		float own = open * Mathf.Pow(mufflingCutoff / open, muffling);
		float water = open * Mathf.Pow(this.settings.underwaterMuffling.cutoff / open, this.underwater.GetLevel());

		return Mathf.Min(own, water);
	}

	/*
	Measures the place of the camera:
		- outside, from the rays of the Dynamic Reverb that point up and reach open air
		- caveness, from being enclosed, dark and surrounded by natural blocks. In the Underground layer only the blocks matter
		- skyDistance, from the height maps around the camera
	*/
	private void SampleSurroundings(Vector3 listener){
		CaveDetectionSettings detection = this.settings.caveDetection;
		DynamicReverb probe = this.cl.playerPositionHandler.GetDynamicReverb();
		CastCoord coord = WorldOrigin.ToCastCoord(listener);
		float naturalShare = 0f;
		float natural;
		int light;

		if(probe != null && probe.HasProbed()){
			this.outside = Mathf.InverseLerp(detection.enclosedOpenness, detection.openOpenness, probe.GetSkyOpenness());
			naturalShare = probe.GetBlockShare(this.naturalBlocks);
		}

		light = Mathf.Max(this.cl.GetLight(coord), this.cl.GetLight(WorldOrigin.ToCastCoord(this.cl.playerPositionHandler.GetPlayerMiddlePoint().position)));

		// Keeps the last value while the light of the chunk isn't calculated
		if(light >= 0)
			this.darkness = 1f - Mathf.InverseLerp(detection.darkLight, detection.brightLight, light);

		natural = Mathf.InverseLerp(detection.minNaturalShare, detection.fullNaturalShare, naturalShare);

		if(coord.chunkY == (int)ChunkDepthID.UNDERGROUND)
			this.caveness = natural;
		else
			this.caveness = natural * this.darkness * (1f - this.outside);

		this.skyDistance = GetSkyDistance(coord);

		if(showDebug){
			Debug.Log($"[AmbientSounds] outside {this.outside:0.00}, darkness {this.darkness:0.00}, natural walls {naturalShare:0.00}, cave {this.caveness:0.00}, sky distance {this.skyDistance:0.0}");
			Debug.Log($"[AmbientSounds] in range (closeness): lava {this.lava}, leaves {this.leaves}, seawater {this.seawater}, water {this.water}");
		}
	}

	/*
	Blocks from the camera to the open sky: 0 under it. Otherwise, the closest of the camera's column and 8 columns searchRadius blocks around it,
	each one as far as its horizontal distance plus how deep the camera is below its highest light-blocking voxel
	*/
	private float GetSkyDistance(CastCoord coord){
		int radius = this.settings.rainCover.searchRadius;
		float closest = GetDepth(coord, 0, 0);

		if(closest <= 0f)
			return 0f;

		for(int x=-1; x <= 1; x++){
			for(int z=-1; z <= 1; z++){
				if(x != 0 || z != 0)
					closest = Mathf.Min(closest, GetDepth(coord, x*radius, z*radius) + radius * (x != 0 && z != 0 ? 1.4142f : 1f));
			}
		}

		return closest;
	}

	// Blocks the camera is below the highest light-blocking voxel of a column of its layer. Infinity if the column isn't loaded
	private float GetDepth(CastCoord coord, int offsetX, int offsetZ){
		int width = Chunk.chunkWidth;
		int x = coord.blockX + offsetX;
		int z = coord.blockZ + offsetZ;
		int moveX = Mathf.FloorToInt((float)x / width);
		int moveZ = Mathf.FloorToInt((float)z / width);
		ChunkPos pos = new ChunkPos(coord.chunkX + moveX, coord.chunkZ + moveZ, coord.chunkY);
		Chunk chunk;

		if(!this.cl.Contains(pos))
			return float.PositiveInfinity;

		chunk = this.cl.Get(pos);
		chunk.data.EnsureHeightMaps();

		return Mathf.Max(0, chunk.data.GetHeight((byte)(x - moveX*width), (byte)(z - moveZ*width)) - coord.blockY);
	}

	private void BuildNaturalBlocks(){
		this.naturalBlocks = new bool[VoxelLoader.GetAmountOfBlocks()];

		foreach(string block in this.settings.caveDetection.naturalBlocks){
			if(!VoxelLoader.HasVoxel(block) || !VoxelLoader.IsBlock(VoxelLoader.GetBlockID(block))){
				Debug.LogError($"[AMBIENT_SOUNDS] naturalBlocks has {block}, which isn't a block. It was ignored");
				continue;
			}

			this.naturalBlocks[VoxelLoader.GetBlockID(block)] = true;
		}
	}

	private void BuildOceanBiomes(){
		this.oceanBiomes = new bool[byte.MaxValue + 1];

		foreach(string biome in this.settings.anchorBehaviour.oceanBiomes){
			if(!BiomeLoader.HasCodename(biome)){
				Debug.LogError($"[AMBIENT_SOUNDS] oceanBiomes has the unknown biome {biome}. It was ignored");
				continue;
			}

			this.oceanBiomes[BiomeLoader.GetCode(biome)] = true;
		}
	}

	// A sound that follows the voxels of some Anchors
	private class AnchorSound{
		public readonly AnchorSoundEntry entry;
		public readonly AmbientSoundChannel channel;
		public readonly int[] anchors;

		// Voxels in range, and the same amount counting the closest ones more. Kept for showDebug
		public float amount = 0f;
		public float closeness = 0f;
		public bool hasEnough = false;


		public AnchorSound(AudioManager audioManager, AnchorSoundEntry entry, string section, Transform root){
			List<int> found = new List<int>();

			this.entry = entry;
			this.channel = new AmbientSoundChannel(audioManager, entry, root);

			foreach(string anchor in entry.anchors){
				if(!AnchorLoader.Has(anchor)){
					Debug.LogError($"[AMBIENT_SOUNDS] {section} listens to {anchor}, which isn't in ANCHOR_LIST. It was ignored");
					continue;
				}

				found.Add(AnchorLoader.GetIndex(anchor));
			}

			this.anchors = found.ToArray();
		}

		public override string ToString(){return $"{this.amount:0} ({this.closeness:0})";}
	}
}
