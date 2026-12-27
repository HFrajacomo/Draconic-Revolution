using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
Client only. Thin lines of wind that sweep past the player while it's outside, mostly during gusts (see Game Details/Wind_Streaks.md)
	Owned by the ChunkLoader (cl.windStreaks, only with the Particles option on) and ticked in its LateUpdate, after the camera moved
	The wind is the same on every client (see GlobalWindHandler), so nothing goes through the network. Each client places its own lines
	A line lives in the world: its path (see WindStreak) is placed once in open air, inside the view, and never moves with the camera
	Every line is a ribbon that faces the camera, in one mesh drawn once. Nothing is allocated after the constructor
	The material is a copy of the lit ParticleBase, so lines are as bright as the terrain. Its soft texture is made here, and it's smooth on
	purpose, unlike the Point filtered textures of the rest of the game
*/
public class WindStreakRenderer{
	private ChunkLoader cl;
	private WindStreakSettings settings;
	private Material material;
	private Texture2D texture;
	private Mesh mesh;
	private Camera viewCamera;
	private bool searchedCamera = false;
	private ushort waterCode;

	// The first activeCount are being drawn
	private WindStreak[] streaks;
	private int activeCount = 0;

	// How outside the camera is (0 to 1), and the same value eased over fadeSeconds, which multiplies the opacity
	private float outside = 0f;
	private float visibility = 0f;
	private float sampleTimer = 0f;

	// Mesh: point k of line n is vertices 2*(n*RIBBON_POINTS + k) and the next one
	private Vector3[] vertices;
	private Vector4[] uvs;
	private Color[] colors;
	private int[] indices;

	private static readonly string MATERIAL_RESPATH = "Particles/Materials/ParticleBase";
	private static readonly int RIBBON_POINTS = 32;
	private static readonly int PLACE_TRIES = 6;
	// Every other point of the path is checked when a line is placed
	private static readonly int PATH_CHECK_STEP = 2;
	private static readonly int PATH_CHECKS = (WindStreak.PATH_POINTS - 1) / PATH_CHECK_STEP + 1;
	private static readonly float SAMPLE_INTERVAL = 0.25f;
	private static readonly float DEFAULT_FOV = 60f;
	private static readonly int TEXTURE_SIZE = 16;
	// Share of the visible part that fades in from the tail and out to the head
	private static readonly float TAIL_FADE = 0.6f;
	private static readonly float HEAD_FADE = 0.2f;
	// Blocks from the ends of the path where the line fades, so it never starts or stops with a cut
	private static readonly float PATH_FADE = 2.5f;
	// Width where the line is fully faded, compared to its full width
	private static readonly float END_WIDTH = 0.4f;


	public WindStreakRenderer(ChunkLoader cl){
		Material template = Resources.Load<Material>(MATERIAL_RESPATH);
		int vertexCount;

		this.cl = cl;
		this.settings = WindStreakSettings.Load();

		if(this.settings == null)
			return;

		if(template == null || !template.HasProperty(SlashTrailProfile.TEXTURE_PROPERTY)){
			Debug.LogError($"[WindStreakRenderer] Resources/{MATERIAL_RESPATH} is missing or doesn't use the ParticleLit shader: no wind streaks are drawn");
			this.settings = null;
			return;
		}

		this.waterCode = VoxelLoader.GetBlockID("BASE_Water");
		this.streaks = new WindStreak[this.settings.amount.maxStreaks];

		for(int i=0; i < this.streaks.Length; i++)
			this.streaks[i] = new WindStreak();

		vertexCount = this.streaks.Length * RIBBON_POINTS * 2;
		this.vertices = new Vector3[vertexCount];
		this.uvs = new Vector4[vertexCount];
		this.colors = new Color[vertexCount];

		BuildIndices();
		BuildTexture();

		this.material = new Material(template);
		this.material.name = "WindStreak";
		this.material.SetTexture(SlashTrailProfile.TEXTURE_PROPERTY, this.texture);
		// Sets HDRP's keywords, render states and queue for the graph's transparent surface
		HDMaterial.ValidateMaterial(this.material);

		this.mesh = new Mesh();
		this.mesh.name = "WindStreaks";
		this.mesh.MarkDynamic();
	}

	public void LateUpdate(float deltaTime){
		if(this.settings == null)
			return;

		Profiler.BeginSample("WindStreakRenderer");
		Tick(deltaTime);
		Profiler.EndSample();
	}

