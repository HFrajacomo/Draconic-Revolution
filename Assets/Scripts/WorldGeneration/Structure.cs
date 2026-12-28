using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;

/*
A structure loaded from its JSON (see StructureLoader): its voxels and how they're written over the terrain.
Placed structures are StructurePlacements, and every chunk their bounds overlap writes its own part of them (ApplyClipped)

Rotations turn the structure around its pivot (offsetX, offsetZ). Structures without a pivot are anchored by their
lowest X and Z corner, which stays at the placement origin for every rotation

Structures with belowGround never write above the ground of the Surface terrain, column by column. The ground is the terrain before
outcrops and caves (see ProtoChunk.groundMap), so they don't show up over the ground, inside outcrops or in boulders. At most, their
top voxel is the surface voxel of a column

Structures with needsSupport need a voxel (ground, water or another structure) right under the lowest voxel of each of their columns,
so they never hang in the air, like fallen trunks over a waterfall. Like the Free Space test, it only checks the part of the structure
inside the chunk that places it

Structures with needsAnchor must be held by a solid voxel (rock or another structure, never air or fluids), like fossils in the rock of
caves: at least one of their voxels must replace a solid voxel, rest on one right under it or hang from one right over it. The structure is
one rigid body, so a single hold is enough, and the rest of it may overhang. Placements with no hold are rejected, so they never float.
Like the Free Space test, it only checks the part of the structure inside the chunk that places it, so their origins are picked to keep
the structure inside that chunk on the axes it fits in (GetOriginRange)
*/
[Serializable]
public class Structure
{
    public string name;
    public bool considerAir;
    public bool needsBase;
    public bool needsSupport;
    public bool needsAnchor;
    public bool randomStates;
    public bool crossLayer;
    public bool belowGround;
    public int sizeX, sizeY, sizeZ;
    public int offsetX, offsetZ;

    /*
    0: OverwriteAll
    1: FreeSpace
    2: SpecificOverwrite
    */
    public int type;

    public ushort[] blockdata_raw;
    public ushort[] statedata_raw;
    public ushort[] hpdata_raw;
    public string[] overwriteBlocks;
    public string[] acceptableBaseBlocks;

    // Post-Serialization. Voxels are indexed by x*sizeZ*sizeY + y*sizeZ + z
    private ushort code;
    private ushort[] blocks;
    private ushort[] hps;
    private ushort[] states;
    private ushort[] turnedStates; // States when rotated by 90 or 270 degrees. Same array as states if no block changes
    private FillType fillType;
    private ushort[] overwriteCodes;
    private HashSet<ushort> baseCodes;


    public void SetupAfterSerialize(ushort code){
        this.code = code;
        this.fillType = (FillType)this.type;

        this.blocks = Compression.DecompressStructureBlocks(blockdata_raw, this.sizeX, this.sizeY, this.sizeZ);
        this.hps = Compression.DecompressStructureMetadata(hpdata_raw, this.sizeX, this.sizeY, this.sizeZ);
        NormalizeHP(this.hps);
        this.states = Compression.DecompressStructureMetadata(statedata_raw, this.sizeX, this.sizeY, this.sizeZ);
        this.turnedStates = TurnStates();

        if(this.fillType == FillType.SpecificOverwrite){
            this.overwriteCodes = new ushort[this.overwriteBlocks.Length];

            for(int i=0; i < this.overwriteBlocks.Length; i++)
                this.overwriteCodes[i] = VoxelLoader.GetBlockID(this.overwriteBlocks[i]);
        }

        if(this.needsBase){
            this.baseCodes = new HashSet<ushort>();

            foreach(string block in this.acceptableBaseBlocks)
                this.baseCodes.Add(VoxelLoader.GetBlockID(block));
        }

        // Pulling chunks only look at the layer right below them (see StructurePlanner)
        if(this.crossLayer && this.sizeY > Chunk.chunkDepth)
            Debug.LogError($"[{this.name}] crossLayer structures can't be taller than {Chunk.chunkDepth} voxels");

        this.overwriteBlocks = null;
        this.acceptableBaseBlocks = null;
        this.blockdata_raw = null;
        this.hpdata_raw = null;
        this.statedata_raw = null;
    }

    public ushort GetCode(){return this.code;}
    public bool IsPivoted(){return this.offsetX != 0 || this.offsetZ != 0;}

    public int RotatedSizeX(int rotation){return (rotation & 1) == 0 ? this.sizeX : this.sizeZ;}
    public int RotatedSizeZ(int rotation){return (rotation & 1) == 0 ? this.sizeZ : this.sizeX;}

