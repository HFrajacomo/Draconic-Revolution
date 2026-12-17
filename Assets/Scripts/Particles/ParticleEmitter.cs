using System.Collections.Generic;
using UnityEngine;

/*
Client only. Runtime of a ParticleEmitterDefinition: owns its particle systems (one per texture sheet row it uses) and spawns their particles
from the Anchor voxels near the camera. The particle systems have no emission or shape of their own: every particle is placed under an Anchor voxel,
picked among a few random ones for how well the player will see it fall (see ParticleEmissionHandler.Score).
While the emitter is close to its cap, particles left behind the camera are faded out early so new ones can spawn in view.
Particles are drawn with the lit ParticleLit Shader Graph, so HDRP lights them like the terrain. The voxel light of their spawn point
goes into their Custom1 data, which the renderer streams to TEXCOORD0.zw (TEXCOORD0.xy is the texture sheet UV).
They're created the first time the emitter starts and disabled after it has been stopped and empty for DISABLE_DELAY seconds.
Owned by the ParticleEmissionHandler
*/
public class ParticleEmitter{
	private static readonly float DISABLE_DELAY = 3f;
	private static readonly float MAX_ACCUMULATED = 4f;   // Particles owed at most, so a stall doesn't cause a burst
	private static readonly int CANDIDATES = 8;           // Anchor voxels compared to pick the spawn point of a particle
	private static readonly float SPAWN_FACE_OFFSET = 0.05f;
	private static readonly float SPAWN_SPREAD = 0.45f;
	private static readonly float MIN_LIFETIME = 0.1f;
	private static readonly float MIN_FALL_SPEED = 0.05f;
	private static readonly float VERTICAL_NOISE = 0.3f;  // Vertical noise relative to the horizontal one, so falling time stays close to the expected
	private static readonly float CULL_INTERVAL = 0.5f;   // Seconds between checks for particles left behind
	private static readonly float CULL_PRESSURE = 0.6f;   // Fraction of maxParticles alive from which particles left behind are faded out
	private static readonly float NAME_INTERVAL = 0.25f;  // Seconds between updates of the GameObject's name, in the Editor only

	// Vertex data sent to the ParticleLit Shader Graph: UV goes to TEXCOORD0.xy and Custom1XY (the voxel light) to TEXCOORD0.zw.
	// Also used by the snow of AmbientHandler, which is drawn with ParticleLit too
	public static readonly List<ParticleSystemVertexStream> VERTEX_STREAMS = new List<ParticleSystemVertexStream>{
		ParticleSystemVertexStream.Position,
		ParticleSystemVertexStream.Normal,
		ParticleSystemVertexStream.Color,
		ParticleSystemVertexStream.UV,
		ParticleSystemVertexStream.Custom1XY
	};

	private ParticleEmitterDefinition definition;
	private AnchorRegistration registration;
	private uint anchorBit;
	private Transform parent;
	private GameObject root;
	private ParticleSystem[] systems;    // Indexed by sheet row. Null for rows that aren't used
	private List<ParticleSystem> systemList = new List<ParticleSystem>();
	private ParticleSystem.Particle[] particleBuffer;   // Reused by Cull, sized to the capacity
	private List<Vector4>[] pendingLight;               // Per sheet row: voxel light of the particles emitted this frame, in order
	private List<Vector4> customBuffer;                 // Reused by ApplyPendingLight, sized to the capacity

	// Parameters ease from "from" to "to" while transition goes from 0 to 1
	private EmitterLevelParameters from = new EmitterLevelParameters();
	private EmitterLevelParameters to = new EmitterLevelParameters();
	private EmitterLevelParameters current = new EmitterLevelParameters();
	private float transition = 1f;
	private bool hasParameters = false;

	private int targetLevel = 0;         // 0 while stopped
	private float accumulated = 0f;
	private float idleTime = 0f;
	private float cullTimer = 0f;
	private float nameTimer = 0f;


	public ParticleEmitter(ParticleEmitterDefinition definition, Transform parent){
		this.definition = definition;
		this.registration = AnchorLoader.Get(definition.anchor);
		this.anchorBit = 1u << definition.anchor;
		this.parent = parent;
	}

	public ParticleEmitterDefinition GetDefinition(){return this.definition;}
	public int GetTargetLevel(){return this.targetLevel;}
	public float GetCurrentRate(){return this.hasParameters ? this.current.rate : 0f;}

