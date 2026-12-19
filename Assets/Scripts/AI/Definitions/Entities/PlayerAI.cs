using UnityEngine;
using Unity.Mathematics;

/*
The Server side of a connected player. Its behaviour is defined in Resources/Entities/Player.json
	Its position comes from the client (ExternalBody). It exists while the player is connected
	Items taken during a tick are sent to the client in a single inventory message at the end of the tick
	Its health and poise are sent to its client in PLAYERBARS when they change (SendBars, called by CombatSystem), for the HUD
		Poise alone is sent at most every MobAI.BAR_POISE_TICKS ticks, since its regen changes it a little every tick
*/
public class PlayerAI : AbstractAI
{
	private PlayerServerInventory psi;
	private bool receivedItems;
	// Bars last sent to the client. The first SendBars always sends them
	private bool sentBars;
	private ushort lastSentHealth;
	private ushort lastSentMaxHealth;
	private ushort lastSentPoise;
	private ushort lastSentMaxPoise;
	private long lastBarsTick = long.MinValue;

	public static readonly string DEFINITION_NAME = "Player";


	public PlayerAI(EntityDefinition definition, float3 pos, float3 rot, ulong code, EntityHandler_Server handler, ChunkLoader_Server cl){
		this.Construct(definition, EntityType.PLAYER, code, handler, cl);
		this.SetInitialPosition(pos, rot);
		this.psi = cl.playerServerInventory;
	}

	// The player's CharacterSheet, while it's loaded
	public override CreatureSheet GetSheet(){
		return this.entityHandler.FindSheet(this.entityCode);
	}

	/*
	Puts as much of a stack as fits in the player's inventory and returns how many items were taken
		If the item went to an empty slot that is the one in hand, the hold event of the item runs and other players are told
	*/
	public byte TakeItems(ItemStack stack){
		int createdSlot;
		byte taken = this.psi.AddPickup(this.entityCode, stack, out createdSlot);

		if(taken == 0)
			return 0;

		this.receivedItems = true;

		// Only a previously empty slot can change the item in hand, which triggers the OnHold event
		if(createdSlot == this.entityHandler.GetSheet(this.entityCode).GetHotbarSlot()){
			ItemStack heldStack = this.psi.GetSlot(this.entityCode, (byte)createdSlot).GetItemStack();
			heldStack.GetItem().OnHoldServer(this.cl, heldStack, this.entityCode);

			NetMessage message = new NetMessage(NetCode.SENDITEMINHAND);
			message.SendItemInHand(this.cl.server.GetPlayerNetID(this.entityCode), true, heldStack.GetID(), heldStack.GetAmount());
			this.cl.server.SendToClientsExcept(this.entityCode, message);
		}

		return taken;
	}

	public override bool SendBars(long tick){
		CreatureSheet sheet = GetSheet();

		if(sheet == null)
			return true;

		DepletableAttribute health = sheet.GetHealth();
		DepletableAttribute poise = sheet.GetPoise();
		bool healthChanged = !this.sentBars || health.GetCurrentValue() != this.lastSentHealth || health.GetMaximumValue() != this.lastSentMaxHealth;
		bool poiseChanged = poise.GetCurrentValue() != this.lastSentPoise || poise.GetMaximumValue() != this.lastSentMaxPoise;

		if(!healthChanged && !poiseChanged)
			return true;
		if(!healthChanged && tick - this.lastBarsTick < MobAI.BAR_POISE_TICKS)
			return false;

		NetMessage message = new NetMessage(NetCode.PLAYERBARS);

		this.sentBars = true;
		this.lastSentHealth = health.GetCurrentValue();
		this.lastSentMaxHealth = health.GetMaximumValue();
		this.lastSentPoise = poise.GetCurrentValue();
		this.lastSentMaxPoise = poise.GetMaximumValue();
		this.lastBarsTick = tick;
		message.PlayerBars(this.lastSentHealth, this.lastSentMaxHealth, this.lastSentPoise, this.lastSentMaxPoise);
		this.cl.server.Send(message.GetMessage(), message.size, this.entityCode);
		return true;
	}

	protected override void OnTickEnd(){
		if(!this.receivedItems)
			return;

		this.receivedItems = false;

		int length = this.psi.ConvertInventoryToBytes(this.entityCode);
		NetMessage message = new NetMessage(NetCode.SENDINVENTORY);
		message.SendInventory(this.psi.GetBuffer(), length);
		this.cl.server.Send(message.GetMessage(), message.size, this.entityCode);
	}

	// Players are never despawned by the simulation: they leave when they disconnect
	public override void Despawn(){}
}
