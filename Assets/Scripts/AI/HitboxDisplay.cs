using System.Collections.Generic;
using UnityEngine;

/*
Client only, debug (SeeHitboxes command). Draws entity hitboxes as wireframe boxes, from the feet up (EntityDefinition.hitbox)
	CLIENT: every MOB (green), other player (cyan) and dropped item (yellow) this client shows, where it shows them. Rebuilt every
	frame from the EntityHandler, so the boxes follow the models exactly. These positions are interpolated, a little behind the Server
	BOTH: also the hitboxes the Server sent (HITBOXES, magenta), where combat tests them. They're kept absolute and converted every
	frame, so a Floating Origin shift doesn't move them, and dropped when no HITBOXES came for SERVER_STALE_SECONDS
	One mesh of lines, one submesh per color, drawn with DebugHitArea (Resources/Materials), seen through terrain and models
	Created by the first HITBOXVIEW that turns it on and destroyed by OFF or with the scene. Costs nothing while off
*/
public class HitboxDisplay : MonoBehaviour{
	private static HitboxDisplay instance;

	private static readonly string MATERIAL_RESPATH = "Materials/DebugHitArea";
	private static readonly float SERVER_STALE_SECONDS = 1f;
	private static readonly int UNLIT_COLOR = Shader.PropertyToID("_UnlitColor");

	// One submesh each
	private static readonly int SUBMESH_MOB = 0;
	private static readonly int SUBMESH_PLAYER = 1;
	private static readonly int SUBMESH_DROP = 2;
	private static readonly int SUBMESH_SERVER = 3;
	private static readonly int SUBMESH_COUNT = 4;
	private static readonly Color[] COLORS = new Color[]{
		new Color(0.3f, 1f, 0.3f, 0.9f),
		new Color(0.3f, 0.8f, 1f, 0.9f),
		new Color(1f, 0.85f, 0.2f, 0.9f),
		new Color(1f, 0.25f, 0.9f, 0.9f)
	};
	// Corner pairs of the 12 edges of a box. Corner i has +x when bit 0 is set, +y with bit 1 and +z with bit 2
	private static readonly int[] EDGES = new int[]{
		0,1, 2,3, 4,5, 6,7,
		0,2, 1,3, 4,6, 5,7,
		0,4, 1,5, 2,6, 3,7
	};

	private HitboxViewMode mode = HitboxViewMode.OFF;
	private EntityHandler entityHandler;
	private Material material;
	private Mesh mesh;
	private MeshRenderer meshRenderer;

	private List<Vector3> vertices = new List<Vector3>();
	private List<int>[] indices;
	private List<Vector3> feet = new List<Vector3>();
	private List<Vector3> sizes = new List<Vector3>();
	// Last HITBOXES, absolute
	private List<Vector3> serverFeet = new List<Vector3>();
	private List<Vector3> serverSizes = new List<Vector3>();
	private float serverTime;


	// HITBOXVIEW
	public static void SetMode(HitboxViewMode mode, EntityHandler entityHandler){
		if(mode == HitboxViewMode.OFF){
			if(instance != null)
				Destroy(instance.gameObject);

			instance = null;
			return;
		}

		if(instance == null)
			instance = new GameObject("HitboxDisplay").AddComponent<HitboxDisplay>();

		instance.mode = mode;
		instance.entityHandler = entityHandler;
		instance.serverFeet.Clear();
		instance.serverSizes.Clear();
	}

	// HITBOXES. feet are absolute. Ignored unless BOTH is on
	public static void SetServerBoxes(List<ushort> definitions, List<Vector3> feet){
		if(instance == null || instance.mode != HitboxViewMode.BOTH)
			return;

		instance.serverFeet.Clear();
		instance.serverSizes.Clear();

		for(int i=0; i < feet.Count; i++){
			if(definitions[i] >= EntityLoader.Count())
				continue;

			instance.serverFeet.Add(feet[i]);
			instance.serverSizes.Add(EntityLoader.GetDefinition(definitions[i]).hitbox);
		}

		instance.serverTime = Time.time;
	}

