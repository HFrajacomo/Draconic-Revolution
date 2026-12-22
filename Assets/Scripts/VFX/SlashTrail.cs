using UnityEngine;

/*
Client only. One slash trail: the ribbon a blade leaves behind while it swings (see SlashTrailRenderer and Game Details/Slash_Trails.md)
	source: what the blade is, a weapon attachment or a bone. Its base and tip points are given in its own space
		offsetsInBlocks: the points are in blocks along the source's axes, so the source's scale doesn't change them (bones)
		Else they're in the source's local space, scaled with it (points found from an attachment's mesh)
	space: the model the trail belongs to (its animator object). Samples are kept in its local space, so the trail moves and turns
		with the character: running doesn't smear it, and a first person trail stays on screen while the camera turns
	lightAnchor: where the Voxel Light is read (the entity's feet), every LIGHT_INTERVAL seconds

	Drawn with the profile's copy of ParticleBase (the lit ParticleLit Shader Graph): TEXCOORD0.xy is the strip's UV and TEXCOORD0.zw the
	Voxel Light (natural, extra), like particles. The vertex color is the profile's tint. An emissive profile is lit as if extra light were 15

	While emitting, every frame the blade's base and tip are sampled. The newest sample always follows the blade, and a sample is kept
	every SAMPLE_INTERVAL of the lifetime, so at most MAX_SAMPLES are stored whatever the framerate. Samples older than the lifetime are dropped
	The ribbon is rebuilt every frame from the samples, with up to MAX_SUBDIVISIONS Catmull-Rom points between two of them where the blade turned,
	so a fast swing is an arc instead of a polygon. UV x is the age over the lifetime (0 at the blade), UV y goes from the base (0) to the tip (1)
	It stops emitting at Stop, after its profile's maxSeconds, or when its source is destroyed (unequipped). Then it fades out and is finished
	Its own clock only runs while it isn't frozen (SeeTrailPoints keeps finished trails frozen for a while)
*/
public class SlashTrail{
	public SlashTrailKey key;
	public SlashTrailProfile profile;
	public int layer;
	public float startTime;

	private Transform source;
	private Transform space;
	private Transform lightAnchor;
	private Vector3 baseOffset;
	private Vector3 tipOffset;
	private bool offsetsInBlocks;
	private bool emitting;
	private float clock;
	private float frozenUntil;

	// Oldest first, in the space's local coordinates
	private Vector3[] sampleBase = new Vector3[MAX_SAMPLES];
	private Vector3[] sampleTip = new Vector3[MAX_SAMPLES];
	private float[] sampleTime = new float[MAX_SAMPLES];
	private int sampleCount;

	// Voxel Light
	private float natural = 1f;
	private float extra = 0f;
	private float lightTimer;

	// Ribbon
	private Mesh mesh;
	private Vector3[] vertices = new Vector3[MAX_POINTS * 2];
	private Vector4[] uvs = new Vector4[MAX_POINTS * 2];
	private Color[] colors = new Color[MAX_POINTS * 2];
	private int pointCount;
	private Bounds bounds;

	// SeeTrailPoints: one base to tip line per sample
	private Mesh debugMesh;
	private Vector3[] debugVertices = new Vector3[MAX_SAMPLES * 2];

	public static readonly int MAX_SAMPLES = 32;
	public static readonly int MAX_SUBDIVISIONS = 4;
	public static readonly int MAX_POINTS = (MAX_SAMPLES - 1) * MAX_SUBDIVISIONS + 1;
	// Degrees the blade may turn between two points of the ribbon before a Catmull-Rom point is added
	private static readonly float SUBDIVISION_ANGLE = 6f;
	// Fraction of the lifetime between two kept samples
	private static readonly float SAMPLE_INTERVAL = 1f / (MAX_SAMPLES - 4);
	private static readonly float LIGHT_INTERVAL = 0.2f;
	// Two quads a pair of points, shared by every trail
	private static int[] INDICES;
	private static int[] DEBUG_INDICES;


	public SlashTrail(){
		this.mesh = new Mesh();
		this.mesh.name = "SlashTrail";
		this.mesh.MarkDynamic();

		if(INDICES == null)
			BuildIndices();
	}

