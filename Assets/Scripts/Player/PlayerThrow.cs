using UnityEngine;

/*
Client only. The local player aiming and throwing the item of the selected action (EA_ThrowItemBehaviour)
	Owned by the ChunkLoader (cl.playerThrow), ticked in its Update, and in its LateUpdate for the item in the hand
	Aiming: while the Use key is held, the arm is up (PlayerActionController.SetThrowAiming) and ThrowAimLine shows where the throw lands
	Throwing: a click plays Throw, and the item leaves the hand releaseSeconds later (AttackDefinition). Only then the Server is told and the item
		is used up, with the aim of that moment. Before it, changing the slot, the hotbar or the item, dying or being stunned cancels
		the throw, and nothing is lost
	A click while a weapon is still being put away waits for it, up to WAIT_SECONDS
	The Server checks every throw again, when it arrives (Server.ThrowItem)
*/
public class PlayerThrow{
	private ChunkLoader cl;
	private HeldThrowItem heldItem;

	// The throw whose item is still in the hand. attack is null when there is none
	private AttackDefinition attack;
	private ushort itemID;
	private byte slot;
	private float releaseTime;

	// Time.time when the player can throw again. The same for every slot, since one arm throws everything
	private float nextThrow = 0f;
	// Time.time until which a click waits for the arm to be free
	private float waitUntil = 0f;

	private static readonly float WAIT_SECONDS = 1.5f;


	public PlayerThrow(ChunkLoader cl){
		this.cl = cl;
		this.heldItem = new HeldThrowItem(cl, true);
	}

	// Once per frame, before the PlayerActionController plays what was asked of it (LateUpdate)
	public void Update(){
		AttackDefinition selected = GetSelectedThrow();

		if(this.attack != null)
			UpdateThrow();
		else if(this.waitUntil > 0f)
			UpdateWait(selected);

		this.cl.playerActionController.SetThrowAiming(MainControllerManager.aiming && selected != null && CanAct());
	}

	public void LateUpdate(){
		this.heldItem.LateUpdate(this.cl.playerActionController.GetAnimationHandler(), GetItemInHand());
	}

	public void Dispose(){
		this.heldItem.Dispose();
		this.attack = null;
	}

	// The Attack key was pressed with an action that throws its item
	public void Throw(){
		AttackDefinition selected = GetSelectedThrow();

		if(selected == null || this.attack != null || Time.time < this.nextThrow || !CanAct())
			return;

		if(this.cl.playerActionController.CanPlayThrow())
			StartThrow(selected);
		else
			this.waitUntil = Time.time + WAIT_SECONDS;
	}

	// The attack of the selected action, when it throws something and the player can aim now
	public AttackDefinition GetSelectedThrow(){
		EntityAction action;
		ItemStack its;

		return MainControllerManager.InUI ? null : FindThrow(out action, out its);
	}

	// The action in use, its item and the attack that throws it. null when it throws nothing
	private AttackDefinition FindThrow(out EntityAction action, out ItemStack its){
		action = null;
		its = null;

		if(PlayerHotbarHandler.IS_NORMAL_HOTBAR || PlayerHotbarHandler.IS_SWITCHING)
			return null;
		if(this.cl.playerDeathHandler != null && this.cl.playerDeathHandler.IsDead())
			return null;

		action = this.cl.hotbarHandler.GetSlotStack() as EntityAction;

		if(action == null)
			return null;

		its = action.GetItemStack(this.cl.playerInventoryManager);
		return action.GetThrowAttack(its);
	}

	private bool CanAct(){
		PlayerActionController controller = this.cl.playerActionController;

		return !controller.HasRestriction(PlayerActionRestriction.STUNNED) && !controller.HasRestriction(PlayerActionRestriction.SYSTEM);
	}

	private void UpdateWait(AttackDefinition selected){
		if(selected == null || Time.time > this.waitUntil || !CanAct()){
			this.waitUntil = 0f;
			return;
		}

		if(this.cl.playerActionController.CanPlayThrow())
			StartThrow(selected);
	}

	private void StartThrow(AttackDefinition selected){
		EntityAction action;
		ItemStack its;

		FindThrow(out action, out its);

		this.attack = selected;
		this.itemID = its.GetID();
		this.slot = PlayerHotbarHandler.attackHotbarSlot;
		this.releaseTime = Time.time + selected.releaseSeconds;
		this.nextThrow = Time.time + selected.cooldownSeconds;
		this.waitUntil = 0f;
		this.cl.playerActionController.PlayThrow();
	}

	// The arm is swinging with the item still in the hand. Opening a UI doesn't stop it, but taking the item away does
	private void UpdateThrow(){
		EntityAction action;
		ItemStack its;
		AttackDefinition current = FindThrow(out action, out its);

		if(current != this.attack || its.GetID() != this.itemID || PlayerHotbarHandler.attackHotbarSlot != this.slot || !CanAct()){
			Cancel();
			return;
		}

		if(Time.time >= this.releaseTime)
			Release(action, its);
	}

	// The item leaves the hand, toward where the player looks now. It comes back if the Server refuses the throw (THROWDENIED)
	private void Release(EntityAction action, ItemStack its){
		NetMessage message = new NetMessage(NetCode.THROWITEM);

		message.ThrowItem(this.cl.playerPositionHandler.GetAimPitch(), this.cl.playerPositionHandler.GetAimYaw(), this.itemID, action.GetConnectedStackInventory(), action.GetConnectedStackSlot(), this.slot, action.GetID());
		this.cl.client.Send(message);

		this.attack = null;
		action.UseUpOne(this.cl);
	}

	private void Cancel(){
		this.attack = null;
		this.nextThrow = 0f;
		this.cl.playerActionController.StopThrow();
	}

	// The item of the throw until it's released. After that the hand is empty until the arm is raised again
	private ushort GetItemInHand(){
		EntityAction action;
		ItemStack its;

		if(this.attack != null)
			return this.itemID;
		if(this.cl.playerActionController.IsThrowing() || GetSelectedThrow() == null)
			return 0;

		FindThrow(out action, out its);
		return its.GetID();
	}
}
