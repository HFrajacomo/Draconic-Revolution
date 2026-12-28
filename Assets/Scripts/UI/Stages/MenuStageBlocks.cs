using System;
using Unity.Mathematics;

/*
Client only. The blocks of a stage, made from its MenuStageProfile. Every part is placed over the ones before it: terrain, liquid, ceiling, structures,
blocks and grass.

DevScripts/MenuStages/stage.js builds the same stages in the browser, so both must give the same blocks: whole numbers are 32 bits and overflow, the other
ones are doubles, and only + - * / and floor are used on them. Change both together
*/
public class MenuStageBlocks{
	// Stages are low. Nothing is placed over this height
	public static readonly int HEIGHT = 64;
	public static readonly string GRASS_VOXEL = "BASE_Grass_Blade";

	private static readonly int SHORE_SEED = 77;
	private static readonly double SHORE_SCALE = 3;
	private static readonly int SHORE_DEPTH = 3; // Blocks of the shore's voxel, from the ground down
	private static readonly int PATCH_SEED = 101;
	private static readonly int GRASS_SEED = 9001;
	private static readonly int COVER_SEED = 78;

	private MenuStageProfile profile;
	private int sizeX;
	private int sizeZ;
	private ushort[] blocks;
	private ushort[] states;
	private int[] ground; // Height of the top block of the terrain in every column. -1 without a terrain


	public MenuStageBlocks(MenuStageProfile profile){
		this.profile = profile;
		this.sizeX = profile.GetSize()[0] * Chunk.chunkWidth;
		this.sizeZ = profile.GetSize()[1] * Chunk.chunkWidth;
		this.blocks = new ushort[this.sizeX*this.sizeZ*HEIGHT];
		this.states = new ushort[this.blocks.Length];
		this.ground = new int[this.sizeX*this.sizeZ];
		Array.Fill(this.ground, -1);

		if(profile.HasTerrain())
			BuildTerrain(profile.terrain);
		if(profile.HasLiquid())
			BuildLiquid(profile.liquid);
		if(profile.HasCeiling())
			BuildCeiling(profile.ceiling);

		if(profile.structures != null){
			foreach(MenuStageStructure structure in profile.structures)
				PlaceStructure(structure);
		}

		if(profile.blocks != null){
			foreach(MenuStageBox box in profile.blocks)
				PlaceBox(box);
		}

		if(profile.HasGrass())
			GrowGrass(profile.grass);
	}

	// Voxels of one of the stage's chunks, in the order of VoxelData. Also sets their states
	public ushort[] GetChunk(int chunkX, int chunkZ, VoxelMetadata metadata){
		ushort[] voxels = new ushort[Chunk.chunkWidth*Chunk.chunkDepth*Chunk.chunkWidth];
		int index;

		for(int x=0; x < Chunk.chunkWidth; x++){
			for(int z=0; z < Chunk.chunkWidth; z++){
				index = Index(chunkX*Chunk.chunkWidth + x, 0, chunkZ*Chunk.chunkWidth + z);

				for(int y=0; y < HEIGHT; y++){
					voxels[x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z] = this.blocks[index + y];

					if(this.states[index + y] != 0)
						metadata.SetState(x, y, z, this.states[index + y]);
				}
			}
		}

		return voxels;
	}

	private void BuildTerrain(MenuStageTerrain t){
		ushort[] layers = GetCodes(t.layers);
		ushort[] patches = GetCodes(t.patches);
		int top, patch, depth;

		for(int x=0; x < this.sizeX; x++){
			for(int z=0; z < this.sizeZ; z++){
				top = Math.Max(0, Math.Min(HEIGHT - 1, Surface(t, x, z, false)));
				patch = PatchAt(t, x, z);

				for(int y=top; y >= 0; y--){
					depth = top - y;
					Set(x, y, z, patch >= 0 && IsFirstLayer(t, depth) ? patches[patch] : layers[LayerAt(t, depth)]);
				}

				BuildBands(t, x, z, top);
				this.ground[x*this.sizeZ + z] = top;
			}
		}
	}

	// Bands follow heights instead of the ground, so they only show on cliffs. The top block of the ground is never part of one
	private void BuildBands(MenuStageTerrain t, int x, int z, int top){
		if(t.bands == null)
			return;

		foreach(MenuStageBand band in t.bands){
			for(int y=Math.Max(0, band.bottom); y <= Math.Min(band.top, top - 1); y++)
				Set(x, y, z, VoxelLoader.GetBlockID(band.voxel));
		}
	}

