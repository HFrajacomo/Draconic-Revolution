using UnityEngine;
using Unity.Mathematics;

/*
An item stack lying in the world. Its behaviour is defined in Resources/Entities/DroppedItem.json
	This class keeps the stack, who dropped it, and whether a player already took it (claimed)
	Movement is published to clients through the Server at the end of each tick it moved in
*/
public class DroppedItemAI : AbstractAI
{
	public ulong playerCode;
	public ItemStack its;

	private bool createdByPlayer;
	private bool claimed;

	public static readonly string DEFINITION_NAME = "DroppedItem";


	/*
	Creates a dropped item
		launch: movement it's thrown with. playerCode: who dropped it (ulong.MaxValue if nobody), who can't pick it up for a while
	*/
	public DroppedItemAI(EntityDefinition definition, float3 pos, float3 rot, float3 launch, ulong code, ItemStack its, ulong playerCode, EntityHandler_Server handler, ChunkLoader_Server cl){
		this.Construct(definition, EntityType.DROP, code, handler, cl);
		this.SetInitialPosition(pos, rot);
		this.its = its;
		this.playerCode = playerCode;
		this.createdByPlayer = playerCode != ulong.MaxValue;

		definition.body.Initialize(this, new Vector3(launch.x, launch.y, launch.z));
	}

	public ItemStack GetItemStack(){return this.its;}

	public byte GetItemStackAmount(){return this.its.GetAmount();}

	public void SetItemStackAmount(byte amount){this.its.SetAmount(amount);}

	public bool IsStanding(){return this.bodyState.resting;}

	public bool IsCreatedByPlayer(){return this.createdByPlayer;}

	public void ClearOwner(){this.createdByPlayer = false;}

	// A player is taking this item: nothing else can see it as available anymore
	public bool IsClaimed(){return this.claimed;}

	public void Claim(){this.claimed = true;}

	// Tells the clients that see this item that an entity took it, all of it or a part, so they play its sound. They only see it being deleted otherwise, like when it merges or gets old
	public void SendPickup(AbstractAI taker){
		NetMessage message = new NetMessage(NetCode.ITEMPICKUP);

		message.ItemPickup(taker.type, taker.entityCode, this.position);
		this.cl.server.SendToClients(this.chunkPos, message);
	}

	protected override void OnMoved(ChunkPos previousChunk){
		// Clients that can only see one of the chunks spawn or delete it
		if(previousChunk != this.chunkPos)
			this.cl.server.MoveEntityBetweenChunks(this, previousChunk);

		this.cl.server.MarkEntityMoved(this);
	}

	public override bool TryBuildSpawnMessage(out NetMessage message){
		message = new NetMessage(NetCode.DROPSPAWN);
		message.DropSpawn((uint)this.entityCode, this.position.x, this.position.y, this.position.z, IsStanding(), this.rotation.y, this.rotation.z, (ushort)this.its.GetID(), this.its.GetAmount(), this.cl.time.GetEntityTimestamp());
		return true;
	}

	// Persistence: 1 if it's resting on the ground
	public override byte GetState(){
		return (byte)(this.bodyState.resting ? 1 : 0);
	}

	public override void LoadState(byte state){
		if(state != 1)
			return;

		this.bodyState.resting = true;
		this.bodyState.velocity = Vector3.zero;
		this.bodyState.refresh = false;
		this.PostEvent(new EntityEvent(EntityEventType.BODY_LANDED));
		this.cl.server.MarkEntityMoved(this);
	}
}
