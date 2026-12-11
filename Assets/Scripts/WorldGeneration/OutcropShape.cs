using Unity.Collections;
using Unity.Mathematics;

// Part of a BEDDED outcrop above a block column: the tower the column belongs to and the towers around it
public struct BeddedColumn{
	public int top;							// First empty height above the tower. 0 if the column has no tower
	public float tilt;						// Moves the beds up and down, so they are slightly tilted
	public float towerGround;				// Ground height of the whole tower
	public float towerHeight;
	public bool core;						// The middle of a tower is always solid, so it never splits

	// Neighbor towers: distance to the border with them, their height and their ground height
	public FixedList512Bytes<float3> neighbors;
}

// Part of a BLOCKY outcrop above a block column, in voxels above the ground
public struct BlockyColumn{
	public int height;
	public bool slab;						// Rock level with the ground
	public int boulderStart;				// Big boulder, from its first voxel up to boulderEnd (not included)
	public int boulderEnd;
}

// Part of a BOULDER outcrop in a block column: rock from start up to end (not included), in heights of the chunk. Empty when end <= start
public struct BoulderColumn{
	public int start;
	public int end;
}

/*
Shapes of the rock outcrops (see GenerateOutcropsJob and OUTCROPS.json). The footprint is an ellipse bent by noise, split into Voronoi cells:
	BEDDED: every cell is a tower of horizontal beds. Towers are joined at the bottom and separated by joints at the top
	BLOCKY: every cell is a big block with a tilted top, and boulders and slabs are scattered around them
	OASIS: the footprint is the water of a pond, with bands of shore and ring around it by the distance to the water (no Voronoi cells)
	BOULDER: the footprint is a single rounded boulder, partly buried (no Voronoi cells)
Positions are relative to the site and follow its angle (see OutcropSite.ToLocal).
Everything is static, allocation free and only depends on the site and the position, so chunks always agree on their borders
*/
public static class OutcropShape{
	// Salts of the random values of a site
	public const uint SALT_ROLL = 1;				// Of the site's seed, so every outcrop and cell rolls on its own
	public const uint SALT_RADIUS = 2;
	public const uint SALT_HEIGHT = 3;
	public const uint SALT_ELONGATION = 4;
	public const uint SALT_OFFSET = 5;
	public const uint SALT_ANGLE = 6;
	public const uint SALT_POSITION = 7;
	private const uint SALT_CELL_X = 11;
	private const uint SALT_CELL_Z = 12;
	private const uint SALT_CELL_HEIGHT = 13;
	private const uint SALT_BLOCK_ANGLE = 14;
	private const uint SALT_BLOCK_TILT = 15;
	private const uint SALT_BLOCK_CRACK = 16;
	private const uint SALT_BLOCK_LEAN = 17;
	private const uint SALT_BED = 21;
	private const uint SALT_BED_INSET = 22;
	private const uint SALT_BED_LINE = 23;
	private const uint SALT_BOULDER_RADIUS = 31;
	private const uint SALT_BOULDER_X = 32;
	private const uint SALT_BOULDER_Z = 33;
	private const uint SALT_BOULDER_CHANCE = 34;
	private const uint SALT_BOULDER_ANGLE = 35;
	private const uint SALT_BOULDER_HEIGHT = 36;
	private const uint SALT_BIG_CHANCE = 41;
	private const uint SALT_BIG_ANGLE = 42;
	private const uint SALT_BIG_RADIUS = 43;
	private const uint SALT_BOULDER_SINK = 51;
	private const uint SALT_BOULDER_TILT_ANGLE = 52;
	private const uint SALT_BOULDER_TILT = 53;
	public const uint SALT_SITE = 1000;

	// Footprint
	private const float JITTER = 0.5f;				// How far the cell seeds move from the middle of their cell, as a share of the cell
	private const float BEND_WAVES = 1.6f;			// Noise waves that bend the footprint along a radius
	private const int NOISE_OCTAVES = 2;
	private const float BEND_REACH = 1.42f;			// Both axes bend, so a corner moves sqrt(2) times the bend