	// The world was moved by -delta (see FloatingOrigin)
	public void ShiftOrigin(Vector3 delta){
		for(int i=0; i < this.activeCount; i++)
			this.streaks[i].Move(-delta);
	}

	public void Dispose(){
		if(this.mesh != null)
			Object.Destroy(this.mesh);
		if(this.material != null)
			Object.Destroy(this.material);
		if(this.texture != null)
			Object.Destroy(this.texture);

		this.mesh = null;
		this.material = null;
		this.texture = null;
		this.settings = null;
		this.activeCount = 0;
	}

	private void Tick(float deltaTime){
		Transform view = this.cl.cam != null ? this.cl.cam : this.cl.player;

		this.sampleTimer -= deltaTime;

		if(this.sampleTimer <= 0f){
			this.sampleTimer = SAMPLE_INTERVAL;
			this.outside = GetOutside();
		}

		this.visibility = Mathf.MoveTowards(this.visibility, this.outside, deltaTime / this.settings.look.fadeSeconds);

		if(this.visibility <= 0f){
			this.activeCount = 0;
			return;
		}

		// A finished line trades places with the last one, so its object is used again
		for(int i=this.activeCount - 1; i >= 0; i--){
			if(this.streaks[i].Tick(deltaTime))
				continue;

			this.activeCount--;
			Swap(i, this.activeCount);
		}

		TrySpawn(view, deltaTime);

		if(this.activeCount > 0)
			Draw(view.position);
	}

	/*
	How outside the camera is, from 0 to 1: how much open sky is around it, with the measurement of the Dynamic Reverb that the wind sound uses
		0 in ambiences without a sky and with the head in water
	*/
	private float GetOutside(){
		DynamicReverb probe;

		if(this.cl.ambientHandler == null || !this.cl.ambientHandler.IsSurfaceAmbience())
			return 0f;
		if(this.cl.playerPositionHandler.GetHeadVoxel() == this.waterCode)
			return 0f;

		probe = this.cl.playerPositionHandler.GetDynamicReverb();

		if(probe == null || !probe.HasProbed())
			return 0f;

		return Mathf.InverseLerp(this.settings.place.enclosedOpenness, this.settings.place.openOpenness, probe.GetSkyOpenness());
	}

	// Starts at most one line per frame, by chance: rarely in steady wind and often during a gust. Never in weak wind
	private void TrySpawn(Transform view, float deltaTime){
		WindStreakAmountSettings amount = this.settings.amount;
		WindStreakShapeSettings shape = this.settings.shape;
		Vector2 wind = this.cl.ambientHandler.GetNormalizedWind();
		float strength = wind.magnitude;
		float gust = this.cl.ambientHandler.GetGustLevel();
		float perSecond;
		WindStreak streak;

		if(this.activeCount == this.streaks.Length || strength <= amount.minWind)
			return;

		perSecond = (amount.steadyPerSecond + amount.gustPerSecond * gust) * Mathf.InverseLerp(amount.minWind, amount.fullWind, strength);
		perSecond *= this.visibility * Mathf.Lerp(1f, amount.rainFactor, this.cl.ambientHandler.GetSurfaceRainStrength());

		if(Random.value >= perSecond * deltaTime)
			return;

		streak = this.streaks[this.activeCount];
		streak.Shape(new Vector3(wind.x, 0f, wind.y) / strength, strength, Mathf.Lerp(shape.loopChance, shape.gustLoopChance, gust), shape, this.settings.look);

		if(Place(streak, view))
			this.activeCount++;
	}

	// Tries a few places for the middle of the path, inside the view. False if none of them leaves the whole path in open air
	private bool Place(WindStreak streak, Transform view){
		WindStreakPlaceSettings place = this.settings.place;
		// Horizontal, also while looking straight up or down
		Vector3 forward = Vector3.Cross(view.right, Vector3.up).normalized;
		float halfFov = GetHorizontalFov() * 0.5f;
		Vector3 current = Vector3.zero;
		Vector3 target;

		for(int i=0; i < PLACE_TRIES; i++){
			target = view.position + Quaternion.AngleAxis(Random.Range(-halfFov, halfFov), Vector3.up) * forward * Random.Range(place.minDistance, place.maxDistance);
			target.y += Random.Range(place.minHeight, place.maxHeight);

			streak.Move(target - current);
			current = target;

			if(IsInOpenAir(streak, view.position))
				return true;
		}

		return false;
	}

