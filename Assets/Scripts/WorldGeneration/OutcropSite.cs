using Unity.Mathematics;

/*
An outcrop placed in the world: its type, position, size, angle and random seed. Blittable, so the GenerateOutcropsJob gets it as it is.

Every outcrop splits the Surface into its own grid of square cells (its cellSize in OUTCROPS.json), with one site each at most.
The whole outcrop stays inside its cell, so a chunk only needs the site of its own cell in each grid (see WorldGenerator.GetOutcropSite).
Sites of different outcrops that would overlap are dropped (see WorldGenerator.FindOutcropSite). Everything only depends on the world seed and the cell
*/
public struct OutcropSite{
	// Points per side of the terrain samples around the site, and the distance between them, as a share of the radius
	public static readonly int GROUND_POINTS = 4;
	private static readonly float GROUND_SPACING = 0.8f;

	private static readonly float OFFSET_RANGE = 200f;

	public int outcrop;				// Index in WorldGenerationLoader.outcrops. -1 when the cell has no outcrop
	public int2 center;				// World X and Z
	public int reach;				// No voxel of the outcrop is farther than this from the center
	public uint seed;
	public float radius;
	public float height;
	public float elongation;
	public float2 direction;		// Cosine and sine of the angle of the outcrop
	public float2 offset;			// Shifts the noises of the outcrop, so each one samples different parts of them
	public float4x4 ground;			// Terrain height around the site, so each tower has one ground height instead of following the bumps under it
	public int waterLevel;			// OASIS: water fills every height below this one (see WorldGenerator.SetOasisLevel)


	// Site an outcrop would have in a cell, without its ground
	public static OutcropSite Create(int2 cell, int cellSize, int index, in OutcropData outcrop, int worldSeed){
		OutcropSite site = new OutcropSite();
		float angle, width, size;

		site.outcrop = index;
		site.seed = OutcropShape.Hash(cell.x, cell.y, (uint)worldSeed, OutcropShape.SALT_SITE + (uint)index);
		size = OutcropShape.Random(0, 0, site.seed, OutcropShape.SALT_RADIUS);

		// Boulders are mostly small, with a big one now and then
		if(outcrop.style == OutcropStyle.BOULDER)
			size = math.pow(size, outcrop.boulder.sizeBias);

		site.radius = math.lerp(outcrop.radius.x, outcrop.radius.y, size);
		site.height = math.lerp(outcrop.height.x, outcrop.height.y, OutcropShape.Random(0, 0, site.seed, OutcropShape.SALT_HEIGHT));
		site.elongation = math.lerp(outcrop.elongation.x, outcrop.elongation.y, OutcropShape.Random(0, 0, site.seed, OutcropShape.SALT_ELONGATION));
		site.offset = OFFSET_RANGE * new float2(OutcropShape.Random(0, 0, site.seed, OutcropShape.SALT_OFFSET), OutcropShape.Random(1, 0, site.seed, OutcropShape.SALT_OFFSET));

		angle = 2f*math.PI * OutcropShape.Random(0, 0, site.seed, OutcropShape.SALT_ANGLE);
		site.direction = new float2(math.cos(angle), math.sin(angle));

		// Smaller outcrops have more room to move inside the cell
		site.reach = OutcropShape.Reach(in outcrop, site.radius);
		width = cellSize - 2*site.reach;
		site.center.x = cell.x*cellSize + site.reach + (int)(width * OutcropShape.Random(0, 0, site.seed, OutcropShape.SALT_POSITION));
		site.center.y = cell.y*cellSize + site.reach + (int)(width * OutcropShape.Random(1, 0, site.seed, OutcropShape.SALT_POSITION));

		return site;
	}

	// World X and Z of a ground point
	public float2 GroundPosition(int i, int j){
		float2 p = (new float2(i, j) - (GROUND_POINTS-1)*0.5f) * this.radius * GROUND_SPACING;

		return new float2(this.center.x + p.x*this.direction.x - p.y*this.direction.y, this.center.y + p.x*this.direction.y + p.y*this.direction.x);
	}

	// Terrain height at a position of the outcrop, interpolated from the ground points
	public float GroundAt(float2 p){
		float2 position = math.clamp(p/(this.radius*GROUND_SPACING) + (GROUND_POINTS-1)*0.5f, 0f, GROUND_POINTS-1);
		int2 point = math.min((int2)position, GROUND_POINTS-2);
		float2 t = position - point;
		float4 near = this.ground[point.x];
		float4 far = this.ground[point.x+1];

		return math.lerp(math.lerp(near[point.y], near[point.y+1], t.y), math.lerp(far[point.y], far[point.y+1], t.y), t.x);
	}

	// Turns a world offset from the center into a position of the outcrop, whose X axis follows its angle
	public float2 ToLocal(float2 offsetFromCenter){
		return new float2(offsetFromCenter.x*this.direction.x + offsetFromCenter.y*this.direction.y, offsetFromCenter.y*this.direction.x - offsetFromCenter.x*this.direction.y);
	}

	public bool ReachesChunk(ChunkPos pos){
		int2 min = new int2(pos.x*Chunk.chunkWidth, pos.z*Chunk.chunkWidth);
		int2 distance = this.center - math.clamp(this.center, min, min + Chunk.chunkWidth-1);

		return distance.x*distance.x + distance.y*distance.y <= this.reach*this.reach;
	}
}