	public void Begin(SlashTrailKey key, SlashTrailProfile profile, Transform source, Transform space, Transform lightAnchor, Vector3 baseOffset, Vector3 tipOffset, bool offsetsInBlocks, int layer, ChunkLoader cl){
		this.key = key;
		this.profile = profile;
		this.source = source;
		this.space = space;
		this.lightAnchor = lightAnchor != null ? lightAnchor : space;
		this.offsetsInBlocks = offsetsInBlocks;
		this.layer = layer;
		this.startTime = Time.time;
		this.emitting = true;
		this.clock = 0f;
		this.frozenUntil = 0f;
		this.sampleCount = 0;
		this.pointCount = 0;
		this.lightTimer = 0f;

		// widthScale keeps the part of the blade next to its tip
		this.tipOffset = tipOffset;
		this.baseOffset = tipOffset + (baseOffset - tipOffset) * profile.widthScale;

		SampleLight(cl);
	}

	public bool IsEmitting(){return this.emitting;}
	public bool IsFrozen(){return Time.time < this.frozenUntil;}

	public void Stop(){
		this.emitting = false;
	}

	// SeeTrailPoints: stops aging for a while, so the whole swing can be looked at
	public void Freeze(float seconds){
		this.frozenUntil = Time.time + seconds;
	}

	// False once it faded out (or its model is gone): it goes back to the pool
	public bool Tick(float deltaTime, ChunkLoader cl){
		if(this.space == null)
			return false;

		if(!IsFrozen())
			this.clock += deltaTime;

		if(this.emitting){
			if(this.source == null || this.clock >= this.profile.maxSeconds)
				this.emitting = false;
			else
				AddSample();
		}

		DropExpired();

		if(!this.emitting && (this.sampleCount == 0 || GetAge(this.sampleTime[this.sampleCount - 1]) >= 1f))
			return false;

		this.lightTimer -= deltaTime;

		if(this.lightTimer <= 0f)
			SampleLight(cl);

		BuildRibbon();
		return true;
	}

	public void Draw(){
		RenderParams renderParams;

		if(this.pointCount < 2)
			return;

		renderParams = new RenderParams(this.profile.material);
		renderParams.layer = this.layer;
		renderParams.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
		renderParams.receiveShadows = false;
		renderParams.worldBounds = TransformBounds(this.bounds, this.space.localToWorldMatrix);

		Graphics.RenderMesh(renderParams, this.mesh, 0, this.space.localToWorldMatrix);
	}

	// SeeTrailPoints: the base to tip segment of every sample, in the debug material
	public void DrawPoints(Material material){
		RenderParams renderParams;

		if(this.sampleCount == 0 || material == null)
			return;

		if(this.debugMesh == null){
			this.debugMesh = new Mesh();
			this.debugMesh.name = "SlashTrailPoints";
			this.debugMesh.MarkDynamic();
		}

		for(int i=0; i < this.sampleCount; i++){
			this.debugVertices[i*2] = this.sampleBase[i];
			this.debugVertices[i*2 + 1] = this.sampleTip[i];
		}

		this.debugMesh.Clear(true);
		this.debugMesh.SetVertices(this.debugVertices, 0, this.sampleCount * 2);
		this.debugMesh.SetIndices(DEBUG_INDICES, 0, this.sampleCount * 2, MeshTopology.Lines, 0, true);

		renderParams = new RenderParams(material);
		renderParams.layer = this.layer;
		renderParams.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
		renderParams.receiveShadows = false;
		renderParams.worldBounds = TransformBounds(this.debugMesh.bounds, this.space.localToWorldMatrix);

		Graphics.RenderMesh(renderParams, this.debugMesh, 0, this.space.localToWorldMatrix);
	}

	public void Dispose(){
		if(this.mesh != null)
			Object.Destroy(this.mesh);
		if(this.debugMesh != null)
			Object.Destroy(this.debugMesh);

		this.mesh = null;
		this.debugMesh = null;
	}

