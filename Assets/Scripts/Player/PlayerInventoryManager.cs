using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

public class PlayerInventoryManager : MonoBehaviour {
    // Unity Reference
    public MainControllerManager mainControllerManager;
    public ChunkLoader cl;
    public Material itemIconMaterial;
    public Material actionSlotMaterial;

    private bool INIT = false;
    private bool bulkMoveAbove = true; // If inventory shift-move should be done upwards or downwards
    private List<int> bulkMoveTargets = new List<int>(); // Reused by shift-moves: the inventories to try, in order

    // Container UI
    [HideInInspector]
    public ContainerInventoryManager containerManager;

    // Crafting pages ask the Server through it, and Client gives it the answers
    public readonly CraftingPermission craftingPermission = new CraftingPermission();

    // Layout of the inventory screen, built in Init. The slots are put on its pages
    private JournalUI journal;

    // The slot under the cursor
    private bool isSlotHovered = false;
    private byte hoveredInventory;
    private ushort hoveredSlot;

    // Tooltip of the hovered item slot, built in Init
    private ItemTooltip itemTooltip;
    private bool containerMode = false;

    // Cache
	private ItemStack NULL_STACK;

	// Positions of the default inventories in the inventory list
	private static readonly byte ACTION_HOTBAR_CODE = 0;
	private static readonly byte HOTBAR_CODE = 1;
	public static readonly byte BAG_CODE = 2;
	public static readonly byte EQUIPMENT_CODE = 3;

	// Text key of the name of each slot of the EQUIPMENT inventory
	private static readonly string[] EQUIPMENT_SLOT_KEYS = new string[]{"journal.slot.right_hand", "journal.slot.left_hand"};

	// Inventory Item Count
	private Dictionary<ushort, int> itemCounter = new Dictionary<ushort, int>();
	private Dictionary<byte, int2> actionConnections = new Dictionary<byte, int2>();

	// Inventory data and draw info
	private List<BaseInventory> inventory = new List<BaseInventory>();
	private Dictionary<int, Image[]> slotImages = new Dictionary<int, Image[]>();
	private Dictionary<int, TextMeshProUGUI[]> slotText = new Dictionary<int, TextMeshProUGUI[]>();

	private byte[] buffer = new byte[30000];

	// The last WEAPONWEAR received. Sent with the inventory, so the Server knows how recent the wear of its weapons is
	private uint lastWearCounter = 0;

	// Slots changed by the inventory being loaded: x is the inventory, y the slot
	private List<int2> changedSlots = new List<int2>();

	// Drag and Drop overlay
	private Image dragOverlay;
	private ClickableSlot draggedStack;
	private TextMeshProUGUI dragStacksize;
	private Material draggedItemStackMaterial;
	private Material draggedActionMaterial;
	private byte draggedStackOriginInventory;
	private ushort draggedStackOriginSlot;
	private bool draggedFromSkillTree = false; // What is held started as an action of a skill tree, which has no slot to go back to

	// Constants
	private readonly Item NULL_ITEM = ItemLoader.GetItem(0);

	void OnDisable(){
		// The inventory closed: the cursor may have left without an exit event
		if(this.itemTooltip != null)
			this.itemTooltip.Hide();

		if(this.draggedStack == null)
			return;

		if(this.draggedStack.IsItemStack()){
			RemoveConnection(this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot);
			this.mainControllerManager.DropItem((ItemStack)this.draggedStack);
			ResetSelection();
		}
		else{
			ReleaseHeldAction();
		}
	}

	public void Init(){
		if(this.INIT)
			return;

		if(this.inventory.Count == 0)
			StartInventory();

		Build();
		INIT = true;
	}

	/*
	Builds the journal again, with another UI theme or language. Only while it's closed, so no container is open and nothing is held
		The materials of the old slots are left without a user, and Resources.UnloadUnusedAssets removes them (ChunkLoader.RunTimerFunctions)
	*/
	public void Rebuild(){
		ContainerInventoryManager previous = this.containerManager;

		if(!this.INIT)
			return;

		this.journal.Remove();
		Destroy(this.itemTooltip.gameObject);
		Destroy(this.dragOverlay.transform.parent.gameObject);
		this.slotImages.Clear();
		this.slotText.Clear();
		this.isSlotHovered = false;

		Build();

		// The ones under the bag
		for(int i = EQUIPMENT_CODE + 1; i < this.inventory.Count; i++)
			CreateAdditionalSlots(i);

		this.containerManager.KeepPendingOps(previous);
		ReloadInventory();
	}

	private void Build(){
		this.journal = JournalUI.Create(this);
		CreateHotbarSlots(this.journal.GetActionHotbar(), ACTION_HOTBAR_CODE);
		CreateHotbarSlots(this.journal.GetItemHotbar(), HOTBAR_CODE);
		CreateGridSlots(this.journal.GetBagContent(), "BagSlots", BAG_CODE);
		CreateEquipmentSlots();
		CreateContainerPanel();
		CreateDragSlot(this.gameObject);
		this.itemTooltip = ItemTooltip.Create(this);
	}

	/*
	Fills the inventories with the ones in a byte array
		length is the amount of valid bytes in data. Received network buffers can be bigger than the message
		The Server sends the whole inventory after every pickup, so only what is different changes. Copying every item and action again
		makes thousands of small objects for the garbage collector
	*/
	public void LoadFromBytes(byte[] data, int init, int length=-1){
		// Control variables
		int bytesRead = init;
		int currentInventory = 0;
		byte type;
		MemoryStorageType mst;

		if(length < 0)
			length = data.Length;

		// Cached variables
		ushort id;
		byte quantity;
		uint wear;
		byte refineLv;
		EnchantmentType enchant;
		ItemStack its, actionIts;
		Item actionItem;
		Weapon weapon;
		SubWeapon subWeapon;

		// Cached Action
		EntityAction ea, aux;
		bool connectedToStack;
		ushort currentCooldown;
		ushort totalCooldown;
		byte connectedStackInventory;
		byte connectedStackSlot;

		// Whether an inventory was replaced by one of another type, so all its slots are different
		bool replacedInventory = false;

		this.itemCounter.Clear();
		this.actionConnections.Clear();
		this.changedSlots.Clear();

		if(this.inventory.Count == 0)
			StartInventory();

		while(bytesRead < length){
			type = data[bytesRead];
			bytesRead++;

			if(this.inventory.Count <= currentInventory){
				AddInventory(InventoryLoader.GetInventory(type));
			}
			else if(type != this.inventory[currentInventory].GetID()){
				this.inventory[currentInventory] = InventoryLoader.GetInventory(type);
				replacedInventory = true;
			}

			for(ushort i=0; i < this.inventory[currentInventory].GetLimit(); i++){
				mst = (MemoryStorageType)data[bytesRead];
				bytesRead++;

				switch(mst){
					case MemoryStorageType.EMPTY:
						if(!IsNullSlot((byte)currentInventory, i))
							ReplaceStack(currentInventory, i, NULL_STACK);
						break;
					case MemoryStorageType.ITEM:
						id = NetDecoder.ReadUshort(data, bytesRead);
						bytesRead += 2;
						quantity = data[bytesRead];
						bytesRead++;
						its = this.inventory[currentInventory].GetSlot(i);

						if(its != null && its.GetID() == id)
							ChangeAmount(currentInventory, i, its, quantity);
						else
							ReplaceStack(currentInventory, i, new ItemStack(id, quantity));

						AddToCounter(id, quantity);
						break;
					case MemoryStorageType.WEAPON:
						id = NetDecoder.ReadUshort(data, bytesRead);
						bytesRead += 2;
						wear = NetDecoder.ReadUint(data, bytesRead);
						bytesRead += 4;
						refineLv = data[bytesRead];
						bytesRead++;
						enchant = (EnchantmentType)data[bytesRead];
						bytesRead++;

						its = this.inventory[currentInventory].GetSlot(i);
						weapon = its != null && its.GetID() == id ? its.GetItem() as Weapon : null;

						if(weapon == null || weapon.wear != wear || weapon.refineLevel != refineLv || weapon.extraEffect != enchant){
							weapon = (Weapon)ItemLoader.GetCopy(id);
							weapon.SetWear(wear);
							weapon.SetExtraEffects(enchant);
							weapon.SetRefineLevel(refineLv);
							ReplaceStack(currentInventory, i, new ItemStack(weapon, 1));
						}

						AddToCounter(id, 1);
						break;
					case MemoryStorageType.SUBWEAPON:
						id = NetDecoder.ReadUshort(data, bytesRead);
						bytesRead += 2;
						wear = NetDecoder.ReadUint(data, bytesRead);
						bytesRead += 4;
						quantity = data[bytesRead];
						bytesRead++;

						its = this.inventory[currentInventory].GetSlot(i);
						subWeapon = its != null && its.GetID() == id ? its.GetItem() as SubWeapon : null;

						// Stacks that were split share their item, so another durability needs a new copy
						if(subWeapon != null && subWeapon.wear == wear)
							ChangeAmount(currentInventory, i, its, quantity);
						else{
							subWeapon = (SubWeapon)ItemLoader.GetCopy(id);
							subWeapon.SetWear(wear);
							ReplaceStack(currentInventory, i, new ItemStack(subWeapon, quantity));
						}

						AddToCounter(id, quantity);
						break;
					case MemoryStorageType.ACTION:
						id = NetDecoder.ReadUshort(data, bytesRead);
						bytesRead += 2;
						connectedToStack = NetDecoder.ReadBool(data, bytesRead);
						bytesRead++;
						currentCooldown = NetDecoder.ReadUshort(data, bytesRead);
						bytesRead += 2;
						totalCooldown = NetDecoder.ReadUshort(data, bytesRead);
						bytesRead += 2;
						connectedStackInventory = NetDecoder.ReadByte(data, bytesRead);
						bytesRead++;
						connectedStackSlot = NetDecoder.ReadByte(data, bytesRead);
						bytesRead++;
						ea = this.inventory[currentInventory].GetPos(i);

						if(!IsSameAction(ea, id, connectedToStack, connectedStackInventory, connectedStackSlot)){
							ea = ActionLoader.GetCopy(id);
							this.inventory[currentInventory].AddStack(ea, i);
							this.changedSlots.Add(new int2(currentInventory, i));
						}

						ea.SetMemoryData(connectedToStack, currentCooldown, totalCooldown, connectedStackInventory, connectedStackSlot);
						break;
				}
			}
			currentInventory++;
		}

		// Creates connection for all Actions
		bool removedBrokenAction = false;

		for(ushort i=0; i < this.inventory[0].GetLimit(); i++){
			aux = (EntityAction)this.inventory[0].GetPos(i);

			if(aux == null || !aux.connectedToStack)
				continue;

			connectedStackInventory = aux.GetConnectedStackInventory();
			connectedStackSlot = aux.GetConnectedStackSlot();
			actionIts = GetConnectableStack(connectedStackInventory, connectedStackSlot);

			// Saves made before connections were kept on load can point to the action hotbar or to empty slots
			if(actionIts == null){
				Debug.LogWarning($"[PlayerInventoryManager] Removed action {aux.GetID()} in action slot {i}: its item connection ({connectedStackInventory}, {connectedStackSlot}) doesn't hold an item");
				this.inventory[0].SetNull(i);
				this.changedSlots.Add(new int2(0, i));
				removedBrokenAction = true;
				continue;
			}

			// The action already uses this stack
			if(aux.GetItemStack(null) == actionIts){
				AddConnection((byte)i, connectedStackInventory, connectedStackSlot);
				continue;
			}

			actionItem = actionIts.GetItem();
			ea = actionItem.OnCreateAction(this.cl, actionIts);

			// The slot's action may have been kept from another item, so items that don't create one get a new copy
			if(ea == null)
				ea = ActionLoader.GetCopy(aux.GetID());

			// The new action replaces the loaded one, so it receives the loaded connection and cooldowns
			ea.CopyMemoryDataFrom(aux);
			ea.SetItemStack(actionIts);
			this.inventory[0].AddStack(ea, i);
			this.changedSlots.Add(new int2(0, i));
			AddConnection((byte)i, connectedStackInventory, connectedStackSlot);
		}

		FindEmptySlots();

		// A closed journal isn't drawn: opening it draws every slot (MainControllerManager.OpenUI)
		if(this.gameObject.activeInHierarchy){
			if(replacedInventory)
				DrawStacks();
			else{
				for(int i=0; i < this.changedSlots.Count; i++)
					DrawSlot((byte)this.changedSlots[i].x, (ushort)this.changedSlots[i].y);
			}
		}

		// The Server keeps the broken connection until it receives the repaired inventory
		if(removedBrokenAction)
			SendInventoryDataToServer();
	}

