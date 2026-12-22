using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

using Object = UnityEngine.Object;

/*
Client only. Draws the health and poise bars above monsters, all of them in one mesh and a single draw call
	A MOB shows its bar while it targets the local player (MOBTARGET) or for enemyBarHurtSeconds after it was hurt (MOBHEALTH),
	within enemyBarDistance blocks of the camera. Bars fade in and out over enemyBarFadeSeconds (COMBAT.json). Dead MOBs never show it,
	nor do MOBs whose health reached 0 (killed, with their death flag still on its way), so a MOB killed in one blow never shows a bar
	Only the MOBs in EntityHandler's bar list are looked at: a MOB enters it when it's hurt or targets the player, and leaves it once its bar faded out

	Each bar is a set of camera-facing quads: border, background, damage trail, health, poise background and poise. They're rebuilt every frame
	at the MOB's healthBarHeight (ModelDescriptor), scaled with distance so far bars stay readable
	Colors come from a small point-filtered palette texture (columns: colors, rows: opacity steps), picked by each quad's UV, since HDRP Unlit
	has no vertex colors. The material (Materials/EnemyHealthBar) is HDRP Unlit, transparent, drawn after post-processing (so biome color grading
	and bloom don't touch it) and depth tested, so terrain hides the bars
*/
public class EnemyHealthBars{
	private static readonly string MATERIAL_RESPATH = "Materials/EnemyHealthBar";
	private static readonly int COLOR_MAP_ID = Shader.PropertyToID("_UnlitColorMap");
	private static readonly int COLOR_ID = Shader.PropertyToID("_UnlitColor");

	// Sizes in blocks, at the scale of a bar closer than SCALE_DISTANCE
	private static readonly float WIDTH = 0.9f;
	private static readonly float HEALTH_HEIGHT = 0.1f;
	private static readonly float POISE_HEIGHT = 0.03f;
	private static readonly float BORDER = 0.015f;
	private static readonly float GAP = 0.01f;
	// Farther than this, bars grow with distance so they keep their size on screen
	private static readonly float SCALE_DISTANCE = 12f;

	// Palette: one column per color, one row per opacity step (row r has opacity (r+1)/ALPHA_STEPS)
	private static readonly int PALETTE_SIZE = 8;
	private static readonly int ALPHA_STEPS = 8;
	private static readonly int BORDER_COLOR = 0;
	private static readonly int BACKGROUND_COLOR = 1;
	private static readonly int TRAIL_COLOR = 2;
	private static readonly int HEALTH_COLOR = 3;
	private static readonly int POISE_BACKGROUND_COLOR = 4;
	private static readonly int POISE_COLOR = 5;
	private static readonly Color[] COLORS = {
		new Color(0.03f, 0.02f, 0.02f, 0.9f),
		new Color(0.16f, 0.11f, 0.1f, 0.85f),
		new Color(1f, 0.86f, 0.74f, 1f),
		new Color(0.76f, 0.14f, 0.12f, 1f),
		new Color(0.2f, 0.16f, 0.08f, 0.85f),
		new Color(0.95f, 0.74f, 0.22f, 1f)
	};

	private Material material;
	private Texture2D palette;
	private Mesh mesh;
	private RenderParams renderParams;
	private List<Vector3> vertices = new List<Vector3>();
	private List<Vector2> uvs = new List<Vector2>();
	private List<int> triangles = new List<int>();


	public EnemyHealthBars(){
		Material sharedMaterial = Resources.Load<Material>(MATERIAL_RESPATH);

		if(sharedMaterial == null){
			Debug.LogError($"[EnemyHealthBars] Couldn't load the {MATERIAL_RESPATH} material. Monsters won't show health bars");
			return;
		}

		this.palette = BuildPalette();
		this.material = new Material(sharedMaterial);
		this.material.SetTexture(COLOR_MAP_ID, this.palette);
		this.material.SetColor(COLOR_ID, Color.white);
		// The asset is already in this pass; this only sets the render queue, so no keyword (and no stripped shader variant) changes
		HDMaterial.SetRenderingPass(this.material, HDMaterial.RenderingPass.AfterPostProcess);

		this.mesh = new Mesh();
		this.mesh.name = "EnemyHealthBars";
		this.mesh.MarkDynamic();

		this.renderParams = new RenderParams(this.material);
		this.renderParams.shadowCastingMode = ShadowCastingMode.Off;
		this.renderParams.receiveShadows = false;
		this.renderParams.motionVectorMode = MotionVectorGenerationMode.ForceNoMotion;
		this.renderParams.lightProbeUsage = LightProbeUsage.Off;
		this.renderParams.reflectionProbeUsage = ReflectionProbeUsage.Off;
	}