	// BEDDED
	private const float SMOOTH = 2.5f;				// Radius that rounds the corners of the towers, in blocks
	private const float ROUGHNESS_STEP = 0.09f;
	private const float CLOSED_JOINT = 0.25f;		// Joints open less than this share are closed
	private const float BED_JITTER = 0.6f;			// How much the thickness of the beds varies
	private const float CORE_RADIUS_SQR = 2.5f;
	private const int SUPPORT_DEPTH = 3;			// How far below the ground of a column its neighbors are checked for support

	// BLOCKY
	private const float CRACK_WIDTH = 0.5f;			// Distance to the border of a block that is cracked
	private const float LEAN_WIDTH = 4f;			// Distance to the border of a block where its face leans towards lower blocks
	private const float LEAN_MIN = 1.5f;			// Steepness of the leaning faces
	private const float LEAN_MAX = 5f;
	private const float BOULDER_START = 0.9f;		// Boulders get rarer from this share of the radius on
	private const float SLAB_STEP = 0.11f;
	private const float SLAB_REACH = 0.9f;			// Share of the boulder reach that has slabs
	private const float BIG_BOULDER_DISTANCE = 1.15f;

	// BOULDER
	private const float BUMP_STEP = 0.3f;			// Frequency of the bumps on top of a boulder
	private const float BUMP_FULL_RADIUS = 3f;		// Smaller boulders get smaller bumps, so they stay round


	public static uint Hash(int a, int b, uint seed, uint salt){
		uint hash = math.hash(new uint4((uint)a, (uint)b, seed, salt));

		// math.hash is linear, so nearby cells would get related values without mixing the bits
		hash ^= hash >> 15;
		hash *= 0x2C1B3C6Du;
		hash ^= hash >> 12;
		hash *= 0x297A2D39u;
		hash ^= hash >> 15;

		return hash;
	}

	// Uniform value in [0, 1)
	public static float Random(int a, int b, uint seed, uint salt){
		return (Hash(a, b, seed, salt) >> 8) * (1f/16777216f);
	}

	// Farthest a voxel of an outcrop can be from its center, for a radius
	public static int Reach(in OutcropData outcrop, float radius){
		float bend = BEND_REACH*outcrop.bend;
		float reach;

		if(outcrop.style == OutcropStyle.BEDDED)
			reach = radius*(1f+bend) + 1.5f*(outcrop.bedded.towerSize + outcrop.bedded.roughness);
		else if(outcrop.style == OutcropStyle.OASIS)
			reach = radius*(1f+bend) + (outcrop.oasis.shoreWidth + outcrop.oasis.ringWidth)/outcrop.elongation.x + 2f;
		else if(outcrop.style == OutcropStyle.BOULDER)
			reach = radius*(1f+bend) + 1f;
		else{
			reach = radius*(1f+bend) + 1.5f*outcrop.blocky.blockSize;
			reach = math.max(reach, radius*(outcrop.blocky.boulderReach+bend) + 1.5f*outcrop.blocky.boulderRadius.y);
			reach = math.max(reach, radius*BIG_BOULDER_DISTANCE + 2f*outcrop.blocky.bigBoulderRadius.y);
		}

		return (int)math.ceil(reach);
	}

	/*
	BEDDED
	*/