	private void BuildLiquid(MenuStageLiquid l){
		ushort liquid = VoxelLoader.GetBlockID(l.voxel);
		ushort shore = l.HasShore() ? VoxelLoader.GetBlockID(l.shore.voxel) : (ushort)0;
		ushort cover = l.HasCover() ? VoxelLoader.GetBlockID(l.cover.voxel) : (ushort)0;
		int top;

		for(int x=0; x < this.sizeX; x++){
			for(int z=0; z < this.sizeZ; z++){
				top = this.ground[x*this.sizeZ + z];

				if(l.HasShore() && top <= l.level + l.shore.above && IsNearLiquid(l, x, z)){
					for(int y=top; y > top - SHORE_DEPTH; y--)
						Set(x, y, z, shore);
				}

				for(int y=top+1; y <= l.level; y++)
					Set(x, y, z, liquid);

				if(l.HasCover() && top < l.level && Noise(x, z, l.cover.scale, COVER_SEED) < l.cover.amount)
					Set(x, l.level, z, cover);
			}
		}
	}

	private bool IsWet(MenuStageLiquid l, int x, int z){
		return IsInside(x, 0, z) && this.ground[x*this.sizeZ + z] < l.level;
	}

	private bool IsNearLiquid(MenuStageLiquid l, int x, int z){
		// Blocks to the liquid. The width changes along the shore, so its edge looks natural
		double width = l.shore.width * (0.5 + Noise(x, z, SHORE_SCALE, SHORE_SEED));
		int reach = (int)Math.Ceiling(width);

		if(IsWet(l, x, z))
			return true;

		for(int dx=-reach; dx <= reach; dx++){
			for(int dz=-reach; dz <= reach; dz++){
				if(dx*dx + dz*dz <= width*width && IsWet(l, x + dx, z + dz))
					return true;
			}
		}

		return false;
	}

	private void BuildCeiling(MenuStageTerrain t){
		ushort[] layers = GetCodes(t.layers);
		ushort[] patches = GetCodes(t.patches);
		int bottom, patch, depth;

		for(int x=0; x < this.sizeX; x++){
			for(int z=0; z < this.sizeZ; z++){
				bottom = Surface(t, x, z, true);
				patch = PatchAt(t, x, z);

				for(int y=Math.Max(0, bottom); y <= t.top; y++){
					if(Get(x, y, z) != 0)
						continue;

					depth = y - bottom;
					Set(x, y, z, patch >= 0 && IsFirstLayer(t, depth) ? patches[patch] : layers[LayerAt(t, depth)]);
				}
			}
		}
	}

	/*
	A structure of the world. Its pivot (the trunk of a tree) goes at "at". With no y it stands on the ground.
	What it can replace is what its file says: trees only air, and veins only their rocks. Bones replace anything
	*/
	private void PlaceStructure(MenuStageStructure p){
		Structure structure = StructureLoader.GetForStage(p.name);
		int2 pivot = structure.RotatedPivot(p.rotation);
		int px = p.at[0];
		int pz = p.at[p.at.Length - 1];
		int minX = px - pivot.x;
		int minY = p.at.Length == 3 ? p.at[1] : this.ground[px*this.sizeZ + pz] + 1 + p.raise;
		int minZ = pz - pivot.y;
		ushort voxel;

		for(int x=0; x < structure.RotatedSizeX(p.rotation); x++){
			for(int z=0; z < structure.RotatedSizeZ(p.rotation); z++){
				for(int y=0; y < structure.sizeY; y++){
					voxel = structure.GetVoxel(x, y, z, p.rotation);

					if(voxel == 0 || !structure.CanReplace(Get(minX + x, minY + y, minZ + z)))
						continue;

					Set(minX + x, minY + y, minZ + z, voxel, structure.GetState(x, y, z, p.rotation));
				}
			}
		}
	}

	private void PlaceBox(MenuStageBox box){
		ushort code = VoxelLoader.GetBlockID(box.voxel);
		int maxX = Math.Max(box.from[0], box.to[0]);
		int maxY = Math.Max(box.from[1], box.to[1]);
		int maxZ = Math.Max(box.from[2], box.to[2]);

		for(int x=Math.Min(box.from[0], box.to[0]); x <= maxX; x++){
			for(int y=Math.Min(box.from[1], box.to[1]); y <= maxY; y++){
				for(int z=Math.Min(box.from[2], box.to[2]); z <= maxZ; z++)
					Set(x, y, z, code, box.state);
			}
		}
	}

	private void GrowGrass(MenuStageGrass g){
		ushort grass = VoxelLoader.GetBlockID(GRASS_VOXEL);
		ushort[] soils = new ushort[g.on.Length];
		double dx, dz;
		int y;

		for(int i=0; i < soils.Length; i++)
			soils[i] = VoxelLoader.GetBlockID(g.on[i]);

		for(int x=0; x < this.sizeX; x++){
			for(int z=0; z < this.sizeZ; z++){
				y = this.ground[x*this.sizeZ + z];

				if(Array.IndexOf(soils, Get(x, y, z)) < 0 || Get(x, y + 1, z) != 0)
					continue;

				dx = x - (double)this.profile.actor[0];
				dz = z - (double)this.profile.actor[2];

				if(dx*dx + dz*dz < g.clear*g.clear || Hash(x, z, GRASS_SEED) >= g.density)
					continue;

				Set(x, y + 1, z, grass);
			}
		}
	}

