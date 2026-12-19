using System.Collections.Generic;
using UnityEngine;

/*
Client only, debug (SeeHitArea command). Draws the volume of every attack the Server executed near this admin's player (HITAREA)
	The shape comes from the attack's own delivery (AttackDelivery.BuildHitAreaMesh), so it's exactly what the Server tested
	Red when it hit something, yellow when it hit nothing. The hitbox points it hit are white cubes. Each one fades out in SHOW_SECONDS
	Drawn with DebugHitArea (Resources/Materials): transparent and unlit, with depth test off, so it's seen through terrain
	Positions are kept absolute and converted every frame, so a Floating Origin shift doesn't move them
	Created on the first HITAREA and destroyed with the scene. Costs nothing while SeeHitArea is off
*/
public class HitAreaDisplay : MonoBehaviour{
	private static HitAreaDisplay instance;

	private static readonly string MATERIAL_RESPATH = "Materials/DebugHitArea";
	private static readonly float SHOW_SECONDS = 1.5f;
	private static readonly int MAX_SHOWN = 32;
	private static readonly float POINT_SIZE = 0.15f;
	private static readonly Color HIT_COLOR = new Color(1f, 0.2f, 0.15f, 0.35f);
	private static readonly Color MISS_COLOR = new Color(1f, 0.85f, 0.2f, 0.25f);
	private static readonly Color POINT_COLOR = new Color(1f, 1f, 1f, 0.9f);
	private static readonly int UNLIT_COLOR = Shader.PropertyToID("_UnlitColor");

	private Material material;
	private List<Shown> shown = new List<Shown>();
	private MaterialPropertyBlock block;
	private List<Vector3> vertices = new List<Vector3>();
	private List<int> areaTriangles = new List<int>();
	private List<int> pointTriangles = new List<int>();

	private class Shown{
		public GameObject gameObject;
		public MeshRenderer renderer;
		public Mesh mesh;
		public Vector3 absoluteOrigin;
		public float timeLeft;
		public Color areaColor;
	}


	// HITAREA. origin and points are absolute
	public static void Show(int attackCode, Vector3 origin, float yaw, float pitch, List<Vector3> points){
		if(!AttackLoader.IsValidCode(attackCode))
			return;

		if(instance == null)
			instance = new GameObject("HitAreaDisplay").AddComponent<HitAreaDisplay>();

		instance.Add(AttackLoader.Get(attackCode), origin, yaw, pitch, points);
	}

	void Awake(){
		this.material = Resources.Load<Material>(MATERIAL_RESPATH);
		this.block = new MaterialPropertyBlock();

		if(this.material == null)
			Debug.LogError($"[HitAreaDisplay] Resources/{MATERIAL_RESPATH} is missing: SeeHitArea can't draw");
	}

	void Update(){
		Shown entry;
		float alpha;

		for(int i=0; i < this.shown.Count; i++){
			entry = this.shown[i];

			if(!entry.gameObject.activeSelf)
				continue;

			entry.timeLeft -= Time.deltaTime;

			if(entry.timeLeft <= 0f){
				entry.gameObject.SetActive(false);
				continue;
			}

			alpha = entry.timeLeft / SHOW_SECONDS;
			entry.gameObject.transform.position = WorldOrigin.ToUnity(entry.absoluteOrigin);
			SetColors(entry, alpha);
		}
	}

	void OnDestroy(){
		for(int i=0; i < this.shown.Count; i++)
			Destroy(this.shown[i].mesh);
	}

	private void Add(AttackDefinition attack, Vector3 origin, float yaw, float pitch, List<Vector3> points){
		Shown entry;

		if(this.material == null)
			return;

		this.vertices.Clear();
		this.areaTriangles.Clear();
		this.pointTriangles.Clear();

		if(!attack.delivery.BuildHitAreaMesh(yaw, pitch, this.vertices, this.areaTriangles))
			return;

		for(int i=0; i < points.Count; i++)
			AddCube(points[i] - origin);

		entry = GetFreeEntry();
		entry.mesh.Clear();
		entry.mesh.SetVertices(this.vertices);
		entry.mesh.subMeshCount = 2;
		entry.mesh.SetTriangles(this.areaTriangles, 0);
		entry.mesh.SetTriangles(this.pointTriangles, 1);
		entry.mesh.RecalculateBounds();

		entry.absoluteOrigin = origin;
		entry.timeLeft = SHOW_SECONDS;
		entry.areaColor = points.Count > 0 ? HIT_COLOR : MISS_COLOR;
		entry.gameObject.transform.position = WorldOrigin.ToUnity(origin);
		entry.gameObject.SetActive(true);
		SetColors(entry, 1f);
	}

	// An inactive entry, or the one closest to fading out when MAX_SHOWN are shown
	private Shown GetFreeEntry(){
		Shown entry;
		Shown oldest = null;
		GameObject go;

		for(int i=0; i < this.shown.Count; i++){
			if(!this.shown[i].gameObject.activeSelf)
				return this.shown[i];
			if(oldest == null || this.shown[i].timeLeft < oldest.timeLeft)
				oldest = this.shown[i];
		}

		if(this.shown.Count >= MAX_SHOWN)
			return oldest;

		go = new GameObject("HitArea");
		go.transform.SetParent(this.transform, false);

		entry = new Shown();
		entry.gameObject = go;
		entry.mesh = new Mesh();
		entry.mesh.MarkDynamic();
		go.AddComponent<MeshFilter>().sharedMesh = entry.mesh;
		entry.renderer = go.AddComponent<MeshRenderer>();
		entry.renderer.sharedMaterials = new Material[]{this.material, this.material};
		entry.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
		entry.renderer.receiveShadows = false;

		this.shown.Add(entry);
		return entry;
	}

	private void SetColors(Shown entry, float alpha){
		Color area = entry.areaColor;
		Color point = POINT_COLOR;

		area.a *= alpha;
		point.a *= alpha;

		this.block.SetColor(UNLIT_COLOR, area);
		entry.renderer.SetPropertyBlock(this.block, 0);
		this.block.SetColor(UNLIT_COLOR, point);
		entry.renderer.SetPropertyBlock(this.block, 1);
	}

	// A small cube around center (relative to the origin), in the points submesh
	private void AddCube(Vector3 center){
		int first = this.vertices.Count;
		float s = POINT_SIZE * 0.5f;

		for(int i=0; i < 8; i++)
			this.vertices.Add(center + new Vector3((i & 1) == 0 ? -s : s, (i & 2) == 0 ? -s : s, (i & 4) == 0 ? -s : s));

		AddQuad(first, 0, 2, 3, 1);	// -z
		AddQuad(first, 4, 5, 7, 6);	// +z
		AddQuad(first, 0, 4, 6, 2);	// -x
		AddQuad(first, 1, 3, 7, 5);	// +x
		AddQuad(first, 0, 1, 5, 4);	// -y
		AddQuad(first, 2, 6, 7, 3);	// +y
	}

	private void AddQuad(int first, int a, int b, int c, int d){
		this.pointTriangles.Add(first + a);
		this.pointTriangles.Add(first + b);
		this.pointTriangles.Add(first + c);
		this.pointTriangles.Add(first + a);
		this.pointTriangles.Add(first + c);
		this.pointTriangles.Add(first + d);
	}
}