	// Puts a loaded stack in a slot that had something else, or nothing
	private void ReplaceStack(int inventoryCode, ushort slot, ItemStack its){
		this.inventory[inventoryCode].ForceAddStack(its, slot);
		this.changedSlots.Add(new int2(inventoryCode, slot));
	}

	// The slot already has the loaded item, so its stack stays and the actions connected to it keep working
	private void ChangeAmount(int inventoryCode, ushort slot, ItemStack its, byte amount){
		if(its.GetAmount() == amount)
			return;

		its.SetAmount(amount);
		this.changedSlots.Add(new int2(inventoryCode, slot));
	}

	// Whether the action of a slot is the loaded one, with the same item connection. An action without a connection can't be using a stack
	private bool IsSameAction(EntityAction ea, ushort id, bool connectedToStack, byte connectedStackInventory, byte connectedStackSlot){
		if(ea == null || ea.GetID() != id || ea.connectedToStack != connectedToStack)
			return false;
		if(!connectedToStack)
			return ea.GetItemStack(null) == null;

		return ea.GetConnectedStackInventory() == connectedStackInventory && ea.GetConnectedStackSlot() == connectedStackSlot;
	}

	// The stack an action can be connected to, or null if the slot isn't an item slot with an item
	private ItemStack GetConnectableStack(byte inventoryCode, byte slot){
		if(inventoryCode >= this.inventory.Count || !this.inventory[inventoryCode].itemInventory)
			return null;
		if(slot >= this.inventory[inventoryCode].GetLimit())
			return null;

		return this.inventory[inventoryCode].GetSlot(slot);
	}

	public void PrintConnections(){
		Debug.Log("===================================================");

		foreach(byte id in this.actionConnections.Keys){
			Debug.Log($"({id}, {this.actionConnections[id]})");
		}
	}

	/*
	Turns player inventory into a serialized version in buffer
	and returns the amount of written bytes
	*/
	public int SerializeInventory(){
		ItemStack its;
		EntityAction ea;
		int bytesWritten = 0;

		for(int inventoryCode=0; inventoryCode < this.inventory.Count; inventoryCode++){
			this.buffer[bytesWritten] = this.inventory[inventoryCode].GetID();
			bytesWritten++;

			for(ushort i=0; i < this.inventory[inventoryCode].GetLimit(); i++){
				// Item Inventory
				if(this.inventory[inventoryCode].itemInventory){
					// Empty
					if(this.inventory[inventoryCode].GetSlot(i) == null){
						this.buffer[bytesWritten] = (byte)MemoryStorageType.EMPTY;
						bytesWritten++;
					}
					// Item
					else{
						its = this.inventory[inventoryCode].GetSlot(i);
						bytesWritten += its.ConvertToMemory(this.buffer, bytesWritten);
					}
				}
				// Action Inventory
				else{
					// Empty
					if(this.inventory[inventoryCode].GetPos(i) == null){
						this.buffer[bytesWritten] = (byte)MemoryStorageType.EMPTY;
						bytesWritten++;
					}
					// Action
					else{
						ea = this.inventory[inventoryCode].GetPos(i);
						bytesWritten += ea.ConvertToMemory(this.buffer, bytesWritten);
					}
				}
			}
		}

		return bytesWritten;
	}

	// Sets the EmptySlot position and Draw all slots
    public void ReloadInventory(){
        FindEmptySlots();
        DrawStacks();
    }

    private void FindEmptySlots(){
		for(int i=0; i < this.inventory.Count; i++){
			if(this.inventory[i].itemInventory)
				this.inventory[i].FindLastEmptySlot();
		}
    }

    // Sends a SENDINVENTORY message to the server
    public void SendInventoryDataToServer(){
    	int inventorySize = SerializeInventory();

		NetMessage message = new NetMessage(NetCode.SENDINVENTORY);
		message.SendInventory(this.buffer, inventorySize, this.lastWearCounter);
		this.cl.client.Send(message);
    }

    // Takes ClickableSlots, but they are all assumed to be ItemStacks
    public void SendEquipDataToServer(int inventoryCode, ClickableSlot oldItem, ClickableSlot newItem){
        if(!IsEquipmentInventory(inventoryCode))
        	return;

        ItemStack old = oldItem as ItemStack;
        ItemStack neew = newItem as ItemStack;

    	if(old == null && neew == null)
    		return;

    	NetMessage message = new NetMessage(NetCode.EQUIPITEM);

    	// Triggers OnEquipChangePlayer
    	if(!PlayerHotbarHandler.IS_NORMAL_HOTBAR){
    		EntityAction ea = this.inventory[0].GetPos(PlayerHotbarHandler.attackHotbarSlot);

    		if(ea != null)
    			ea.OnEquipChangePlayer(this.cl);
    	}

    	if(old == null)
			message.EquipItem(NULL_ITEM, neew.GetItem());
		else if(newItem == null)
			message.EquipItem(old.GetItem(), NULL_ITEM);
		else
			message.EquipItem(old.GetItem(), neew.GetItem());

		this.cl.client.Send(message);
    }

    // Drops an item, or its whole stack, from the slot under the cursor
    public void DropHovered(bool wholeStack){
    	if(this.isSlotHovered)
    		Drop(this.hoveredInventory, (byte)this.hoveredSlot, wholeStack);
    }

    // Drops an item from a given inventory and slot
    public void Drop(byte inventoryCode, byte slot, bool ctrl){
    	// Container slots can't be dropped from. Items must be taken out first
    	if(inventoryCode == Constants.CONTAINER_INVENTORY_CODE)
    		return;

    	// Hit drop in an item inventory
    	if(this.inventory[inventoryCode].itemInventory){
    		ItemStack its = this.inventory[inventoryCode].GetSlot(slot);

    		if(its == null)
    			return;

	        byte amount;

	        if(!ctrl){
	            amount = 1;
	            SubToCounter(its.GetID(), amount);

	            if(its.Decrement()){
	                SetNull(inventoryCode, slot);
	            }

	            its = new ItemStack(its.GetItem(), amount);
	            DrawSlot(inventoryCode, slot);
	        }
	        else{
	            SubToCounter(its);
	            SetNull(inventoryCode, slot);
	            DrawSlot(inventoryCode, slot);
	        }

	        DropItem(its, inventoryCode, slot);
    	}
    	// Destroy action
    	else{
    		this.inventory[inventoryCode].SetNull(slot);
    		RemoveConnection((byte)slot);
    		DrawSlot(inventoryCode, slot);
    	}
    }
    private void DropItem(ItemStack its, byte inventoryCode, byte slot){
        Vector3 force = this.mainControllerManager.playerCamera.forward / 5f;

        if(this.inventory[inventoryCode].GetInventoryType() != "HOTBAR" || PlayerHotbarHandler.hotbarSlot != slot){
        	slot = byte.MaxValue;
        }

        NetMessage message = new NetMessage(NetCode.DROPITEM);
        Vector3 origin = WorldOrigin.ToAbsolute(this.mainControllerManager.playerCamera.position);
        message.DropItem(origin.x, origin.y, origin.z, force.x, force.y, force.z, its, slot);       
        this.cl.client.Send(message);

        SendInventoryDataToServer();
        SendEquipDataToServer(inventoryCode, (ClickableSlot)its, null);
    }

    public Inventory GetMainInventory(){
    	for(int i=0; i < this.inventory.Count; i++){
    		if(this.inventory[i].itemInventory && this.inventory[i].GetMainInventory())
    			return (Inventory)this.inventory[i];
    	}

    	throw new MainInventoryNotFoundException($"[PlayerInventoryManager] None of the current inventories have the main flag set. Inventory count: {this.inventory.Count}");
    }

    public ActionInventory GetActionInventory(){
    	for(int i=0; i < this.inventory.Count; i++){
    		if(!this.inventory[i].itemInventory)
    			return (ActionInventory)this.inventory[i];
    	}

    	throw new MainInventoryNotFoundException($"[PlayerInventoryManager] None of the current inventories have the main flag set. Inventory count: {this.inventory.Count}");
    }

    private bool IsEquipmentInventory(int inventoryCode){return this.inventory[inventoryCode].inventoryType == "EQUIPMENT";}

    // Draws the ItemStacks into the Inventory Screen
    private void DrawStacks(){
    	for(int i=0; i < this.inventory.Count; i++){
    		for(ushort j=0; j < this.inventory[i].GetLimit(); j++){
    			DrawSlot((byte)i, j);
    		}
    	}
    }

