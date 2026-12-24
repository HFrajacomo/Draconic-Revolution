using System.Collections.Generic;
using UnityEngine;

/*
Server only, debug (SeeHitboxes both). Owned by the EntityHandler_Server
	Every SEND_INTERVAL_TICKS ticks, each viewer gets the hitbox of every MOB, other player and dropped item within VIEW_DISTANCE
	blocks of it, as the Server has them (HITBOXES): the definition (its hitbox size) and the position (the middle of the feet)
	A message is sent even when there are none, so the viewer's old boxes go away
	Runs after the entities ticked and the hits were resolved, so the positions are the ones combat tested in that tick
	Viewers that left the world stop watching. Costs nothing while nobody watches
*/
public class HitboxViewers{
	private EntityHandler_Server handler;

	private HashSet<ulong> viewers = new HashSet<ulong>();
	private List<ulong> leftViewers = new List<ulong>();
	private List<AbstractAI> chunkEntities = new List<AbstractAI>();
	private List<ushort> definitions = new List<ushort>();
	private List<Vector3> positions = new List<Vector3>();

	// 20 messages per second at the 40 Hz entity tick
	private static readonly int SEND_INTERVAL_TICKS = 2;
	// Blocks. Entities farther than this from a viewer aren't sent to it
	private static readonly float VIEW_DISTANCE = 48f;
	private static readonly int CHUNK_RADIUS = Mathf.CeilToInt(VIEW_DISTANCE / Chunk.chunkWidth);
	// Most hitboxes in one HITBOXES (14 bytes each)
	public static readonly int MAX_BOXES = 1024;


	public HitboxViewers(EntityHandler_Server handler){
		this.handler = handler;
	}

	public void SetViewer(ulong accountID, bool viewing){
		if(viewing)
			this.viewers.Add(accountID);
		else
			this.viewers.Remove(accountID);
	}

	// Once per entity tick, at its end
	public void Tick(long tick){
		AbstractAI viewer;

		if(this.viewers.Count == 0 || tick % SEND_INTERVAL_TICKS != 0)
			return;

		this.leftViewers.Clear();

		foreach(ulong code in this.viewers){
			// Left the world: stops watching
			if(!this.handler.registry.TryGet(new EntityKey(EntityType.PLAYER, code), out viewer) || viewer.markedForDelete){
				this.leftViewers.Add(code);
				continue;
			}

			Send(viewer);
		}

		for(int i=0; i < this.leftViewers.Count; i++)
			this.viewers.Remove(this.leftViewers[i]);
	}

	private void Send(AbstractAI viewer){
		List<AbstractAI> players = this.handler.GetPlayers();
		ChunkPos center = viewer.GetChunkPos();
		NetMessage message;
		int layer;

		this.definitions.Clear();
		this.positions.Clear();

		for(int i=0; i < players.Count; i++){
			if(players[i] != viewer)
				Add(viewer, players[i]);
		}

		// MOBs and dropped items are found through the chunks around the viewer, in its layer and the ones touching it
		for(int dy=-1; dy <= 1; dy++){
			layer = center.y + dy;

			if(layer < (int)ChunkDepthID.CORE || layer > (int)ChunkDepthID.SURFACE)
				continue;

			for(int dx=-CHUNK_RADIUS; dx <= CHUNK_RADIUS; dx++){
				for(int dz=-CHUNK_RADIUS; dz <= CHUNK_RADIUS; dz++){
					this.handler.GetNetworkedEntitiesInChunk(new ChunkPos(center.x + dx, center.z + dz, layer), this.chunkEntities);

					for(int i=0; i < this.chunkEntities.Count; i++)
						Add(viewer, this.chunkEntities[i]);
				}
			}
		}

		message = new NetMessage(NetCode.HITBOXES);
		message.Hitboxes(this.definitions, this.positions, MAX_BOXES);
		viewer.GetChunkLoader().server.Send(message.GetMessage(), message.size, viewer.entityCode);
	}

	private void Add(AbstractAI viewer, AbstractAI entity){
		if(entity.markedForDelete || this.positions.Count >= MAX_BOXES)
			return;
		if((entity.position - viewer.position).sqrMagnitude > VIEW_DISTANCE * VIEW_DISTANCE)
			return;

		this.definitions.Add(entity.definition.id);
		this.positions.Add(entity.position);
	}
}
