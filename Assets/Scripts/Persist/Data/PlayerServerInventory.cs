using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;

public class PlayerServerInventory{
    private Dictionary<ulong, List<PlayerServerInventorySlot>> inventories = new Dictionary<ulong, List<PlayerServerInventorySlot>>();
    private InventoryFileHandler inventoryHandler;
    private byte[] buffer = new byte[16000];

    private byte[] emptyInventoryBuffer;

    // Changes of wear sent to each player, and the inventories that changed wear since they were last written to disk
    private Dictionary<ulong, WeaponWearLog> wearLogs = new Dictionary<ulong, WeaponWearLog>();
    private HashSet<ulong> unsavedWear = new HashSet<ulong>();
    
    public PlayerServerInventory(){
        this.inventoryHandler = new InventoryFileHandler();
    }

    /*
    Adds and updates inventories of players
    Used whenever a slot changes type (goes empty or picks something)
    data is the SENDINVENTORY of the client: [Code 1][Counter of the last WEAPONWEAR it received 4][Inventory]
    */
    // Length is the amount of valid bytes in data. Received network buffers can be bigger than the message
    public void AddInventory(ulong playerId, byte[] data, int length=-1){
        int refVoid = 0;
        List<PlayerServerInventorySlot> inv = PlayerServerInventorySlot.BuildInventory(data, 5, ref refVoid, readSize:length);
        WeaponWearLog log;

        // Changes of wear the client didn't know about when it sent the inventory
        if(this.wearLogs.TryGetValue(playerId, out log))
            log.Reapply(NetDecoder.ReadUint(data, 1), inv);

        AddInventory(playerId, inv);
    }

    public void AddInventory(ulong playerId, List<PlayerServerInventorySlot> inv){
        // If it's a pre-existing inventory in RAM that is being changed
        if(this.inventories.ContainsKey(playerId)){
            this.inventories[playerId] = inv;
            this.inventoryHandler.SaveInventory(playerId, this.inventories[playerId]);
        }
        // If player doesn't exist yet
        else{
            this.inventories.Add(playerId, inv);
            this.inventoryHandler.SaveInventory(playerId, this.inventories[playerId]);
        }
    }
    public void AddInventory(ulong playerId, PlayerServerInventorySlot[] inv){AddInventory(playerId, new List<PlayerServerInventorySlot>(inv));}

    // Manually saves the current inventory without changing anything
    public void SaveInventory(ulong playerId){
        this.inventoryHandler.SaveInventory(playerId, this.inventories[playerId]);
    }

    public int ConvertInventoryToBytes(ulong playerId){
        PlayerServerInventorySlot psis;
        int bytesRead = 0;

        if(this.inventories.ContainsKey(playerId)){
            byte lastType = this.inventories[playerId][0].GetInventoryType();

            this.buffer[bytesRead] = lastType;
            bytesRead++;

            for(int i=0; i < this.inventories[playerId].Count; i++){
                psis = this.inventories[playerId][i];

                if(psis.GetInventoryType() != lastType){
                    lastType = psis.GetInventoryType();
                    this.buffer[bytesRead] = lastType;
                    bytesRead++;
                }

                bytesRead += psis.SaveToBuffer(this.buffer, bytesRead);
            }
        }

        return bytesRead;
    }

    // Loads player inventory from memory if it exists or creates and saves a new empty inventory
    // (out bool) exists to tell the user whether to use the normal buffer or the empty one
    public int LoadInventoryIntoBuffer(ulong playerId, out bool isEmpty){
        // If exists in RAM
        if(this.inventories.ContainsKey(playerId)){
            isEmpty = false;
            return ConvertInventoryToBytes(playerId);
        }
        // If exists in Disk
        else if(this.inventoryHandler.IsIndexed(playerId)){
            isEmpty = false;
            this.inventories.Add(playerId, this.inventoryHandler.LoadInventory(playerId));
            return ConvertInventoryToBytes(playerId);
        }
        // If is a new player
        // The freshly created slots are serialized like any other inventory, so the client receives the inventory type headers and the default Action
        else{
            isEmpty = true;
            AddInventory(playerId, GetEmptySlots());
            return ConvertInventoryToBytes(playerId);
        }
    }