	// Height is the ground of the column
	public static BeddedColumn GetBeddedColumn(float2 p, int height, in OutcropSite site, in OutcropData outcrop, NativeArray<byte> noise){
		BeddedColumn column = new BeddedColumn();
		BeddedData data = outcrop.bedded;
		float2 seedPos, neighborPos, normal;
		float distance, seedTop;
		int2 cell, neighborCell;

		column.tilt = p.x * data.bedTilt;

		// Bends the borders of the towers. The tilt ignores it, so beds stay straight
		float2 q = p*ROUGHNESS_STEP + site.offset;
		p.x += TerrainNoise.Fbm(q.x, q.y + 3.1f, noise, NOISE_OCTAVES) * data.roughness;
		p.y += TerrainNoise.Fbm(q.x + 51.7f, q.y + 17.9f, noise, NOISE_OCTAVES) * data.roughness;

		cell = NearestCell(p, data.towerSize, site.seed, out seedPos);
		column.towerHeight = CellHeight(cell, data.towerSize, data.heightVariation, data.edge, data.edge, in site, in outcrop, noise);

		if(column.towerHeight < 1f)
			return column;

		column.towerGround = site.GroundAt(seedPos);
		column.core = math.distancesq(p, seedPos) < CORE_RADIUS_SQR;

		// Towers end at the top of a bed. They can't rise much over ground that is far below the rest of the tower, like a ravine
		seedTop = BedStart(BedAt(column.towerGround + column.towerHeight + seedPos.x*data.bedTilt, data.bedThickness, site.seed), data.bedThickness, site.seed);
		column.top = math.min((int)math.floor(seedTop - column.tilt), (int)math.floor(height + column.towerHeight*2f + 2f));

		for(int i=-2; i <= 2; i++){
			for(int j=-2; j <= 2; j++){
				if(i == 0 && j == 0)
					continue;

				neighborCell = cell + new int2(i, j);
				neighborPos = CellSeed(neighborCell, data.towerSize, site.seed);
				normal = math.normalize(neighborPos - seedPos);
				distance = math.dot((neighborPos + seedPos)*0.5f - p, normal);

				if(distance < data.towerSize*0.25f + SMOOTH + 1f)
					column.neighbors.Add(new float3(distance, CellHeight(neighborCell, data.towerSize, data.heightVariation, data.edge, data.edge, in site, in outcrop, noise), site.GroundAt(neighborPos)));
			}
		}

		return column;
	}

	// Whether a height of the column is rock, for heights below its top
	public static bool IsBeddedSolid(int y, ref BeddedColumn column, in OutcropSite site, in OutcropData outcrop){
		if(column.core)
			return true;

		return BeddedRoom(y, ref column, in site, in outcrop, out float open, out float inset) >= inset;
	}

	/*
	Whether a rock voxel is in the band around the top bed of its tower: down its walls and along the border of its top.
	Only the room to the outside and to open joints counts, so the band never runs inside towers that are joined
	*/
	public static bool IsBeddedRim(int y, ref BeddedColumn column, in OutcropSite site, in OutcropData outcrop){
		if(column.core)
			return false;

		BeddedData data = outcrop.bedded;

		if(BedAt(y + column.tilt, data.bedThickness, site.seed) != BedAt(column.top - 1 + column.tilt, data.bedThickness, site.seed))
			return false;

		BeddedRoom(y, ref column, in site, in outcrop, out float open, out float inset);

		return open < inset + data.rimWidth;
	}

	/*
	Room left from a height of the column to the closest border of its tower, in blocks. The height is rock where it's at least "inset", how far the beds are set back there.
	"open" is the room to the outside and to the open joints only
	*/
	private static float BeddedRoom(int y, ref BeddedColumn column, in OutcropSite site, in OutcropData outcrop, out float open, out float inset){
		BeddedData data = outcrop.bedded;
		float bedY = y + column.tilt;
		int bed = BedAt(bedY, data.bedThickness, site.seed);
		float rounding = data.rounding * math.smoothstep(0.6f, 1f, (y - column.towerGround)/column.towerHeight);
		float maxSetback = data.towerSize*0.25f - data.bedInset;
		open = 1000f;						// Room left to the open joints and the outside
		float closed = 1000f;					// Room left to the closed joints
		float room, joint, lowGround, lowTop;
		float3 neighbor;

		for(int i=0; i < column.neighbors.Length; i++){
			neighbor = column.neighbors[i];

			// Outside of the outcrop
			if(neighbor.y < 1f){
				open = SmoothMin(open, neighbor.x - math.min(rounding, maxSetback));
				continue;
			}

			// Joints open towards the top of the lower tower
			lowGround = math.min(column.towerGround, neighbor.z);
			lowTop = math.min(column.towerGround + column.towerHeight, neighbor.z + neighbor.y);
			joint = math.smoothstep(data.jointStart, 1f, (y - lowGround)/math.max(1f, lowTop - lowGround));
			room = neighbor.x - math.min(joint*(data.jointWidth*0.5f + rounding), maxSetback);

			if(joint < CLOSED_JOINT)
				closed = math.min(closed, room + (1f - joint/CLOSED_JOINT)*(data.bedInset + 0.3f));
			else
				open = SmoothMin(open, room);
		}

		// The first row of a bed is inset the most, which draws the lines between beds
		if(bedY - BedStart(bed, data.bedThickness, site.seed) < 1f)
			inset = data.bedInset;
		else
			inset = data.bedInset * 0.5f*Random(bed, 1, site.seed, SALT_BED_INSET);

		return SmoothMin(open, closed);
	}

