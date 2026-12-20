/*
A voxel of a chunk that emits light, in coordinates inside the chunk (see SpawnChunkHints)
*/
public struct SpawnLightEmitter{
	public byte x;
	public byte y;
	public byte z;
	public byte level;

	public SpawnLightEmitter(byte x, byte y, byte z, byte level){
		this.x = x;
		this.y = y;
		this.z = z;
		this.level = level;
	}
}
