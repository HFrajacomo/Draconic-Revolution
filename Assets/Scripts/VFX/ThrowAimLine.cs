using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

/*
Client only. The line that shows where a throw lands, while the Use key is held with an action that throws its item (EA_ThrowItemBehaviour)
	It only shows once the arm is all the way up (PlayerActionController.IsThrowAimReady), and hides during the throw until the arm is up again
	Owned by the ChunkLoader (cl.throwAimLine) and ticked in its LateUpdate, after the camera moved
	The path is flown like the Server will (ProjectileSystem.StepProjectile): same launch point, speed (AD_Projectile.GetLaunchSpeed) and steps.
		It stops on the first solid voxel, with a white cube where it hits. It doesn't stop on creatures
	It's a dashed band, flat and upright, with real width, so it gets smaller with distance. It's hidden by what is in front of it
	The dashes are measured as the player sees them (degrees of the view, not blocks), so they look equally long near the hand and far away
	The band starts at the item in the hand and joins the real path little by little, until they meet where it lands. From the eyes, a band that
		starts at the eyes and goes where they look would be seen end-on
	One mesh, drawn twice (the band and the cube). Nothing is allocated after the constructor, and nothing is done while it's hidden
*/
public class ThrowAimLine{
	private ChunkLoader cl;
	private Material material;
	private Mesh mesh;
	private MaterialPropertyBlock markBlock;

	// The path, in Unity space (see WorldOrigin). Only the first pointCount are used
	private Vector3[] points = new Vector3[MAX_POINTS];
	private int pointCount = 0;
	private Vector3 eyes;

	// Where the path ended
	private bool hasHit;

	// Mesh: the 8 corners of the cube, then 4 vertices per point of the dashes: left, right, below and above
	private Vector3[] vertices = new Vector3[MARK_VERTICES + MAX_BAND_POINTS * POINT_VERTICES];
	private int[] markIndices;
	private int[] bandIndices = new int[MAX_BAND_POINTS * SEGMENT_INDICES];
	private int vertexCount;
	private int bandIndexCount;

	private static readonly string MATERIAL_RESPATH = "Materials/ThrowAim";
	private static readonly float TICK_SECONDS = 1f / TimeOfDay.tickRate;
	private static readonly int WORLD_HEIGHT = Chunk.chunkDepth * (Chunk.chunkMaxY + 1);
	// About 6 seconds of flight
	private static readonly int MAX_POINTS = 256;
	// Each step of the path is measured in this many pieces, since the first ones are long as seen from the eyes
	private static readonly int PIECES = 4;
	// Every piece, and the start and end of every dash
	private static readonly int MAX_BAND_POINTS = MAX_POINTS * PIECES + 512;
	private static readonly int MARK_VERTICES = 8;
	private static readonly int POINT_VERTICES = 4;
	private static readonly int MARK_INDICES = 36;
	private static readonly int SEGMENT_INDICES = 24; // Two quads, both with two sides, since the material only draws front faces
	private static readonly int BAND_SUBMESH = 0;
	private static readonly int MARK_SUBMESH = 1;
	private static readonly int UNLIT_COLOR = Shader.PropertyToID("_UnlitColor");
	private static readonly Color MARK_COLOR = new Color(1f, 1f, 1f, 0.9f);

	// Blocks to the right of and below the launch point (launchOffset ahead of the eyes) where the band starts, so it's seen leaving the item in
	// the hand. They follow the pose of Action - StartingThrow -FP (_HOLD in DevScripts/Animations/make_fp.py)
	private static readonly float HAND_RIGHT = 0.33f;
	private static readonly float HAND_DOWN = 0.14f;

	// Half of the band's width, in blocks. It's thin at the hand, which is close to the camera, and gets its full width this far along the path
	private static readonly float HALF_WIDTH_HAND = 0.012f;
	private static readonly float HALF_WIDTH = 0.08f;
	private static readonly float FULL_WIDTH_DISTANCE = 4f;
	// Length of a dash and of the gap after it, in degrees of the player's view
	private static readonly float DASH_ANGLE = 3f * Mathf.Deg2Rad;
	private static readonly float GAP_ANGLE = 2f * Mathf.Deg2Rad;
	// Half of the side of the cube
	private static readonly float MARK_HALF_SIZE = 0.1f;


