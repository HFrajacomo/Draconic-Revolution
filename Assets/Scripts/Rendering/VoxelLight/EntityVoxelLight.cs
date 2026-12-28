using System.Collections.Generic;
using UnityEngine;

/*
Client only. Samples the Voxel Light around an entity (players, dropped items) and sends it to the
_EntityLightNatural and _EntityLightExtra properties of its renderers, so entities are as dark as the blocks around them.
In menus there are no chunks to sample, so the light is set once with SetFixedLight.
Values are applied per material through MaterialPropertyBlocks, merging with blocks set by other systems (AttachmentInstantiator)
*/
public class EntityVoxelLight : MonoBehaviour{
	private ChunkLoader cl;
	private MaterialPropertyBlock block;
	private List<Renderer> renderers = new List<Renderer>();
	private List<Material> materials = new List<Material>();

	private float natural = 1f;
	private float extra = 0f;
	private float targetNatural = 1f;
	private float targetExtra = 0f;
	private float sampleTimer = 0f;
	private bool hasSample = false;
	private bool isFixed = false;

	private static readonly float SAMPLE_INTERVAL = 0.2f;
	private static readonly float SMOOTHING_SPEED = 3f;
	private static readonly float CHANGE_THRESHOLD = 0.002f;
	private static readonly float SAMPLE_HEIGHT = 0.25f;
	private static readonly int NATURAL_ID = Shader.PropertyToID("_EntityLightNatural");
	private static readonly int EXTRA_ID = Shader.PropertyToID("_EntityLightExtra");


	public void SetChunkLoader(ChunkLoader cl){
		this.cl = cl;
	}

	// Keeps the same light instead of sampling it. The values are the ones of _EntityLightNatural and _EntityLightExtra
	public void SetFixedLight(float natural, float extra){
		this.isFixed = true;
		this.natural = this.targetNatural = natural;
		this.extra = this.targetExtra = extra;
		Apply();
	}

	void Awake(){
		this.block = new MaterialPropertyBlock();
	}

	void Update(){
		if(this.cl == null && !this.isFixed)
			return;

		this.sampleTimer -= Time.deltaTime;

		if(this.sampleTimer <= 0f){
			this.sampleTimer = SAMPLE_INTERVAL;

			if(!this.isFixed && Sample()){
				// The first sample is applied right away, so new entities don't fade in from full light
				if(!this.hasSample){
					this.natural = this.targetNatural;
					this.extra = this.targetExtra;
					this.hasSample = true;
				}
			}

			// Renderers change with equipment and held items, and other systems may replace their property blocks
			Apply();
			return;
		}

		float lastNatural = this.natural;
		float lastExtra = this.extra;
		float step = Time.deltaTime * SMOOTHING_SPEED;

		this.natural = Mathf.MoveTowards(this.natural, this.targetNatural, step);
		this.extra = Mathf.MoveTowards(this.extra, this.targetExtra, step);

		if(Mathf.Abs(lastNatural - this.natural) > CHANGE_THRESHOLD || Mathf.Abs(lastExtra - this.extra) > CHANGE_THRESHOLD)
			Apply();
	}

	// A chunk without light yet keeps the last targets
	private bool Sample(){
		float natural, extra;

		if(!SampleAt(this.cl, this.transform.position, out natural, out extra))
			return false;

		this.targetNatural = natural;
		this.targetExtra = extra;
		return true;
	}

	/*
	Voxel Light of an entity whose pivot (feet) is at pos, a Unity position: natural and extra normalized like _EntityLightNatural and _EntityLightExtra
		Takes the brightest of the block it's in and the one above it, since its pivot may touch the ground block
		False while that chunk has no light yet. Also used by effects that follow an entity (SlashTrail)
	*/
	public static bool SampleAt(ChunkLoader cl, Vector3 pos, out float natural, out float extra){
		Vector3 samplePos = pos + Vector3.up * SAMPLE_HEIGHT;
		CastCoord lower = WorldOrigin.ToCastCoord(samplePos);
		CastCoord upper = WorldOrigin.ToCastCoord(samplePos + Vector3.up);

		int naturalLevel = Mathf.Max(cl.GetLight(lower), cl.GetLight(upper));
		int extraLevel = Mathf.Max(cl.GetLight(lower, isNatural:false), cl.GetLight(upper, isNatural:false));

		natural = 1f;
		extra = 0f;

		if(naturalLevel < 0 || extraLevel < 0)
			return false;

		// Same normalization as the Light UV of chunk meshes (see VoxelLightIntensity.hlsl)
		natural = naturalLevel / 15f;
		extra = Mathf.Max(0, extraLevel - 1) / 15f;
		return true;
	}

	private void Apply(){
		GetComponentsInChildren<Renderer>(true, this.renderers);

		foreach(Renderer rend in this.renderers){
			if(!(rend is MeshRenderer) && !(rend is SkinnedMeshRenderer))
				continue;

			rend.GetSharedMaterials(this.materials);

			for(int i=0; i < this.materials.Count; i++){
				rend.GetPropertyBlock(this.block, i);
				this.block.SetFloat(NATURAL_ID, this.natural);
				this.block.SetFloat(EXTRA_ID, this.extra);
				rend.SetPropertyBlock(this.block, i);
			}
		}
	}
}
