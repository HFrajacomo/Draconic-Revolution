using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;

/*
The Server side of a connected player. Its behaviour is defined in Resources/Entities/Player.json
	Its position comes from the client (ExternalBody). It exists while the player is connected
	Items taken during a tick are sent to the client in a single inventory message at the end of the tick
	Its health and poise are sent to its client in PLAYERBARS when they change (SendBars, called by CombatSystem), for the HUD
		Poise alone is sent at most every MobAI.BAR_POISE_TICKS ticks, since its regen changes it a little every tick
	Death (Die): every item of its inventory and hotbars drops where it died (actions and equipment stay), and it lies dead for
	CombatConfig.playerRespawnSeconds. Its client shows the death screen (PLAYERDEATH). Then, or sooner when the client asks
	(RESPAWNREQUEST), it respawns (Respawn): full bars, at the world spawn (PLAYERRESPAWN). Its client keeps moving its body while dead
		After a respawn, positions from its client are ignored until one arrives near the spawn, so ones sent from the death
		spot before the client teleported can't undo it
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
	// Set by Respawn until its client reports a position near the spawn
	private bool awaitingRespawnPosition;
	private Vector3 respawnPosition;
	private static readonly System.Random DROP_RANDOM = new System.Random();
	private static readonly List<ItemStack> CACHED_DROPS = new List<ItemStack>();
	private static readonly float RESPAWN_ACCEPT_DISTANCE = 4f;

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

	// Sends the items taken outside of a tick (GiveCommand) at once, since a player that does nothing may be asleep
	public void SendTakenItems(){OnTickEnd();}

	// Drops a stack where the player is, like the items of a broken voxel. It doesn't come from its inventory
	public void DropItem(ItemStack stack){
		Vector3 origin = this.position + Vector3.up*0.5f;

		this.entityHandler.AddItem(new float3(origin.x, origin.y, origin.z), Item.GenerateForceVector(), stack.GetItem(), stack.GetAmount(), this.cl);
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

	/*
	Attacks start at the player's camera, where its crosshair aims from, so it hits what the crosshair is on. The camera's height
	depends on the race's scale (PlayerHitbox.GetEyeHeight). The definition's eyeOffset stays for perceptions (pickups, being seen)
	*/
	public override Vector3 GetAttackOrigin(){
		CharacterSheet sheet = this.entityHandler.FindSheet(this.entityCode);
		Race race = sheet != null ? sheet.GetRace() : Race.HUMAN;

		return this.position + Vector3.up * PlayerHitbox.GetEyeHeight(PlayerHitbox.GetScale(race));
	}

	public override float GetThrowHeight(){
		CharacterSheet sheet = this.entityHandler.FindSheet(this.entityCode);

		return PlayerHitbox.GetEyeHeightAboveFeet(PlayerHitbox.GetScale(sheet != null ? sheet.GetRace() : Race.HUMAN));
	}

	// Death ------------------------------------------------

	public override void Die(){
		long now = this.entityHandler.currentTick;
		CombatConfig config = AttackLoader.GetConfig();
		NetMessage message;

		if(this.markedForDelete || this.brainState.dead)
			return;

		DropInventory();
		BeginDeath(DeathPhase.LIE, now + config.playerRespawnTicks);
		this.entityHandler.MarkSheetDirty(this.entityCode);

		message = new NetMessage(NetCode.PLAYERDEATH);
		message.PlayerDeath(config.playerRespawnSeconds);
		this.cl.server.Send(message.GetMessage(), message.size, this.entityCode);
	}

	// A dead player only waits for its respawn. Its body is moved by its client
	protected override void TickDeath(){
		if(this.entityHandler.currentTick >= this.deathState.untilTick){
			Respawn(true);
			return;
		}

		OnTickEnd();
		this.keepAwake = ShouldStayAwake();
	}

	/*
	Brings the dead player back at the world spawn with full bars
		notify: tells its client (PLAYERRESPAWN). False when it's leaving or the Server is closing, so it's saved alive at the spawn
	*/
	public void Respawn(bool notify){
		CharacterSheet sheet = this.entityHandler.FindSheet(this.entityCode);
		PlayerData pdat;
		float3 spawn;
		NetMessage message;
		int style;

		if(!this.brainState.dead)
			return;

		if(sheet != null){
			FillBar(sheet.GetHealth());
			FillBar(sheet.GetMana());
			FillBar(sheet.GetPower());
			FillBar(sheet.GetSanity());
			FillBar(sheet.GetProtection());
			FillBar(sheet.GetPoise());
			this.entityHandler.MarkSheetDirty(this.entityCode);
		}

		EndDeath();

		spawn = this.cl.spawnFinder.GetNewPlayerSpawn();

		if(this.cl.regionHandler.allPlayerData.TryGetValue(this.entityCode, out pdat)){
			pdat.SetPosition(spawn.x, spawn.y, spawn.z);

			if(notify)
				this.cl.server.ResolveSpawn(this.entityCode, pdat);

			spawn = new float3(pdat.posX, pdat.posY, pdat.posZ);
		}

		SetTransform(new Vector3(spawn.x, spawn.y, spawn.z), this.rotation);

		if(!notify)
			return;

		this.respawnPosition = new Vector3(spawn.x, spawn.y, spawn.z);
		this.awaitingRespawnPosition = true;
		this.entityHandler.combat.MarkBarsChanged(this);

		message = new NetMessage(NetCode.PLAYERRESPAWN);
		message.PlayerRespawn(this.respawnPosition, this.rotation.y);
		this.cl.server.Send(message.GetMessage(), message.size, this.entityCode);

		// The hands were emptied at death: the battle style (a carried torch, for one) follows
		if(sheet != null){
			style = BattleStyleDeterminator.Resolve(this.cl, this.entityCode);

			if(style != sheet.GetBattleStyleCode())
				this.cl.server.SendBattleStyle(this.entityCode, style);
		}
	}

	/*
	Whether a position its client sent can be used. After a respawn, only one near the spawn is, and from then on all are again
	*/
	public bool AcceptsClientPosition(float3 pos){
		if(!this.awaitingRespawnPosition)
			return true;

		if(Vector3.Distance(new Vector3(pos.x, pos.y, pos.z), this.respawnPosition) > RESPAWN_ACCEPT_DISTANCE)
			return false;

		this.awaitingRespawnPosition = false;
		return true;
	}

	private static void FillBar(DepletableAttribute bar){
		int missing = bar.GetMaximumValue() - bar.GetCurrentValue();

		if(missing > 0)
			bar.Add((ushort)missing);
	}

	// Every item of the inventory and hotbars becomes a drop where the player is, with a small random launch
	private void DropInventory(){
		CharacterSheet sheet = this.entityHandler.FindSheet(this.entityCode);
		Vector3 origin = this.position + Vector3.up*0.5f;
		ItemStack stack;
		float3 move;
		NetMessage message;
		int length;
		bool handEmptied = false;

		CACHED_DROPS.Clear();

		if(sheet != null)
			handEmptied = UnholdHeld(sheet);

		if(!this.psi.TakeAllItems(this.entityCode, CACHED_DROPS))
			return;

		for(int i=0; i < CACHED_DROPS.Count; i++){
			stack = CACHED_DROPS[i];
			move = new float3(RandomRange(-0.08f, 0.08f), RandomRange(0.08f, 0.16f), RandomRange(-0.08f, 0.08f));
			this.entityHandler.AddItem(new float3(origin.x, origin.y, origin.z), move, stack.GetItem(), stack.GetAmount(), this.cl);
		}

		CACHED_DROPS.Clear();

		// The client gets the emptied inventory, and other players see empty hands
		length = this.psi.ConvertInventoryToBytes(this.entityCode);
		message = new NetMessage(NetCode.SENDINVENTORY);
		message.SendInventory(this.psi.GetBuffer(), length);
		this.cl.server.Send(message.GetMessage(), message.size, this.entityCode);

		if(!handEmptied)
			return;

		message = new NetMessage(NetCode.SENDITEMINHAND);
		message.SendItemInHand(this.cl.server.GetPlayerNetID(this.entityCode), true, 0, 0);
		this.cl.server.SendToClientsExcept(this.entityCode, message);
	}

	/*
	The hold events of what's in hand end before it drops. True when the hand empties: what's held comes from the hotbar or the
	main inventory. An attack action of an equipped weapon keeps it in hand, since equipment never drops
		An action's connection is read from its slot: GetAction() is the shared ActionLoader template, which holds none
	*/
	private bool UnholdHeld(CharacterSheet sheet){
		PlayerServerInventorySlot slot, target;
		ActionInventorySlot actionSlot;
		ItemStack held;
		EntityAction action;
		byte inventory;

		if(sheet.IsInNormalHotbar()){
			slot = this.psi.GetSlot(this.entityCode, sheet.GetHotbarSlot());
			held = slot.GetItemStack();

			if(held == null || held.GetID() == 0)
				return false;

			held.GetItem().OnUnholdServer(this.cl, held, this.entityCode);
			return true;
		}

		slot = this.psi.GetSlot(this.entityCode, sheet.GetAttackHotbarSlot());

		actionSlot = slot as ActionInventorySlot;

		if(actionSlot == null || !actionSlot.IsConnectedToItem())
			return false;

		action = actionSlot.GetAction();

		if(action == null || action.GetID() == 0)
			return false;

		target = this.psi.FindSlot(this.entityCode, actionSlot.GetStackInventory(), actionSlot.GetStackSlot());

		if(target == null || target is EmptyPlayerInventorySlot)
			return false;

		inventory = target.GetInventoryType();

		if(inventory != InventoryLoader.GetInventoryID("HOTBAR") && inventory != InventoryLoader.GetInventoryID("PLAYER"))
			return false;

		action.OnUnholdServer(this.cl, target.GetItemStack(), this.entityCode);
		return true;
	}

	private static float RandomRange(float min, float max){
		return min + (float)DROP_RANDOM.NextDouble()*(max - min);
	}
}