    // Redraws a specific slot
    public void DrawSlot(byte inventoryCode, ushort slot){
    	if(this.inventory[inventoryCode].itemInventory)
    		DrawSlotItem(inventoryCode, slot);
    	else
    		DrawSlotAction(inventoryCode, slot);
    }
    private void DrawSlotItem(byte inventoryCode, ushort slot){
    	// The Normal Attack has the durability of the equipped weapon
    	if(inventoryCode == EQUIPMENT_CODE)
    		RefreshActionBars();

    	DrawItem(this.slotImages[inventoryCode][slot], this.slotText[inventoryCode][slot], this.inventory[inventoryCode], slot);

    	// The journal shows the used slots of the bag, what the equipment gives, and what can be crafted with everything else
    	if(this.journal != null)
    		this.journal.MarkDirty();
    }
    private void DrawSlotAction(byte inventoryCode, ushort slot){
    	EntityAction ea = this.inventory[inventoryCode].GetPos(slot);
    	Image image = this.slotImages[inventoryCode][slot];
    	Texture2D icon, underlay;

    	if(ea == null){
    		image.material.SetTexture("_ItemIcon", null);
    		image.material.SetTexture("_Underlay", null);
    	}
    	else{
    		ea.OnIconDraw(this.cl, ea.GetItemStack(this), out underlay, out icon);
    		image.material.SetTexture("_ItemIcon", icon);
    		image.material.SetTexture("_Underlay", underlay);
    	}

    	image.enabled = ea != null;
    	DurabilityBar.Show(image, ea == null ? null : ea.GetShownWeapon(this.cl));
    }

    // Durability of the weapons used by actions, in the action hotbar of the journal and the one shown while playing
    private void RefreshActionBars(){
    	EntityAction ea;
    	Image[] images;

    	if(this.slotImages.TryGetValue(ACTION_HOTBAR_CODE, out images)){
	    	for(ushort i=0; i < images.Length; i++){
	    		if(images[i] == null)
	    			continue;

	    		ea = this.inventory[ACTION_HOTBAR_CODE].GetPos(i);
	    		DurabilityBar.Show(images[i], ea == null ? null : ea.GetShownWeapon(this.cl));
	    	}
	    }

    	this.cl.hotbarHandler.RefreshActionBars();
    }

    /*
    One of the player's weapons lost durability (WEAPONWEAR). It may have been moved since, so it's found by its item and the wear it had
    	From the last slot to the first, like the Server does (WeaponWearLog), then in the cursor. Nothing happens when it's gone (dropped, or in a container)
    */
    public void ApplyWeaponWear(WeaponWearChange change){
    	ItemStack its;

    	this.lastWearCounter = change.counter;

    	for(int i=this.inventory.Count-1; i >= 0; i--){
    		if(!this.inventory[i].itemInventory)
    			continue;

    		for(int j=this.inventory[i].GetLimit()-1; j >= 0; j--){
    			if(!ApplyWear(this.inventory[i].GetSlot((ushort)j), change))
    				continue;

    			// A closed journal is drawn when it opens
    			if(this.gameObject.activeInHierarchy)
    				DrawSlot((byte)i, (ushort)j);
    			else if(i == EQUIPMENT_CODE)
    				this.cl.hotbarHandler.RefreshActionBars();

    			if(i == HOTBAR_CODE)
    				this.cl.hotbarHandler.DrawHotbarSlot((byte)j);
    			return;
    		}
    	}

    	its = this.draggedStack as ItemStack;
    	ApplyWear(its, change);
    }

    private static bool ApplyWear(ItemStack its, WeaponWearChange change){
    	BaseWeapon weapon;

    	if(its == null || its.GetID() != change.itemID)
    		return false;

    	weapon = its.GetItem() as BaseWeapon;

    	if(weapon == null || weapon.wear != change.before)
    		return false;

    	weapon.SetWear(change.after);
    	return true;
    }

    // Draws the stack of an item slot, or the slot's default picture (like a hand) when it's empty. Also used for the slots of containers
    public static void DrawItem(Image image, TextMeshProUGUI text, BaseInventory inv, ushort slot){
    	ItemStack its = inv.GetSlot(slot);
    	Texture2D texture = null;
    	string iconName;

    	if(its != null){
    		texture = ItemLoader.GetSprite(its);
    	}
    	else if(inv.HasInventoryIcons()){
    		iconName = inv.GetIconName(slot);

    		if(iconName != "")
    			texture = InventoryLoader.GetSlotIcon(iconName);
    	}

    	image.material.SetTexture("_Texture", texture);
    	image.enabled = texture != null;
    	text.text = its != null && its.GetStacksize() > 1 ? its.GetAmount().ToString() : "";
    	DurabilityBar.Show(image, its == null ? null : its.GetItem() as BaseWeapon);
    }

    // Activates on Left Click of a slot
    public void LeftClick(byte inventoryCode, ushort slot){
    	if(inventoryCode == Constants.CONTAINER_INVENTORY_CODE){
    		this.containerManager.LeftClick(slot);
    		return;
    	}

    	// While a container is open, shift-clicking an item sends it to the container
    	if(this.containerMode && MainControllerManager.shifting && this.draggedStack == null && this.inventory[inventoryCode].itemInventory){
    		this.containerManager.DepositFromPlayer(inventoryCode, slot);
    		return;
    	}

    	PlayerLeftClick(inventoryCode, slot);
    }

    // Activates on Right Click of a slot
    public void RightClick(byte inventoryCode, ushort slot){
    	if(inventoryCode == Constants.CONTAINER_INVENTORY_CODE){
    		this.containerManager.RightClick(slot);
    		return;
    	}

    	PlayerRightClick(inventoryCode, slot);
    }

    // Left Click of a slot of the player inventories
    private void PlayerLeftClick(byte inventoryCode, ushort slot){
    	// If has no slot selected and not shifting
    	if(this.draggedStack == null && !MainControllerManager.shifting){
    		// Avoid null slot click
    		if(this.IsNullSlot(inventoryCode, slot))
    			return;

    		// If has clicked in an ItemStack
    		if(this.inventory[inventoryCode].itemInventory){
	    		this.draggedStack = this.inventory[inventoryCode].GetSlot(slot);
	    		this.inventory[inventoryCode].SetNull(slot);
	    		DrawSlot(inventoryCode, slot);
	    		ToggleHighlight(true, this.draggedStack);
	            SubToCounter((ItemStack)this.draggedStack);
	            this.draggedStackOriginInventory = inventoryCode;
	            this.draggedStackOriginSlot = slot;
	        }
	        // If is an Action
	        else{
	        	this.draggedStack = this.inventory[inventoryCode].GetPos(slot);
	    		this.inventory[inventoryCode].SetNull(slot);
	    		RemoveConnection((byte)slot);
	    		DrawSlot(inventoryCode, slot);
	    		ToggleHighlight(true, this.draggedStack);
	            this.draggedStackOriginInventory = inventoryCode;
	            this.draggedStackOriginSlot = slot;
	        }

            SendInventoryDataToServer();
            SendEquipDataToServer(inventoryCode, this.draggedStack, null);
    	}
    	// If has no slot selected and shift clicked
    	else if(this.draggedStack == null && MainControllerManager.shifting){
    		if(IsNullSlot(inventoryCode, slot))
    			return;

    		// If is Item
    		if(this.inventory[inventoryCode].itemInventory){
	    		ItemStack its = this.inventory[inventoryCode].GetSlot(slot);
	    		List<InventoryTransaction> changes;
	    		int target;
	    		int lastTarget = -1;
	    		ushort lastSlot = 0;
	    		byte amount;
	    		byte receivedItems;
	    		bool fullyMoved = false;

	    		// Fills the first target inventory with room, then passes what's left on to the next one
	    		GetBulkMoveTargets(inventoryCode, its, this.bulkMoveTargets);

	    		for(int i=0; i < this.bulkMoveTargets.Count && !fullyMoved; i++){
	    			target = this.bulkMoveTargets[i];
	    			changes = this.inventory[target].CanFit(its);

	    			if(changes.Count == 0)
	    				continue;

	    			amount = its.GetAmount();
	    			receivedItems = this.inventory[target].AddStack(its, changes);

	    			if(receivedItems < amount)
	    				its.SetAmount((byte)(amount - receivedItems));
	    			else
	    				fullyMoved = true;

	    			// Where the last part of the stack landed, which is the slot its action connection follows
	    			lastTarget = target;
	    			lastSlot = changes[changes.Count-1].slotNumber;

	    			foreach(InventoryTransaction it in changes){
	    				DrawSlot((byte)target, it.slotNumber);
	    			}
	    		}

	    		// No inventory had room for any of it
	    		if(lastTarget == -1)
	    			return;

	    		// A stack that only partly moved stays in its slot: it keeps its connection and stays equipped
	    		if(fullyMoved){
	    			this.inventory[inventoryCode].SetNull(slot);

	    			if(ContainsValueConnection((byte)inventoryCode, (byte)slot)){
	    				UpdateConnection(inventoryCode, (byte)slot, (byte)lastTarget, (byte)lastSlot);
	    			}
	    		}

	    		SendInventoryDataToServer();

	    		if(fullyMoved)
	    			SendEquipDataToServer(inventoryCode, (ClickableSlot)its, null);
			}
			// If is Action
			else{
				EntityAction ea = this.inventory[inventoryCode].GetPos(slot);

				if(ea == null)
					return;

				// If is a normal action
				if(!ea.keepInHotbar){
					RemoveConnection((byte)slot);
					this.inventory[inventoryCode].SetNull(slot);
				}
				// If is an action that MUST be in the hotbar at all times
				else{
					return;
				}

				SendInventoryDataToServer();
				SendEquipDataToServer(inventoryCode, (ClickableSlot)ea, null);
			}

    		DrawSlot(inventoryCode, slot);
    	}
    	// If has a selected slot
    	else if(this.draggedStack != null){
    		// If can't move, ignore
    		// or if is dragging an Action
    		if(!CanSwitchToInventory(this.draggedStack, inventoryCode, slot)){
    			// Items stay selected, which blocks invalid equipment combinations like two SubWeapons
    			if(this.draggedStack.IsItemStack())
    				return;

    			if(((EntityAction)this.draggedStack).keepInHotbar)
    				return;

    			// Remove Action from DraggedStack
    			this.draggedStack = null;
    			DrawSlot(inventoryCode, slot);
    			ResetSelection();

    			return;
    		}

    		// If is dragging an item
    		if(this.draggedStack.IsItemStack()){
    			// And clicked and item inventory
    			if(this.inventory[inventoryCode].itemInventory){
    				// If clicked slot is null
    				if(this.inventory[inventoryCode].GetSlot(slot) == null){
    					ItemStack aux = this.draggedStack as ItemStack;
    					AddToCounter(aux);
    					this.draggedStack = null;
    					this.inventory[inventoryCode].ForceAddStack(aux, slot);
    					UpdateConnection(this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot, (byte)inventoryCode, (byte)slot);
    					ResetSelection();    					
						DrawSlot(inventoryCode, slot);

						SendInventoryDataToServer();
			            SendEquipDataToServer(inventoryCode, this.draggedStack, aux);
    				}
		    		// If items are different, or can't stack, like two weapons with another durability
		    		else if(!((ItemStack)this.draggedStack).CanStackWith(this.inventory[inventoryCode].GetSlot(slot))){
						ItemStack aux = this.draggedStack as ItemStack;
						AddToCounter(aux);
						this.draggedStack = this.inventory[inventoryCode].GetSlot(slot);
						SubToCounter((ItemStack)this.draggedStack);
						this.inventory[inventoryCode].ForceAddStack(aux, slot);
						UpdateConnection(this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot, (byte)inventoryCode, (byte)slot);

						if(this.draggedStack == null)
							ResetSelection();
						else{
							ToggleHighlight(true, this.draggedStack);
						}

						DrawSlot(inventoryCode, slot);

						SendInventoryDataToServer();
			            SendEquipDataToServer(inventoryCode, this.draggedStack, aux);
					}
					// Stack together same Stacks
					else{
						int previousAmount = ((ItemStack)this.draggedStack).GetAmount();
						this.draggedStack = this.inventory[inventoryCode].Transfer((ItemStack)this.draggedStack, slot);

						if(this.draggedStack == null){
							AddToCounter(((ItemStack)this.inventory[inventoryCode].GetSlot(slot)).GetID(), (byte)previousAmount);
							ResetSelection();
						}
						else{
							AddToCounter(((ItemStack)this.draggedStack).GetID(), (byte)(previousAmount - ((ItemStack)this.draggedStack).GetAmount()));
							ToggleHighlight(true, this.draggedStack);
						}

						UpdateConnection(this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot, (byte)inventoryCode, (byte)slot);

						DrawSlot(inventoryCode, slot);
						SendInventoryDataToServer();
					}
				}
				// If clicked an action inventory
				else{
					// Actions can't be connected to items that came from a container and weren't put in the player's inventories
					if(this.draggedStackOriginInventory == Constants.CONTAINER_INVENTORY_CODE)
						return;

					EntityAction ea = ((ItemStack)this.draggedStack).GetItem().OnCreateAction(this.cl, (ItemStack)this.draggedStack);
					EntityAction current = this.inventory[inventoryCode].GetPos(slot);

					if(ea == null)
						return;

					if(current != null && current.keepInHotbar)
						return;

					if(this.inventory[inventoryCode].GetPos(slot) != null){
						this.inventory[inventoryCode].SetNull(slot);
						RemoveConnection((byte)slot);
					}

					this.inventory[inventoryCode].AddStack(ea, slot);
					DrawSlot(inventoryCode, slot);
					AddConnection((byte)slot, this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot);

					if(IsNullSlot(this.draggedStackOriginInventory, this.draggedStackOriginSlot)){
						this.inventory[this.draggedStackOriginInventory].ForceAddStack((ItemStack)this.draggedStack, this.draggedStackOriginSlot);
						AddToCounter((ItemStack)this.draggedStack);
						DrawSlot(this.draggedStackOriginInventory, this.draggedStackOriginSlot);
						this.draggedStack = null;
						ResetSelection();
						SendInventoryDataToServer();
					}
				}
			}
			// If is dragging an action
			else{
    			// And clicked and item inventory
    			if(this.inventory[inventoryCode].itemInventory){
    				if(((EntityAction)this.draggedStack).keepInHotbar)
    					return;

    				this.draggedStack = null;
    				RemoveConnection((byte)this.draggedStackOriginSlot);
    				ResetSelection();
    			}
    			// And clicked an action inventory
    			else{
    				if(!CanSwapHeldAction(inventoryCode, slot))
    					return;

    				EntityAction clickedSlot = this.inventory[inventoryCode].AddStack((EntityAction)this.draggedStack, slot);

    				if(clickedSlot != null){
    					ToggleHighlight(true, clickedSlot);
    					RemoveConnection((byte)slot);
    				}
	   					
	   				AddConnection((byte)slot, ((EntityAction)this.draggedStack).GetConnectedStackInventory(), ((EntityAction)this.draggedStack).GetConnectedStackSlot());
    				this.draggedStack = clickedSlot;

    				if(this.draggedStack == null){
    					ResetSelection();
    					ToggleHighlight(false, null);
    				}

    				DrawSlot(inventoryCode, slot);
					SendInventoryDataToServer();
		            SendEquipDataToServer(inventoryCode, this.draggedStack, this.inventory[inventoryCode].GetPos(slot));
    			}
			}
    	}
    }

