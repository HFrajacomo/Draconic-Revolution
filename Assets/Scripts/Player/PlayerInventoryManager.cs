using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

public class PlayerInventoryManager : MonoBehaviour {
    // Unity Reference
    public MainControllerManager mainControllerManager;
    public Image background;
    public GameObject detailsPanel;
    public Image detailsImage;
    public TextMeshProUGUI detailsName;
    public TextMeshProUGUI detailsDescription;
    public TextMeshProUGUI detailsStats;
    public ChunkLoader cl;
    public Material itemIconMaterial;
    public Material backgroundMaterial;
    public Material actionSlotMaterial;

    private bool INIT = false;
    private bool bulkMoveAbove = true; // If inventory shift-move should be done upwards or downwards
    private List<int> bulkMoveTargets = new List<int>(); // Reused by shift-moves: the inventories to try, in order

    // Container UI
    [HideInInspector]
    public ContainerInventoryManager containerManager;

    // Tooltip of the hovered item slot, built in Init
    private ItemTooltip itemTooltip;
    private bool containerMode = false;
    private GameObject actionHotbarObject;
    private GameObject equipmentObject;
    private RectTransform scrollAreaTransform;
    private Vector2 scrollAreaPosition; // anchoredPosition, which doesn't depend on the size the canvas had when the UI was built
    private static readonly float CONTAINER_BAG_OFFSET = -380f; // Horizontal shift of the bag while a container is open (to the left)

    // Cache
	private readonly string EMPTY_OBJECT_PATHNAME = "----- PrefabModels -----/EmptyObjectUI";
	private GameObject EMPTY_OBJECT;
	private ItemStack NULL_STACK;

	// Inventory Item Count
	private Dictionary<ushort, int> itemCounter = new Dictionary<ushort, int>();
	private Dictionary<byte, int2> actionConnections = new Dictionary<byte, int2>();

	// Inventory data and draw info
	private List<BaseInventory> inventory = new List<BaseInventory>();
	private Dictionary<int, Image[]> slotImages = new Dictionary<int, Image[]>();
	private Dictionary<int, TextMeshProUGUI[]> slotText = new Dictionary<int, TextMeshProUGUI[]>();
	private GameObject scrollingAreaContent;

	private byte[] buffer = new byte[30000];
	private Vector2 textPivot = new Vector2(1, 0);

	// Drag and Drop overlay
	private Image dragOverlay;
	private ClickableSlot draggedStack;
	private TextMeshProUGUI dragStacksize;
	private Material draggedItemStackMaterial;
	private Material draggedActionMaterial;
	private byte draggedStackOriginInventory;
	private ushort draggedStackOriginSlot;

	// Constants
	private readonly Vector2 slotSizes = new Vector2(80f, 80f);
	private readonly Item NULL_ITEM = ItemLoader.GetItem(0);

	void OnDisable(){
		// The inventory closed: the cursor may have left without an exit event
		if(this.itemTooltip != null)
			this.itemTooltip.Hide();

		if(this.draggedStack != null){
			RemoveConnection(this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot);

			if(this.draggedStack.IsItemStack()){
				this.mainControllerManager.DropItem((ItemStack)this.draggedStack);
				ResetSelection();
			}
			else{
				if(((EntityAction)this.draggedStack).keepInHotbar){
					this.inventory[this.draggedStackOriginInventory].AddStack((EntityAction)this.draggedStack, this.draggedStackOriginSlot);
    				ToggleHighlight(true, this.draggedStack);
    				RemoveConnection((byte)this.draggedStackOriginSlot);
   					AddConnection((byte)this.draggedStackOriginSlot, (byte)this.draggedStackOriginInventory, (byte)this.draggedStackOriginSlot);
    				DrawSlot(this.draggedStackOriginInventory, this.draggedStackOriginSlot);
					SendInventoryDataToServer();
				}
				else{
					this.draggedStack = null;
					ResetSelection();
				}
			}
		}
	}