	/*
	Base and tip of a weapon from its mesh, in the attachment's local space, so new weapons get trails without measuring them
		The blade lies along the longest axis of the mesh's bounds. The tip is the end of that axis farthest from the attachment's pivot,
		which is the grip in the hand. The base is baseFraction of the way from the tip back to the grip
		False when the attachment has no mesh
	*/
	public static bool GetBladePoints(GameObject attachment, float baseFraction, out Vector3 basePoint, out Vector3 tipPoint){
		MeshFilter filter = attachment != null ? attachment.GetComponentInChildren<MeshFilter>(true) : null;
		Bounds meshBounds;
		Vector3 size, grip;
		int axis;

		basePoint = Vector3.zero;
		tipPoint = Vector3.zero;

		if(filter == null || filter.sharedMesh == null)
			return false;

		meshBounds = GetBoundsInRoot(filter, attachment.transform);
		size = meshBounds.size;
		axis = size.x >= size.y && size.x >= size.z ? 0 : (size.y >= size.z ? 1 : 2);

		tipPoint = meshBounds.center;
		grip = meshBounds.center;

		// The far end from the pivot is the tip. The grip is where the pivot is along the blade, kept inside the mesh
		tipPoint[axis] = Mathf.Abs(meshBounds.max[axis]) >= Mathf.Abs(meshBounds.min[axis]) ? meshBounds.max[axis] : meshBounds.min[axis];
		grip[axis] = Mathf.Clamp(0f, meshBounds.min[axis], meshBounds.max[axis]);
		basePoint = Vector3.Lerp(tipPoint, grip, Mathf.Clamp01(baseFraction));

		return true;
	}

	// Bounds of the mesh in the attachment root's local space (the mesh may be on a child of it)
	private static Bounds GetBoundsInRoot(MeshFilter filter, Transform root){
		Bounds local = filter.sharedMesh.bounds;
		Bounds result;
		Vector3 corner;

		if(filter.transform == root)
			return local;

		result = new Bounds(root.InverseTransformPoint(filter.transform.TransformPoint(local.min)), Vector3.zero);

		for(int i=0; i < 8; i++){
			corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.y : local.max.y, (i & 4) == 0 ? local.min.z : local.max.z);
			result.Encapsulate(root.InverseTransformPoint(filter.transform.TransformPoint(corner)));
		}