	/*
	Whether every point of the path is lit by the sky, out of solid voxels and water, and not too close to the camera
		Points are less than a block apart, so not even a thin wall is missed. Leaves aren't solid, so lines pass through them
		Also keeps the average light of the path, which lights the line
	*/
	private bool IsInOpenAir(WindStreak streak, Vector3 viewPosition){
		float minCameraDistance = this.settings.place.minCameraDistance;
		float naturalSum = 0f;
		float extraSum = 0f;
		Vector3 point;
		CastCoord coord;
		int natural;

		for(int i=0; i < WindStreak.PATH_POINTS; i+=PATH_CHECK_STEP){
			point = streak.GetPathPoint(i);

			if((point - viewPosition).sqrMagnitude < minCameraDistance * minCameraDistance)
				return false;

			coord = WorldOrigin.ToCastCoord(point);
			natural = this.cl.GetLight(coord);

			// -1: not loaded or not lit yet
			if(natural < this.settings.place.minLight || natural < 0 || IsBlocked(this.cl.GetBlock(coord)))
				return false;

			naturalSum += natural;
			extraSum += Mathf.Max(0, this.cl.GetLight(coord, isNatural:false) - 1);
		}

		// Same normalization as EntityVoxelLight.SampleAt
		streak.natural = naturalSum / (PATH_CHECKS * 15f);
		streak.extra = extraSum / (PATH_CHECKS * 15f);
		return true;
	}

	private static bool IsBlocked(ushort code){
		int obj;

		if(code <= ushort.MaxValue/2)
			return code >= BlockEncyclopediaECS.blockSolid.Length || BlockEncyclopediaECS.blockSolid[code] || BlockEncyclopediaECS.blockLiquid[code];

		obj = ushort.MaxValue - code;
		return obj >= BlockEncyclopediaECS.objectSolid.Length || BlockEncyclopediaECS.objectSolid[obj];
	}

	private void Draw(Vector3 viewPosition){
		RenderParams renderParams;
		Bounds bounds = new Bounds(this.streaks[0].GetPosition(this.streaks[0].GetHead()), Vector3.zero);
		float pixelSize = GetPixelSize();
		int vertexCount = this.activeCount * RIBBON_POINTS * 2;

		for(int i=0; i < this.activeCount; i++)
			BuildRibbon(i, viewPosition, pixelSize, ref bounds);

		// Room for the width of the ribbons
		bounds.Expand(1f);

		this.mesh.Clear(true);
		this.mesh.SetVertices(this.vertices, 0, vertexCount);
		this.mesh.SetUVs(0, this.uvs, 0, vertexCount);
		this.mesh.SetColors(this.colors, 0, vertexCount);
		this.mesh.SetIndices(this.indices, 0, this.activeCount * (RIBBON_POINTS - 1) * 6, MeshTopology.Triangles, 0, false);
		this.mesh.bounds = bounds;

		renderParams = new RenderParams(this.material);
		renderParams.shadowCastingMode = ShadowCastingMode.Off;
		renderParams.receiveShadows = false;
		renderParams.worldBounds = bounds;

		Graphics.RenderMesh(renderParams, this.mesh, 0, Matrix4x4.identity);
	}