    // Right Click of a slot of the player inventories
    private void PlayerRightClick(byte inventoryCode, ushort slot){
    	// If has no selection
    	if(this.draggedStack == null){
    		if(IsNullSlot(inventoryCode, slot))
    			return;

    		// If right clicked an ItemStack
    		if(this.inventory[inventoryCode].itemInventory){
	    		// If clicked stack has only a single item, grab it
	    		if(this.inventory[inventoryCode].GetSlot(slot).GetAmount() == 1){
		    		// Selects slot
		    		this.draggedStack = this.inventory[inventoryCode].GetSlot(slot);
		    		this.inventory[inventoryCode].SetNull(slot);
		    		SubToCounter((ItemStack)this.draggedStack);
		    		DrawSlot(inventoryCode, slot);
		    		ToggleHighlight(true, this.draggedStack);
		            this.draggedStackOriginInventory = inventoryCode;
		            this.draggedStackOriginSlot = slot;

		            SendInventoryDataToServer();
		            SendEquipDataToServer(inventoryCode, this.draggedStack, null);
	    		}
	    		// If stack has more than 1 item
	    		else{
	    			this.draggedStack = this.inventory[inventoryCode].GetSlot(slot).Split();

	    			SubToCounter((ItemStack)this.draggedStack);
					DrawSlot(inventoryCode, slot);
					ToggleHighlight(true, this.draggedStack);
		            this.draggedStackOriginInventory = inventoryCode;
		            this.draggedStackOriginSlot = slot;

		            SendInventoryDataToServer();
	    		}
	    	}
	    	// If right clicked Action Inventory
	    	else{
	    		EntityAction ea = this.inventory[inventoryCode].GetPos(slot);

	    		if(ea == null)
	    			return;
	    		if(ea.keepInHotbar)
	    			return;

	    		this.inventory[inventoryCode].SetNull(slot);
	    		RemoveConnection((byte)slot);
	    		DrawSlot(inventoryCode, slot);

	    		SendInventoryDataToServer();
	    	}
    	}
    	// If there is a selection and right clicks another slot
    	else{
    		// If clicked an item inventory...
    		if(this.inventory[inventoryCode].itemInventory){
    			// ... while dragging an item
    			if(this.draggedStack.IsItemStack()){
		    		// Case 1: Right clicks on empty slot
		    		if(IsNullSlot(inventoryCode, slot)){
		    			if(!CanSwitchToInventory(this.draggedStack, inventoryCode, slot))
		    				return;

		    			AddToCounter(((ItemStack)this.draggedStack).GetID(), 1);
		    			bool shouldBeDestroyed = ((ItemStack)this.draggedStack).Decrement();

		    			// If was only holding 1 item
		    			if(shouldBeDestroyed){
		    				this.inventory[inventoryCode].ForceAddStack(((ItemStack)this.draggedStack), slot);
		    				this.draggedStack = null;
		    				DrawSlot(inventoryCode, slot);
		    				ResetSelection();
		    				UpdateConnection(this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot, (byte)inventoryCode, (byte)slot);
		    				SendInventoryDataToServer();
		    				SendEquipDataToServer(inventoryCode, null, this.inventory[inventoryCode].GetSlot(slot));
		    				return;
		    			}
		    			else{
		    				this.inventory[inventoryCode].ForceAddStack(new ItemStack(((ItemStack)this.draggedStack).GetItem(), 1), slot);
		    				DrawSlot(inventoryCode, slot);
		    				ToggleHighlight(true, this.draggedStack);
		    				SendInventoryDataToServer();
		    				SendEquipDataToServer(inventoryCode, null, this.inventory[inventoryCode].GetSlot(slot));
		    				return;
		    			}
		    		}
		    		// Case 2: Clicks on a slot with the same item
		    		else if(((ItemStack)this.draggedStack).CanStackWith(this.inventory[inventoryCode].GetSlot(slot))){
		    			if(this.inventory[inventoryCode].GetSlot(slot).IsFull())
		    				return;

		    			AddToCounter(((ItemStack)this.draggedStack).GetID(), 1);

		     			if(((ItemStack)this.draggedStack).Decrement()){
		    				this.draggedStack = null;
		    				UpdateConnection(this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot, (byte)inventoryCode, (byte)slot);
		    				ResetSelection();
		    			}
		    			else{
		    				ToggleHighlight(true, this.draggedStack);
		    			}

		    			this.inventory[inventoryCode].GetSlot(slot).Increment();

		    			DrawSlot(inventoryCode, slot);
		    			SendInventoryDataToServer();
		    		}
		    		// Case 3: Clicks a slot that contains a different item, or one that can't stack
		    		else{
		    			if(!CanSwitchToInventory(this.draggedStack, inventoryCode, slot))
		    				return;

						ItemStack aux = this.draggedStack as ItemStack;
		    			AddToCounter(aux);
						this.draggedStack = this.inventory[inventoryCode].GetSlot(slot);
						SubToCounter((ItemStack)this.draggedStack);
						UpdateConnection(this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot, (byte)inventoryCode, (byte)slot);
						this.inventory[inventoryCode].ForceAddStack(aux, slot);

						if(this.draggedStack == null)
							ResetSelection();
						else
							ToggleHighlight(true, this.draggedStack);

						DrawSlot(inventoryCode, slot);
						SendInventoryDataToServer();
						SendEquipDataToServer(inventoryCode, this.draggedStack, aux);
		    		}
		    	}
		    	// ... while dragging an action
		    	else{
		    		if(((EntityAction)this.draggedStack).keepInHotbar)
		    			return;

    				this.draggedStack = null;
    				RemoveConnection((byte)this.draggedStackOriginSlot);
    				ResetSelection();
    				SendInventoryDataToServer();
		    	}
	    	}
	    	// If clicked an Action Inventory
	    	else{
	    		// while draggin an item
				if(this.draggedStack.IsItemStack()){
					// Actions can't be connected to items that came from a container and weren't put in the player's inventories
					if(this.draggedStackOriginInventory == Constants.CONTAINER_INVENTORY_CODE)
						return;

					EntityAction ea = ((ItemStack)this.draggedStack).GetItem().OnCreateAction(this.cl, (ItemStack)this.draggedStack);
					EntityAction current = this.inventory[inventoryCode].GetPos(slot);

					if(ea == null)
						return;

					if(current != null && current.keepInHotbar)
						return;

					if(this.inventory[inventoryCode].GetPos(slot) != null){
						this.inventory[inventoryCode].SetNull(slot);
						RemoveConnection((byte)slot);
					}

					this.inventory[inventoryCode].AddStack(ea, slot);
					DrawSlot(inventoryCode, slot);
					AddConnection((byte)slot, this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot);

					if(IsNullSlot(this.draggedStackOriginInventory, this.draggedStackOriginSlot)){
						this.inventory[this.draggedStackOriginInventory].ForceAddStack((ItemStack)this.draggedStack, this.draggedStackOriginSlot);
						AddToCounter((ItemStack)this.draggedStack);
						DrawSlot(this.draggedStackOriginInventory, this.draggedStackOriginSlot);
						this.draggedStack = null;
						ResetSelection();
						SendInventoryDataToServer();
					}
				}
				// while draggin an action
				else{
    				if(!CanSwapHeldAction(inventoryCode, slot))
    					return;

    				this.draggedStack = this.inventory[inventoryCode].AddStack((EntityAction)this.draggedStack, slot);

    				if(this.draggedStack == null)
    					ResetSelection();

    				DrawSlot(inventoryCode, slot);
    				SendInventoryDataToServer();
		            SendEquipDataToServer(inventoryCode, this.draggedStack, this.inventory[inventoryCode].GetPos(slot));
				}
	    	}
    	}
    }