	public ThrowAimLine(ChunkLoader cl){
		this.cl = cl;
		this.material = Resources.Load<Material>(MATERIAL_RESPATH);

		if(this.material == null){
			Debug.LogError($"[ThrowAimLine] Resources/{MATERIAL_RESPATH} is missing: the aim of throws isn't drawn");
			return;
		}

		BuildMarkIndices();
		this.mesh = new Mesh();
		this.mesh.name = "ThrowAimLine";
		this.mesh.MarkDynamic();
		this.markBlock = new MaterialPropertyBlock();
		this.markBlock.SetColor(UNLIT_COLOR, MARK_COLOR);
	}

	public void LateUpdate(){
		AttackDefinition attack;
		AD_Projectile delivery;

		if(this.mesh == null || !MainControllerManager.aiming || !this.cl.playerActionController.IsThrowAimReady())
			return;

		attack = this.cl.playerThrow != null ? this.cl.playerThrow.GetSelectedThrow() : null;
		delivery = attack != null ? attack.delivery as AD_Projectile : null;

		if(delivery == null)
			return;

		Profiler.BeginSample("ThrowAimLine");

		if(FindPath(delivery))
			Draw();

		Profiler.EndSample();
	}

	public void Dispose(){
		if(this.mesh != null)
			Object.Destroy(this.mesh);

		this.mesh = null;
	}

	// Fills points with the path of a throw made now. False when there is nothing to draw (the sheet wasn't received, or a wall is right ahead)
	private bool FindPath(AD_Projectile delivery){
		CharacterSheet sheet = this.cl.playerSheetController.GetSheet();
		float pitch = this.cl.playerPositionHandler.GetAimPitch();
		Vector3 scale, direction, velocity, position, delta;
		float distanceLeft = delivery.maxDistance;
		float length, time;

		this.pointCount = 0;
		this.hasHit = false;

		if(sheet == null)
			return false;

		scale = PlayerHitbox.GetScale(sheet.GetRace());
		this.eyes = this.cl.playerPositionHandler.GetPlayerWorldPosition() + Vector3.up * PlayerHitbox.GetEyeHeight(scale);
		direction = Quaternion.Euler(pitch, this.cl.playerPositionHandler.GetAimYaw(), 0f) * Vector3.forward;
		position = this.eyes + direction * delivery.launchOffset;
		velocity = direction * delivery.GetLaunchSpeed(pitch, PlayerHitbox.GetEyeHeightAboveFeet(scale), sheet);

		if(IsBlocked(Mathf.FloorToInt(position.x + 0.5f), Mathf.FloorToInt(position.y + 0.5f), Mathf.FloorToInt(position.z + 0.5f)))
			return false;

		this.points[this.pointCount++] = position;

		while(this.pointCount < MAX_POINTS && distanceLeft > 0.0001f){
			velocity.y -= delivery.gravity * TICK_SECONDS;
			delta = velocity * TICK_SECONDS;
			length = delta.magnitude;

			if(length <= 0f)
				break;

			if(length > distanceLeft){
				delta *= distanceLeft / length;
				length = distanceLeft;
			}

			time = FindVoxel(position, delta);

			if(time <= 1f){
				this.points[this.pointCount++] = position + delta * time;
				break;
			}

			position += delta;
			distanceLeft -= length;
			this.points[this.pointCount++] = position;
		}

		return this.pointCount > 1;
	}