	/*
	level is the current level of its Anchor, inBiome whether the player is in one of its biomes and nearby the Anchor voxels near the camera
	*/
	public void Update(int level, bool inBiome, List<AnchorSample> nearby, ParticleEmissionHandler handler, float deltaTime){
		int newTarget = inBiome && this.definition.IsActiveAt(level) ? level : 0;
		int alive;
		float rate;

		if(newTarget != this.targetLevel)
			SetTarget(newTarget);

		if(!this.hasParameters)
			return;

		if(this.transition < 1f){
			this.transition = this.definition.transitionSeconds > 0f ? Mathf.Min(1f, this.transition + deltaTime / this.definition.transitionSeconds) : 1f;
			this.current.Lerp(this.from, this.to, Mathf.SmoothStep(0f, 1f, this.transition));
		}

		if(this.targetLevel > 0)
			Enable();

		if(this.root == null || !this.root.activeSelf)
			return;

		alive = CountParticles();
		ApplyModules(handler);

		if(this.targetLevel == 0 && this.transition >= 1f){
			this.accumulated = 0f;

			if(alive == 0){
				this.idleTime += deltaTime;

				if(this.idleTime >= DISABLE_DELAY)
					this.root.SetActive(false);
			}

			UpdateEditorName(alive, 0f, deltaTime);
			return;
		}

		this.idleTime = 0f;
		this.cullTimer += deltaTime;

		if(this.cullTimer >= CULL_INTERVAL){
			this.cullTimer = 0f;

			if(alive >= this.current.maxParticles * CULL_PRESSURE)
				Cull(handler);
		}

		rate = this.current.rate;
		rate *= Mathf.Lerp(1f, this.current.windRate, handler.GetWindStrength());
		rate *= Mathf.Lerp(1f, this.current.rainRate, handler.GetRain());
		this.accumulated = Mathf.Min(this.accumulated + rate * deltaTime, MAX_ACCUMULATED);

		while(this.accumulated >= 1f && alive < this.current.maxParticles){
			if(nearby.Count == 0 || !TryEmit(nearby, handler)){
				this.accumulated = 0f;
				break;
			}

			this.accumulated -= 1f;
			alive++;
		}

		ApplyPendingLight();
		UpdateEditorName(alive, rate, deltaTime);
	}

	/*
	Shows the state of the emitter in the Hierarchy: Emitter <name> [L<level> · <alive>/<cap of the level> · <particles per second>/s].
	The cap and rate are the eased ones in use right now, wind and rain included in the rate. Calls are removed from builds
	*/
	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	private void UpdateEditorName(int alive, float rate, float deltaTime){
		this.nameTimer += deltaTime;

		if(this.nameTimer < NAME_INTERVAL)
			return;

		this.nameTimer = 0f;
		this.root.name = $"Emitter {this.definition.name} [L{this.targetLevel} · {alive}/{Mathf.CeilToInt(this.current.maxParticles)} · {rate:0.0}/s]";
	}

	public void Dispose(){
		if(this.root != null)
			Object.Destroy(this.root);

		this.root = null;
		this.systems = null;
		this.particleBuffer = null;
		this.pendingLight = null;
		this.customBuffer = null;
		this.systemList.Clear();
	}

	// Eases from the current parameters to the ones of the new level, or to a rate of 0 when stopping
	private void SetTarget(int level){
		this.targetLevel = level;

		if(level > 0){
			this.to.CopyFrom(this.definition.GetParameters(level));

			// Starting for the first time: only the rate eases in
			if(!this.hasParameters){
				this.current.CopyFrom(this.to);
				this.current.rate = 0f;
				this.hasParameters = true;
			}
		}
		else{
			if(!this.hasParameters)
				return;

			this.to.CopyFrom(this.current);
			this.to.rate = 0f;
		}

		this.from.CopyFrom(this.current);
		this.transition = 0f;
	}

	private void Enable(){
		if(this.root == null)
			Build();

		if(this.root.activeSelf)
			return;

		this.root.SetActive(true);

		foreach(ParticleSystem ps in this.systemList)
			ps.Play();

		this.idleTime = 0f;
	}