	/*
	Writes the visible part of a line, wide toward the camera
		Fades at the tail, at the head, near the ends of the path and when the camera gets close to it
		A line thinner than minPixelWidth is drawn that wide and more transparent instead, so far lines don't flicker
	*/
	private void BuildRibbon(int index, Vector3 viewPosition, float pixelSize, ref Bounds bounds){
		WindStreak streak = this.streaks[index];
		WindStreakLookSettings look = this.settings.look;
		float minCameraDistance = this.settings.place.minCameraDistance;
		float length = streak.GetLength();
		float visibleLength = streak.GetVisibleLength();
		float tail = streak.GetHead() - visibleLength;
		float start = Mathf.Max(tail, 0f);
		float step = (Mathf.Min(streak.GetHead(), length) - start) / (RIBBON_POINTS - 1);
		int v = index * RIBBON_POINTS * 2;
		Vector3 position = streak.GetPosition(start);
		Vector3 previous = position;
		Vector3 next, toView, across;
		Vector3 lastAcross = Vector3.up;
		Vector4 uv = new Vector4(0f, 0f, streak.natural, streak.extra);
		Color color = look.tint;
		float distance, share, fade, width, minWidth, viewDistance;

		for(int i=0; i < RIBBON_POINTS; i++){
			distance = start + step * i;
			share = (distance - tail) / visibleLength;
			next = i < RIBBON_POINTS - 1 ? streak.GetPosition(distance + step) : position;

			toView = viewPosition - position;
			viewDistance = toView.magnitude;

			fade = WindStreak.SmoothStep(share / TAIL_FADE) * WindStreak.SmoothStep((1f - share) / HEAD_FADE);
			fade *= WindStreak.SmoothStep(distance / PATH_FADE) * WindStreak.SmoothStep((length - distance) / PATH_FADE);

			// The path and the camera on the same line have no side: the last one is kept
			across = Vector3.Cross(next - previous, toView);
			across = across.sqrMagnitude > 0.000001f ? across.normalized : lastAcross;
			lastAcross = across;

			width = this.settings.shape.width * Mathf.Lerp(END_WIDTH, 1f, fade);
			minWidth = look.minPixelWidth * pixelSize * viewDistance;

			// After the width, which only follows the shape of the line
			fade *= Mathf.InverseLerp(minCameraDistance * 0.5f, minCameraDistance, viewDistance);

			if(width < minWidth){
				fade *= width / minWidth;
				width = minWidth;
			}

			color.a = look.opacity * this.visibility * fade;
			uv.x = share;

			uv.y = 0f;
			this.vertices[v] = position - across * (width * 0.5f);
			this.uvs[v] = uv;
			this.colors[v] = color;

			uv.y = 1f;
			this.vertices[v + 1] = position + across * (width * 0.5f);
			this.uvs[v + 1] = uv;
			this.colors[v + 1] = color;

			bounds.Encapsulate(position);
			previous = position;
			position = next;
			v += 2;
		}
	}

	private void Swap(int a, int b){
		WindStreak streak = this.streaks[a];

		this.streaks[a] = this.streaks[b];
		this.streaks[b] = streak;
	}

	private Camera GetCamera(){
		if(!this.searchedCamera && this.cl.cam != null){
			this.viewCamera = this.cl.cam.GetComponent<Camera>();
			this.searchedCamera = true;
		}

		return this.viewCamera;
	}

	// In degrees
	private float GetHorizontalFov(){
		Camera camera = GetCamera();

		return camera != null ? Camera.VerticalToHorizontalFieldOfView(camera.fieldOfView, camera.aspect) : DEFAULT_FOV;
	}

	// Blocks that one pixel covers, one block away from the camera
	private float GetPixelSize(){
		Camera camera = GetCamera();
		float fov = camera != null ? camera.fieldOfView : DEFAULT_FOV;
		int height = camera != null ? camera.pixelHeight : Screen.height;

		return 2f * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) / Mathf.Max(height, 1);
	}

	// Faces aren't culled, so the winding doesn't matter
	private void BuildIndices(){
		int i = 0;
		int v;

		this.indices = new int[this.streaks.Length * (RIBBON_POINTS - 1) * 6];

		for(int n=0; n < this.streaks.Length; n++){
			for(int k=0; k < RIBBON_POINTS - 1; k++){
				v = (n * RIBBON_POINTS + k) * 2;

				this.indices[i++] = v;
				this.indices[i++] = v + 1;
				this.indices[i++] = v + 3;
				this.indices[i++] = v;
				this.indices[i++] = v + 3;
				this.indices[i++] = v + 2;
			}
		}
	}

	// White, solid in the middle of the line and see-through at its edges
	private void BuildTexture(){
		Color32[] pixels = new Color32[TEXTURE_SIZE];
		float edge;

		for(int y=0; y < TEXTURE_SIZE; y++){
			edge = 1f - Mathf.Abs((y + 0.5f) / TEXTURE_SIZE * 2f - 1f);
			pixels[y] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(WindStreak.SmoothStep(edge) * 255f));
		}

		this.texture = new Texture2D(1, TEXTURE_SIZE, TextureFormat.RGBA32, false);
		this.texture.name = "WindStreak";
		this.texture.filterMode = FilterMode.Bilinear;
		this.texture.wrapMode = TextureWrapMode.Clamp;
		this.texture.SetPixels32(pixels);
		this.texture.Apply(false, true);
	}
}
