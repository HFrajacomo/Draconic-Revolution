using System.Collections.Generic;

/*
Slots of the entities that are inside a chunk, split by EntityType
	Every entity keeps its index in its list (AbstractAI.chunkIndex), so entities leave a chunk with a swap-remove
*/
public class ChunkEntities{
	private List<int>[] byType = new List<int>[EntityRegistry.TYPE_COUNT];
	public int total;

	// Returns null if the chunk never had an entity of this type
	public List<int> Get(EntityType type){
		return this.byType[(int)type];
	}

	public List<int> GetOrCreate(EntityType type){
		if(this.byType[(int)type] == null)
			this.byType[(int)type] = new List<int>();

		return this.byType[(int)type];
	}
}