	public void Init(){
		if(this.INIT)
			return;

		EMPTY_OBJECT = GameObject.Find(EMPTY_OBJECT_PATHNAME);

		if(this.inventory.Count == 0)
			StartInventory();

		CreateActionHotbar(this.gameObject);
		CreateHotbarInventory(this.gameObject);
		CreatePlayerBagInventory(this.gameObject);
		CreateEquipmentInventory(this.gameObject);
		CreateContainerPanel(this.gameObject);
		CreateDragSlot(this.gameObject);
		this.itemTooltip = ItemTooltip.Create(this);

		this.detailsImage.material = Instantiate(this.itemIconMaterial);
		this.background.material = Instantiate(this.backgroundMaterial);
		INIT = true;
	}

	// Creates inventories based on byte array
	// Length is the amount of valid bytes in data. Received network buffers can be bigger than the message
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
		uint currentDur;
		byte refineLv;
		EnchantmentType enchant;
		ItemStack its, actionIts;
		Item item, actionItem;
		Weapon weapon;
		SubWeapon subWeapon;

		// Cached Action
		EntityAction ea, aux;
		bool connectedToStack;
		ushort currentCooldown;
		ushort totalCooldown;
		byte connectedStackInventory;
		byte connectedStackSlot;

		this.itemCounter.Clear();
		this.actionConnections.Clear();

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
			}

			for(ushort i=0; i < this.inventory[currentInventory].GetLimit(); i++){
				mst = (MemoryStorageType)data[bytesRead];
				bytesRead++;

				switch(mst){
					case MemoryStorageType.EMPTY:
						this.inventory[currentInventory].ForceAddStack(NULL_STACK, i);
						break;
					case MemoryStorageType.ITEM:
						id = NetDecoder.ReadUshort(data, bytesRead);
						bytesRead += 2;
						quantity = data[bytesRead];
						bytesRead++;
						item = ItemLoader.GetCopy(id);
						its = new ItemStack(item, quantity);
						this.inventory[currentInventory].ForceAddStack(its, i);
						AddToCounter(id, quantity);
						break;
					case MemoryStorageType.WEAPON:
						id = NetDecoder.ReadUshort(data, bytesRead);
						bytesRead += 2;
						currentDur = NetDecoder.ReadUint(data, bytesRead);
						bytesRead += 4;
						refineLv = data[bytesRead];
						bytesRead++;
						enchant = (EnchantmentType)data[bytesRead];
						bytesRead++;

						weapon = (Weapon)ItemLoader.GetCopy(id);
						weapon.SetDurability(currentDur);
						weapon.SetExtraEffects(enchant);
						weapon.SetRefineLevel(refineLv);
						its = new ItemStack(weapon, 1);
						this.inventory[currentInventory].ForceAddStack(its, i);
						AddToCounter(id, 1);
						break;
					case MemoryStorageType.SUBWEAPON:
						id = NetDecoder.ReadUshort(data, bytesRead);
						bytesRead += 2;
						currentDur = NetDecoder.ReadUint(data, bytesRead);
						bytesRead += 4;
						quantity = data[bytesRead];
						bytesRead++;

						subWeapon = (SubWeapon)ItemLoader.GetCopy(id);
						subWeapon.SetDurability(currentDur);
						its = new ItemStack(subWeapon, quantity);
						this.inventory[currentInventory].ForceAddStack(its, i);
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
						ea = ActionLoader.GetCopy(id);
						this.inventory[currentInventory].AddStack(ea, i);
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
				removedBrokenAction = true;
				continue;
			}

			actionItem = actionIts.GetItem();
			ea = actionItem.OnCreateAction(this.cl, actionIts);

			// The action created by the item replaces the loaded one, so it receives the loaded connection and cooldowns
			if(ea == null)
				ea = aux;
			else
				ea.CopyMemoryDataFrom(aux);

			ea.SetItemStack(actionIts);
			this.inventory[0].AddStack(ea, i);
			AddConnection((byte)i, connectedStackInventory, connectedStackSlot);
		}

		ReloadInventory();

		// The Server keeps the broken connection until it receives the repaired inventory
		if(removedBrokenAction)
			SendInventoryDataToServer();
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
		for(int i=0; i < this.inventory.Count; i++){
			if(this.inventory[i].itemInventory)
				this.inventory[i].FindLastEmptySlot();
		}

        DrawStacks();
    }

    // Sends a SENDINVENTORY message to the server
    public void SendInventoryDataToServer(){
    	int inventorySize = SerializeInventory();

		NetMessage message = new NetMessage(NetCode.SENDINVENTORY);
		message.SendInventory(this.buffer, inventorySize);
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

	        ushort id = its.GetID();
	        byte amount;

	        if(!ctrl){
	            amount = 1;
	            SubToCounter(its.GetID(), amount);

	            if(its.Decrement()){
	                SetNull(inventoryCode, slot);
	            }

	            its = new ItemStack(id, amount);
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
        message.DropItem(origin.x, origin.y, origin.z, force.x, force.y, force.z, its.GetID(), its.GetAmount(), slot);       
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
    	ItemStack its = this.inventory[inventoryCode].GetSlot(slot);
    	string iconName = "";

		if(its == null){
			if(this.inventory[inventoryCode].HasInventoryIcons()){
				iconName = this.inventory[inventoryCode].GetIconName(slot);

				if(iconName != ""){
					this.slotImages[inventoryCode][slot].material.SetTexture("_Texture", InventoryLoader.GetSlotIcon(iconName));
					this.slotText[inventoryCode][slot].text = "";
					return;
				}
			}

			this.slotImages[inventoryCode][slot].material.SetTexture("_Texture", null);
			this.slotText[inventoryCode][slot].text = "";
		}
		else{
    		this.slotImages[inventoryCode][slot].material.SetTexture("_Texture", ItemLoader.GetSprite(its));

    		if(its.GetStacksize() > 1)
    			this.slotText[inventoryCode][slot].text = its.GetAmount().ToString();
    		else
    			this.slotText[inventoryCode][slot].text = "";   			
		}
    }
    private void DrawSlotAction(byte inventoryCode, ushort slot){
    	EntityAction ea = this.inventory[inventoryCode].GetPos(slot);
    	Texture2D icon, underlay;

    	if(ea == null){
    		this.slotImages[inventoryCode][slot].material.SetTexture("_ItemIcon", null);
    		this.slotImages[inventoryCode][slot].material.SetTexture("_Underlay", null);
    	}
    	else{
    		ea.OnIconDraw(this.cl, ea.GetItemStack(this), out underlay, out icon);
    		this.slotImages[inventoryCode][slot].material.SetTexture("_ItemIcon", icon);
    		this.slotImages[inventoryCode][slot].material.SetTexture("_Underlay", underlay);
    	}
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

    	if(this.containerMode)
    		this.detailsPanel.SetActive(false);
    }

    // Activates on Right Click of a slot
    public void RightClick(byte inventoryCode, ushort slot){
    	if(inventoryCode == Constants.CONTAINER_INVENTORY_CODE){
    		this.containerManager.RightClick(slot);
    		return;
    	}

    	PlayerRightClick(inventoryCode, slot);

    	if(this.containerMode)
    		this.detailsPanel.SetActive(false);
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
	            string[] details; 
	    		this.draggedStack = this.inventory[inventoryCode].GetSlot(slot);
	    		this.inventory[inventoryCode].SetNull(slot);
	    		DrawSlot(inventoryCode, slot);
	    		ToggleHighlight(true, this.draggedStack);
	            ResetDetails();
	            SubToCounter((ItemStack)this.draggedStack);
	            this.detailsPanel.SetActive(true);

	            // Finds the item selected
	            Item item = ((ItemStack)this.draggedStack).GetItem();

	            details = item.GetDetails();
	            this.detailsName.text = details[0];

	            if(item is BaseWeapon)
	                this.detailsStats.text = details[1];
	            else if(item is Item)
	                this.detailsDescription.text = details[1];

	            this.draggedStackOriginInventory = inventoryCode;
	            this.draggedStackOriginSlot = slot;
	            this.detailsImage.material.SetTexture("_Texture", ItemLoader.GetSprite(item.GetID()));
	        }
	        // If is an Action
	        else{
	        	this.draggedStack = this.inventory[inventoryCode].GetPos(slot);
	    		this.inventory[inventoryCode].SetNull(slot);
	    		RemoveConnection((byte)slot);
	    		DrawSlot(inventoryCode, slot);
	    		ToggleHighlight(true, this.draggedStack);
	            ResetDetails();
	            this.draggedStackOriginInventory = inventoryCode;
	            this.draggedStackOriginSlot = slot;
	            this.detailsPanel.SetActive(false);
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
		    		// If items are different
		    		else if(!((ItemStack)this.draggedStack).IsEqual(this.inventory[inventoryCode].GetSlot(slot))){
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
	    		string[] details;

	    		// If clicked stack has only a single item, grab it
	    		if(this.inventory[inventoryCode].GetSlot(slot).GetAmount() == 1){
		    		// Selects slot
		    		this.draggedStack = this.inventory[inventoryCode].GetSlot(slot);
		    		this.inventory[inventoryCode].SetNull(slot);
		    		SubToCounter((ItemStack)this.draggedStack);
		    		DrawSlot(inventoryCode, slot);
		    		ToggleHighlight(true, this.draggedStack);
		            ResetDetails();
		            this.detailsPanel.SetActive(true);

		            // Finds the item selected
		            Item item = ((ItemStack)this.draggedStack).GetItem();

		            details = item.GetDetails();
		            this.detailsName.text = details[0];

		            if(item is BaseWeapon)
		                this.detailsStats.text = details[1];
		            else if(item is Item)
		                this.detailsDescription.text = details[1];

		            this.detailsImage.material.SetTexture("_Texture", ItemLoader.GetSprite(item.GetID()));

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
					ResetDetails();
					this.detailsPanel.SetActive(true);

					Item item = ((ItemStack)this.draggedStack).GetItem();
		            details = item.GetDetails();
		            this.detailsName.text = details[0];

		            if(item is BaseWeapon)
		                this.detailsStats.text = details[1];
		            else if(item is Item)
		                this.detailsDescription.text = details[1];

		            this.draggedStackOriginInventory = inventoryCode;
		            this.draggedStackOriginSlot = slot;

		            this.detailsImage.material.SetTexture("_Texture", ItemLoader.GetSprite(item.GetID()));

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
		    		else if(((ItemStack)this.draggedStack).IsEqual(this.inventory[inventoryCode].GetSlot(slot))){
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
		    		// Case 3: Clicks a slot that contains a different item
		    		else if(this.draggedStack.GetID() != this.inventory[inventoryCode].GetSlot(slot).GetID()){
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

    // Create a new inventory in the scroll area of the Inventory UI
    public void AddInventory(Inventory inv){
    	int inventoryCode = this.inventory.Count;

		int amountOfColumns = inv.columnCount;
		int inventorySize = inv.GetLimit();
		int amounfOfRows = Mathf.CeilToInt(inventorySize/amountOfColumns);
		Vector2 anchor = new Vector2(0.5f, 0.5f);
		Vector2 groupSizes = new Vector2(amountOfColumns * this.slotSizes.x, Mathf.CeilToInt(inventorySize/amountOfColumns) * this.slotSizes.y);

    	this.inventory.Add(inv);

		// Slots and Text
		GameObject goSlots = GameObject.Instantiate(EMPTY_OBJECT);

		goSlots.name = $"Additional Inventory {inventoryCode-2}";
		goSlots.transform.SetParent(this.scrollingAreaContent.transform);
		RectTransform slotTransform = goSlots.GetComponent<RectTransform>();
		FixTransform(slotTransform, groupSizes, this.textPivot);

		GridLayoutGroup glpSlot = goSlots.AddComponent<GridLayoutGroup>();
		glpSlot.spacing = new Vector2(4f, 4f);
		glpSlot.cellSize = this.slotSizes;
		glpSlot.childAlignment = TextAnchor.LowerCenter;
		glpSlot.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
		glpSlot.constraintCount = amountOfColumns;

		this.slotImages.Add(inventoryCode, new Image[inventorySize]);
		this.slotText.Add(inventoryCode, new TextMeshProUGUI[inventorySize]);

		for(int i=0; i < inventorySize; i++){
			this.slotImages[inventoryCode][i] = CreateImageComponent(goSlots, $"Slot-{i+1}", inventoryCode, i, this.slotSizes, anchor);
			this.slotText[inventoryCode][i] = CreateTextComponent(this.slotImages[inventoryCode][i].gameObject, $"TSlot-{i+1}", this.slotSizes, anchor);
		}

		SendInventoryDataToServer();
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
        this.detailsPanel.SetActive(false);
        this.ResetDetails();
	}

	// ------------------------- Container Support --------------------------------

	public bool IsInContainerMode(){return this.containerMode;}
	public ClickableSlot GetDraggedStack(){return this.draggedStack;}

	// Shows or hides the container layout: the bag on the left and the container panel on the right, without equipment, details and action hotbar
	public void SetContainerMode(bool active){
		this.containerMode = active;
		this.containerManager.gameObject.SetActive(active);
		this.equipmentObject.SetActive(!active);
		this.actionHotbarObject.SetActive(!active);
		this.detailsPanel.SetActive(false);

		if(active)
			this.scrollAreaTransform.anchoredPosition = this.scrollAreaPosition + new Vector2(CONTAINER_BAG_OFFSET, 0f);
		else
			this.scrollAreaTransform.anchoredPosition = this.scrollAreaPosition;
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
		if(this.itemTooltip != null)
			this.itemTooltip.SetHoveredSlot(inventoryCode, slot);
	}

	// An InventoryButton was left
	public void ClearHoveredSlot(byte inventoryCode, ushort slot){
		if(this.itemTooltip != null)
			this.itemTooltip.ClearHoveredSlot(inventoryCode, slot);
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

	// Gives back a single item whose placement was denied by the server
	// Tries its origin slot first, then the first empty slot of the non-equipment item inventories. Drops it if there's no room
	// If it was placed through an action that got removed from the action hotbar, the action is recreated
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

    // Resets text in details panel
    private void ResetDetails(){
        this.detailsName.text = "";
        this.detailsDescription.text = "";
        this.detailsStats.text = "";
        this.detailsImage.material.SetTexture("_Texture", null);
    }

	// Toggles selection highlighting
	private void ToggleHighlight(bool b, ClickableSlot cs){
		this.dragOverlay.gameObject.SetActive(b);
		this.dragStacksize.gameObject.SetActive(b);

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

	// Creates Action hotbar UI
	private void CreateActionHotbar(GameObject parent){
		int amountOfColumns = InventoryLoader.GetActionColumnCount("ACTION_HOTBAR");

		GameObject goSlots = GameObject.Instantiate(EMPTY_OBJECT);
		Vector2 groupSizes = new Vector2(amountOfColumns * this.slotSizes.x, this.slotSizes.y);
		Vector2 anchorMain = new Vector2(0.5f, 0f);
		Vector2 anchorSec = new Vector2(0.5f, 0.5f);

		int inventorySize = InventoryLoader.GetInventorySize("ACTION_HOTBAR");

		goSlots.name = "ActionHotbarSlots";
		goSlots.transform.SetParent(parent.transform);
		this.actionHotbarObject = goSlots;
		RectTransform slotTransform = goSlots.GetComponent<RectTransform>();
		FixTransform(slotTransform, groupSizes, anchorMain, addX:-48, addY:20);

		HorizontalLayoutGroup hlpSlot = goSlots.AddComponent<HorizontalLayoutGroup>();
		hlpSlot.spacing = 4f;
		hlpSlot.childForceExpandHeight = true;
		hlpSlot.childForceExpandWidth = true;
		hlpSlot.childAlignment = TextAnchor.MiddleCenter;
		hlpSlot.childControlHeight = false;
		hlpSlot.childControlWidth = false;

		this.slotImages.Add(0, new Image[inventorySize]);
		this.slotText.Add(0, new TextMeshProUGUI[inventorySize]);

		for(int i=0; i < inventorySize; i++){
			this.slotImages[0][i] = CreateImageComponent(goSlots, $"Slot-{i+1}", 0, i, this.slotSizes, anchorSec, itemInventory:false);
			this.slotText[0][i] = null;
		}
	}

	// Creates hotbar UI
	private void CreateHotbarInventory(GameObject parent){
		int amountOfColumns = InventoryLoader.GetColumnCount("HOTBAR");

		GameObject goSlots = GameObject.Instantiate(EMPTY_OBJECT);
		Vector2 groupSizes = new Vector2(amountOfColumns * this.slotSizes.x, this.slotSizes.y);
		Vector2 anchorMain = new Vector2(0.5f, 0f);
		Vector2 anchorSec = new Vector2(0.5f, 0.5f);

		int inventorySize = InventoryLoader.GetInventorySize("HOTBAR");

		goSlots.name = "HotbarSlots";
		goSlots.transform.SetParent(parent.transform);
		RectTransform slotTransform = goSlots.GetComponent<RectTransform>();
		FixTransform(slotTransform, groupSizes, anchorMain, addX:-48, addY:(int)(20 + this.slotSizes.y + 10));


		HorizontalLayoutGroup hlpSlot = goSlots.AddComponent<HorizontalLayoutGroup>();
		hlpSlot.spacing = 4f;
		hlpSlot.childForceExpandHeight = true;
		hlpSlot.childForceExpandWidth = true;
		hlpSlot.childAlignment = TextAnchor.MiddleCenter;
		hlpSlot.childControlHeight = false;
		hlpSlot.childControlWidth = false;

		this.slotImages.Add(1, new Image[inventorySize]);
		this.slotText.Add(1, new TextMeshProUGUI[inventorySize]);

		for(int i=0; i < inventorySize; i++){
			this.slotImages[1][i] = CreateImageComponent(goSlots, $"Slot-{i+1}", 1, i, this.slotSizes, anchorSec);
			this.slotText[1][i] = CreateTextComponent(this.slotImages[1][i].gameObject, $"TSlot-{i+1}", this.slotSizes, anchorSec);
		}
	}

	// Creates Main Bag UI
	private void CreatePlayerBagInventory(GameObject parent){
		int amountOfColumns = InventoryLoader.GetColumnCount("PLAYER");
		int inventorySize = InventoryLoader.GetInventorySize("PLAYER");
		int amounfOfRows = Mathf.CeilToInt(inventorySize/amountOfColumns);


		Vector2 scrollAreaSizes = new Vector2(850f, 820f);
		Vector2 groupSizes = new Vector2(amountOfColumns * this.slotSizes.x, amounfOfRows * this.slotSizes.y);
		Vector2 anchorMain = new Vector2(0.5f, 0f);
		Vector2 anchorSec = new Vector2(0.5f, 0.5f);

		// Scroll Object
		GameObject scrollObject = GameObject.Instantiate(EMPTY_OBJECT);
		scrollObject.name = "ScrollArea";
		scrollObject.transform.SetParent(parent.transform);
		RectTransform rectTransf = scrollObject.GetComponent<RectTransform>();
		FixTransform(rectTransf, scrollAreaSizes, anchorMain, addY:200);
		this.scrollAreaTransform = rectTransf;
		this.scrollAreaPosition = rectTransf.anchoredPosition;
		ScrollRectNoDrag scroll = scrollObject.AddComponent<ScrollRectNoDrag>();
		scroll.movementType = ScrollRect.MovementType.Clamped;
		scroll.scrollSensitivity = 100f;
		scroll.viewport = rectTransf;
		Image transparentImage = scrollObject.AddComponent<Image>();
		transparentImage.color = new Color(1f,1f,1f,0f);
		RectMask2D rm = scrollObject.AddComponent<RectMask2D>();
		rm.padding = new Vector4(0f,36f,0f,0f);
		rm.softness = new Vector2Int(0,30);
		scroll.horizontal = false;

		// Content
		GameObject contentObject = GameObject.Instantiate(EMPTY_OBJECT);
		contentObject.name = "Content";
		contentObject.transform.SetParent(scrollObject.transform);
		this.scrollingAreaContent = contentObject;
		RectTransform rectTransform = contentObject.GetComponent<RectTransform>();
		FixTransform(rectTransform, scrollAreaSizes, anchorMain);
		scroll.content = contentObject.GetComponent<RectTransform>();

		VerticalLayoutGroup vlg = contentObject.AddComponent<VerticalLayoutGroup>();
		vlg.spacing = 80;
		vlg.childForceExpandHeight = false;
		vlg.childForceExpandWidth = false;
		vlg.childAlignment = TextAnchor.LowerCenter;
		vlg.childControlHeight = false;
		vlg.childControlWidth = false;
		vlg.reverseArrangement = true;
		vlg.padding = new RectOffset(0, 0, 54, 54);

		ContentSizeFitter csf = contentObject.AddComponent<ContentSizeFitter>();
		csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		// Slots and Text
		GameObject goSlots = GameObject.Instantiate(EMPTY_OBJECT);

		goSlots.name = "MainInventorySlots";
		goSlots.transform.SetParent(contentObject.transform);
		RectTransform slotTransform = goSlots.GetComponent<RectTransform>();
		FixTransform(slotTransform, groupSizes, this.textPivot, addY:50);

		GridLayoutGroup glpSlot = goSlots.AddComponent<GridLayoutGroup>();
		glpSlot.spacing = new Vector2(4f, 4f);
		glpSlot.cellSize = this.slotSizes;
		glpSlot.childAlignment = TextAnchor.LowerCenter;
		glpSlot.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
		glpSlot.constraintCount = amountOfColumns;

		this.slotImages.Add(2, new Image[inventorySize]);
		this.slotText.Add(2, new TextMeshProUGUI[inventorySize]);

		for(int i=0; i < inventorySize; i++){
			this.slotImages[2][i] = CreateImageComponent(goSlots, $"Slot-{i+1}", 2, i, this.slotSizes, anchorSec);
			this.slotText[2][i] = CreateTextComponent(this.slotImages[2][i].gameObject, $"TSlot-{i+1}", this.slotSizes, anchorSec);
		}
	}

	// Creates Equipment UI
	private void CreateEquipmentInventory(GameObject parent){
		GameObject goSlots = GameObject.Instantiate(EMPTY_OBJECT);
		GameObject goTexts = GameObject.Instantiate(EMPTY_OBJECT);
		Vector2 groupSizes = new Vector2(96f, 96f);
		Vector2 anchorSec = new Vector2(0f, 0.5f);

		int inventorySize = InventoryLoader.GetInventorySize("EQUIPMENT");

		goSlots.name = "EquipmentSlots";
		goSlots.transform.SetParent(parent.transform);
		this.equipmentObject = goSlots;
		RectTransform slotTransform = goSlots.GetComponent<RectTransform>();
		FixTransform(slotTransform, groupSizes, anchorSec, addX:400);

		this.slotImages.Add(3, new Image[inventorySize]);
		this.slotText.Add(3, new TextMeshProUGUI[inventorySize]);

		for(int i=0; i < inventorySize; i++){
			this.slotImages[3][i] = CreateImageComponent(goSlots, $"Slot-{i+1}", 3, i, this.slotSizes, anchorSec);
			this.slotText[3][i] = CreateTextComponent(this.slotImages[3][i].gameObject, $"TSlot-{i+1}", this.slotSizes, anchorSec);

			this.slotImages[3][i].gameObject.transform.localPosition = new Vector3(i*(-80), 0f, 0f);
		}
	}

	// Creates the panel of external inventories (chests and other containers). Hidden until a container is opened
	private void CreateContainerPanel(GameObject parent){
		GameObject go = GameObject.Instantiate(EMPTY_OBJECT);

		go.name = "ContainerPanel";
		go.transform.SetParent(parent.transform);

		this.containerManager = go.AddComponent<ContainerInventoryManager>();
		this.containerManager.Setup(this, this.cl, this.mainControllerManager, EMPTY_OBJECT);

		go.SetActive(false);
	}

	private void CreateDragSlot(GameObject parent){
		GameObject go = GameObject.Instantiate(EMPTY_OBJECT);
		Vector2 anchor = new Vector2(0.5f, 0.5f);

		go.name = "DragBase";
		go.transform.SetParent(parent.transform);
		RectTransform transf = go.GetComponent<RectTransform>();
		FixTransform(transf, this.slotSizes, anchor);


		this.dragOverlay = CreateImageComponent(go, "DragSlot", this.slotSizes, anchor);
		this.dragStacksize = CreateTextComponent(go, "DragStacksize", this.slotSizes, anchor);
		this.dragStacksize.gameObject.AddComponent<MouseFollowerUI>();

		this.draggedItemStackMaterial = Instantiate(this.itemIconMaterial);
		this.draggedActionMaterial = Instantiate(this.actionSlotMaterial);

		this.dragOverlay.gameObject.SetActive(false);
		this.dragStacksize.gameObject.SetActive(false);
	}


	// ------------------------- Component Generation ------------------------------------------

	// Creates an Image component using Inventory's default style
	public Image CreateImageComponent(GameObject parent, string goName, int inventoryCode, int slot, Vector2 size, Vector2 anchor, bool itemInventory=true){
		GameObject go = GameObject.Instantiate(EMPTY_OBJECT);
		go.name = goName;
		go.transform.SetParent(parent.transform);
		RectTransform transf = go.GetComponent<RectTransform>();
		FixTransform(transf, size, anchor);


		Image img = go.AddComponent<Image>();
		img.raycastTarget = true;

		if(itemInventory){
			img.material = Instantiate(this.itemIconMaterial);
			img.material.name = $"Slot-{slot+1}";
			img.material.SetTexture("_Texture", null);
		}
		else{
			img.material = Instantiate(this.actionSlotMaterial);
			img.material.name = $"Slot-{slot+1}";
			img.material.SetTexture("_Texture", null);
		}

		InventoryButton button = go.AddComponent<InventoryButton>();
		button.inventoryCode = (byte)inventoryCode;
		button.slot = (ushort)slot;
		button.SetController(this);

		return img;
	}

	// Creates an Image that follows the cursor using Inventory's default style
	private Image CreateImageComponent(GameObject parent, string goName, Vector2 size, Vector2 anchor){
		GameObject go = GameObject.Instantiate(EMPTY_OBJECT);
		go.name = goName;
		go.transform.SetParent(parent.transform);
		RectTransform transf = go.GetComponent<RectTransform>();
		FixTransform(transf, size, anchor);

		Image img = go.AddComponent<Image>();
		img.raycastTarget = false;
		img.material = Instantiate(this.itemIconMaterial);
		img.material.SetTexture("_Texture", null);

		go.AddComponent<MouseFollowerUI>();

		return img;
	}

	// Creates a TextMeshProUI component using Inventory's default style
	public TextMeshProUGUI CreateTextComponent(GameObject parent, string goName, Vector2 size, Vector2 anchor){
		GameObject go = GameObject.Instantiate(EMPTY_OBJECT);
		go.name = goName;
		go.transform.SetParent(parent.transform);
		RectTransform transf = go.GetComponent<RectTransform>();
		FixTransform(transf, size, anchor);

		TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();

		tmp.font = GameFonts.Body();
		tmp.fontSize = 24;
		tmp.raycastTarget = false;
		tmp.alignment = TextAlignmentOptions.BottomRight;

		return tmp;
	}

	public void FixTransform(RectTransform rect, Vector2 size, Vector2 anchor, int addX = 0, int addY = 0, bool special = false){
		if(!special){
			rect.anchorMin = anchor;
			rect.anchorMax = anchor;
			rect.pivot = anchor;
		}
		else{
			rect.anchorMin = new Vector2(0.5f, 0f);
			rect.anchorMax = new Vector2(0.5f, 1f);
			rect.pivot = new Vector2(0.5f, 0.5f);
		}
		rect.anchoredPosition = Vector2.zero;
		rect.localScale = Vector3.one;
		rect.localRotation = Quaternion.identity;
		rect.sizeDelta = size;
		rect.localPosition = new Vector3(rect.localPosition.x + addX, rect.localPosition.y + addY, 0f);
	}
}
