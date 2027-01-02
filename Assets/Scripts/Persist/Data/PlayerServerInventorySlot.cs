using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public abstract class PlayerServerInventorySlot{
	protected MemoryStorageType type;
	protected int slotMemorySize;
	protected ushort itemID;
	protected byte quantity;
	protected byte inventoryType;
	protected byte slotID;

	public int GetSlotMemorySize(){return this.slotMemorySize;}
	public byte GetSlotID(){return this.slotID;}
	public abstract bool IsItem();
	public virtual ItemStack GetItemStack(){return new ItemStack(this.itemID, this.quantity);}
	public abstract int SaveToBuffer(byte[] buffer, int init);
	public virtual EntityAction GetAction(){throw new ServerInventorySlotHasNoAction($"{this.GetType().Name} doesn't have an Action defined");}
	public virtual int GetItemID(){return (int)this.itemID;}
	public virtual int GetQuantity(){return 1;}
	public virtual void SetQuantity(byte quantity){}
	public byte GetInventoryType(){return this.inventoryType;}
	public bool IsInGlobalWhitelist(ItemStack its){return InventoryLoader.GetInventory(GetInventoryType()).IsInGlobalWhitelist(its);}
	public bool IsInLocalWhitelist(ItemStack its){return InventoryLoader.GetInventory(GetInventoryType()).IsInLocalWhitelist(its, this.slotID);}
	public override string ToString(){return $"{this.GetType().Name} - {this.GetItemID()}";}
	// A copy of the item the slot holds, with its state (wear, refine, enchantment). Used to drop it (a player's death)
	public virtual Item BuildItem(){return ItemLoader.GetCopy(this.itemID);}

	public static List<PlayerServerInventorySlot> BuildInventory(byte[] data, int init, ref int bytesWritten, int readSize = -1){
		List<PlayerServerInventorySlot> slots = new List<PlayerServerInventorySlot>();

		// Cached data
		MemoryStorageType cachedType;
		ushort cachedId;
		byte cachedQuantity;
		uint cachedWear;
		byte cachedRefine;
		EnchantmentType cachedEnchant;

		// Action
		bool connectedToStack;
		ushort currentCooldown;
		ushort totalCooldown;
		byte connectedStackInventory;
		byte connectedStackSlot;

		// Iterators
		int currentPosition = init;
		byte invType;

		if(readSize == -1){
			readSize = data.Length;
		}

		while(currentPosition < readSize){
			invType = NetDecoder.ReadByte(data, currentPosition);
			currentPosition++;

			for(byte i=0; i < InventoryLoader.GetInventorySize(invType); i++){
				cachedType = (MemoryStorageType)NetDecoder.ReadByte(data, currentPosition);
				currentPosition++;

				switch(cachedType){
					case MemoryStorageType.EMPTY:
						slots.Add(new EmptyPlayerInventorySlot(invType, i));
						break;
					case MemoryStorageType.ITEM:
						cachedId = NetDecoder.ReadUshort(data, currentPosition);
						currentPosition += 2;
						cachedQuantity = NetDecoder.ReadByte(data, currentPosition);
						currentPosition++;
						slots.Add(new ItemPlayerInventorySlot(cachedId, cachedQuantity, invType, i));
						break;
					case MemoryStorageType.WEAPON:
						cachedId = NetDecoder.ReadUshort(data, currentPosition);
						currentPosition += 2;
						cachedWear = NetDecoder.ReadUint(data, currentPosition);
						currentPosition += 4;
						cachedRefine = NetDecoder.ReadByte(data, currentPosition);
						currentPosition++;
						cachedEnchant = (EnchantmentType)NetDecoder.ReadByte(data, currentPosition);
						currentPosition++;
						slots.Add(new WeaponPlayerInventorySlot(cachedId, cachedWear, cachedRefine, cachedEnchant, invType, i));
						break;
					case MemoryStorageType.SUBWEAPON:
						cachedId = NetDecoder.ReadUshort(data, currentPosition);
						currentPosition += 2;
						cachedWear = NetDecoder.ReadUint(data, currentPosition);
						currentPosition += 4;
						cachedQuantity = NetDecoder.ReadByte(data, currentPosition);
						currentPosition++;
						slots.Add(new SubWeaponPlayerInventorySlot(cachedId, cachedWear, cachedQuantity, invType, i));
						break;
					case MemoryStorageType.ACTION:
						cachedId = NetDecoder.ReadUshort(data, currentPosition);
						currentPosition += 2;
						connectedToStack = NetDecoder.ReadBool(data, currentPosition);
						currentPosition++;
						currentCooldown = NetDecoder.ReadUshort(data, currentPosition);
						currentPosition += 2;
						totalCooldown = NetDecoder.ReadUshort(data, currentPosition);
						currentPosition += 2;
						connectedStackInventory = NetDecoder.ReadByte(data, currentPosition);
						currentPosition++;
						connectedStackSlot = NetDecoder.ReadByte(data, currentPosition);
						currentPosition++;
						slots.Add(new ActionInventorySlot(cachedId, connectedToStack, currentCooldown, totalCooldown, connectedStackInventory, connectedStackSlot, invType, i));
						break;
				}
			}
		}

		return slots;
	}
}