	// Once per frame, after the MOBs were moved and the floating origin applied
	public void Render(EntityHandler entityHandler, Camera camera){
		if(this.material == null || camera == null)
			return;

		List<MobVisual> bars = entityHandler.GetBarVisuals();

		if(bars.Count == 0)
			return;

		CombatConfig config = AttackLoader.GetConfig();
		Transform view = camera.transform;
		Vector3 cameraPos = view.position;
		Vector3 right = view.right;
		Vector3 up = view.up;
		Vector3 forward = view.forward;
		Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
		Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
		float now = Time.time;
		float deltaTime = Time.deltaTime;
		float fadeStep = config.enemyBarFadeSeconds > 0f ? deltaTime / config.enemyBarFadeSeconds : 1f;
		float maxDistanceSqr = config.enemyBarDistance * config.enemyBarDistance;
		MobVisual visual;
		Vector3 center;
		float distanceSqr, scale;
		bool wanted;

		this.vertices.Clear();
		this.uvs.Clear();
		this.triangles.Clear();

		// Backwards: faded bars are swap-removed
		for(int i=bars.Count-1; i >= 0; i--){
			visual = bars[i];

			if(visual.IsRemoved()){
				entityHandler.RemoveBar(visual);
				continue;
			}

			center = visual.root.transform.position + new Vector3(0f, visual.GetBarHeight(), 0f);
			distanceSqr = (center - cameraPos).sqrMagnitude;
			wanted = (visual.targetsLocalPlayer || now < visual.barShowUntil) && !visual.IsDying() && distanceSqr <= maxDistanceSqr && visual.root.activeInHierarchy;

			visual.barAlpha = Mathf.MoveTowards(visual.barAlpha, wanted ? 1f : 0f, fadeStep);
			UpdateTrail(visual, config, now, deltaTime);

			if(visual.barAlpha <= 0f){
				if((!visual.targetsLocalPlayer && now >= visual.barShowUntil) || visual.IsDying())
					entityHandler.RemoveBar(visual);
				continue;
			}

			// Behind the camera
			if(Vector3.Dot(center - cameraPos, forward) <= 0f)
				continue;

			scale = Mathf.Max(1f, Mathf.Sqrt(distanceSqr) / SCALE_DISTANCE);
			AddBar(visual, center, right * scale, up * scale);

			min = Vector3.Min(min, center);
			max = Vector3.Max(max, center);
		}

		if(this.vertices.Count == 0)
			return;

		this.mesh.Clear();
		this.mesh.SetVertices(this.vertices);
		this.mesh.SetUVs(0, this.uvs);
		this.mesh.SetTriangles(this.triangles, 0, false);

		Bounds bounds = new Bounds();
		float extent = WIDTH * Mathf.Max(1f, config.enemyBarDistance / SCALE_DISTANCE);
		bounds.SetMinMax(min - new Vector3(extent, extent, extent), max + new Vector3(extent, extent, extent));
		this.mesh.bounds = bounds;
		this.renderParams.worldBounds = bounds;

		Graphics.RenderMesh(this.renderParams, this.mesh, 0, Matrix4x4.identity);
	}

	public void Dispose(){
		if(this.mesh != null)
			Object.Destroy(this.mesh);
		if(this.material != null)
			Object.Destroy(this.material);
		if(this.palette != null)
			Object.Destroy(this.palette);

		this.mesh = null;
		this.material = null;
		this.palette = null;
	}

