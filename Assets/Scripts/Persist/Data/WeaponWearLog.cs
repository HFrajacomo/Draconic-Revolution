using System.Collections.Generic;

/*
Server only. The last changes of wear sent to a player, kept because the client sends its whole inventory whenever it moves something (SENDINVENTORY)
	An inventory sent before a change arrived still has the older wear, which would repair the weapon. Inventories carry the counter of the last change the
	client received, so the newer ones are made again on top of it
*/
public class WeaponWearLog{
	// Far more than what a player can make while an inventory is on its way
	private static readonly int MAX_CHANGES = 64;

	private readonly Queue<WeaponWearChange> changes = new Queue<WeaponWearChange>();
	private uint counter = 0;


	public WeaponWearChange Add(ushort itemID, uint before, uint after){
		WeaponWearChange change = new WeaponWearChange();

		this.counter++;
		change.counter = this.counter;
		change.itemID = itemID;
		change.before = before;
		change.after = after;

		this.changes.Enqueue(change);

		if(this.changes.Count > MAX_CHANGES)
			this.changes.Dequeue();

		return change;
	}

	// received is the counter of the last change the client had when it sent these slots
	public void Reapply(uint received, List<PlayerServerInventorySlot> slots){
		while(this.changes.Count > 0 && this.changes.Peek().counter <= received)
			this.changes.Dequeue();

		foreach(WeaponWearChange change in this.changes)
			Apply(change, slots);
	}

	// From the last slot to the first, like the client does (PlayerInventoryManager.ApplyWeaponWear), so both pick the same one of two equal weapons
	private static void Apply(WeaponWearChange change, List<PlayerServerInventorySlot> slots){
		BaseWeaponPlayerInventorySlot slot;

		for(int i=slots.Count-1; i >= 0; i--){
			slot = slots[i] as BaseWeaponPlayerInventorySlot;

			if(slot == null || slot.GetItemID() != change.itemID || slot.GetWear() != change.before)
				continue;

			slot.SetWear(change.after);
			return;
		}
	}
}