/*
Empty Inventory Slot
*/
public class EmptyPlayerInventorySlot : PlayerServerInventorySlot {

	public EmptyPlayerInventorySlot(byte invType, byte slotID){
		this.type = MemoryStorageType.EMPTY;
		this.slotMemorySize = 1;
		this.inventoryType = invType;
		this.slotID = slotID;
	}

	public override int SaveToBuffer(byte[] buffer, int init){
		NetDecoder.WriteByte((byte)this.type, buffer, init);
		return this.slotMemorySize;
	}

	public static int WriteBlank(byte[] buffer, int init){
		NetDecoder.WriteByte((byte)MemoryStorageType.EMPTY, buffer, init);
		return 1;
	}

	public override ItemStack GetItemStack(){return new ItemStack(0, 1);}
	public override EntityAction GetAction(){return ActionLoader.GetCopy(0);}

	public override int GetItemID(){return 0;}
	public override bool IsItem(){return true;}

	public override int GetQuantity(){return 0;}
}

/*
Inventory Slot that contains a basic and untagged item
*/
public class ItemPlayerInventorySlot : PlayerServerInventorySlot {
	public ItemPlayerInventorySlot(ushort id, byte quantity, byte invType, byte slotID){
		this.type = MemoryStorageType.ITEM;
		this.slotMemorySize = 4;
		this.itemID = id;
		this.quantity = quantity;
		this.inventoryType = invType;
		this.slotID = slotID;
	}

	public override bool IsItem(){return true;}

	public override int SaveToBuffer(byte[] buffer, int init){
		NetDecoder.WriteByte((byte)this.type, buffer, init);
		NetDecoder.WriteUshort(this.itemID, buffer, init+1);
		NetDecoder.WriteByte(this.quantity, buffer, init+3);
		return this.slotMemorySize;
	}

	public override void SetQuantity(byte quantity){
		this.quantity = quantity;
	}

	public override int GetQuantity(){
		return this.quantity;
	}
}

/*
Inventory Slot that contains anything that can be equipped as a Weapon
*/
public abstract class BaseWeaponPlayerInventorySlot : PlayerServerInventorySlot {
	protected uint wear;

	public override bool IsItem(){return true;}

	public uint GetWear(){
		return this.wear;
	}

	public void SetWear(uint wear){
		this.wear = wear;
	}

	// The item of the slot as it was loaded, without the slot's state
	public BaseWeapon GetWeapon(){
		return ItemLoader.GetItem(this.itemID) as BaseWeapon;
	}

	public bool IsBroken(){
		return GetWeapon().IsBrokenAt(this.wear);
	}

	public override Item BuildItem(){
		Item item = base.BuildItem();
		BaseWeapon weapon = item as BaseWeapon;

		if(weapon != null)
			weapon.wear = this.wear;

		return item;
	}
}

/*
Inventory Slot that contains a Weapon
*/
public class WeaponPlayerInventorySlot : BaseWeaponPlayerInventorySlot {
	private byte refineLevel;
	private EnchantmentType enchant;

	public WeaponPlayerInventorySlot(ushort id, uint wear, byte refineLevel, EnchantmentType enchant, byte invType, byte slotID){
		this.type = MemoryStorageType.WEAPON;
		this.slotMemorySize = 9;
		this.itemID = id;
		this.wear = wear;
		this.refineLevel = refineLevel;
		this.enchant = enchant;
		this.inventoryType = invType;
		this.slotID = slotID;
	}

	public override int SaveToBuffer(byte[] buffer, int init){
		NetDecoder.WriteByte((byte)this.type, buffer, init);
		NetDecoder.WriteUshort(this.itemID, buffer, init+1);
		NetDecoder.WriteUint(this.wear, buffer, init+3);
		NetDecoder.WriteByte(this.refineLevel, buffer, init+7);
		NetDecoder.WriteByte((byte)this.enchant, buffer, init+8);
		return this.slotMemorySize;
	}

	public override Item BuildItem(){
		Item item = base.BuildItem();
		Weapon weapon = item as Weapon;

		if(weapon != null){
			weapon.refineLevel = this.refineLevel;
			weapon.extraEffect = this.enchant;
		}

		return item;
	}
}