	// Height of the top block of a column, for the ground and, upside down, of the lowest one for the ceiling
	private int Surface(MenuStageTerrain t, int x, int z, bool down){
		double h = t.height;
		double sign = down ? -1 : 1;
		double dx, dz, d;

		if(t.HasRoughness())
			h += (Noise(x, z, t.roughness.scale, t.seed) * 2 - 1) * t.roughness.height;

		if(t.hills != null){
			foreach(MenuStageHill hill in t.hills){
				dx = (x - hill.at[0]) / hill.radius;
				dz = (z - hill.at[1]) / hill.radius;
				d = dx*dx + dz*dz;

				if(d < 1)
					h += sign * hill.height * (1 - d) * (1 - d);
			}
		}

		// The rim rises towards the left, right and far edges, but not towards the camera's
		if(t.HasRim()){
			int edge = Math.Min(x, Math.Min(this.sizeX - 1 - x, this.sizeZ - 1 - z));

			if(edge < t.rim.width)
				h += sign * t.rim.height * Smooth(1 - edge / t.rim.width);
		}

		if(t.flats != null){
			foreach(MenuStageHill flat in t.flats){
				dx = (x - flat.at[0]) / flat.radius;
				dz = (z - flat.at[1]) / flat.radius;
				d = dx*dx + dz*dz; // 1 at the end of the flat ground, and 4 where it has blended with the rest
				h += (flat.height - h) * (1 - Smooth(Math.Max(0, Math.Min(1, (d - 1) / 3))));
			}
		}

		return (int)Math.Floor(h + 0.5);
	}

	private static bool IsFirstLayer(MenuStageTerrain t, int depth){return t.layers[0].depth == 0 || depth < t.layers[0].depth;}

	// Index of the layer at a depth under the surface
	private static int LayerAt(MenuStageTerrain t, int depth){
		for(int i=0; i < t.layers.Length; i++){
			if(t.layers[i].depth == 0 || depth < t.layers[i].depth)
				return i;

			depth -= t.layers[i].depth;
		}

		return t.layers.Length - 1;
	}

	// Index of the first patch of a column, which takes the place of the first layer. -1 without one
	private static int PatchAt(MenuStageTerrain t, int x, int z){
		if(t.patches == null)
			return -1;

		for(int i=0; i < t.patches.Length; i++){
			if(Noise(x, z, t.patches[i].scale, t.seed + PATCH_SEED * (i + 1)) < t.patches[i].amount)
				return i;
		}

		return -1;
	}

	private static ushort[] GetCodes(MenuStageLayer[] layers){
		ushort[] codes = new ushort[layers.Length];

		for(int i=0; i < codes.Length; i++)
			codes[i] = VoxelLoader.GetBlockID(layers[i].voxel);

		return codes;
	}

	private static ushort[] GetCodes(MenuStagePatch[] patches){
		ushort[] codes = new ushort[patches == null ? 0 : patches.Length];

		for(int i=0; i < codes.Length; i++)
			codes[i] = VoxelLoader.GetBlockID(patches[i].voxel);

		return codes;
	}

	// Smooth noise from 0 to 1. scale is the distance between its points, in blocks
	private static double Noise(int x, int z, double scale, int seed){
		double fx = x / scale;
		double fz = z / scale;
		int x0 = (int)Math.Floor(fx);
		int z0 = (int)Math.Floor(fz);
		double tx = Smooth(fx - x0);
		double tz = Smooth(fz - z0);
		double a = Hash(x0, z0, seed);
		double b = Hash(x0 + 1, z0, seed);
		double c = Hash(x0, z0 + 1, seed);
		double d = Hash(x0 + 1, z0 + 1, seed);
		double near = a + (b - a) * tx;
		double far = c + (d - c) * tx;

		return near + (far - near) * tz;
	}

	// From 0 to 1, always the same for the same column and seed
	private static double Hash(int x, int z, int seed){
		unchecked{
			int h = x*374761393 + z*668265263 + seed*1274126177;
			h = (h ^ (int)((uint)h >> 13)) * 1274126177;
			return (uint)(h ^ (int)((uint)h >> 16)) / 4294967296.0;
		}
	}

	private static double Smooth(double t){return t * t * (3 - 2 * t);}

	private bool IsInside(int x, int y, int z){
		return x >= 0 && x < this.sizeX && z >= 0 && z < this.sizeZ && y >= 0 && y < HEIGHT;
	}

	private int Index(int x, int y, int z){return (x*this.sizeZ + z)*HEIGHT + y;}
	private ushort Get(int x, int y, int z){return IsInside(x, y, z) ? this.blocks[Index(x, y, z)] : (ushort)0;}

	private void Set(int x, int y, int z, ushort code, ushort state=0){
		if(!IsInside(x, y, z))
			return;

		this.blocks[Index(x, y, z)] = code;
		this.states[Index(x, y, z)] = state;
	}
}
