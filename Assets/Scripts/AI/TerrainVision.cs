using System;

/*
The part of the terrain an entity knows about, relative to the voxel it's in. Picked by the "terrainVision" of an EntityDefinition
	Reads go straight to the loaded chunks through the TerrainReader of the EntityHandler_Server: nothing is copied per entity
	Voxels beyond the vision radius read as air, so bodies and (later) pathing can't use what the entity can't know
*/
[Serializable]
public abstract class TerrainVision{
	public string type;

	[NonSerialized] protected int radiusHorizontal;
	[NonSerialized] protected int radiusVertical;

	public virtual void PostDeserialize(EntityDefinition definition){}

	public int GetRadiusHorizontal(){return this.radiusHorizontal;}
	public int GetRadiusVertical(){return this.radiusVertical;}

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

	private bool InRange(int dx, int dy, int dz){
		return dx <= this.radiusHorizontal && -dx <= this.radiusHorizontal &&
			dz <= this.radiusHorizontal && -dz <= this.radiusHorizontal &&
			dy <= this.radiusVertical && -dy <= this.radiusVertical;
	}
}
