using System.Collections.Generic;
using UnityEngine;

/*
Client only. Every slash trail of the session: the ribbons blades leave while they swing (see SlashTrail and Game Details/Slash_Trails.md)
	Owned by the ChunkLoader (cl.slashTrails) and ticked in its LateUpdate, after the animators moved the blades this frame
	Started and stopped by animation events (AN_SlashTrailStartBehaviour, AN_SlashTrailStopBehaviour) of every player model,
	and by MobVisual for MOB actions (the trails of their model). Each client builds its own trails: nothing goes through the network
	Trails are pooled with their meshes, so swinging allocates nothing. With no trail active it does nothing
	Each trail is drawn on the layer of its model: the local player's First Person trails only show in first person (layer 12) and
	its Third Person ones only on the death camera (layer 9), like the models themselves

	SeeTrailPoints (console): also draws the base to tip segment of every sample of every trail, and keeps a stopped trail
	frozen on screen for FREEZE_SECONDS, to tune base and tip points and the start and stop times of events
*/
public class SlashTrailRenderer{
	private ChunkLoader cl;
	private Material template;
	private Material pointsMaterial;
	private Dictionary<string, SlashTrailProfile> profiles = new Dictionary<string, SlashTrailProfile>();
	private HashSet<string> reportedMissing = new HashSet<string>();
	private List<SlashTrail> active = new List<SlashTrail>();
	private Stack<SlashTrail> pool = new Stack<SlashTrail>();

	// SeeTrailPoints
	public static bool showPoints = false;

	// The lit ParticleLit Shader Graph, shared with the particle emitters
	private static readonly string MATERIAL_RESPATH = "Particles/Materials/ParticleBase";
	private static readonly string POINTS_MATERIAL_RESPATH = "Materials/DebugHitArea";
	private static readonly int UNLIT_COLOR = Shader.PropertyToID("_UnlitColor");
	// Events of the same trail this close together are one start (a clip whose event runs twice in a frame)
	private static readonly float RESTART_SECONDS = 0.05f;
	private static readonly float FREEZE_SECONDS = 3f;
	// More trails at once are never drawn: the oldest is dropped
	private static readonly int MAX_TRAILS = 64;


	public SlashTrailRenderer(ChunkLoader cl){
		this.cl = cl;
		this.template = Resources.Load<Material>(MATERIAL_RESPATH);

		if(this.template == null || !this.template.HasProperty(SlashTrailProfile.TEXTURE_PROPERTY)){
			Debug.LogError($"[SlashTrailRenderer] Resources/{MATERIAL_RESPATH} is missing or doesn't use the ParticleLit shader: no slash trails are drawn");
			this.template = null;
			return;
		}

		foreach(SlashTrailProfile profile in SlashTrailProfile.LoadAll(this.template))
			this.profiles[profile.name] = profile;
	}

	/*
	Starts the trail of key, following source. Points are in the source's space (offsetsInBlocks: in blocks along its axes)
		A trail of the same key that is still emitting stops and fades, unless it just started (the same event twice)
		An unknown profile is logged once and draws nothing
	*/
	public void StartTrail(SlashTrailKey key, string profileName, Transform source, Transform space, Transform lightAnchor, Vector3 basePoint, Vector3 tipPoint, bool offsetsInBlocks, int layer){
		SlashTrailProfile profile;
		SlashTrail trail;
		int index;

		if(source == null || space == null || !TryGetProfile(profileName, out profile))
			return;

		index = FindEmitting(key);

		if(index >= 0){
			if(Time.time - this.active[index].startTime < RESTART_SECONDS)
				return;

			StopAt(index);
		}

		if(this.active.Count >= MAX_TRAILS)
			Release(0);

		trail = this.pool.Count > 0 ? this.pool.Pop() : new SlashTrail();
		trail.Begin(key, profile, source, space, lightAnchor, basePoint, tipPoint, offsetsInBlocks, layer, this.cl);
		this.active.Add(trail);
	}

	// Stops the trail of key: it fades out
	public void StopTrail(SlashTrailKey key){
		int index = FindEmitting(key);

		if(index >= 0)
			StopAt(index);
	}

	public bool HasProfile(string profileName){
		return !string.IsNullOrEmpty(profileName) && this.profiles.ContainsKey(profileName);
	}

	// After the animators: samples the blades, rebuilds the ribbons and draws them
	public void LateUpdate(float deltaTime){
		if(this.active.Count == 0)
			return;

		if(showPoints && this.pointsMaterial == null)
			LoadPointsMaterial();

		for(int i=this.active.Count - 1; i >= 0; i--){
			if(!this.active[i].Tick(deltaTime, this.cl)){
				Release(i);
				continue;
			}

			this.active[i].Draw();

			if(showPoints)
				this.active[i].DrawPoints(this.pointsMaterial);
		}
	}

	public void Dispose(){
		foreach(SlashTrail trail in this.active)
			trail.Dispose();
		foreach(SlashTrail trail in this.pool)
			trail.Dispose();
		foreach(SlashTrailProfile profile in this.profiles.Values){
			if(profile.material != null)
				Object.Destroy(profile.material);
		}
		if(this.pointsMaterial != null)
			Object.Destroy(this.pointsMaterial);

		this.pointsMaterial = null;
		this.active.Clear();
		this.pool.Clear();
		this.profiles.Clear();
	}

	private bool TryGetProfile(string profileName, out SlashTrailProfile profile){
		if(!string.IsNullOrEmpty(profileName) && this.profiles.TryGetValue(profileName, out profile))
			return true;

		profile = null;

		if(this.template != null && this.reportedMissing.Add(profileName ?? ""))
			Debug.LogError($"[SlashTrailRenderer] Trail profile \"{profileName}\" isn't in Resources/VFX/Trails/TRAIL_LIST.txt: its trails aren't drawn");

		return false;
	}

	private int FindEmitting(SlashTrailKey key){
		for(int i=0; i < this.active.Count; i++){
			if(this.active[i].IsEmitting() && this.active[i].key.Equals(key))
				return i;
		}

		return -1;
	}

	private void StopAt(int index){
		this.active[index].Stop();

		if(showPoints)
			this.active[index].Freeze(FREEZE_SECONDS);
	}

	private void Release(int index){
		SlashTrail trail = this.active[index];

		this.active.RemoveAt(index);
		this.pool.Push(trail);
	}

	private void LoadPointsMaterial(){
		Material material = Resources.Load<Material>(POINTS_MATERIAL_RESPATH);

		if(material == null){
			Debug.LogError($"[SlashTrailRenderer] Resources/{POINTS_MATERIAL_RESPATH} is missing: SeeTrailPoints can't draw");
			showPoints = false;
			return;
		}

		this.pointsMaterial = new Material(material);
		this.pointsMaterial.name = "SlashTrailPoints";

		if(this.pointsMaterial.HasProperty(UNLIT_COLOR))
			this.pointsMaterial.SetColor(UNLIT_COLOR, new Color(1f, 0.25f, 0.9f, 0.9f));
	}
}