		return result;
	}

	private void AddSample(){
		Matrix4x4 toSpace = this.space.worldToLocalMatrix;
		Vector3 baseWorld, tipWorld;

		if(this.offsetsInBlocks){
			baseWorld = this.source.position + this.source.rotation * this.baseOffset;
			tipWorld = this.source.position + this.source.rotation * this.tipOffset;
		}
		else{
			baseWorld = this.source.TransformPoint(this.baseOffset);
			tipWorld = this.source.TransformPoint(this.tipOffset);
		}

		// The newest sample follows the blade. A new one is kept once the one before it is old enough
		if(this.sampleCount < 2 || GetAge(this.sampleTime[this.sampleCount - 2]) >= SAMPLE_INTERVAL){
			if(this.sampleCount == MAX_SAMPLES)
				RemoveOldest();

			this.sampleCount++;
		}

		this.sampleBase[this.sampleCount - 1] = toSpace.MultiplyPoint3x4(baseWorld);
		this.sampleTip[this.sampleCount - 1] = toSpace.MultiplyPoint3x4(tipWorld);
		this.sampleTime[this.sampleCount - 1] = this.clock;
	}

	// Keeps one expired sample at the end of the tail, so the tail reaches the end of the texture instead of popping
	private void DropExpired(){
		while(this.sampleCount >= 2 && GetAge(this.sampleTime[1]) >= 1f)
			RemoveOldest();
	}

	private void RemoveOldest(){
		for(int i=1; i < this.sampleCount; i++){
			this.sampleBase[i-1] = this.sampleBase[i];
			this.sampleTip[i-1] = this.sampleTip[i];
			this.sampleTime[i-1] = this.sampleTime[i];
		}

		this.sampleCount--;
	}

	// Age of a sample over the lifetime: 0 just sampled, 1 or more expired
	private float GetAge(float time){
		return (this.clock - time) / this.profile.lifetime;
	}

	private void SampleLight(ChunkLoader cl){
		float sampledNatural, sampledExtra;

		this.lightTimer = LIGHT_INTERVAL;

		if(cl == null || this.lightAnchor == null)
			return;

		if(EntityVoxelLight.SampleAt(cl, this.lightAnchor.position, out sampledNatural, out sampledExtra)){
			this.natural = sampledNatural;
			this.extra = sampledExtra;
		}
	}

	private void BuildRibbon(){
		int subdivisions;
		float t;

		this.pointCount = 0;

		if(this.sampleCount < 2){
			this.mesh.Clear(true);
			return;
		}

		this.bounds = new Bounds(this.sampleTip[0], Vector3.zero);

		for(int i=0; i < this.sampleCount - 1; i++){
			subdivisions = GetSubdivisions(i);

			for(int s=0; s < subdivisions; s++){
				t = (float)s / subdivisions;
				AddPoint(i, t);
			}
		}

		AddPoint(this.sampleCount - 2, 1f);

		this.mesh.Clear(true);
		this.mesh.SetVertices(this.vertices, 0, this.pointCount * 2);
		this.mesh.SetUVs(0, this.uvs, 0, this.pointCount * 2);
		this.mesh.SetColors(this.colors, 0, this.pointCount * 2);
		this.mesh.SetIndices(INDICES, 0, (this.pointCount - 1) * 6, MeshTopology.Triangles, 0, false);
		this.mesh.bounds = this.bounds;
	}

	// More points where the blade turned more between two samples
	private int GetSubdivisions(int i){
		float angle = Vector3.Angle(this.sampleTip[i] - this.sampleBase[i], this.sampleTip[i+1] - this.sampleBase[i+1]);

		return Mathf.Clamp(Mathf.CeilToInt(angle / SUBDIVISION_ANGLE), 1, MAX_SUBDIVISIONS);
	}

	// Point at t between samples i and i+1
	private void AddPoint(int i, float t){
		int previous = Mathf.Max(i - 1, 0);
		int next = Mathf.Min(i + 2, this.sampleCount - 1);
		Vector3 basePoint = CatmullRom(this.sampleBase[previous], this.sampleBase[i], this.sampleBase[i+1], this.sampleBase[next], t);
		Vector3 tipPoint = CatmullRom(this.sampleTip[previous], this.sampleTip[i], this.sampleTip[i+1], this.sampleTip[next], t);
		float age = Mathf.Clamp01(GetAge(Mathf.Lerp(this.sampleTime[i], this.sampleTime[i+1], t)));
		float extraLight = this.profile.emissive ? 1f : this.extra;
		int v = this.pointCount * 2;

		this.vertices[v] = basePoint;
		this.vertices[v + 1] = tipPoint;
		this.uvs[v] = new Vector4(age, 0f, this.natural, extraLight);
		this.uvs[v + 1] = new Vector4(age, 1f, this.natural, extraLight);
		this.colors[v] = this.profile.color;
		this.colors[v + 1] = this.profile.color;
		this.bounds.Encapsulate(basePoint);
		this.bounds.Encapsulate(tipPoint);
		this.pointCount++;
	}

	private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t){
		float t2 = t * t;
		float t3 = t2 * t;

		return 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
	}

	private static Bounds TransformBounds(Bounds local, Matrix4x4 matrix){
		Vector3 center = matrix.MultiplyPoint3x4(local.center);
		Vector3 extents = local.extents;
		Vector3 worldExtents = new Vector3(
			Mathf.Abs(matrix.m00) * extents.x + Mathf.Abs(matrix.m01) * extents.y + Mathf.Abs(matrix.m02) * extents.z,
			Mathf.Abs(matrix.m10) * extents.x + Mathf.Abs(matrix.m11) * extents.y + Mathf.Abs(matrix.m12) * extents.z,
			Mathf.Abs(matrix.m20) * extents.x + Mathf.Abs(matrix.m21) * extents.y + Mathf.Abs(matrix.m22) * extents.z);

		return new Bounds(center, worldExtents * 2f);
	}

	// Point k is vertices 2k (base) and 2k+1 (tip). Faces aren't culled, so the winding doesn't matter
	private static void BuildIndices(){
		INDICES = new int[(MAX_POINTS - 1) * 6];
		DEBUG_INDICES = new int[MAX_SAMPLES * 2];

		for(int k=0; k < MAX_POINTS - 1; k++){
			INDICES[k*6] = k*2;
			INDICES[k*6 + 1] = k*2 + 1;
			INDICES[k*6 + 2] = k*2 + 3;
			INDICES[k*6 + 3] = k*2;
			INDICES[k*6 + 4] = k*2 + 3;
			INDICES[k*6 + 5] = k*2 + 2;
		}

		for(int i=0; i < DEBUG_INDICES.Length; i++)
			DEBUG_INDICES[i] = i;
	}
}