	// Whether a height is in the first row of a bed that is made of the secondary block. Only depends on the bed, so the stripes line up across towers and chunks
	public static bool IsBedLine(int y, in BeddedColumn column, in OutcropSite site, in OutcropData outcrop){
		BeddedData data = outcrop.bedded;
		float bedY = y + column.tilt;
		int bed = BedAt(bedY, data.bedThickness, site.seed);

		return bedY - BedStart(bed, data.bedThickness, site.seed) < 1f && Random(bed, 0, site.seed, SALT_BED_LINE) < data.insetChance;
	}

	/*
	Height up to which a neighbor column is solid from the ground. Overhangs need a neighbor solid at their height, so no voxel floats.
	The ground of the neighbor is unknown, since it may be in another chunk, so it's checked from a few blocks below the column's own ground
	*/
	public static int BeddedSupport(float2 p, int height, in OutcropSite site, in OutcropData outcrop, NativeArray<byte> noise){
		int y = height - SUPPORT_DEPTH;
		BeddedColumn column = GetBeddedColumn(p, y, in site, in outcrop, noise);

		while(y < column.top && IsBeddedSolid(y, ref column, in site, in outcrop))
			y++;

		return y;
	}

	// Beds have the same limits in the whole outcrop
	private static int BedAt(float y, float thickness, uint seed){
		int bed = (int)math.floor(y/thickness);

		return y < BedStart(bed, thickness, seed) ? bed-1 : bed;
	}

	private static float BedStart(int bed, float thickness, uint seed){
		return (bed + Random(bed, 0, seed, SALT_BED)*BED_JITTER) * thickness;
	}

	/*
	BLOCKY
	*/

	public static BlockyColumn GetBlockyColumn(float2 p, in OutcropSite site, in OutcropData outcrop, NativeArray<byte> noise){
		BlockyColumn column = new BlockyColumn();
		float height = math.max(CragHeight(p, in site, in outcrop, noise), BoulderHeight(p, in site, in outcrop, noise));

		if(height < 1f)
			height = SlabHeight(p, in site, in outcrop, noise, ref column);

		column.height = (int)math.floor(height);
		AddBigBoulder(p, in site, in outcrop, ref column);

		return column;
	}

