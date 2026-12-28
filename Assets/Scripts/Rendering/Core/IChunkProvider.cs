/*
What the chunk build and light code needs to know about the chunks around the one it works on.
Implemented by the ChunkLoader (the world of a game session) and by MenuStage (the chunks shown behind menus, see Game Details/Menu_Stages.md),
so both are drawn by the same pipeline
*/
public interface IChunkProvider{
	// The chunk must exist (see Contains)
	Chunk Get(ChunkPos pos);
	bool Contains(ChunkPos pos);

	// Whether the 8 horizontal neighbors of a chunk exist
	bool CanBeDrawn(ChunkPos pos);

	// Columns where direct sunlight enters the top of a chunk
	SunExitMask GetSkyFromAbove(ChunkPos pos);
}
