using System;

/*
The part of the terrain an entity knows about, relative to the voxel it's in. Picked by the "terrainVision" of an EntityDefinition
	Reads go straight to the loaded chunks through the TerrainReader of the EntityHandler_Server: nothing is copied per entity
	GetBlock and GetState read voxels beyond the vision radius as air, so bodies can't use what the entity can't know
	TryGetBlockAt tells unknown voxels (beyond the vision or in unloaded chunks) apart, for decisions that must be safe (WalkerBody: jumps and edges)
	Children set visionHorizontal and visionVertical in PostDeserialize
*/
[Serializable]
public abstract class TerrainVision{
	public string type;

	[NonSerialized] protected int visionHorizontal;
	[NonSerialized] protected int visionVertical;

	public virtual void PostDeserialize(EntityDefinition definition){}

	public int GetRadiusHorizontal(){return this.visionHorizontal;}
	public int GetRadiusVertical(){return this.visionVertical;}

	// Block code of the voxel at an offset from origin
	public ushort GetBlock(AbstractAI ai, CastCoord origin, int dx, int dy, int dz){
		if(!InRange(dx, dy, dz))
			return 0;

		return ai.GetHandler().terrain.GetBlock(origin.GetWorldX() + dx, origin.GetWorldY() + dy, origin.GetWorldZ() + dz);
	}

	// State of the voxel at an offset from origin
	public ushort GetState(AbstractAI ai, CastCoord origin, int dx, int dy, int dz){
		if(!InRange(dx, dy, dz))
			return 0;

		return ai.GetHandler().terrain.GetState(origin.GetWorldX() + dx, origin.GetWorldY() + dy, origin.GetWorldZ() + dz);
	}

	// Block code of a voxel in world coordinates. False if it's beyond the vision around origin, in an unloaded chunk or below the world
	public bool TryGetBlockAt(AbstractAI ai, CastCoord origin, int x, int y, int z, out ushort block){
		if(!InRange(x - origin.GetWorldX(), y - origin.GetWorldY(), z - origin.GetWorldZ())){
			block = 0;
			return false;
		}

		return ai.GetHandler().terrain.TryGetBlock(x, y, z, out block);
	}

	private bool InRange(int dx, int dy, int dz){
		return dx <= this.visionHorizontal && -dx <= this.visionHorizontal &&
			dz <= this.visionHorizontal && -dz <= this.visionHorizontal &&
			dy <= this.visionVertical && -dy <= this.visionVertical;
	}
}