    public void SetNull(int inventoryCode, byte slot){
    	this.inventory[inventoryCode].SetNull(slot);
    	DrawSlot((byte)inventoryCode, slot);

    	if(!this.inventory[inventoryCode].itemInventory){
    		RemoveConnection((byte)inventoryCode, slot);
    	}
    	else{
    		List<byte> connectedActions = GetActionsConnectedTo((byte)inventoryCode, slot);
    		EntityAction ea;

    		for(int i=0; i < connectedActions.Count; i++){
    			ea = GetActionInventory().GetPos(connectedActions[i]);
	            if(ea != null){
	            	ea.SetItemStack(null);
	                if(ea.notConnectedToSpecificStack){	                	
	                    if(ea.GetItemStack(this) == null){
	                        this.inventory[0].SetNull(connectedActions[i]);
	                        RemoveConnection(connectedActions[i]);
	                    }
	                }
	                else{
	                	this.inventory[0].SetNull(connectedActions[i]);
	                	RemoveConnection(connectedActions[i]);
	                }

	                DrawSlot(0, connectedActions[i]);
	            }
	        }
    	}
    }

    public ClickableSlot GetSlot(int inventoryCode, byte slot){
    	if(this.inventory[inventoryCode].itemInventory)
    		return this.inventory[inventoryCode].GetSlot(slot);
    	return this.inventory[inventoryCode].GetPos(slot);
    }

    // Create a new inventory in the scroll area of the Inventory UI, under the bag
    public void AddInventory(Inventory inv){
    	int inventoryCode = this.inventory.Count;

    	this.inventory.Add(inv);
		CreateAdditionalSlots(inventoryCode);

		SendInventoryDataToServer();
    }

    private void CreateAdditionalSlots(int inventoryCode){
		CreateGridSlots(this.journal.GetBagContent(), $"Additional Inventory {inventoryCode-2}", inventoryCode);
    }

    // Checks if there are more than 2 inventories with a shift-clicking capability
    private bool CanShiftMove(){
    	int counter = 0;

    	for(int i=0; i < this.inventory.Count; i++){
    		if(this.inventory[i].GetBulkMovedTo())
    			counter++;

    		if(counter >= 2)
    			return true;
    	}

    	return false;
    }

    /*
    Lists, in shift-move order, the inventories a stack can be shift-moved to from inventory index: the next ones up (or down,
    when bulkMoveAbove is false) that take bulk moves and accept the item. Clears targets first. Empty when shift-moving is off
    */
    private void GetBulkMoveTargets(int index, ItemStack its, List<int> targets){
    	int count = this.inventory.Count;
    	int target;

    	targets.Clear();

    	if(!CanShiftMove())
    		return;

    	for(int i=1; i < count; i++){
    		if(this.bulkMoveAbove)
    			target = (index + i) % count;
    		else
    			target = (index - i + count) % count;

    		if(!this.inventory[target].GetBulkMovedTo() || !this.inventory[target].IsInGlobalWhitelist(its))
    			continue;

    		targets.Add(target);
    	}
    }

    // To be used with the draggedItem ItemStack
    private bool CanSwitchToInventory(ClickableSlot cs, int indexInventory, ushort slot){
    	if(cs.IsItemStack()){
	    	if(!this.inventory[indexInventory].IsInGlobalWhitelist((ItemStack)cs) || !this.inventory[indexInventory].IsInLocalWhitelist((ItemStack)cs, slot))
	    		return false;

	    	if(IsEquipmentInventory(indexInventory))
	    		return IsValidEquipment(indexInventory, slot, (ItemStack)cs);

	    	return true;
	    }
	    else{
	    	return !this.inventory[indexInventory].itemInventory;
	    }
    }

    // Checks if placing an item in an Equipment slot results in a combination of equipments that has a BattleStyle
    private bool IsValidEquipment(int indexInventory, ushort slot, ItemStack its){
    	Item other = null;
    	ItemStack otherStack;

    	for(ushort i=0; i < this.inventory[indexInventory].GetLimit(); i++){
    		if(i == slot)
    			continue;

    		otherStack = this.inventory[indexInventory].GetSlot(i);

    		if(otherStack != null)
    			other = otherStack.GetItem();
    	}

    	return BattleStyleDeterminator.IsValidCombination(its.GetItem(), other);
    }

    // Gets the inventory index based on slot number
    private int GetInventoryIndex(byte slot){
    	int sum = 0;

    	for(int index = 0; index < this.inventory.Count; index++){
    		sum += this.inventory[index].GetLimit();
    		if(slot < sum){
    			return index;
    		}
    	}

    	throw new SlotOutOfRangeException($"[PlayerInventoryManager] Slot {slot} is out of range. Total limit is {sum}");
    }

    // Returns true if slot is null
    private bool IsNullSlot(byte inventoryCode, ushort slot){
    	if(this.inventory[inventoryCode].itemInventory){
    		if(this.inventory[inventoryCode].GetSlot(slot) == null){
    			return true;
    		}
    	}
    	else{
    		if(this.inventory[inventoryCode].GetPos(slot) == null){
    			return true;
    		}
    	}

		return false;
    }

    // Resets selection
    public void ResetSelection(){
    	this.ToggleHighlight(false, null);
    	this.draggedStack = null;
    	this.draggedFromSkillTree = false;
	}

	/*
	Puts the action of an ACTIVE node on the cursor, from its skill tree. It's then put in the action hotbar like any other action
		It isn't connected to an item (connectedToStack is false in its JSON). Whatever was held is put away first
	*/
	public void HoldSkillAction(SkillNode node){
		if(!StowHeld())
			return;

		this.draggedStack = ActionLoader.GetCopy(node.action);
		this.draggedStackOriginInventory = ACTION_HOTBAR_CODE;
		this.draggedStackOriginSlot = byte.MaxValue; // No slot
		this.draggedFromSkillTree = true;
		ToggleHighlight(true, this.draggedStack);
	}

	// An action that must always be in the hotbar goes back to the slot the held one came from, so it can't be swapped with one that came from no slot
	private bool CanSwapHeldAction(byte inventoryCode, ushort slot){
		EntityAction current = this.inventory[inventoryCode].GetPos(slot);

		return !this.draggedFromSkillTree || current == null || !current.keepInHotbar;
	}

	// The held action goes back to its slot if it must always be in the hotbar. Any other one is removed
	private void ReleaseHeldAction(){
		EntityAction ea = (EntityAction)this.draggedStack;
		byte origin = this.draggedStackOriginInventory;
		byte slot = (byte)this.draggedStackOriginSlot;

		RemoveConnection(origin, slot);

		if(ea.keepInHotbar){
			this.inventory[origin].AddStack(ea, slot);
			RemoveConnection(slot);
			AddConnection(slot, origin, slot);
			DrawSlot(origin, slot);
			SendInventoryDataToServer();
		}

		ResetSelection();
	}

	// ------------------------- Journal --------------------------------

	public JournalSection GetSection(){return this.journal.GetSection();}

	/*
	Shows a section of the journal, from its tab or its key. An open container is closed
		Only the Inventory section has slots for items, so the held stack is put away before the other ones. If nothing has room for it, the section doesn't change
	*/
	public void ShowSection(JournalSection section){
		if(section != JournalSection.INVENTORY && !StowHeld())
			return;

		this.containerManager.Close(notifyServer:true);
		this.journal.SetSection(section);
	}

	// Opens the skill tree of a skill, from the Skills section. ShowSection(SKILLS) goes back to the list of skills
	public void ShowSkillTree(SkillType skill){
		if(StowHeld())
			this.journal.ShowSkillTree(skill);
	}

	// Values shown by the journal changed: a new sheet or new bars came from the Server
	public void RefreshJournal(){
		if(this.journal != null)
			this.journal.MarkDirty();
	}

	/*
	Puts what the cursor holds back in the inventories, with the same clicks the player would do, so connections and equipment follow
		Tries the slot it came from, then the first empty one, then stacks of the same item. Returns false if some of it is still held
	*/
	private bool StowHeld(){
		ItemStack held;
		List<int> targets;

		if(this.draggedStack == null)
			return true;

		if(!this.draggedStack.IsItemStack()){
			ReleaseHeldAction();
			return true;
		}

		if(this.draggedStackOriginInventory != Constants.CONTAINER_INVENTORY_CODE && StowInEmptySlot(this.draggedStackOriginInventory, this.draggedStackOriginSlot))
			return true;

		held = (ItemStack)this.draggedStack;
		targets = GetStoreTargets(held);

		for(int i=0; i < targets.Count; i++){
			for(ushort j=0; j < this.inventory[targets[i]].GetLimit(); j++){
				if(StowInEmptySlot((byte)targets[i], j))
					return true;
			}
		}

		if(held.GetStacksize() == 1)
			return false;

		for(int i=0; i < targets.Count; i++){
			for(ushort j=0; j < this.inventory[targets[i]].GetLimit(); j++){
				ItemStack current = this.inventory[targets[i]].GetSlot(j);

				if(current == null || !held.IsEqual(current) || current.IsFull())
					continue;

				PlayerLeftClick((byte)targets[i], j);

				if(this.draggedStack == null)
					return true;

				held = (ItemStack)this.draggedStack;
			}
		}

		return false;
	}

	private bool StowInEmptySlot(byte inventoryCode, ushort slot){
		if(!IsNullSlot(inventoryCode, slot) || !CanSwitchToInventory(this.draggedStack, inventoryCode, slot))
			return false;

		PlayerLeftClick(inventoryCode, slot);
		return this.draggedStack == null;
	}

	// Whether the held stack could be put in a slot. True when nothing is held. Actions are never refused: clicking an item slot removes them
	public bool CanReceiveHeld(byte inventoryCode, ushort slot){
		if(this.draggedStack == null || !this.draggedStack.IsItemStack())
			return true;
		if(inventoryCode == Constants.CONTAINER_INVENTORY_CODE)
			return this.containerManager.CanStore((ItemStack)this.draggedStack, slot);
		if(!this.inventory[inventoryCode].itemInventory)
			return true;

		return CanSwitchToInventory(this.draggedStack, inventoryCode, slot);
	}

	// Amount of slots with an item
	public int GetUsedSlots(byte inventoryCode){
		int used = 0;

		for(ushort i=0; i < GetInventoryLimit(inventoryCode); i++){
			if(GetItemStack(inventoryCode, i) != null)
				used++;
		}

		return used;
	}