	private bool TryEmit(List<AnchorSample> nearby, ParticleEmissionHandler handler){
		AnchorSample sample, best = default(AnchorSample);
		ParticleSystem.EmitParams emit = new ParticleSystem.EmitParams();
		ParticleSystem system;
		Vector3 position;
		int row;
		float score, bestScore = float.MinValue;
		float fallSpeed, lifetime, drop;
		bool found = false;

		// Rolled first, so the spawn point is judged by how this particle will fall
		fallSpeed = Mathf.Max(MIN_FALL_SPEED, Random.Range(this.current.fallSpeed.x, this.current.fallSpeed.y));

		for(int i=0; i < CANDIDATES; i++){
			sample = nearby[Random.Range(0, nearby.Count)];

			if(!this.definition.TriggersIn(sample.biome))
				continue;

			score = handler.Score(sample, fallSpeed, this.current.lifetime.y);

			if(score > bestScore){
				bestScore = score;
				best = sample;
				found = true;
			}
		}

		if(!found)
			return false;

		// Falls from under the column of Anchor voxels the sample is part of, not from inside it
		best.block.y = handler.GetColumnBottom(best, this.anchorBit, this.definition.maxDropScan);
		row = this.definition.GetRow(best.code);
		system = this.systems[row];
		position = GetSpawnPosition(best);

		if(this.definition.lifetimeMode == EmitterLifetimeMode.UNTIL_GROUND){
			drop = handler.GetDropHeight(best, position.y, this.definition.maxDropScan);
			lifetime = drop < 0f ? this.current.lifetime.y : Mathf.Clamp(drop / fallSpeed, MIN_LIFETIME, this.current.lifetime.y);
		}
		else{
			lifetime = Random.Range(this.current.lifetime.x, this.current.lifetime.y);
		}

		emit.position = position;
		emit.velocity = new Vector3(0f, -fallSpeed, 0f);
		emit.startLifetime = lifetime;
		emit.startSize = Random.Range(this.current.size.x, this.current.size.y);
		emit.rotation = Random.Range(0f, 360f);
		emit.angularVelocity = Random.Range(this.current.rotationSpeed.x, this.current.rotationSpeed.y);
		emit.startColor = this.definition.GetTint(best.code);

		system.Emit(emit, 1);
		this.pendingLight[row].Add(handler.GetVoxelLight(position));
		return true;
	}

	/*
	Writes the voxel light of the particles emitted this frame into their Custom1 data. Particles emitted from script are added at the end
	of their system, and nothing is simulated before this runs, so they're the last ones of each system
	*/
	private void ApplyPendingLight(){
		List<Vector4> pending;
		ParticleSystem ps;
		int count, start;

		for(int row=0; row < this.systems.Length; row++){
			pending = this.pendingLight[row];

			if(pending == null || pending.Count == 0)
				continue;

			ps = this.systems[row];
			count = ps.GetCustomParticleData(this.customBuffer, ParticleSystemCustomData.Custom1);
			start = count - pending.Count;

			for(int i=0; i < pending.Count; i++){
				if(start + i >= 0)
					this.customBuffer[start + i] = pending[i];
			}

			ps.SetCustomParticleData(this.customBuffer, ParticleSystemCustomData.Custom1);
			pending.Clear();
		}
	}

	// Random point just below the bottom face of the voxel, since every particle falls
	private Vector3 GetSpawnPosition(AnchorSample sample){
		Vector3 center = sample.GetUnityCenter();

		return new Vector3(
			center.x + Random.Range(-SPAWN_SPREAD, SPAWN_SPREAD),
			center.y - 0.5f - SPAWN_FACE_OFFSET,
			center.z + Random.Range(-SPAWN_SPREAD, SPAWN_SPREAD)
		);
	}

	/*
	Shortens the life of the particles that are behind the camera and further than the Anchor's radius, so they fade out
	(their color over lifetime jumps to where fadeOut starts) and their slots go to particles in view
	*/
	private void Cull(ParticleEmissionHandler handler){
		Vector3 camera = handler.GetCameraPosition();
		Vector2 forward = handler.GetCameraForward();
		float radiusSqr = this.registration.radius * this.registration.radius;
		float dx, dz, limit;
		int count;
		bool changed;

		if(this.particleBuffer == null)
			return;

		foreach(ParticleSystem ps in this.systemList){
			count = ps.GetParticles(this.particleBuffer);
			changed = false;

			for(int i=0; i < count; i++){
				dx = this.particleBuffer[i].position.x - camera.x;
				dz = this.particleBuffer[i].position.z - camera.z;

				if(dx*dx + dz*dz <= radiusSqr || dx*forward.x + dz*forward.y > 0f)
					continue;

				limit = Mathf.Max(MIN_LIFETIME, this.definition.fadeOut * this.particleBuffer[i].startLifetime);

				if(this.particleBuffer[i].remainingLifetime > limit){
					this.particleBuffer[i].remainingLifetime = limit;
					changed = true;
				}
			}

			if(changed)
				ps.SetParticles(this.particleBuffer, count);
		}
	}

	private int CountParticles(){
		int count = 0;

		foreach(ParticleSystem ps in this.systemList)
			count += ps.particleCount;

		return count;
	}

	// Noise and wind follow the current parameters, so they also change the particles already alive
	private void ApplyModules(ParticleEmissionHandler handler){
		Vector2 wind = handler.GetWind();
		float strength = this.current.noiseStrength * Mathf.Lerp(1f, this.current.windNoise, handler.GetWindStrength());
		ParticleSystem.NoiseModule noise;
		ParticleSystem.VelocityOverLifetimeModule velocity;

		foreach(ParticleSystem ps in this.systemList){
			noise = ps.noise;
			noise.strengthX = strength;
			noise.strengthY = strength * VERTICAL_NOISE;
			noise.strengthZ = strength;
			noise.frequency = this.current.noiseFrequency;

			if(this.definition.windMovement){
				velocity = ps.velocityOverLifetime;
				velocity.x = wind.x * this.current.windInfluence;
				velocity.y = 0f;
				velocity.z = wind.y * this.current.windInfluence;
			}
		}
	}