	/*
	The voxel walk of ProjectileSystem.FindVoxel: the t (0 to 1) where start + delta * t enters the first solid voxel, or 2 when there is none
		Sets hasHit. Chunks that aren't loaded also stop it, without a mark
		Works in Unity space, whose origin is always a whole number of blocks away from the absolute one, so the voxels have the same edges
	*/
	private float FindVoxel(Vector3 start, Vector3 delta){
		float ox = start.x + 0.5f, oy = start.y + 0.5f, oz = start.z + 0.5f;
		int x = Mathf.FloorToInt(ox), y = Mathf.FloorToInt(oy), z = Mathf.FloorToInt(oz);
		int stepX = delta.x > 0f ? 1 : -1, stepY = delta.y > 0f ? 1 : -1, stepZ = delta.z > 0f ? 1 : -1;
		float deltaX = delta.x != 0f ? Mathf.Abs(1f / delta.x) : float.PositiveInfinity;
		float deltaY = delta.y != 0f ? Mathf.Abs(1f / delta.y) : float.PositiveInfinity;
		float deltaZ = delta.z != 0f ? Mathf.Abs(1f / delta.z) : float.PositiveInfinity;
		float maxX = delta.x != 0f ? (delta.x > 0f ? (x + 1 - ox) : (ox - x)) * deltaX : float.PositiveInfinity;
		float maxY = delta.y != 0f ? (delta.y > 0f ? (y + 1 - oy) : (oy - y)) * deltaY : float.PositiveInfinity;
		float maxZ = delta.z != 0f ? (delta.z > 0f ? (z + 1 - oz) : (oz - z)) * deltaZ : float.PositiveInfinity;
		float t;

		while(true){
			if(maxX < maxY && maxX < maxZ){
				t = maxX;
				x += stepX;
				maxX += deltaX;
			}
			else if(maxY < maxZ){
				t = maxY;
				y += stepY;
				maxY += deltaY;
			}
			else{
				t = maxZ;
				z += stepZ;
				maxZ += deltaZ;
			}

			if(t > 1f)
				return 2f;

			if(!IsBlocked(x, y, z))
				continue;

			this.hasHit = IsLoaded(x, y, z);
			return t;
		}
	}

	// Whether a throw stops in this voxel (Unity space): it's solid, its chunk isn't loaded or it's below the world
	private bool IsBlocked(int x, int y, int z){
		CastCoord coord;

		if(y >= WORLD_HEIGHT)
			return false;
		if(!IsLoaded(x, y, z))
			return true;

		coord = ToCoord(x, y, z);

		return VoxelLoader.CheckSolid(this.cl.Get(coord.GetChunkPos()).data.GetCell(coord.blockX, coord.blockY, coord.blockZ));
	}

	private bool IsLoaded(int x, int y, int z){
		return y >= 0 && this.cl.Contains(ToCoord(x, y, z).GetChunkPos());
	}

	private static CastCoord ToCoord(int x, int y, int z){
		return new CastCoord(x + WorldOrigin.GetOffsetX(), y, z + WorldOrigin.GetOffsetZ());
	}

	private void Draw(){
		Bounds bounds = new Bounds(this.points[0], Vector3.zero);
		RenderParams renderParams;

		BuildMark();
		BuildBand(ref bounds);

		// Room for the cube and the width of the band
		bounds.Expand(1f);

		this.mesh.Clear(true);
		this.mesh.subMeshCount = 2;
		this.mesh.SetVertices(this.vertices, 0, this.vertexCount);
		this.mesh.SetIndices(this.bandIndices, 0, this.bandIndexCount, MeshTopology.Triangles, BAND_SUBMESH, false);
		this.mesh.SetIndices(this.markIndices, 0, MARK_INDICES, MeshTopology.Triangles, MARK_SUBMESH, false);
		this.mesh.bounds = bounds;

		renderParams = new RenderParams(this.material);
		renderParams.shadowCastingMode = ShadowCastingMode.Off;
		renderParams.receiveShadows = false;
		renderParams.worldBounds = bounds;
		Graphics.RenderMesh(renderParams, this.mesh, BAND_SUBMESH, Matrix4x4.identity);

		if(!this.hasHit)
			return;

		renderParams.matProps = this.markBlock;
		Graphics.RenderMesh(renderParams, this.mesh, MARK_SUBMESH, Matrix4x4.identity);
	}

	// A cube where the throw hits. Corner i has +x when bit 0 is set, +y with bit 1 and +z with bit 2
	private void BuildMark(){
		Vector3 center = this.points[this.pointCount - 1];
		float s = MARK_HALF_SIZE;

		for(int i=0; i < MARK_VERTICES; i++)
			this.vertices[i] = center + new Vector3((i & 1) == 0 ? -s : s, (i & 2) == 0 ? -s : s, (i & 4) == 0 ? -s : s);
	}