	// Solid mass of big blocks
	private static float CragHeight(float2 p, in OutcropSite site, in OutcropData outcrop, NativeArray<byte> noise){
		BlockyData data = outcrop.blocky;
		float2 seedPos, neighborPos, normal;
		float blockTop, height, angle, lean, distance, neighborHeight;
		float border = 1000f;
		int2 cell = NearestCell(p, data.blockSize, site.seed, out seedPos);
		int2 neighborCell;

		height = CellHeight(cell, data.blockSize, data.heightVariation, data.gentleEdge, data.steepEdge, in site, in outcrop, noise);

		if(height < 1f)
			return 0f;

		// Tilted top
		angle = 2f*math.PI * Random(cell.x, cell.y, site.seed, SALT_BLOCK_ANGLE);
		height += math.dot(p - seedPos, new float2(math.cos(angle), math.sin(angle))) * data.blockTilt * Random(cell.x, cell.y, site.seed, SALT_BLOCK_TILT);
		blockTop = height;
		lean = math.lerp(LEAN_MIN, LEAN_MAX, Random(cell.x, cell.y, site.seed, SALT_BLOCK_LEAN));

		// Faces lean towards lower blocks
		for(int i=-2; i <= 2; i++){
			for(int j=-2; j <= 2; j++){
				if(i == 0 && j == 0)
					continue;

				neighborCell = cell + new int2(i, j);
				neighborPos = CellSeed(neighborCell, data.blockSize, site.seed);
				normal = math.normalize(neighborPos - seedPos);
				distance = math.dot((neighborPos + seedPos)*0.5f - p, normal);
				border = math.min(border, distance);

				if(distance >= LEAN_WIDTH)
					continue;

				neighborHeight = CellHeight(neighborCell, data.blockSize, data.heightVariation, data.gentleEdge, data.steepEdge, in site, in outcrop, noise);
				height = math.min(height, math.max(1f, math.min(blockTop, neighborHeight)) + math.max(distance, 0f)*lean + 0.5f);
			}
		}

		if(border < CRACK_WIDTH)
			height -= math.lerp(1f, data.crackDepth, Random(cell.x, cell.y, site.seed, SALT_BLOCK_CRACK));

		return math.max(height, 1f);
	}

	// Half buried boulders around the crag, rarer far from it
	private static float BoulderHeight(float2 p, in OutcropSite site, in OutcropData outcrop, NativeArray<byte> noise){
		BlockyData data = outcrop.blocky;
		int2 middle = (int2)math.floor(p/data.boulderSpacing);
		float2 boulder, d, axis;
		float radius, random, ellipse, angle, u, w, q;
		float height = 0f;
		int2 cell;

		for(int i=-1; i <= 1; i++){
			for(int j=-1; j <= 1; j++){
				cell = middle + new int2(i, j);

				// Small boulders are more common
				random = Random(cell.x, cell.y, site.seed, SALT_BOULDER_RADIUS);
				radius = math.lerp(data.boulderRadius.x, data.boulderRadius.y, random*random);
				boulder = (cell + new float2(Random(cell.x, cell.y, site.seed, SALT_BOULDER_X), Random(cell.x, cell.y, site.seed, SALT_BOULDER_Z))) * data.boulderSpacing;
				d = p - boulder;

				if(math.lengthsq(d) > radius*radius*1.7f)
					continue;

				ellipse = Ellipse(boulder, in site, in outcrop, noise);

				if(ellipse > data.boulderReach)
					continue;
				if(Random(cell.x, cell.y, site.seed, SALT_BOULDER_CHANCE) > data.boulderChance*(1f - math.saturate((ellipse - BOULDER_START)/(data.boulderReach - BOULDER_START))))
					continue;

				// Between a box and an ellipsoid
				angle = math.PI * Random(cell.x, cell.y, site.seed, SALT_BOULDER_ANGLE);
				axis = new float2(math.cos(angle), math.sin(angle));
				u = (d.x*axis.x + d.y*axis.y)/(radius*1.25f);
				w = (d.y*axis.x - d.x*axis.y)/(radius*0.85f);
				q = u*u*u*u + w*w*w*w;

				if(q < 1f)
					height = math.max(height, math.round(math.sqrt(1f-q)*radius*math.lerp(0.6f, 1.1f, Random(cell.x, cell.y, site.seed, SALT_BOULDER_HEIGHT))));
			}
		}

		return height;
	}

	// Flat patches of rock, level with the ground or 1 voxel above it
	private static float SlabHeight(float2 p, in OutcropSite site, in OutcropData outcrop, NativeArray<byte> noise, ref BlockyColumn column){
		BlockyData data = outcrop.blocky;
		float ellipse, value, threshold;

		if(data.slabs <= 0f)
			return 0f;

		ellipse = Ellipse(p, in site, in outcrop, noise);

		if(ellipse >= data.boulderReach*SLAB_REACH)
			return 0f;

		value = TerrainNoise.Fbm(p.x*SLAB_STEP + site.offset.x, p.y*SLAB_STEP + site.offset.y + 41.3f, noise, NOISE_OCTAVES)*0.5f + 0.5f;
		threshold = 1f - data.slabs*(1.15f - 0.5f*ellipse/data.boulderReach);

		if(value <= threshold - 0.12f)
			return 0f;

		column.slab = true;
		return value > threshold - 0.05f ? 1f : 0f;
	}