    // Fetches the Item in a slot directly from the buffer data
    public PlayerServerInventorySlot GetSlot(ulong playerCode, byte slot){
        return this.inventories[playerCode][slot];
    }

    // Fetches the Item in a slot directly from the buffer data
    public PlayerServerInventorySlot GetSlot(ulong playerCode, int inventoryCode, byte slot){
        int index = GetFlatIndex(playerCode, inventoryCode, slot);

        if(index < 0)
            throw new IndexOutOfRangeException($"[PlayerServerInventory] GetSlot(ushort, int, byte) couldn't find the indicated slot for player {playerCode} in inventory {inventoryCode} and slot {slot}");

        return this.inventories[playerCode][index];
    }

    // Like GetSlot(ulong, int, byte), but returns null when the slot doesn't exist
    public PlayerServerInventorySlot FindSlot(ulong playerCode, int inventoryCode, byte slot){
        int index;

        if(!this.inventories.ContainsKey(playerCode))
            return null;

        index = GetFlatIndex(playerCode, inventoryCode, slot);

        if(index < 0)
            return null;

        return this.inventories[playerCode][index];
    }

    // Converts an (inventoryCode, slot) pair into the index of the flattened inventory list
    // Returns -1 if it couldn't be found
    private int GetFlatIndex(ulong playerCode, int inventoryCode, byte slot){
        int i=0;
        int typeCounter = 0;
        byte currentInventoryType = this.inventories[playerCode][0].GetInventoryType();

        if(inventoryCode == 0)
            return slot < this.inventories[playerCode].Count ? slot : -1;

        while(i < this.inventories[playerCode].Count){
            if(currentInventoryType != this.inventories[playerCode][i].GetInventoryType()){
                currentInventoryType = this.inventories[playerCode][i].GetInventoryType();
                typeCounter++;

                if(typeCounter == inventoryCode){
                    if(slot + i >= this.inventories[playerCode].Count || this.inventories[playerCode][slot + i].GetInventoryType() != currentInventoryType)
                        return -1;
                    return slot + i;
                }
            }

            i++;
        }

        return -1;
    }

    public bool HasInventory(ulong playerCode){
        return this.inventories.ContainsKey(playerCode);
    }

    /*
    Removes inventory from this handler
    */
    public void RemoveInventory(ulong playerId){
        FlushWear();
        this.wearLogs.Remove(playerId);
        this.inventories.Remove(playerId);
        this.inventoryHandler.UnloadIndex();
    }


    public void ChangeQuantity(ulong playerId, byte slotId, byte quantity){
        if(this.inventories.ContainsKey(playerId)){
            if(quantity == 0){
                this.inventories[playerId][slotId] = new EmptyPlayerInventorySlot(this.inventories[playerId][slotId].GetInventoryType(), this.inventories[playerId][slotId].GetSlotID());
            }
            else{
                this.inventories[playerId][slotId].SetQuantity(quantity);
            }

            SaveInventory(playerId);
        }
    }

    // Changes quantity of a slot given by the client's (inventoryCode, slot) pair
    public void ChangeQuantity(ulong playerId, int inventoryCode, byte slot, byte quantity){
        if(!this.inventories.ContainsKey(playerId))
            return;

        int index = GetFlatIndex(playerId, inventoryCode, slot);

        if(index < 0)
            return;

        if(quantity == 0){
            this.inventories[playerId][index] = new EmptyPlayerInventorySlot(this.inventories[playerId][index].GetInventoryType(), this.inventories[playerId][index].GetSlotID());
        }
        else{
            this.inventories[playerId][index].SetQuantity(quantity);
        }

        SaveInventory(playerId);
    }