	// Walks the path from the hand, adding the dashes and skipping the gaps. phase: how far into the current dash and its gap it is
	private void BuildBand(ref Bounds bounds){
		float yaw = this.cl.playerPositionHandler.GetAimYaw();
		Vector3 hand = Quaternion.Euler(this.cl.playerPositionHandler.GetAimPitch(), yaw, 0f) * new Vector3(HAND_RIGHT, -HAND_DOWN, 0f);
		Vector3 side = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
		Vector3 previous = this.points[0] + hand;
		Vector3 current, raw;
		float length = GetLength();
		float previousDistance = 0f;
		float distance = 0f;
		float phase = 0f;
		float segment, angle, done, need, t;
		bool inDash = true;

		this.vertexCount = MARK_VERTICES;
		this.bandIndexCount = 0;
		AddBandPoint(previous, 0f, side, false);
		bounds.Encapsulate(previous);

		for(int i=1; i < this.pointCount; i++){
			segment = (this.points[i] - this.points[i - 1]).magnitude;

			for(int piece=1; piece <= PIECES; piece++){
				raw = Vector3.Lerp(this.points[i - 1], this.points[i], (float)piece / PIECES);
				distance += segment / PIECES;
				current = raw + hand * (length > 0f ? Mathf.Clamp01(1f - distance / length) : 0f);

				// For angles this small, the distance between two directions is the angle in radians
				angle = ((current - this.eyes).normalized - (previous - this.eyes).normalized).magnitude;
				done = 0f;

				// Every dash or gap that ends inside this piece
				while(true){
					need = (inDash ? DASH_ANGLE : DASH_ANGLE + GAP_ANGLE) - phase;

					// Written this way so an invalid angle (NaN) also leaves the loop
					if(!(angle - done > need))
						break;

					done += need;
					t = done / angle;
					AddBandPoint(Vector3.Lerp(previous, current, t), Mathf.Lerp(previousDistance, distance, t), side, inDash);
					phase = inDash ? DASH_ANGLE : 0f;
					inDash = !inDash;
				}

				phase += angle - done;

				if(inDash)
					AddBandPoint(current, distance, side, true);

				previous = current;
				previousDistance = distance;
			}

			bounds.Encapsulate(previous);
		}
	}

	// Adds a point of a dash, distance blocks along the path. joined: the band goes on from the last point. False starts a new dash
	private void AddBandPoint(Vector3 position, float distance, Vector3 side, bool joined){
		float halfWidth = Mathf.Lerp(HALF_WIDTH_HAND, HALF_WIDTH, distance / FULL_WIDTH_DISTANCE);
		int first = this.vertexCount - POINT_VERTICES;

		if(this.vertexCount + POINT_VERTICES > this.vertices.Length)
			return;

		this.vertices[this.vertexCount++] = position - side * halfWidth;
		this.vertices[this.vertexCount++] = position + side * halfWidth;
		this.vertices[this.vertexCount++] = position - Vector3.up * halfWidth;
		this.vertices[this.vertexCount++] = position + Vector3.up * halfWidth;

		if(!joined)
			return;

		// The flat half (left and right), then the upright one (below and above), each seen from both sides
		for(int pair=first; pair < first + POINT_VERTICES; pair += 2){
			AddQuad(this.bandIndices, ref this.bandIndexCount, pair, pair + 1, pair + 1 + POINT_VERTICES, pair + POINT_VERTICES);
			AddQuad(this.bandIndices, ref this.bandIndexCount, pair, pair + POINT_VERTICES, pair + 1 + POINT_VERTICES, pair + 1);
		}
	}

	private float GetLength(){
		float length = 0f;

		for(int i=1; i < this.pointCount; i++)
			length += (this.points[i] - this.points[i - 1]).magnitude;

		return length;
	}

	private void BuildMarkIndices(){
		int i = 0;

		this.markIndices = new int[MARK_INDICES];
		AddQuad(this.markIndices, ref i, 0, 2, 3, 1);	// -z
		AddQuad(this.markIndices, ref i, 4, 5, 7, 6);	// +z
		AddQuad(this.markIndices, ref i, 0, 4, 6, 2);	// -x
		AddQuad(this.markIndices, ref i, 1, 3, 7, 5);	// +x
		AddQuad(this.markIndices, ref i, 0, 1, 5, 4);	// -y
		AddQuad(this.markIndices, ref i, 2, 6, 7, 3);	// +y
	}

	private static void AddQuad(int[] indices, ref int i, int a, int b, int c, int d){
		indices[i++] = a;
		indices[i++] = b;
		indices[i++] = c;
		indices[i++] = a;
		indices[i++] = c;
		indices[i++] = d;
	}
}