	private void Build(){
		List<int> rows = this.definition.GetUsedRows();

		this.root = new GameObject($"Emitter {this.definition.name}");
		this.root.transform.SetParent(this.parent, false);
		this.systems = new ParticleSystem[this.definition.sheetRows];
		this.particleBuffer = new ParticleSystem.Particle[Mathf.Max(1, this.definition.capacity)];
		this.pendingLight = new List<Vector4>[this.definition.sheetRows];
		this.customBuffer = new List<Vector4>(Mathf.Max(1, this.definition.capacity));

		foreach(int row in rows){
			this.systems[row] = CreateSystem(row);
			this.systemList.Add(this.systems[row]);
			this.pendingLight[row] = new List<Vector4>();
		}
	}

	private ParticleSystem CreateSystem(int row){
		GameObject go = new GameObject($"Row {row}");
		ParticleSystem ps;
		ParticleSystemRenderer renderer;
		ParticleSystem.MainModule main;
		ParticleSystem.EmissionModule emission;
		ParticleSystem.ShapeModule shape;
		ParticleSystem.ColorOverLifetimeModule color;
		ParticleSystem.NoiseModule noise;
		ParticleSystem.VelocityOverLifetimeModule velocity;
		ParticleSystem.TextureSheetAnimationModule sheet;

		go.transform.SetParent(this.root.transform, false);
		ps = go.AddComponent<ParticleSystem>();
		ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

		main = ps.main;
		main.loop = true;
		main.playOnAwake = false;
		main.simulationSpace = ParticleSystemSimulationSpace.World;
		main.maxParticles = this.definition.capacity;
		main.startSpeed = 0f;
		main.startLifetime = 1f;
		main.gravityModifier = 0f;

		emission = ps.emission;
		emission.enabled = false;

		shape = ps.shape;
		shape.enabled = false;

		color = ps.colorOverLifetime;
		color.enabled = true;
		color.color = new ParticleSystem.MinMaxGradient(BuildFade());

		noise = ps.noise;
		noise.enabled = true;
		noise.separateAxes = true;
		noise.quality = ParticleSystemNoiseQuality.Medium;

		velocity = ps.velocityOverLifetime;
		velocity.enabled = this.definition.windMovement;
		velocity.space = ParticleSystemSimulationSpace.World;
		velocity.x = 0f;
		velocity.y = 0f;
		velocity.z = 0f;

		if(this.definition.sheetColumns * this.definition.sheetRows > 1){
			sheet = ps.textureSheetAnimation;
			sheet.enabled = true;
			sheet.mode = ParticleSystemAnimationMode.Grid;
			sheet.numTilesX = this.definition.sheetColumns;
			sheet.numTilesY = this.definition.sheetRows;
			sheet.animation = ParticleSystemAnimationType.SingleRow;
			sheet.rowMode = ParticleSystemAnimationRowMode.Custom;
			sheet.rowIndex = row;
			// A random column for every particle, kept for its whole life
			sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f, 0.999f);
			sheet.cycleCount = 1;
		}

		renderer = go.GetComponent<ParticleSystemRenderer>();
		renderer.renderMode = ParticleSystemRenderMode.Billboard;
		renderer.sharedMaterial = this.definition.material;
		renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
		renderer.receiveShadows = true;
		// The Custom Data module stays disabled, so it never overwrites the voxel light written by ApplyPendingLight
		renderer.SetActiveVertexStreams(VERTEX_STREAMS);

		ps.Play();
		return ps;
	}

	// UnityEngine.Gradient is written in full, since the project has its own global Gradient
	private UnityEngine.Gradient BuildFade(){
		UnityEngine.Gradient gradient = new UnityEngine.Gradient();
		List<GradientAlphaKey> alphas = new List<GradientAlphaKey>();

		alphas.Add(new GradientAlphaKey(this.definition.fadeIn > 0f ? 0f : 1f, 0f));

		if(this.definition.fadeIn > 0f)
			alphas.Add(new GradientAlphaKey(1f, this.definition.fadeIn));
		if(this.definition.fadeOut > 0f && 1f - this.definition.fadeOut > this.definition.fadeIn)
			alphas.Add(new GradientAlphaKey(1f, 1f - this.definition.fadeOut));

		alphas.Add(new GradientAlphaKey(this.definition.fadeOut > 0f ? 0f : 1f, 1f));

		gradient.SetKeys(
			new GradientColorKey[]{new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f)},
			alphas.ToArray()
		);

		return gradient;
	}
}