    // Position of the pivot inside the rotated structure
    public int2 RotatedPivot(int rotation){
        if(!IsPivoted())
            return new int2(0, 0);

        switch(rotation){
            case 1:
                return new int2(this.sizeZ-1-this.offsetZ, this.offsetX);
            case 2:
                return new int2(this.sizeX-1-this.offsetX, this.sizeZ-1-this.offsetZ);
            case 3:
                return new int2(this.offsetZ, this.sizeX-1-this.offsetX);
            default:
                return new int2(this.offsetX, this.offsetZ);
        }
    }

    // Farthest a voxel of the structure gets from its origin column, towards negative and positive X/Z, in any rotation
    public int GetNegativeReach(){
        if(!IsPivoted())
            return 0;

        return GetPivotReach();
    }

    public int GetPositiveReach(){
        if(!IsPivoted())
            return Mathf.Max(this.sizeX, this.sizeZ) - 1;

        return GetPivotReach();
    }

    /*
    Origins [min, max) along X (x) and Z (y), inside the chunk, that keep the rotated structure inside the chunk that places it,
    so its whole body is checked there (see needsAnchor). Axes the structure doesn't fit in get every column of the chunk
    */
    public void GetOriginRange(int rotation, out int2 min, out int2 max){
        int2 pivot = RotatedPivot(rotation);
        int sizeX = RotatedSizeX(rotation);
        int sizeZ = RotatedSizeZ(rotation);

        min = new int2(0, 0);
        max = new int2(Chunk.chunkWidth, Chunk.chunkWidth);

        if(sizeX <= Chunk.chunkWidth){
            min.x = pivot.x;
            max.x = Chunk.chunkWidth - sizeX + pivot.x + 1;
        }
        if(sizeZ <= Chunk.chunkWidth){
            min.y = pivot.y;
            max.y = Chunk.chunkWidth - sizeZ + pivot.y + 1;
        }
    }

    // Whether a placement fits the terrain of the chunk that places it: its base block and, for FreeSpace structures,
    // the free space in that chunk
    public bool CanPlace(ushort[] voxels, ChunkPos chunk, in StructurePlacement p){
        int chunkX = chunk.x*Chunk.chunkWidth;
        int chunkY = chunk.y*Chunk.chunkDepth;
        int chunkZ = chunk.z*Chunk.chunkWidth;
        int baseY;

        if(this.needsBase){
            baseY = p.origin.y - chunkY - 1;

            if(baseY < 0 || baseY >= Chunk.chunkDepth)
                return false;
            if(!this.baseCodes.Contains(voxels[(p.origin.x-chunkX)*Chunk.chunkWidth*Chunk.chunkDepth + baseY*Chunk.chunkWidth + (p.origin.z-chunkZ)]))
                return false;
        }

        if(this.needsSupport && !IsSupported(voxels, chunk, in p))
            return false;

        if(this.needsAnchor && !IsAnchored(voxels, chunk, in p))
            return false;

        if(this.fillType != FillType.FreeSpace)
            return true;

        int x0, x1, y0, y1, z0, z1, minX, minY, minZ;

        if(!ClipToChunk(chunk, in p, out x0, out x1, out y0, out y1, out z0, out z1, out minX, out minY, out minZ))
            return true;

        for(int x=x0; x < x1; x++){
            for(int y=y0; y < y1; y++){
                for(int z=z0; z < z1; z++){
                    if(voxels[(x-chunkX)*Chunk.chunkWidth*Chunk.chunkDepth + (y-chunkY)*Chunk.chunkWidth + (z-chunkZ)] == 0)
                        continue;
                    if(this.considerAir || this.blocks[StructIndex(x-minX, y-minY, z-minZ, p.rotation)] != 0)
                        return false;
                }
            }
        }

        return true;
    }

    // Whether every column of the part of a placement inside a chunk has a voxel right under its lowest voxel (see needsSupport)
    private bool IsSupported(ushort[] voxels, ChunkPos chunk, in StructurePlacement p){
        int chunkX = chunk.x*Chunk.chunkWidth;
        int chunkY = chunk.y*Chunk.chunkDepth;
        int chunkZ = chunk.z*Chunk.chunkWidth;
        int x0, x1, y0, y1, z0, z1, minX, minY, minZ;

        if(!ClipToChunk(chunk, in p, out x0, out x1, out y0, out y1, out z0, out z1, out minX, out minY, out minZ))
            return true;

        for(int x=x0; x < x1; x++){
            for(int z=z0; z < z1; z++){
                for(int y=y0; y < y1; y++){
                    if(this.blocks[StructIndex(x-minX, y-minY, z-minZ, p.rotation)] == 0)
                        continue;

                    // The lowest voxel of the column: the voxel under it must be inside the chunk and not air
                    if(y-1 < chunkY || voxels[(x-chunkX)*Chunk.chunkWidth*Chunk.chunkDepth + (y-1-chunkY)*Chunk.chunkWidth + (z-chunkZ)] == 0)
                        return false;

                    break;
                }
            }
        }

        return true;
    }

