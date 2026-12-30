using System.Collections.Generic;
using UnityEngine;

/*
Client only. Crafting's view of the player's inventories: what there is to spend, whether the items fit, and the craft itself
	Materials come from the bag, then the other storages, and the hotbar last. Equipped items are never used
	Counts are only taken again by Recount, so call it when the inventories changed
*/
public class CraftingInventory{
	public static readonly int MAX_ORDER = 999; // Most crafts in one order

	private readonly PlayerInventoryManager manager;
	private readonly Dictionary<ushort, int> counts = new Dictionary<ushort, int>();
	private readonly List<byte> inventories = new List<byte>(); // In the order they're used
	private readonly List<Slot> slots = new List<Slot>(); // Reused by Fits


	public CraftingInventory(PlayerInventoryManager manager){
		this.manager = manager;
	}

	public void Recount(){
		ItemStack its;
		int count;

		this.counts.Clear();
		this.manager.GetCraftingInventories(this.inventories);

		foreach(byte inventory in this.inventories){
			for(ushort i=0; i < this.manager.GetInventoryLimit(inventory); i++){
				its = this.manager.GetItemStack(inventory, i);

				if(its == null)
					continue;

				this.counts.TryGetValue(its.GetID(), out count);
				this.counts[its.GetID()] = count + its.GetAmount();
			}
		}
	}

	public int GetCount(ushort id){
		int count;

		this.counts.TryGetValue(id, out count);
		return count;
	}

	// Of every item that the material accepts
	public int GetCount(RecipeItem material){
		int count = 0;

		foreach(ushort id in material.GetIDs())
			count += GetCount(id);

		return count;
	}

	// The item to show for a material: the first one that the player has, if it accepts several
	public Item GetShownItem(RecipeItem material){
		foreach(ushort id in material.GetIDs()){
			if(GetCount(id) > 0)
				return ItemLoader.GetItem(id);
		}

		return material.GetItem();
	}

	// How many times the materials are enough for. The room for the items isn't considered (Fits)
	public int GetMaxCrafts(CraftingRecipe recipe){
		int max = MAX_ORDER;

		foreach(RecipeItem material in recipe.materials)
			max = Mathf.Min(max, GetCount(material) / material.amount);

		return max;
	}

	/*
	Whether the items of several crafts fit, counting the room left by the materials of each one
		Does every craft over a copy of the slots, in the same order as Craft. False too if there aren't enough materials
	*/
	public bool Fits(CraftingRecipe recipe, int times){
		ItemStack output = new ItemStack(recipe.output.GetItem(), 1);

		this.slots.Clear();
		this.manager.GetCraftingInventories(this.inventories);

		foreach(byte inventory in this.inventories){
			for(ushort i=0; i < this.manager.GetInventoryLimit(inventory); i++){
				ItemStack its = this.manager.GetItemStack(inventory, i);

				this.slots.Add(new Slot(its == null ? (ushort)0 : its.GetID(), its == null ? 0 : its.GetAmount(), this.manager.CanStoreInSlot(inventory, i, output)));
			}
		}

		for(int i=0; i < times; i++){
			foreach(RecipeItem material in recipe.materials){
				if(!TakeFromSlots(material))
					return false;
			}

			if(!PutInSlots(recipe.output, output.GetStacksize()))
				return false;
		}

		return true;
	}

	// Does one craft and tells the Server. Nothing changes unless it returns DONE
	public CraftingResult Craft(CraftingRecipe recipe){
		int left;
		byte stacksize = recipe.output.GetItem().stacksize;

		Recount();

		if(GetMaxCrafts(recipe) < 1)
			return CraftingResult.NO_MATERIALS;
		if(!Fits(recipe, 1))
			return CraftingResult.NO_ROOM;

		foreach(RecipeItem material in recipe.materials)
			Spend(material);

		left = recipe.output.amount;

		while(left > 0){
			byte amount = (byte)Mathf.Min(left, stacksize);

			this.manager.GiveBackItems(new ItemStack(recipe.output.GetID(), amount));
			left -= amount;
		}

		this.manager.SendInventoryDataToServer();
		return CraftingResult.DONE;
	}

	private void Spend(RecipeItem material){
		int left = material.amount;

		foreach(byte inventory in this.inventories){
			for(ushort i=0; i < this.manager.GetInventoryLimit(inventory) && left > 0; i++){
				ItemStack its = this.manager.GetItemStack(inventory, i);
				int taken;

				if(its == null || !material.Accepts(its.GetID()))
					continue;

				taken = Mathf.Min(left, its.GetAmount());
				left -= taken;
				this.manager.RemoveFromSlot(inventory, i, (byte)taken);
			}
		}
	}

	private bool TakeFromSlots(RecipeItem material){
		int left = material.amount;

		for(int i=0; i < this.slots.Count && left > 0; i++){
			Slot slot = this.slots[i];
			int taken;

			if(slot.amount == 0 || !material.Accepts(slot.id))
				continue;

			taken = Mathf.Min(left, slot.amount);
			left -= taken;
			slot.amount -= taken;
			this.slots[i] = slot;
		}

		return left == 0;
	}

	// Tops up stacks of the same item and then uses empty slots, like PlayerInventoryManager.StoreInPlayer
	private bool PutInSlots(RecipeItem output, int stacksize){
		int left = output.amount;
		ushort id = output.GetID();

		for(int pass=0; pass < 2; pass++){
			bool intoEmpty = pass == 1;

			for(int i=0; i < this.slots.Count && left > 0; i++){
				Slot slot = this.slots[i];
				int added;

				if(!slot.receives || (slot.amount == 0) != intoEmpty || (!intoEmpty && slot.id != id))
					continue;

				added = Mathf.Min(left, stacksize - slot.amount);

				if(added <= 0)
					continue;

				left -= added;
				slot.id = id;
				slot.amount += added;
				this.slots[i] = slot;
			}
		}

		return left == 0;
	}


	// Copy of a slot, for Fits
	private struct Slot{
		public ushort id;
		public int amount; // 0 when it's empty
		public bool receives; // Whether the output of the recipe can be put there

		public Slot(ushort id, int amount, bool receives){
			this.id = id;
			this.amount = amount;
			this.receives = receives;
		}
	}
}