	// The light part drains to the health once its hold is over, over damageTrailSeconds
	private void UpdateTrail(MobVisual visual, CombatConfig config, float now, float deltaTime){
		float health = visual.GetHealthFraction();

		if(visual.trailFraction <= health){
			visual.trailFraction = health;
			visual.trailSpeed = 0f;
			return;
		}
		if(now < visual.trailHoldUntil)
			return;

		if(visual.trailSpeed <= 0f)
			visual.trailSpeed = (visual.trailFraction - health) / Mathf.Max(config.damageTrailSeconds, 0.001f);

		visual.trailFraction = Mathf.Max(health, visual.trailFraction - visual.trailSpeed * deltaTime);
	}

	/*
	Quads of one bar, back to front (later quads are drawn over earlier ones): border, health background, trail, health,
	poise background, poise. right and up are the camera's axes, already scaled
	*/
	private void AddBar(MobVisual visual, Vector3 center, Vector3 right, Vector3 up){
		int alphaRow = Mathf.Clamp(Mathf.CeilToInt(visual.barAlpha * ALPHA_STEPS) - 1, 0, ALPHA_STEPS - 1);
		float half = WIDTH * 0.5f;
		float healthBottom = -HEALTH_HEIGHT * 0.5f;
		float healthTop = HEALTH_HEIGHT * 0.5f;
		float poiseTop = healthBottom - GAP;
		float poiseBottom = poiseTop - POISE_HEIGHT;
		float health = visual.GetHealthFraction();
		float trail = Mathf.Max(health, visual.trailFraction);
		float poise = visual.GetPoiseFraction();

		AddQuad(center, right, up, -half - BORDER, half + BORDER, poiseBottom - BORDER, healthTop + BORDER, BORDER_COLOR, alphaRow);
		AddQuad(center, right, up, -half, half, healthBottom, healthTop, BACKGROUND_COLOR, alphaRow);

		if(trail > health)
			AddQuad(center, right, up, -half + WIDTH * health, -half + WIDTH * trail, healthBottom, healthTop, TRAIL_COLOR, alphaRow);
		if(health > 0f)
			AddQuad(center, right, up, -half, -half + WIDTH * health, healthBottom, healthTop, HEALTH_COLOR, alphaRow);

		AddQuad(center, right, up, -half, half, poiseBottom, poiseTop, POISE_BACKGROUND_COLOR, alphaRow);

		if(poise > 0f)
			AddQuad(center, right, up, -half, -half + WIDTH * poise, poiseBottom, poiseTop, POISE_COLOR, alphaRow);
	}

	// A rectangle from (x0, y0) to (x1, y1) in the camera plane around the center, facing the camera
	private void AddQuad(Vector3 center, Vector3 right, Vector3 up, float x0, float x1, float y0, float y1, int color, int alphaRow){
		int start = this.vertices.Count;
		Vector2 uv = new Vector2((color + 0.5f) / PALETTE_SIZE, (alphaRow + 0.5f) / PALETTE_SIZE);

		this.vertices.Add(center + right * x0 + up * y0);
		this.vertices.Add(center + right * x0 + up * y1);
		this.vertices.Add(center + right * x1 + up * y1);
		this.vertices.Add(center + right * x1 + up * y0);

		for(int i=0; i < 4; i++)
			this.uvs.Add(uv);

		// Clockwise as seen from the camera
		this.triangles.Add(start);
		this.triangles.Add(start + 1);
		this.triangles.Add(start + 2);
		this.triangles.Add(start);
		this.triangles.Add(start + 2);
		this.triangles.Add(start + 3);
	}

	// Columns are the colors, rows the same colors at growing opacity
	private static Texture2D BuildPalette(){
		Texture2D texture = new Texture2D(PALETTE_SIZE, PALETTE_SIZE, TextureFormat.RGBA32, false, false);
		Color[] pixels = new Color[PALETTE_SIZE * PALETTE_SIZE];
		Color color;

		for(int row=0; row < PALETTE_SIZE; row++){
			for(int column=0; column < PALETTE_SIZE; column++){
				color = column < COLORS.Length ? COLORS[column] : Color.clear;
				color.a *= Mathf.Min(1f, (row + 1f) / ALPHA_STEPS);
				pixels[row * PALETTE_SIZE + column] = color;
			}
		}

		texture.name = "EnemyHealthBarPalette";
		texture.filterMode = FilterMode.Point;
		texture.wrapMode = TextureWrapMode.Clamp;
		texture.SetPixels(pixels);
		texture.Apply(false, true);
		return texture;
	}
}