    /*
    Whether the part of a placement inside a chunk is held by a solid voxel (see needsAnchor): one of its voxels replaces a solid voxel,
    or has one right under it (resting) or right over it (hanging). A part without voxels holds nothing, so it isn't held
    */
    private bool IsAnchored(ushort[] voxels, ChunkPos chunk, in StructurePlacement p){
        int chunkX = chunk.x*Chunk.chunkWidth;
        int chunkY = chunk.y*Chunk.chunkDepth;
        int chunkZ = chunk.z*Chunk.chunkWidth;
        int x0, x1, y0, y1, z0, z1, minX, minY, minZ;
        int column, index;

        if(!ClipToChunk(chunk, in p, out x0, out x1, out y0, out y1, out z0, out z1, out minX, out minY, out minZ))
            return false;

        for(int x=x0; x < x1; x++){
            for(int z=z0; z < z1; z++){
                column = (x-chunkX)*Chunk.chunkWidth*Chunk.chunkDepth + (z-chunkZ);

                for(int y=y0; y < y1; y++){
                    if(this.blocks[StructIndex(x-minX, y-minY, z-minZ, p.rotation)] == 0)
                        continue;

                    index = column + (y-chunkY)*Chunk.chunkWidth;

                    if(VoxelLoader.CheckSolid(voxels[index]))
                        return true;
                    if(y-1 >= chunkY && VoxelLoader.CheckSolid(voxels[index - Chunk.chunkWidth]))
                        return true;
                    if(y+1 < chunkY + Chunk.chunkDepth && VoxelLoader.CheckSolid(voxels[index + Chunk.chunkWidth]))
                        return true;
                }
            }
        }

        return false;
    }

    // Whether a placement has any voxel inside a chunk
    public bool Overlaps(ChunkPos chunk, in StructurePlacement p){
        int x0, x1, y0, y1, z0, z1, minX, minY, minZ;

        return ClipToChunk(chunk, in p, out x0, out x1, out y0, out y1, out z0, out z1, out minX, out minY, out minZ);
    }

    /*
    Writes the part of a placement that is inside a chunk. HP and State arrays may be null when only the voxels matter.
    Structures without crossLayer are clipped at the top of the layer they were placed in.
    The ground map is the chunk's own (ProtoChunk.GetGroundMap), and belowGround structures are clipped at it. Null means no ground clip
    */
    public void ApplyClipped(ChunkPos chunk, ushort[] voxels, ushort[] hp, ushort[] state, float[] groundMap, in StructurePlacement p, int worldSeed){
        int chunkX = chunk.x*Chunk.chunkWidth;
        int chunkY = chunk.y*Chunk.chunkDepth;
        int chunkZ = chunk.z*Chunk.chunkWidth;
        int x0, x1, y0, y1, z0, z1, minX, minY, minZ;
        ushort[] placedStates = (p.rotation & 1) == 0 ? this.states : this.turnedStates;
        bool clipToGround = this.belowGround && groundMap != null;
        int index, structIndex, top;
        ushort block;

        if(!ClipToChunk(chunk, in p, out x0, out x1, out y0, out y1, out z0, out z1, out minX, out minY, out minZ))
            return;

        for(int x=x0; x < x1; x++){
            for(int z=z0; z < z1; z++){
                // The ground voxel of a column is at its height-1, and it's the highest voxel a belowGround structure writes
                top = clipToGround ? Mathf.Min(y1, chunkY + (int)groundMap[(x-chunkX)*(Chunk.chunkWidth+1) + (z-chunkZ)]) : y1;

                for(int y=y0; y < top; y++){
                    structIndex = StructIndex(x-minX, y-minY, z-minZ, p.rotation);
                    block = this.blocks[structIndex];

                    if(block == 0 && !this.considerAir)
                        continue;

                    index = (x-chunkX)*Chunk.chunkWidth*Chunk.chunkDepth + (y-chunkY)*Chunk.chunkWidth + (z-chunkZ);

                    if(this.fillType == FillType.SpecificOverwrite && !IsOverwritable(voxels[index]))
                        continue;

                    voxels[index] = block;

                    if(hp != null)
                        hp[index] = this.hps[structIndex];
                    if(state != null)
                        state[index] = this.randomStates ? StructureHash.RandomState(x, y, z, worldSeed, placedStates[structIndex]) : placedStates[structIndex];
                }
            }
        }
    }