/*
Inventory Slot that contains a SubWeapon
SubWeapons are stackable, so they store the quantity after the durability
*/
public class SubWeaponPlayerInventorySlot : BaseWeaponPlayerInventorySlot {
	public SubWeaponPlayerInventorySlot(ushort id, uint wear, byte quantity, byte invType, byte slotID){
		this.type = MemoryStorageType.SUBWEAPON;
		this.slotMemorySize = 8;
		this.itemID = id;
		this.wear = wear;
		this.quantity = quantity;
		this.inventoryType = invType;
		this.slotID = slotID;
	}

	public override int SaveToBuffer(byte[] buffer, int init){
		NetDecoder.WriteByte((byte)this.type, buffer, init);
		NetDecoder.WriteUshort(this.itemID, buffer, init+1);
		NetDecoder.WriteUint(this.wear, buffer, init+3);
		NetDecoder.WriteByte(this.quantity, buffer, init+7);
		return this.slotMemorySize;
	}

	public override void SetQuantity(byte quantity){
		this.quantity = quantity;
	}

	public override int GetQuantity(){
		return this.quantity;
	}
}

/*
Inventory Slot that contains an Action in ActionInventories
*/
public class ActionInventorySlot : PlayerServerInventorySlot {
	private bool connectedToStack;
	private ushort currentCooldown;
	private ushort totalCooldown;
	private byte connectedStackInventory;
	private byte connectedStackSlot;

	public ActionInventorySlot(ushort id, bool connectedToStack, ushort currentCooldown, ushort totalCooldown, byte connectedStackInventory, byte connectedStackSlot, byte invType, byte slotID){
		this.type = MemoryStorageType.ACTION;
		this.slotMemorySize = 10;
		this.itemID = id;
		this.connectedToStack = connectedToStack;
		this.currentCooldown = currentCooldown;
		this.totalCooldown = totalCooldown;
		this.connectedStackInventory = connectedStackInventory;
		this.connectedStackSlot = connectedStackSlot;
		this.inventoryType = invType;
		this.slotID = slotID;
	}

	public override bool IsItem(){return false;}

	public override int SaveToBuffer(byte[] buffer, int init){
		NetDecoder.WriteByte((byte)this.type, buffer, init);
		NetDecoder.WriteUshort(this.itemID, buffer, init+1);
		NetDecoder.WriteBool(this.connectedToStack, buffer, init+3);
		NetDecoder.WriteUshort(this.currentCooldown, buffer, init+4);
		NetDecoder.WriteUshort(this.totalCooldown, buffer, init+6);
		NetDecoder.WriteByte((byte)this.connectedStackInventory, buffer, init+8);
		NetDecoder.WriteByte((byte)this.connectedStackSlot, buffer, init+9);
		return this.slotMemorySize;
	}

	public override EntityAction GetAction(){return ActionLoader.GetAction(this.itemID);}
	public bool IsConnectedToItem(){return this.connectedToStack;}
	public byte GetStackInventory(){return this.connectedStackInventory;}
	public byte GetStackSlot(){return this.connectedStackSlot;}
}

/*
Inventory Slot for Storage items
*/
public class StoragePlayerInventorySlot : PlayerServerInventorySlot {
	private byte inventorySize;
	private PlayerServerInventorySlot[] inventory;

	public StoragePlayerInventorySlot(ushort id, byte inventorySize, PlayerServerInventorySlot[] inventory, byte invType, byte slotID){
		int size = 0;

		this.type = MemoryStorageType.STORAGE;
		this.itemID = id;
		this.inventorySize = inventorySize;
		this.inventory = inventory;
		this.slotID = slotID;

		if(inventory == null)
			this.slotMemorySize = 4 + this.inventorySize;
		else{
			for(int i=0; i < inventory.Length; i++){
				size += inventory[i].GetSlotMemorySize();
			}

			this.slotMemorySize = 4 + size;
		}

		this.inventoryType = invType;
	}

	public override int SaveToBuffer(byte[] buffer, int init){
		int size = 0;

		NetDecoder.WriteByte((byte)this.type, buffer, init);
		NetDecoder.WriteUshort(this.itemID, buffer, init+1);
		
		if(this.inventory == null){
			for(int i=0; i < this.inventorySize; i++){
				NetDecoder.WriteByte(0, buffer, init+3+i);
			}
		}
		else{
			for(int i=0; i < this.inventory.Length; i++){
				size += this.inventory[i].SaveToBuffer(buffer, init+3+size);
			}
		}

		return this.slotMemorySize;
	}

	public override bool IsItem(){return true;}
}