	void Awake(){
		this.material = Resources.Load<Material>(MATERIAL_RESPATH);
		this.indices = new List<int>[SUBMESH_COUNT];

		for(int i=0; i < SUBMESH_COUNT; i++)
			this.indices[i] = new List<int>();

		if(this.material == null){
			Debug.LogError($"[HitboxDisplay] Resources/{MATERIAL_RESPATH} is missing: SeeHitboxes can't draw");
			return;
		}

		this.mesh = new Mesh();
		this.mesh.MarkDynamic();
		// 8 vertices a box: past 8192 boxes 16-bit indices aren't enough
		this.mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
		gameObject.AddComponent<MeshFilter>().sharedMesh = this.mesh;
		this.meshRenderer = gameObject.AddComponent<MeshRenderer>();
		this.meshRenderer.sharedMaterials = BuildMaterials();
		this.meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
		this.meshRenderer.receiveShadows = false;
		SetColors();
	}

	// After every Update, so the entities already moved this frame
	void LateUpdate(){
		if(this.mesh == null || this.entityHandler == null)
			return;

		this.vertices.Clear();

		for(int i=0; i < SUBMESH_COUNT; i++)
			this.indices[i].Clear();

		AddClientBoxes(EntityType.MOB, SUBMESH_MOB);
		AddClientBoxes(EntityType.PLAYER, SUBMESH_PLAYER);
		AddClientBoxes(EntityType.DROP, SUBMESH_DROP);

		if(this.mode == HitboxViewMode.BOTH && Time.time - this.serverTime <= SERVER_STALE_SECONDS){
			for(int i=0; i < this.serverFeet.Count; i++)
				AddBox(WorldOrigin.ToUnity(this.serverFeet[i]), this.serverSizes[i], SUBMESH_SERVER);
		}

		this.mesh.Clear();
		this.mesh.SetVertices(this.vertices);
		this.mesh.subMeshCount = SUBMESH_COUNT;

		for(int i=0; i < SUBMESH_COUNT; i++)
			this.mesh.SetIndices(this.indices[i], MeshTopology.Lines, i, false);

		this.mesh.RecalculateBounds();
	}

	void OnDestroy(){
		if(this.mesh != null)
			Destroy(this.mesh);
		if(instance == this)
			instance = null;
	}

	private void AddClientBoxes(EntityType type, int submesh){
		this.feet.Clear();
		this.sizes.Clear();
		this.entityHandler.GetHitboxes(type, this.feet, this.sizes);

		for(int i=0; i < this.feet.Count; i++)
			AddBox(this.feet[i], this.sizes[i], submesh);
	}

	// A wireframe box from feet (Unity coordinates, the middle of its bottom) up, in a submesh
	private void AddBox(Vector3 feet, Vector3 size, int submesh){
		int first = this.vertices.Count;
		float halfX = size.x * 0.5f;
		float halfZ = size.z * 0.5f;
		List<int> lines = this.indices[submesh];

		for(int i=0; i < 8; i++)
			this.vertices.Add(feet + new Vector3((i & 1) == 0 ? -halfX : halfX, (i & 2) == 0 ? 0f : size.y, (i & 4) == 0 ? -halfZ : halfZ));

		for(int i=0; i < EDGES.Length; i++)
			lines.Add(first + EDGES[i]);
	}

	private Material[] BuildMaterials(){
		Material[] materials = new Material[SUBMESH_COUNT];

		for(int i=0; i < SUBMESH_COUNT; i++)
			materials[i] = this.material;

		return materials;
	}

	private void SetColors(){
		MaterialPropertyBlock block = new MaterialPropertyBlock();

		for(int i=0; i < SUBMESH_COUNT; i++){
			block.SetColor(UNLIT_COLOR, COLORS[i]);
			this.meshRenderer.SetPropertyBlock(block, i);
		}
	}
}