	// One big boulder detached from the crag
	private static void AddBigBoulder(float2 p, in OutcropSite site, in OutcropData outcrop, ref BlockyColumn column){
		BlockyData data = outcrop.blocky;
		float angle, radius, distance, q, middle, halfHeight;
		float2 d;

		if(Random(0, 0, site.seed, SALT_BIG_CHANCE) >= data.bigBoulderChance)
			return;

		angle = 2f*math.PI * Random(0, 0, site.seed, SALT_BIG_ANGLE);
		radius = math.lerp(data.bigBoulderRadius.x, data.bigBoulderRadius.y, Random(0, 0, site.seed, SALT_BIG_RADIUS));
		distance = site.radius*BIG_BOULDER_DISTANCE + radius;
		d = (p - new float2(math.cos(angle), math.sin(angle)*site.elongation)*distance) / new float2(radius, radius*0.85f);
		q = math.pow(math.lengthsq(d), 1.3f);

		if(q >= 1f)
			return;

		// Partly buried, with a sloped top
		middle = radius*0.55f;
		halfHeight = math.pow(1f-q, 0.4f)*radius*1.05f;
		column.boulderStart = math.max(0, (int)math.ceil(middle - halfHeight));
		column.boulderEnd = (int)math.floor(middle + halfHeight + d.x*1.2f) + 1;
	}

	/*
	BOULDER
	*/

	/*
	A rounded boulder as one rigid rock: it rests on the ground at the middle of the site, with a share of it buried (sink).
	Its top is tilted and bumped by noise. The rim can be a little above the ground (undercut), but a bigger gap, like on the low side
	of a slope, is filled down to the ground, so the boulder never hangs. Height is the ground of the column
	*/
	public static BoulderColumn GetBoulderColumn(float2 p, int height, in OutcropSite site, in OutcropData outcrop, NativeArray<byte> noise){
		BoulderColumn column = new BoulderColumn();
		BoulderData data = outcrop.boulder;
		float ellipse = Ellipse(p, in site, in outcrop, noise);

		if(ellipse >= 1f)
			return column;

		float profile = math.pow(1f - math.pow(ellipse, data.roundness), 1f/data.roundness);
		float visible = site.radius*site.height;
		float sink = math.lerp(data.sink.x, data.sink.y, Random(0, 0, site.seed, SALT_BOULDER_SINK));
		float halfHeight = visible/(1f - sink)*0.5f;
		float middle = site.GroundAt(float2.zero) + visible - halfHeight;
		float angle = 2f*math.PI * Random(0, 0, site.seed, SALT_BOULDER_TILT_ANGLE);
		float tilt = math.dot(p/site.radius, new float2(math.cos(angle), math.sin(angle))) * data.tilt * Random(0, 0, site.seed, SALT_BOULDER_TILT) * visible;
		float2 q = p*BUMP_STEP + site.offset;
		float bump = TerrainNoise.Fbm(q.x + 23.9f, q.y + 61.3f, noise, NOISE_OCTAVES) * data.roughness * math.saturate(site.radius/BUMP_FULL_RADIUS);

		column.start = (int)math.round(middle - halfHeight*profile);
		column.end = (int)math.round(middle + (halfHeight + tilt + bump)*profile);

		if(column.start <= height || column.start - height > data.undercut)
			column.start = height;

		return column;
	}

	/*
	Footprint
	*/

	// Distance to the center as a share of the radius, on the bent ellipse of the outcrop. 1 is its border
	private static float Ellipse(float2 p, in OutcropSite site, in OutcropData outcrop, NativeArray<byte> noise){
		float2 q = p*(BEND_WAVES/site.radius);
		float bend = outcrop.bend*site.radius;
		float x = p.x + TerrainNoise.Fbm(q.x + site.offset.x, q.y + site.offset.y, noise, NOISE_OCTAVES)*bend;
		float z = p.y + TerrainNoise.Fbm(q.x + site.offset.y + 71.37f, q.y + site.offset.x + 19.73f, noise, NOISE_OCTAVES)*bend;

		return math.length(new float2(x, z/site.elongation))/site.radius;
	}