    /*
    Empties every item slot of the player's HOTBAR and PLAYER inventories and adds what they held to items: a copy of each item with its
        state (wear, refine, enchantment) and its amount. The EQUIPMENT inventory and storage items stay. Used when a player dies (PlayerAI.Die)
        Actions connected to a taken item are removed, as the client would do on load (it warns about broken connections). Other actions stay
        Returns whether anything was taken. The inventory is saved
    */
    public bool TakeAllItems(ulong playerId, List<ItemStack> items){
        List<PlayerServerInventorySlot> inv;
        PlayerServerInventorySlot slot;
        byte hotbar = InventoryLoader.GetInventoryID("HOTBAR");
        byte main = InventoryLoader.GetInventoryID("PLAYER");
        bool taken = false;

        if(!this.inventories.TryGetValue(playerId, out inv))
            return false;

        for(int i=0; i < inv.Count; i++){
            slot = inv[i];

            if(!(slot is ItemPlayerInventorySlot || slot is BaseWeaponPlayerInventorySlot))
                continue;
            // Equipment is kept (it's worn, not carried)
            if(slot.GetInventoryType() != hotbar && slot.GetInventoryType() != main)
                continue;
            if(slot.GetItemID() == 0 || slot.GetQuantity() <= 0)
                continue;

            items.Add(new ItemStack(slot.BuildItem(), (byte)slot.GetQuantity()));
            inv[i] = new EmptyPlayerInventorySlot(slot.GetInventoryType(), slot.GetSlotID());
            taken = true;
        }

        if(!taken)
            return false;

        RemoveActionsWithoutItem(playerId, inv);
        SaveInventory(playerId);
        return true;
    }

    // Empties every action slot whose item connection no longer points to an item. Actions not connected to an item stay
    private void RemoveActionsWithoutItem(ulong playerId, List<PlayerServerInventorySlot> inv){
        ActionInventorySlot action;
        int index;

        for(int i=0; i < inv.Count; i++){
            action = inv[i] as ActionInventorySlot;

            if(action == null || !action.IsConnectedToItem())
                continue;

            index = GetFlatIndex(playerId, action.GetStackInventory(), action.GetStackSlot());

            if(index >= 0 && !(inv[index] is EmptyPlayerInventorySlot))
                continue;

            inv[i] = new EmptyPlayerInventorySlot(action.GetInventoryType(), action.GetSlotID());
        }
    }

    public byte GetQuantity(ulong playerId, byte slotId){
        return (byte)(this.inventories[playerId][slotId].GetQuantity());
    }

    /*
    Takes durability from the weapon of a slot of the player. Returns false if it has none left, or never wears out
        Written to disk by FlushWear, or with the next change of the inventory
    */
    public bool AddWear(ulong playerId, BaseWeaponPlayerInventorySlot slot, uint amount, out WeaponWearChange change){
        BaseWeapon weapon = slot.GetWeapon();
        uint before = slot.GetWear();
        WeaponWearLog log;

        change = new WeaponWearChange();

        if(!weapon.WearsOut() || weapon.IsBrokenAt(before) || amount == 0)
            return false;

        slot.SetWear(weapon.AddWear(before, amount));

        if(!this.wearLogs.TryGetValue(playerId, out log)){
            log = new WeaponWearLog();
            this.wearLogs.Add(playerId, log);
        }

        change = log.Add((ushort)slot.GetItemID(), before, slot.GetWear());
        this.unsavedWear.Add(playerId);
        return true;
    }

    // A player joined: its client has received no change yet
    public void ForgetWearLog(ulong playerId){
        this.wearLogs.Remove(playerId);
    }

    // Writes the inventories whose weapons wore out since they were last saved. Runs with EntityHandler_Server.FlushSheets, instead of on every hit
    public void FlushWear(){
        foreach(ulong playerId in this.unsavedWear){
            if(this.inventories.ContainsKey(playerId))
                this.inventoryHandler.SaveInventory(playerId, this.inventories[playerId]);
        }

        this.unsavedWear.Clear();
    }

    public byte[] GetBuffer(){
        return this.buffer;
    }

    public byte[] GetEmptyBuffer(int size){
        return CacheEmptyInventory(size);
    }

    public void Destroy(){
        FlushWear();
        this.inventoryHandler.Close();
    }