	/*
	The journal's Sort button: merges the stacks of the bag, then orders them alphabetically by the name the player reads, in the current language
		Stacks of the same item go together, with the biggest first
		Actions connected to a stack follow it, or follow the stack it was merged into
		Does nothing while a stack is held: its origin slot has to stay empty for it
	*/
	public void SortBag(){
		BaseInventory bag = this.inventory[BAG_CODE];
		int limit = bag.GetLimit();
		ItemStack[] stacks = new ItemStack[limit]; // By slot, before sorting
		int[] receivers = new int[limit]; // Slot of the stack that holds the items of each slot after merging. Itself if it wasn't merged
		byte[] newSlots = new byte[limit];
		List<int> order = new List<int>();
		bool changed = false;

		if(this.draggedStack != null)
			return;

		// Merges each stack into the ones before it
		for(int i=0; i < limit; i++){
			stacks[i] = bag.GetSlot((ushort)i);
			receivers[i] = i;

			if(stacks[i] == null)
				continue;

			for(int j=0; j < order.Count && stacks[i].GetStacksize() > 1; j++){
				ItemStack target = stacks[order[j]];
				byte moved;

				if(!target.IsEqual(stacks[i]) || target.IsFull())
					continue;

				moved = (byte)Mathf.Min(target.GetStacksize() - target.GetAmount(), stacks[i].GetAmount());
				target.Add(moved);
				changed = true;

				if(stacks[i].Subtract(moved)){
					receivers[i] = order[j];
					break;
				}
			}

			if(receivers[i] == i)
				order.Add(i);
		}

		order.Sort((a, b) => CompareForSort(stacks[a], a, stacks[b], b));

		for(int i=0; i < order.Count; i++){
			newSlots[order[i]] = (byte)i;
			changed |= order[i] != i;
		}

		if(!changed)
			return;

		for(ushort i=0; i < limit; i++)
			bag.SetNull(i);
		for(int i=0; i < order.Count; i++)
			bag.ForceAddStack(stacks[order[i]], (ushort)i);

		// Actions follow their items
		foreach(byte action in new List<byte>(this.actionConnections.Keys)){
			int2 connection = this.actionConnections[action];

			if(connection.x == BAG_CODE && stacks[connection.y] != null)
				this.actionConnections[action] = new int2(BAG_CODE, newSlots[receivers[connection.y]]);
		}

		for(ushort i=0; i < this.inventory[ACTION_HOTBAR_CODE].GetLimit(); i++){
			EntityAction ea = this.inventory[ACTION_HOTBAR_CODE].GetPos(i);
			int oldSlot;

			if(ea == null || !ea.connectedToStack || ea.GetConnectedStackInventory() != BAG_CODE)
				continue;

			oldSlot = ea.GetConnectedStackSlot();

			if(oldSlot >= limit || stacks[oldSlot] == null)
				continue;

			ea.SetMemoryData(BAG_CODE, newSlots[receivers[oldSlot]]);
			ea.SetItemStack(stacks[receivers[oldSlot]]);
			DrawSlot(ACTION_HOTBAR_CODE, i);
		}

		for(ushort i=0; i < limit; i++)
			DrawSlot(BAG_CODE, i);

		SendInventoryDataToServer();
	}

	// The language's own alphabet decides the order: accented letters have their place in it, instead of coming after Z
	private static int CompareForSort(ItemStack a, int slotA, ItemStack b, int slotB){
		int result = string.Compare(a.GetItem().GetDisplayName(), b.GetItem().GetDisplayName(), Localization.CurrentCulture(), CompareOptions.IgnoreCase);

		if(result == 0)
			result = a.GetID().CompareTo(b.GetID());
		if(result == 0)
			result = b.GetAmount().CompareTo(a.GetAmount());
		if(result == 0)
			result = slotA.CompareTo(slotB);

		return result;
	}

	// ------------------------- Container Support --------------------------------

	public bool IsInContainerMode(){return this.containerMode;}
	public ClickableSlot GetDraggedStack(){return this.draggedStack;}

	// Shows or hides the open container, on the left page of the journal's Inventory section. The equipment is hidden while it's there
	public void SetContainerMode(bool active){
		this.containerMode = active;

		if(active)
			this.journal.SetSection(JournalSection.INVENTORY);

		this.journal.ShowContainer(active);
	}

	// Holds a stack taken from a container slot
	public void HoldFromContainer(ItemStack its, ushort slot){
		this.draggedStack = its;
		this.draggedStackOriginInventory = Constants.CONTAINER_INVENTORY_CODE;
		this.draggedStackOriginSlot = slot;
		ToggleHighlight(true, its);
	}

	// The whole held stack was put in a container
	public void ReleaseHeldToContainer(){
		if(this.draggedStack != null && this.draggedStack.IsItemStack())
			DetachHeldStack((ItemStack)this.draggedStack);

		ResetSelection();
	}

	// The held stack was put in a container slot and the stack of that slot is now held
	public void SwapHeldWithContainer(ItemStack its, ushort slot){
		if(this.draggedStack != null && this.draggedStack.IsItemStack())
			DetachHeldStack((ItemStack)this.draggedStack);

		HoldFromContainer(its, slot);
	}

	// Redraws the held stack after its amount changed
	public void RefreshHeld(){
		if(this.draggedStack == null)
			ResetSelection();
		else
			ToggleHighlight(true, this.draggedStack);
	}

	// Gets the stack in a slot of an item inventory
	public ItemStack GetItemStack(byte inventoryCode, ushort slot){
		if(inventoryCode >= this.inventory.Count || !this.inventory[inventoryCode].itemInventory)
			return null;
		if(slot >= this.inventory[inventoryCode].GetLimit())
			return null;

		return this.inventory[inventoryCode].GetSlot(slot);
	}

	// ------------------------- Item Tooltip --------------------------------

	// An InventoryButton was entered: shows the tooltip of its item
	public void SetHoveredSlot(byte inventoryCode, ushort slot){
		this.isSlotHovered = true;
		this.hoveredInventory = inventoryCode;
		this.hoveredSlot = slot;

		if(this.itemTooltip != null)
			this.itemTooltip.SetHoveredSlot(inventoryCode, slot);
	}

	// An InventoryButton was left. Ignored when the cursor already entered another one
	public void ClearHoveredSlot(byte inventoryCode, ushort slot){
		if(this.hoveredInventory == inventoryCode && this.hoveredSlot == slot)
			this.isSlotHovered = false;

		if(this.itemTooltip != null)
			this.itemTooltip.ClearHoveredSlot(inventoryCode, slot);
	}

	// A part of the journal that isn't a slot was entered: shows its text in the tooltip. source identifies it when it's left
	public void SetHoveredText(Object source, string text){
		if(this.itemTooltip != null)
			this.itemTooltip.SetHoveredText(source, text);
	}

	public void ClearHoveredText(Object source){
		if(this.itemTooltip != null)
			this.itemTooltip.ClearHoveredText(source);
	}

	// Text shown by the tooltip of an empty slot: the name of an equipment slot. null for any other slot
	public string GetEmptySlotText(byte inventoryCode, ushort slot){
		if(inventoryCode != EQUIPMENT_CODE || slot >= EQUIPMENT_SLOT_KEYS.Length)
			return null;

		return ItemTooltip.BuildText(Localization.Get(EQUIPMENT_SLOT_KEYS[slot]));
	}

	// Item shown by the tooltip of a slot: null for empty slots, action slots and closed containers
	public Item GetTooltipItem(byte inventoryCode, ushort slot){
		ItemStack its;

		if(inventoryCode == Constants.CONTAINER_INVENTORY_CODE)
			return this.containerManager == null ? null : this.containerManager.GetItemAt(slot);

		its = GetItemStack(inventoryCode, slot);
		return its == null ? null : its.GetItem();
	}

	// Action shown by the tooltip of a slot of an action inventory (the action hotbar): null for empty slots and item slots
	public EntityAction GetTooltipAction(byte inventoryCode, ushort slot){
		if(inventoryCode == Constants.CONTAINER_INVENTORY_CODE || inventoryCode >= this.inventory.Count || this.inventory[inventoryCode].itemInventory)
			return null;
		if(slot >= this.inventory[inventoryCode].GetLimit())
			return null;

		return this.inventory[inventoryCode].GetPos(slot);
	}

	public int GetInventoryLimit(byte inventoryCode){
		if(inventoryCode >= this.inventory.Count)
			return 0;

		return this.inventory[inventoryCode].GetLimit();
	}

	// Inventories that "Store All" and "Quick Stack" take items from: the bag and other storages, but not the hotbar or equipment
	public List<byte> GetStoreAllSources(){
		List<byte> output = new List<byte>();

		for(int i=0; i < this.inventory.Count; i++){
			if(!this.inventory[i].itemInventory || IsEquipmentInventory(i))
				continue;
			if(this.inventory[i] == this.cl.hotbarHandler.hotbar || this.inventory[i].GetMainInventory())
				continue;

			output.Add((byte)i);
		}

		return output;
	}

	// Lists the inventories that crafting takes materials from, in order: the bag and other storages, then the hotbar. Clears output first
	public void GetCraftingInventories(List<byte> output){
		int hotbar = -1;

		output.Clear();

		for(int i=0; i < this.inventory.Count; i++){
			if(!this.inventory[i].itemInventory || IsEquipmentInventory(i))
				continue;

			if(this.inventory[i] == this.cl.hotbarHandler.hotbar || this.inventory[i].GetMainInventory()){
				hotbar = i;
				continue;
			}

			output.Add((byte)i);
		}

		if(hotbar >= 0)
			output.Add((byte)hotbar);
	}

	// Whether StoreInPlayer could use a slot for a stack, if the slot was empty
	public bool CanStoreInSlot(byte inventoryCode, ushort slot, ItemStack its){
		return CanStoreInPlayer(inventoryCode, its) && this.inventory[inventoryCode].IsInLocalWhitelist(its, slot);
	}

	// Removes an amount of items from a slot of the player inventories, like when they're moved to a container
	public void RemoveFromSlot(byte inventoryCode, ushort slot, byte amount){
		ItemStack its = GetItemStack(inventoryCode, slot);

		if(its == null || amount == 0)
			return;

		if(amount >= its.GetAmount()){
			SubToCounter(its);
			DetachActionsFrom(its);
			SetNull(inventoryCode, (byte)slot);
			SendEquipDataToServer(inventoryCode, its, null);
		}
		else{
			SubToCounter(its.GetID(), amount);
			its.SetAmount((byte)(its.GetAmount() - amount));
			DrawSlot(inventoryCode, slot);
		}
	}