    // Voxel and state at a position of the rotated structure. Used by the stages behind menus, which place their structures by themselves (see MenuStageBlocks)
    public ushort GetVoxel(int x, int y, int z, int rotation){return this.blocks[StructIndex(x, y, z, rotation)];}
    public ushort GetState(int x, int y, int z, int rotation){
        return ((rotation & 1) == 0 ? this.states : this.turnedStates)[StructIndex(x, y, z, rotation)];
    }

    // Whether a voxel of the structure may take the place of another voxel. FreeSpace structures only replace air here, instead of not being placed at all
    public bool CanReplace(ushort voxel){
        switch(this.fillType){
            case FillType.FreeSpace:
                return voxel == 0;
            case FillType.SpecificOverwrite:
                return IsOverwritable(voxel);
            default:
                return true;
        }
    }

    // World bounds [x0, x1) of a placement inside a chunk, and the minimum corner of the placement. False if they don't overlap
    private bool ClipToChunk(ChunkPos chunk, in StructurePlacement p, out int x0, out int x1, out int y0, out int y1, out int z0, out int z1, out int minX, out int minY, out int minZ){
        int2 pivot = RotatedPivot(p.rotation);
        int chunkX = chunk.x*Chunk.chunkWidth;
        int chunkY = chunk.y*Chunk.chunkDepth;
        int chunkZ = chunk.z*Chunk.chunkWidth;
        int top;

        minX = p.origin.x - pivot.x;
        minY = p.origin.y;
        minZ = p.origin.z - pivot.y;

        x0 = Mathf.Max(minX, chunkX);
        x1 = Mathf.Min(minX + RotatedSizeX(p.rotation), chunkX + Chunk.chunkWidth);
        y0 = Mathf.Max(minY, chunkY);
        y1 = Mathf.Min(minY + this.sizeY, chunkY + Chunk.chunkDepth);
        z0 = Mathf.Max(minZ, chunkZ);
        z1 = Mathf.Min(minZ + RotatedSizeZ(p.rotation), chunkZ + Chunk.chunkWidth);

        if(!this.crossLayer){
            top = (Mathf.FloorToInt(p.origin.y / (float)Chunk.chunkDepth) + 1) * Chunk.chunkDepth;
            y1 = Mathf.Min(y1, top);
        }

        return x0 < x1 && y0 < y1 && z0 < z1;
    }

    // Index of the structure voxel at a position of the rotated structure
    private int StructIndex(int x, int y, int z, int rotation){
        int sx, sz;

        switch(rotation){
            case 1:
                sx = z;
                sz = this.sizeZ-1-x;
                break;
            case 2:
                sx = this.sizeX-1-x;
                sz = this.sizeZ-1-z;
                break;
            case 3:
                sx = this.sizeX-1-z;
                sz = x;
                break;
            default:
                sx = x;
                sz = z;
                break;
        }

        return sx*this.sizeZ*this.sizeY + y*this.sizeZ + sz;
    }

    /*
    Full HP is ushort.MaxValue everywhere, but structure files store it as 0 (the structure exporter writes unassigned HP as 0).
    Placed voxels must match the terrain around them, or every structure voxel breaks the HP runs of the chunk compression
    */
    private static void NormalizeHP(ushort[] hps){
        for(int i=0; i < hps.Length; i++){
            if(hps[i] == 0)
                hps[i] = ushort.MaxValue;
        }
    }

    // Swaps the X and Z axis of the rotatable blocks (see BlockAxis)
    private ushort[] TurnStates(){
        ushort[] turned = this.states;
        ushort state;

        // Random states are picked when placing, so they have no axis
        if(this.randomStates)
            return turned;

        for(int i=0; i < this.blocks.Length; i++){
            if(this.blocks[i] > ushort.MaxValue/2 || !VoxelLoader.GetBlock(this.blocks[i]).needsRotation)
                continue;

            state = BlockAxis.Turn(this.states[i]);

            if(state == this.states[i])
                continue;

            if(turned == this.states)
                turned = (ushort[])this.states.Clone();

            turned[i] = state;
        }

        return turned;
    }

    private bool IsOverwritable(ushort block){
        for(int i=0; i < this.overwriteCodes.Length; i++){
            if(this.overwriteCodes[i] == block)
                return true;
        }
        return false;
    }

    private int GetPivotReach(){
        return Mathf.Max(Mathf.Max(this.offsetX, this.offsetZ), Mathf.Max(this.sizeX-1-this.offsetX, this.sizeZ-1-this.offsetZ));
    }
}

public enum FillType{
    OverwriteAll, // Will erase any blocks in selected region
    FreeSpace, // Will need free space to generate, if considerAir is off, disconsiders self air colision
    SpecificOverwrite, // Will generate structure blocks only on specific blocks
}