    /*
    Adds a picked up ItemStack to the player's pickup target inventories, without changing the given stack
        First fills every non-full stack of the same item in inventory order, then puts the remainder into the first empty slot
        Returns the amount of items taken. createdSlot is the index of the empty slot that was filled, or -1 if none was
    */
    public byte AddPickup(ulong playerCode, ItemStack its, out int createdSlot){
        List<PlayerServerInventorySlot> inv = this.inventories[playerCode];
        PlayerServerInventorySlot aux;
        byte stacksize = its.GetStacksize();
        byte remaining = its.GetAmount();
        byte room, toAdd;

        createdSlot = -1;

        // Fills existing stacks
        for(int i=0; i < inv.Count && remaining > 0; i++){
            aux = inv[i];

            if(aux is EmptyPlayerInventorySlot || aux.GetItemID() != (int)its.GetID())
                continue;
            if(!CanPickupInto(aux, its))
                continue;
            if(aux.GetQuantity() >= stacksize)
                continue;

            room = (byte)(stacksize - aux.GetQuantity());
            toAdd = room < remaining ? room : remaining;
            aux.SetQuantity((byte)(aux.GetQuantity() + toAdd));
            remaining -= toAdd;
        }

        // Puts the remainder in the first empty slot
        if(remaining > 0){
            for(int i=0; i < inv.Count; i++){
                aux = inv[i];

                if(!(aux is EmptyPlayerInventorySlot))
                    continue;
                if(!CanPickupInto(aux, its))
                    continue;

                inv[i] = CreatePickupSlot(its, remaining, aux.GetInventoryType(), aux.GetSlotID());
                createdSlot = i;
                remaining = 0;
                break;
            }
        }

        byte taken = (byte)(its.GetAmount() - remaining);

        if(taken > 0)
            SaveInventory(playerCode);

        return taken;
    }

    private bool CanPickupInto(PlayerServerInventorySlot slot, ItemStack its){
        if(!InventoryLoader.GetPickupTarget(slot.GetInventoryType()))
            return false;

        return slot.IsInGlobalWhitelist(its) && slot.IsInLocalWhitelist(its);
    }

    // Creates the slot that holds a picked up item in a previously empty slot
    private PlayerServerInventorySlot CreatePickupSlot(ItemStack its, byte amount, byte invType, byte slotID){
        Item item = its.GetItem();

        switch(item.GetMemoryStorageType()){
            case MemoryStorageType.ITEM:
                return new ItemPlayerInventorySlot(its.GetID(), amount, invType, slotID);
            case MemoryStorageType.WEAPON:
                Weapon weapon = (Weapon)item;
                return new WeaponPlayerInventorySlot(its.GetID(), weapon.wear, weapon.refineLevel, weapon.extraEffect, invType, slotID);
            case MemoryStorageType.SUBWEAPON:
                return new SubWeaponPlayerInventorySlot(its.GetID(), ((SubWeapon)item).wear, amount, invType, slotID);
            default:
                // STORAGE ITEMS NOT IMPLEMENTED
                return new EmptyPlayerInventorySlot(invType, slotID);
        }
    }
    
    private List<PlayerServerInventorySlot> GetEmptySlots(){
        List<PlayerServerInventorySlot> slots = new List<PlayerServerInventorySlot>();

        slots.Add(new ActionInventorySlot(ActionLoader.GetID("BASE_EquipmentAttack"), false, 0, 0, 0, 0, InventoryLoader.GetActionInventoryID("ACTION_HOTBAR"), 0));
        for(byte i=1; i < InventoryLoader.GetInventorySize("ACTION_HOTBAR"); i++){
            slots.Add(new EmptyPlayerInventorySlot(InventoryLoader.GetActionInventoryID("ACTION_HOTBAR"), i));
        }
        for(byte i=0; i < InventoryLoader.GetInventorySize("HOTBAR"); i++){
            slots.Add(new EmptyPlayerInventorySlot(InventoryLoader.GetInventoryID("HOTBAR"), i));
        }
        for(byte i=0; i < InventoryLoader.GetInventorySize("PLAYER"); i++){
            slots.Add(new EmptyPlayerInventorySlot(InventoryLoader.GetInventoryID("PLAYER"), i));
        }
        for(byte i=0; i < InventoryLoader.GetInventorySize("EQUIPMENT"); i++){
            slots.Add(new EmptyPlayerInventorySlot(InventoryLoader.GetInventoryID("EQUIPMENT"), i));
        }

        return slots;
    }

    private byte[] CacheEmptyInventory(int size){
        byte[] emptyInventoryBuffer = new byte[size];

        int bytesRead = 0;

        for(int i=0; i < size; i++){
            bytesRead += EmptyPlayerInventorySlot.WriteBlank(emptyInventoryBuffer, bytesRead);
        }

        return emptyInventoryBuffer;
    }
}