	/*
	OASIS
	*/

	// Distance in blocks from a column to the water of an oasis, negative inside of it. The offset is from the center, in world axes.
	// The ellipse value is turned into a distance by its gradient without the bend, so the bands around the water are only roughly even
	public static float OasisDistance(float2 offset, in OutcropSite site, in OutcropData outcrop, NativeArray<byte> noise){
		float2 p = site.ToLocal(offset);
		float2 q = p*(BEND_WAVES/site.radius);
		float bend = outcrop.bend*site.radius;
		float x = p.x + TerrainNoise.Fbm(q.x + site.offset.x, q.y + site.offset.y, noise, NOISE_OCTAVES)*bend;
		float z = p.y + TerrainNoise.Fbm(q.x + site.offset.y + 71.37f, q.y + site.offset.x + 19.73f, noise, NOISE_OCTAVES)*bend;
		float length = math.max(math.length(new float2(x, z/site.elongation)), 0.0001f);
		float gradient = math.length(new float2(x, z/(site.elongation*site.elongation))) / (length*site.radius);

		return (length/site.radius - 1f) / math.max(gradient, 1f/site.radius);
	}

	// Whether any of the 8 columns around a column is water. Fluids spread to all of them, so these columns are always shore
	public static bool TouchesOasisWater(float2 offset, in OutcropSite site, in OutcropData outcrop, NativeArray<byte> noise){
		for(int dx=-1; dx <= 1; dx++){
			for(int dz=-1; dz <= 1; dz++){
				if((dx != 0 || dz != 0) && OasisDistance(offset + new float2(dx, dz), in site, in outcrop, noise) < 0f)
					return true;
			}
		}

		return false;
	}

	// Height of a Voronoi cell: the edges are the share of the radius where the outcrop rises to its full height, on each end of its X axis
	private static float CellHeight(int2 cell, float size, float variation, float startEdge, float endEdge, in OutcropSite site, in OutcropData outcrop, NativeArray<byte> noise){
		float2 seedPos = CellSeed(cell, size, site.seed);
		float ellipse = Ellipse(seedPos, in site, in outcrop, noise);

		if(ellipse >= 1f)
			return 0f;

		float edge = math.lerp(startEdge, endEdge, math.saturate(seedPos.x/site.radius*0.5f + 0.5f));

		return site.height * math.smoothstep(0f, edge, 1f-ellipse) * math.lerp(1f-variation, 1f, Random(cell.x, cell.y, site.seed, SALT_CELL_HEIGHT));
	}

	private static float2 CellSeed(int2 cell, float size, uint seed){
		return new float2(cell.x + 0.5f + (Random(cell.x, cell.y, seed, SALT_CELL_X)-0.5f)*JITTER, cell.y + 0.5f + (Random(cell.x, cell.y, seed, SALT_CELL_Z)-0.5f)*JITTER) * size;
	}

	private static int2 NearestCell(float2 p, float size, uint seed, out float2 seedPos){
		int2 middle = (int2)math.floor(p/size);
		int2 nearest = middle;
		float best = float.MaxValue;
		float distance;
		float2 candidate;

		seedPos = float2.zero;

		for(int i=-1; i <= 1; i++){
			for(int j=-1; j <= 1; j++){
				candidate = CellSeed(middle + new int2(i, j), size, seed);
				distance = math.distancesq(candidate, p);

				if(distance < best){
					best = distance;
					nearest = middle + new int2(i, j);
					seedPos = candidate;
				}
			}
		}

		return nearest;
	}

	// Minimum that rounds the corner where both values meet
	private static float SmoothMin(float a, float b){
		float q = math.max(SMOOTH - math.abs(a-b), 0f);

		return math.min(a, b) - q*q/(4f*SMOOTH);
	}
}
