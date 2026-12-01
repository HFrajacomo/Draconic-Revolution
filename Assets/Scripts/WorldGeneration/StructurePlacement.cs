using Unity.Mathematics;

/*
A structure placed by a chunk. The structure is written by every chunk its bounds overlap, each one writing only its own part
(see StructurePlanner). Origin is in world coordinates, with Y counting from the bottom of the Core (layer*Chunk.chunkDepth + y)
*/
public struct StructurePlacement{
	public int3 origin;
	public ushort structure;
	public byte rotation; // 0: 0°, 1: 90°, 2: 180°, 3: 270°

	public StructurePlacement(int3 origin, ushort structure, byte rotation){
		this.origin = origin;
		this.structure = structure;
		this.rotation = rotation;
	}
}