	/*
	Puts as much of a stack as possible in the player inventories, like when it's taken from a container
	First tops up stacks of the same item, then uses the first empty slot. Both go through the bag, then other storages, and the hotbar last
	The given stack isn't changed. Returns the amount of items stored
	*/
	public byte StoreInPlayer(ItemStack its){
		List<int> targets;
		ItemStack current;
		byte remaining = its.GetAmount();
		byte stacksize = its.GetStacksize();
		byte toAdd;
		int inv;

		if(remaining == 0)
			return 0;

		targets = GetStoreTargets(its);

		// Tops up stacks of the same item
		if(stacksize > 1){
			for(int i=0; i < targets.Count && remaining > 0; i++){
				inv = targets[i];

				for(ushort j=0; j < this.inventory[inv].GetLimit() && remaining > 0; j++){
					current = this.inventory[inv].GetSlot(j);

					if(current == null || current.GetID() != its.GetID() || current.IsFull())
						continue;

					toAdd = (byte)Mathf.Min(stacksize - current.GetAmount(), remaining);
					current.Add(toAdd);
					remaining -= toAdd;
					DrawSlot((byte)inv, j);
				}
			}
		}

		// Puts the remainder in the first empty slot
		for(int i=0; i < targets.Count && remaining > 0; i++){
			inv = targets[i];

			for(ushort j=0; j < this.inventory[inv].GetLimit(); j++){
				if(this.inventory[inv].GetSlot(j) != null || !this.inventory[inv].IsInLocalWhitelist(its, j))
					continue;

				this.inventory[inv].ForceAddStack(new ItemStack(its.GetItem(), remaining), j);
				remaining = 0;
				DrawSlot((byte)inv, j);
				break;
			}
		}

		toAdd = (byte)(its.GetAmount() - remaining);
		AddToCounter(its.GetID(), toAdd);

		return toAdd;
	}

	// Inventories a stack can be stored in by StoreInPlayer, in order: the bag and other storages, then the hotbar
	private List<int> GetStoreTargets(ItemStack its){
		List<int> targets = new List<int>();
		int hotbar = -1;

		for(int i=0; i < this.inventory.Count; i++){
			if(!CanStoreInPlayer(i, its))
				continue;

			if(this.inventory[i] == this.cl.hotbarHandler.hotbar || this.inventory[i].GetMainInventory()){
				hotbar = i;
				continue;
			}

			targets.Add(i);
		}

		if(hotbar >= 0)
			targets.Add(hotbar);

		return targets;
	}

	// Gives items back to the player when a change in a container was rejected. Items that don't fit are dropped
	public void GiveBackItems(ItemStack its){
		byte stored = StoreInPlayer(its);

		if(stored < its.GetAmount())
			this.mainControllerManager.DropItem(new ItemStack(its.GetItem(), (byte)(its.GetAmount() - stored)));
	}

	// Takes items back from the player when a change in a container was rejected. The held stack goes first
	public void TakeBackItems(ushort id, byte amount){
		ItemStack its;
		byte toTake;

		if(this.draggedStack != null && this.draggedStack.IsItemStack() && this.draggedStack.GetID() == id){
			its = (ItemStack)this.draggedStack;
			toTake = (byte)Mathf.Min(its.GetAmount(), amount);
			amount -= toTake;

			if(its.Subtract(toTake)){
				DetachActionsFrom(its);
				ResetSelection();
			}
			else{
				ToggleHighlight(true, its);
			}
		}

		for(int i=1; i < this.inventory.Count && amount > 0; i++){
			if(!this.inventory[i].itemInventory)
				continue;

			for(ushort j=0; j < this.inventory[i].GetLimit() && amount > 0; j++){
				its = this.inventory[i].GetSlot(j);

				if(its == null || its.GetID() != id)
					continue;

				toTake = (byte)Mathf.Min(its.GetAmount(), amount);
				amount -= toTake;
				RemoveFromSlot((byte)i, j, toTake);
			}
		}
	}

	private bool CanStoreInPlayer(int inventoryCode, ItemStack its){
		if(!this.inventory[inventoryCode].itemInventory || IsEquipmentInventory(inventoryCode))
			return false;
		if(!this.inventory[inventoryCode].GetBulkMovedTo())
			return false;

		return this.inventory[inventoryCode].IsInGlobalWhitelist(its);
	}

	// A held stack left the player's inventories: actions using it and connections to where it came from are removed
	private void DetachHeldStack(ItemStack its){
		DetachActionsFrom(its);

		if(this.draggedStackOriginInventory == Constants.CONTAINER_INVENTORY_CODE){
			RemoveConnection(this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot);
			return;
		}

		if(this.draggedStackOriginInventory >= this.inventory.Count || !this.inventory[this.draggedStackOriginInventory].itemInventory)
			return;

		// If the origin slot got items again, its connections belong to them
		if(this.inventory[this.draggedStackOriginInventory].GetSlot(this.draggedStackOriginSlot) == null)
			SetNull(this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot);
	}

	// Removes the item reference of actions that use a stack that left the player's inventories
	// Actions bound to that specific stack are removed from the action hotbar
	private void DetachActionsFrom(ItemStack its){
		EntityAction ea;

		for(ushort i=0; i < this.inventory[0].GetLimit(); i++){
			ea = this.inventory[0].GetPos(i);

			if(ea == null || ea.GetItemStack(null) != its)
				continue;

			ea.SetItemStack(null);

			if(!ea.notConnectedToSpecificStack){
				this.inventory[0].SetNull(i);
				RemoveConnection((byte)i);
			}

			DrawSlot(0, i);
		}
	}

	// Gets the nearest ItemStack in inventory given an ID
	public ItemStack GetNextItemStack(ushort id, ref byte inv, ref byte slot){
		if(this.itemCounter.ContainsKey(id)){
			for(int inventory=0; inventory < this.inventory.Count; inventory++){
				if(this.inventory[inventory].itemInventory){
					for(ushort j=0; j < this.inventory[inventory].GetLimit(); j++){
						if(this.inventory[inventory].GetSlot(j) == null)
							continue;

						if(this.inventory[inventory].GetSlot(j).GetID() == id){
							inv = (byte)inventory;
							slot = (byte)j;
							return (ItemStack)this.inventory[inventory].GetSlot(j);
						}
					}
				}
				else{
					continue;
				}
			}

			return null;
		}
		return null;
	}

	// Gets the number of the given item currently in all inventories
	public int GetItemCount(ushort id){
		if(this.itemCounter.ContainsKey(id))
			return this.itemCounter[id];
		return 0;
	}

	// Subtracts items from ItemCounter
	public void SubToCounter(ushort id, int amount){
		if(this.itemCounter.ContainsKey(id)){
			this.itemCounter[id] -= amount;

			if(this.itemCounter[id] <= 0)
				this.itemCounter.Remove(id);
		}
	}
	public void SubToCounter(ItemStack its){
		if(its == null)
			return;

		SubToCounter(its.GetID(), its.GetAmount());
	}

	// Gives back a single item whose placement or throw was denied by the server
	// Tries its origin slot first, then the first empty slot of the non-equipment item inventories. Drops it if there's no room
	// If it was placed or thrown through an action that got removed from the action hotbar, the action is recreated
	public void RestorePlacedItem(ushort itemID, byte inventoryCode, byte slot, byte actionSlot, ushort actionID){
		byte landedInventory;
		ushort landedSlot;

		if(TryRestoreToSlot(itemID, inventoryCode, slot)){
			landedInventory = inventoryCode;
			landedSlot = slot;
		}
		else if(!TryRestoreToFirstEmptySlot(itemID, out landedInventory, out landedSlot)){
			this.mainControllerManager.DropItem(new ItemStack(itemID, 1));
			return;
		}

		AddToCounter(itemID, 1);
		DrawSlot(landedInventory, landedSlot);

		if(this.inventory[landedInventory] == this.cl.hotbarHandler.hotbar)
			this.cl.hotbarHandler.DrawHotbarSlot((byte)landedSlot);

		RestorePlacingAction(actionSlot, actionID, landedInventory, (byte)landedSlot);

		this.cl.hotbarHandler.DrawActionHotbar();
		SendInventoryDataToServer();
	}

	// Puts a single item back into an exact slot if it's empty or has a non-full stack of the same item
	private bool TryRestoreToSlot(ushort itemID, byte inventoryCode, ushort slot){
		if(inventoryCode >= this.inventory.Count || !CanRestoreInto(inventoryCode))
			return false;

		if(slot >= this.inventory[inventoryCode].GetLimit())
			return false;

		ItemStack current = this.inventory[inventoryCode].GetSlot(slot);

		if(current == null){
			ItemStack its = new ItemStack(itemID, 1);

			if(!this.inventory[inventoryCode].IsInGlobalWhitelist(its) || !this.inventory[inventoryCode].IsInLocalWhitelist(its, slot))
				return false;

			this.inventory[inventoryCode].ForceAddStack(its, slot);
			return true;
		}

		if(current.GetID() == itemID)
			return current.Increment();

		return false;
	}

	// Puts a single item in the first empty slot of the non-equipment item inventories
	private bool TryRestoreToFirstEmptySlot(ushort itemID, out byte landedInventory, out ushort landedSlot){
		ItemStack its = new ItemStack(itemID, 1);
		BaseInventory inv;

		landedInventory = 0;
		landedSlot = 0;

		for(int i=0; i < this.inventory.Count; i++){
			if(!CanRestoreInto(i))
				continue;

			inv = this.inventory[i];

			if(!inv.IsInGlobalWhitelist(its))
				continue;

			for(ushort j=0; j < inv.GetLimit(); j++){
				if(inv.GetSlot(j) != null || !inv.IsInLocalWhitelist(its, j))
					continue;

				inv.ForceAddStack(its, j);
				landedInventory = (byte)i;
				landedSlot = j;
				return true;
			}
		}

		return false;
	}

	private bool CanRestoreInto(int inventoryCode){
		return this.inventory[inventoryCode].itemInventory && !IsEquipmentInventory(inventoryCode);
	}

	// Recreates the action that placed an item if it was removed when its stack got depleted
	private void RestorePlacingAction(byte actionSlot, ushort actionID, byte landedInventory, byte landedSlot){
		if(actionSlot == byte.MaxValue || actionSlot >= this.inventory[0].GetLimit())
			return;

		// Action is still there or the slot got occupied in the meantime
		if(this.inventory[0].GetPos(actionSlot) != null)
			return;

		ItemStack landedStack = this.inventory[landedInventory].GetSlot(landedSlot);
		EntityAction ea = landedStack.GetItem().OnCreateAction(this.cl, landedStack);

		if(ea == null)
			ea = ActionLoader.GetCopy(actionID);

		this.inventory[0].AddStack(ea, actionSlot);
		RemoveConnection(actionSlot);
		AddConnection(actionSlot, landedInventory, landedSlot);
		ea.SetItemStack(landedStack);
		DrawSlot(0, actionSlot);
	}

