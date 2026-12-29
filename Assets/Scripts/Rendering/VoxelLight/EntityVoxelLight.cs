using System.Collections.Generic;
using UnityEngine;

/*
Client only. Samples the Voxel Light around an entity (players, dropped items) and sends it to the
_EntityLightNatural and _EntityLightExtra properties of its renderers, so entities are as dark as the blocks around them.
In menus there are no chunks to sample, so the light is set once with SetFixedLight.
Values are applied per material through MaterialPropertyBlocks, merging with blocks set by other systems (AttachmentInstantiator).
They're only applied when the light changes. Code that adds renderers to an entity, or replaces their materials or blocks, must call MarkDirty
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
	private float appliedNatural = 1f;
	private float appliedExtra = 0f;
	private float sampleTimer = 0f;
	private float refreshTimer = 0f;
	private bool isDirty = true; // The renderers changed, so they're searched again and get the light even if it's the same
	private bool hasSample = false;
	private bool isFixed = false;

	private static readonly float SAMPLE_INTERVAL = 0.2f;
	private static readonly float REFRESH_INTERVAL = 2f; // Applies the light again even if nothing was marked, in case a change was missed
	private static readonly float SMOOTHING_SPEED = 3f;
	private static readonly float CHANGE_THRESHOLD = 0.002f;
	private static readonly float SAMPLE_HEIGHT = 0.25f;
	private static readonly int NATURAL_ID = Shader.PropertyToID("_EntityLightNatural");
	private static readonly int EXTRA_ID = Shader.PropertyToID("_EntityLightExtra");


	public void SetChunkLoader(ChunkLoader cl){
		this.cl = cl;
	}

	// The renderers, materials or property blocks of an object changed, so the entity it belongs to (if any) applies its light again
	public static void MarkDirty(GameObject go){
		EntityVoxelLight entityLight = go.GetComponentInParent<EntityVoxelLight>(true);

		if(entityLight != null)
			entityLight.isDirty = true;
	}

	// Keeps the same light instead of sampling it. The values are the ones of _EntityLightNatural and _EntityLightExtra
	public void SetFixedLight(float natural, float extra){
		this.isFixed = true;
		this.natural = this.targetNatural = natural;
		this.extra = this.targetExtra = extra;
		this.isDirty = true;
		Apply();
	}

	void Awake(){
		this.block = new MaterialPropertyBlock();
	}

	void Update(){
		if(this.cl == null && !this.isFixed)
			return;

		float step = Time.deltaTime * SMOOTHING_SPEED;

		this.sampleTimer -= Time.deltaTime;
		this.refreshTimer -= Time.deltaTime;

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
		}

		this.natural = Mathf.MoveTowards(this.natural, this.targetNatural, step);
		this.extra = Mathf.MoveTowards(this.extra, this.targetExtra, step);

		if(this.refreshTimer <= 0f)
			this.isDirty = true;

		if(this.isDirty || NeedsApply(this.natural, this.targetNatural, this.appliedNatural) || NeedsApply(this.extra, this.targetExtra, this.appliedExtra))
			Apply();
	}

	// Small steps are skipped while the light moves, but the value it ends in is always applied
	private bool NeedsApply(float current, float target, float applied){
		if(current == applied)
			return false;

		return current == target || Mathf.Abs(current - applied) > CHANGE_THRESHOLD;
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
		if(this.isDirty){
			GetComponentsInChildren<Renderer>(true, this.renderers);
			this.isDirty = false;
			this.refreshTimer = REFRESH_INTERVAL;
		}

		this.appliedNatural = this.natural;
		this.appliedExtra = this.extra;

		foreach(Renderer rend in this.renderers){
			// Destroyed since the last search, like a weapon that was put away
			if(rend == null)
				continue;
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