	// Toggles selection highlighting
	private void ToggleHighlight(bool b, ClickableSlot cs){
		this.dragOverlay.gameObject.SetActive(b);
		this.dragStacksize.gameObject.SetActive(b);

		// As big as the icons of the slots, which shrink with the journal on ultrawide screens
		if(b){
			this.dragOverlay.transform.localScale = Vector3.one * this.journal.GetScale();
			this.dragStacksize.transform.localScale = Vector3.one * this.journal.GetScale();
		}

		if(cs == null){
			this.dragOverlay.material.SetTexture("_Texture", null);
			this.dragOverlay.material.SetTexture("_ItemIcon", null);
			this.dragOverlay.material.SetTexture("_Underlay", null);
			this.dragStacksize.text = ""; 
			return;
		}

		if(b){
			if(cs.IsItemStack()){
				ItemStack its = cs as ItemStack;
				this.dragOverlay.material = this.draggedItemStackMaterial;
				this.dragOverlay.material.SetTexture("_Texture", ItemLoader.GetSprite(its.GetID()));

				if(its.GetAmount() > 1)
					this.dragStacksize.text = its.GetAmount().ToString();
				else
					this.dragStacksize.text = ""; 
			}
			else{
				EntityAction ea = cs as EntityAction;
				Texture2D icon, underlay;

				ea.OnIconDraw(this.cl, ea.GetItemStack(this), out underlay, out icon);
				this.dragOverlay.material = this.draggedActionMaterial;
				this.dragOverlay.material.SetTexture("_ItemIcon", icon);
				this.dragOverlay.material.SetTexture("_Underlay", underlay);
				this.dragStacksize.text = ea.OnStackDraw(this.cl, ea.GetItemStack(this));
			}
		}
		else{
			if(cs.IsItemStack()){
				this.dragOverlay.material = this.draggedItemStackMaterial;
				this.dragOverlay.material.SetTexture("_Texture", null);
				this.dragStacksize.text = ""; 
			}
			else{
				this.dragOverlay.material = this.draggedActionMaterial;
				this.dragOverlay.material.SetTexture("_ItemIcon", null);
				this.dragOverlay.material.SetTexture("_Underlay", null);
				this.dragStacksize.text = "";
			}
		}
	}

	// Adds items to ItemCounter dictionary
	private void AddToCounter(ushort id, byte count){
		if(this.itemCounter.ContainsKey(id)){
			this.itemCounter[id] += count;
		}
		else{
			this.itemCounter.Add(id, (int)count);
		}
	}
	private void AddToCounter(ItemStack its){
		if(its == null)
			return;

		AddToCounter(its.GetID(), (byte)its.GetAmount());
	}

	// Action Connection Functions
	public List<byte> GetActionsConnectedTo(byte inventory, byte slot){
		List<byte> output = new List<byte>();
		int2 compare = new int2(inventory, slot);

		if(ContainsValueConnection(inventory, slot)){
	    	foreach(byte action in this.actionConnections.Keys){
	    		if(this.actionConnections[action].x == compare.x && this.actionConnections[action].y == compare.y){
	    			output.Add(action);
	    		}
	    	}
		}

		return output;
	}
    private void AddConnection(byte actionID, byte inventory, byte slot){
		this.actionConnections.Add(actionID, new int2(inventory, slot));
		EntityAction ea = this.inventory[0].GetPos(actionID);
		ea.SetMemoryData(inventory, slot);
    }
    private void UpdateConnection(byte previousInventory, byte previousSlot, byte newInventory, byte newSlot){
    	List<byte> toModifyNew = new List<byte>();
    	List<byte> toModifyOld = new List<byte>();
    	int2 lastPos = new int2(previousInventory, previousSlot);
    	int2 newPos = new int2(newInventory, newSlot);
    	EntityAction ea;

    	foreach(byte actionID in this.actionConnections.Keys){
    		if(this.actionConnections[actionID].x == lastPos.x && this.actionConnections[actionID].y == lastPos.y){
    			toModifyNew.Add(actionID);
    			ea = this.inventory[0].GetPos(actionID);
    			ea.SetMemoryData((byte)newPos.x, (byte)newPos.y);
    		}
    		if(this.actionConnections[actionID].x == newPos.x && this.actionConnections[actionID].y == newPos.y){
    			toModifyOld.Add(actionID);
    			ea = this.inventory[0].GetPos(actionID);
    			ea.SetMemoryData((byte)lastPos.x, (byte)lastPos.y);
    		}
    	}

    	for(int i=0; i < toModifyNew.Count; i++){
			this.actionConnections[toModifyNew[i]] = newPos;
    	}
    	for(int i=0; i < toModifyOld.Count; i++){
			this.actionConnections[toModifyOld[i]] = lastPos;
    	}
    }
    private void UpdateKeyConnection(byte previous, byte recent){
    	int2 connection;

    	if(ContainsKeyConnection(previous)){
    		connection = this.actionConnections[previous];
    		this.actionConnections.Remove(previous);

    		if(ContainsKeyConnection(recent))
    			this.actionConnections.Remove(recent);

    		this.actionConnections.Add(recent, connection);
    	}
    }
    private bool ContainsKeyConnection(byte actionID){
    	return this.actionConnections.ContainsKey(actionID);
    }
    private bool ContainsValueConnection(byte inventoryCode, byte slot){
    	return this.actionConnections.ContainsValue(new int2(inventoryCode, slot));
    }
    private void RemoveConnection(byte actionID){
    	this.actionConnections.Remove(actionID);
    }
    private void RemoveConnection(byte inventoryCode, byte slot){
    	List<byte> toRemove = new List<byte>();
    	int2 compare = new int2(inventoryCode, slot);

    	foreach(byte action in this.actionConnections.Keys){
    		if(this.actionConnections[action].x == compare.x && this.actionConnections[action].y == compare.y){
    			toRemove.Add(action);
    		}
    	}

    	foreach(byte action in toRemove){
    		this.actionConnections.Remove(action);
    	}
    }

	// ------------------------- Inventory Generation --------------------------------

	// Creates the default player inventories
	private void StartInventory(){
		this.inventory.Add(InventoryLoader.GetActionInventory("ACTION_HOTBAR"));
		this.inventory.Add(InventoryLoader.GetInventory("HOTBAR"));
		this.inventory.Add(InventoryLoader.GetInventory("PLAYER"));
		this.inventory.Add(InventoryLoader.GetInventory("EQUIPMENT"));
	}

	// Creates the slots of a hotbar, in a single row
	private void CreateHotbarSlots(RectTransform parent, int inventoryCode){
		int size = AddSlotArrays(inventoryCode);

		for(int i=0; i < size; i++)
			JournalArt.Place(CreateSlot(parent, inventoryCode, i), i * (JournalArt.SLOT_SIZE + JournalArt.SLOT_SPACING), 0f, JournalArt.SLOT_SIZE, JournalArt.SLOT_SIZE);
	}

	// Creates the slots of an inventory in rows of its columnCount
	private void CreateGridSlots(Transform parent, string goName, int inventoryCode){
		Transform grid = JournalArt.CreateSlotGrid(parent, goName, this.inventory[inventoryCode].columnCount).transform;
		int size = AddSlotArrays(inventoryCode);

		for(int i=0; i < size; i++)
			CreateSlot(grid, inventoryCode, i);
	}

	// Creates the slots of both hands on the equipment page
	private void CreateEquipmentSlots(){
		int size = AddSlotArrays(EQUIPMENT_CODE);

		for(int i=0; i < size; i++)
			this.journal.PlaceHandSlot(CreateSlot(this.journal.GetEquipmentPage(), EQUIPMENT_CODE, i), i);
	}

	// Creates the page of external inventories (chests and other containers). Hidden until a container is opened
	private void CreateContainerPanel(){
		this.containerManager = this.journal.GetContainerPage().gameObject.AddComponent<ContainerInventoryManager>();
		this.containerManager.Setup(this, this.cl, this.mainControllerManager);
	}

	private void CreateDragSlot(GameObject parent){
		RectTransform rect = JournalArt.CreateRect(parent.transform, "DragBase");

		this.draggedItemStackMaterial = Instantiate(this.itemIconMaterial);
		this.draggedActionMaterial = Instantiate(this.actionSlotMaterial);

		this.dragOverlay = JournalArt.CreateRect(rect, "DragSlot").gameObject.AddComponent<Image>();
		this.dragOverlay.raycastTarget = false;
		this.dragOverlay.material = this.draggedItemStackMaterial;
		FollowCursor(this.dragOverlay.rectTransform);

		this.dragStacksize = JournalArt.CreateAmountText(rect, "DragStacksize");
		FollowCursor(this.dragStacksize.rectTransform);

		this.dragOverlay.gameObject.SetActive(false);
		this.dragStacksize.gameObject.SetActive(false);
	}

	// Centers an icon sized rect on the cursor
	private void FollowCursor(RectTransform rect){
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = new Vector2(JournalArt.ICON_SIZE, JournalArt.ICON_SIZE);
		rect.gameObject.AddComponent<MouseFollowerUI>();
	}

	// ------------------------- Component Generation ------------------------------------------

	// Makes room for the images and texts of an inventory's slots. Returns how many slots it has
	private int AddSlotArrays(int inventoryCode){
		int size = this.inventory[inventoryCode].GetLimit();

		if(!this.slotImages.ContainsKey(inventoryCode)){
			this.slotImages.Add(inventoryCode, new Image[size]);
			this.slotText.Add(inventoryCode, new TextMeshProUGUI[size]);
		}

		return size;
	}

	// Creates a slot of a player inventory and keeps its image and text, to draw it later
	private RectTransform CreateSlot(Transform parent, int inventoryCode, int slot){
		return CreateSlot(parent, inventoryCode, slot, this.inventory[inventoryCode].itemInventory, out this.slotImages[inventoryCode][slot], out this.slotText[inventoryCode][slot]);
	}

	/*
	Creates a slot: a frame that receives the clicks, with the icon and the amount inside
		The icon uses the inventory's materials, so each one has its own instance
	*/
	public RectTransform CreateSlot(Transform parent, int inventoryCode, int slot, bool itemInventory, out Image icon, out TextMeshProUGUI amount){
		Image frame = JournalArt.CreatePicture(parent, $"Slot-{slot+1}", itemInventory ? JournalArt.SLOT : JournalArt.ACTION_SLOT, 0f, 0f, JournalArt.SLOT_SIZE, JournalArt.SLOT_SIZE);
		float border = (JournalArt.SLOT_SIZE - JournalArt.ICON_SIZE) / 2f;
		InventoryButton button;

		icon = JournalArt.CreateRect(frame.transform, "Icon").gameObject.AddComponent<Image>();
		JournalArt.Fill(icon.rectTransform, border);
		icon.raycastTarget = false;
		icon.material = Instantiate(itemInventory ? this.itemIconMaterial : this.actionSlotMaterial);
		icon.material.name = $"Slot-{slot+1}";
		icon.enabled = false;

		amount = JournalArt.CreateAmountText(frame.transform, "Amount");
		JournalArt.Fill(amount.rectTransform, border);
		amount.text = "";

		frame.raycastTarget = true;
		button = frame.gameObject.AddComponent<InventoryButton>();
		button.inventoryCode = (byte)inventoryCode;
		button.slot = (ushort)slot;
		button.SetController(this);
		button.SetFrame(frame, !itemInventory);

		return frame.rectTransform;
	}
}
