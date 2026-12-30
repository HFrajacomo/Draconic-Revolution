using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Builds and runs the UI of external inventories (chests and other VX_ContainerBehaviour voxels)

It's built at runtime by PlayerInventoryManager.Init() on a page of the journal (JournalUI), which is only active while a container is open.
While it's open, PlayerInventoryManager is in container mode: the container takes the place of the equipment on the left page,
and the bag and both hotbars stay where they are

Container slots use InventoryButtons with Constants.CONTAINER_INVENTORY_CODE, so their clicks reach this class through PlayerInventoryManager.
The held stack is the same one used by the player inventories, so items move freely between them

Changes are optimistic: they're applied right away and sent to the Server as CONTAINEROP (slot contents before and after).
The Server answers each of them with CONTAINERRESULT, listing the slots whose change was rejected and their real contents,
and this class undoes the rejected changes in the player inventories
Slots changed by other players arrive as CONTAINERSLOTS. They're ignored for slots with changes still waiting for an answer,
since that answer will carry the right contents
*/
public class ContainerInventoryManager : MonoBehaviour{
	// Unity Reference
	private PlayerInventoryManager playerInventoryManager;
	private MainControllerManager mainControllerManager;
	private ChunkLoader cl;

	// UI
	private TextMeshProUGUI titleText;
	private TextMeshProUGUI counterText;
	private GridLayoutGroup grid;
	private ScrollRect scroll;
	private Image[] slotImages = new Image[0];
	private TextMeshProUGUI[] slotTexts = new TextMeshProUGUI[0];
	private int builtInventoryType = -1;

	// State
	private bool isOpen = false;
	private ContainerKey key;
	private ushort blockCode;
	private Inventory container;

	// Changes sent to the Server and still waiting for an answer, in the order they were sent
	private Queue<PendingOp> pendingOps = new Queue<PendingOp>();
	private ushort nextOpID = 0;

	// Change being built
	private List<ushort> touchedSlots = new List<ushort>();
	private Dictionary<ushort, byte[]> touchedBefore = new Dictionary<ushort, byte[]>();

	// Layout
	private static readonly float COUNTER_WIDTH = 150f;
	private static readonly float BUTTON_GAP = 12f;


	// Builds the static part of the page. Slots are built when a container is opened, since they depend on its inventory type
	public void Setup(PlayerInventoryManager playerInventoryManager, ChunkLoader cl, MainControllerManager mainControllerManager){
		RectTransform page = (RectTransform)this.transform;
		float buttonWidth = (JournalUI.PAGE_WIDTH - 2f * BUTTON_GAP) / 3f;

		this.playerInventoryManager = playerInventoryManager;
		this.mainControllerManager = mainControllerManager;
		this.cl = cl;

		// Long names stop before the counter
		this.titleText = JournalUI.CreateHeader(page, 0f, "");
		this.titleText.rectTransform.sizeDelta -= new Vector2(COUNTER_WIDTH, 0f);
		this.counterText = JournalUI.CreateCounter(page);

		this.scroll = JournalUI.CreatePageScroll(page);
		this.grid = JournalArt.CreateSlotGrid(this.scroll.content, "ContainerSlots", 1);

		JournalUI.CreatePageButton(page, "TakeAll", Localization.Get("container.take_all"), 0f, buttonWidth, TakeAll);
		JournalUI.CreatePageButton(page, "StoreAll", Localization.Get("container.store_all"), buttonWidth + BUTTON_GAP, buttonWidth, StoreAll);
		JournalUI.CreatePageButton(page, "QuickStack", Localization.Get("container.quick_stack"), 2f * (buttonWidth + BUTTON_GAP), buttonWidth, QuickStack);
	}

	// Closes the container when its voxel is gone or the player walked away from it
	void Update(){
		if(!this.isOpen)
			return;

		// The game session is being torn down (disconnect), and the chunks are already gone
		if(this.cl == null || this.cl.client == null)
			return;

		if(!this.cl.Contains(this.key.pos) || this.cl.Get(this.key.pos).data.GetCell(this.key.x, this.key.y, this.key.z) != this.blockCode){
			this.mainControllerManager.CloseUI();
			return;
		}

		Vector3 playerPosition = WorldOrigin.ToAbsolute(this.mainControllerManager.playerCamera.position);

		if((playerPosition - this.key.GetWorldPosition()).sqrMagnitude > Constants.CONTAINER_MAX_DISTANCE * Constants.CONTAINER_MAX_DISTANCE)
			this.mainControllerManager.CloseUI();
	}

	public bool IsOpen(){return this.isOpen;}

	// The journal was built again: answers of the Server to changes made with the previous one still arrive here
	public void KeepPendingOps(ContainerInventoryManager previous){
		this.pendingOps = previous.pendingOps;
		this.nextOpID = previous.nextOpID;
	}

	// Item in a slot of the open container, for the hover tooltip. Null when closed, out of range or empty
	public Item GetItemAt(ushort slot){
		ItemStack its;

		if(!this.isOpen || this.container == null || slot >= this.container.GetLimit())
			return null;

		its = this.container.GetSlot(slot);
		return its == null ? null : its.GetItem();
	}

	// Closes the container UI. The Server is told unless it was the one that closed it
	public void Close(bool notifyServer){
		if(!this.isOpen)
			return;

		this.isOpen = false;

		// No connection is left after a disconnect. The Server already forgot the viewers of a disconnected player
		if(notifyServer && this.cl != null && this.cl.client != null){
			NetMessage message = new NetMessage(NetCode.CONTAINERCLOSE);
			message.ContainerClose(this.key);
			this.cl.client.Send(message);
		}

		this.playerInventoryManager.SetContainerMode(false);
	}

	/*
	Server messages (parsed by Client)
	*/

	// Shows the contents of the container the player opened
	public void Open(ContainerKey openedKey, ushort openedBlock, byte inventoryType, ItemStack[] slots){
		this.key = openedKey;
		this.blockCode = openedBlock;
		this.container = InventoryLoader.GetInventory(inventoryType);

		if(this.builtInventoryType != inventoryType)
			BuildSlots(inventoryType);

		for(ushort i=0; i < slots.Length && i < this.container.GetLimit(); i++)
			SetSlot(i, slots[i]);

		this.titleText.text = GetVoxelName(openedBlock);
		this.scroll.verticalNormalizedPosition = 1f;
		DrawAll();

		this.isOpen = true;
		this.mainControllerManager.OpenContainer();
	}

	// Applies container slots changed by other players
	public void UpdateSlots(ContainerKey changedKey, List<ushort> slots, List<ItemStack> contents){
		if(!this.isOpen || changedKey != this.key)
			return;

		for(int i=0; i < slots.Count; i++){
			if(slots[i] >= this.container.GetLimit() || IsPendingSlot(slots[i]))
				continue;

			SetSlot(slots[i], contents[i]);
			DrawSlot(slots[i]);
		}

		UpdateCounter();
	}

	// Applies the answer to a change. Rejected changes are undone and their slots receive their real contents
	public void ApplyResult(ContainerKey resultKey, ushort opID, List<ushort> rejectedSlots, List<ItemStack> truth){
		PendingOp op = null;
		bool isCurrentContainer = this.isOpen && resultKey == this.key;

		// Answers arrive in order, so older changes without an answer were lost and are forgotten
		while(this.pendingOps.Count > 0){
			op = this.pendingOps.Dequeue();

			if(op.opID == opID)
				break;

			op = null;
		}

		for(int i=0; i < rejectedSlots.Count; i++){
			if(op != null)
				Rollback(op, rejectedSlots[i]);

			if(isCurrentContainer && rejectedSlots[i] < this.container.GetLimit()){
				SetSlot(rejectedSlots[i], truth[i]);
				DrawSlot(rejectedSlots[i]);
			}
		}

		if(rejectedSlots.Count > 0){
			this.playerInventoryManager.SendInventoryDataToServer();

			if(isCurrentContainer)
				UpdateCounter();
		}
	}

	// Server closed the container, because it was broken or the player is too far from it
	public void ForceClose(ContainerKey closedKey){
		if(!this.isOpen || closedKey != this.key)
			return;

		Close(notifyServer:false);
		this.mainControllerManager.CloseUI();
	}

	/*
	Slot interaction
	*/

	// Picks, places, swaps or merges the held stack with a container slot. Shift sends the slot to the player inventories
	public void LeftClick(ushort slot){
		ClickableSlot held;
		ItemStack current, heldStack, rest;

		if(!this.isOpen || slot >= this.container.GetLimit())
			return;

		held = this.playerInventoryManager.GetDraggedStack();
		current = this.container.GetSlot(slot);

		BeginOp();
		Touch(slot);

		// Nothing held
		if(held == null){
			if(current == null)
				return;

			if(MainControllerManager.shifting)
				TakeToPlayer(slot);
			else{
				this.container.SetNull(slot);
				this.playerInventoryManager.HoldFromContainer(current, slot);
			}
		}
		// Holding an item
		else if(held.IsItemStack()){
			heldStack = (ItemStack)held;

			if(!CanStore(heldStack, slot))
				return;

			// Puts the stack in an empty slot
			if(current == null){
				this.container.ForceAddStack(heldStack, slot);
				this.playerInventoryManager.ReleaseHeldToContainer();
			}
			// Merges stacks of the same item
			else if(IsStackable(heldStack, current)){
				rest = this.container.Transfer(heldStack, slot);

				if(rest == null)
					this.playerInventoryManager.ReleaseHeldToContainer();
				else
					this.playerInventoryManager.RefreshHeld();
			}
			// Swaps different items
			else{
				this.container.ForceAddStack(heldStack, slot);
				this.playerInventoryManager.SwapHeldWithContainer(current, slot);
			}
		}
		// Actions can't go in containers
		else{
			return;
		}

		CommitOp();
	}

	// Picks half of a slot, or puts a single held item in it
	public void RightClick(ushort slot){
		ClickableSlot held;
		ItemStack current, heldStack, half;

		if(!this.isOpen || slot >= this.container.GetLimit())
			return;

		held = this.playerInventoryManager.GetDraggedStack();
		current = this.container.GetSlot(slot);

		BeginOp();
		Touch(slot);

		// Nothing held: picks half of the stack
		if(held == null){
			if(current == null)
				return;

			half = current.Split();

			if(half == null){
				this.container.SetNull(slot);
				this.playerInventoryManager.HoldFromContainer(current, slot);
			}
			else{
				this.playerInventoryManager.HoldFromContainer(half, slot);
			}
		}
		// Holding an item: puts a single one
		else if(held.IsItemStack()){
			heldStack = (ItemStack)held;

			if(current == null){
				if(!CanStore(heldStack, slot))
					return;

				if(heldStack.GetAmount() == 1){
					this.container.ForceAddStack(heldStack, slot);
					this.playerInventoryManager.ReleaseHeldToContainer();
				}
				else{
					this.container.ForceAddStack(new ItemStack(heldStack.GetItem(), 1), slot);
					heldStack.Decrement();
					this.playerInventoryManager.RefreshHeld();
				}
			}
			else if(IsStackable(heldStack, current)){
				if(current.IsFull())
					return;

				current.Increment();

				if(heldStack.Decrement())
					this.playerInventoryManager.ReleaseHeldToContainer();
				else
					this.playerInventoryManager.RefreshHeld();
			}
			else{
				if(!CanStore(heldStack, slot))
					return;

				this.container.ForceAddStack(heldStack, slot);
				this.playerInventoryManager.SwapHeldWithContainer(current, slot);
			}
		}
		else{
			return;
		}

		CommitOp();
	}

	// Shift-click on a player slot while a container is open: sends as much of it as possible to the container
	public void DepositFromPlayer(byte inventoryCode, ushort slot){
		ItemStack its;
		byte moved;

		if(!this.isOpen)
			return;

		its = this.playerInventoryManager.GetItemStack(inventoryCode, slot);

		if(its == null)
			return;

		BeginOp();
		moved = StoreInContainer(its);

		if(moved == 0)
			return;

		this.playerInventoryManager.RemoveFromSlot(inventoryCode, slot, moved);
		CommitOp();
	}

	/*
	Buttons
	*/

	// Sends everything in the container to the player inventories
	public void TakeAll(){
		if(!this.isOpen)
			return;

		BeginOp();

		for(ushort i=0; i < this.container.GetLimit(); i++){
			if(this.container.GetSlot(i) == null)
				continue;

			Touch(i);
			TakeToPlayer(i);
		}

		CommitOp();
	}

	// Sends everything in the bag and other storages to the container. Hotbar and equipment are kept
	public void StoreAll(){
		StoreFromPlayer(onlyExisting:false);
	}

	// Like StoreAll, but only for items the container already has
	public void QuickStack(){
		StoreFromPlayer(onlyExisting:true);
	}

	private void StoreFromPlayer(bool onlyExisting){
		HashSet<ushort> existing = null;
		List<byte> sources;
		ItemStack its;
		int limit;
		byte moved;

		if(!this.isOpen)
			return;

		if(onlyExisting){
			existing = new HashSet<ushort>();

			for(ushort i=0; i < this.container.GetLimit(); i++){
				if(this.container.GetSlot(i) != null)
					existing.Add(this.container.GetSlot(i).GetID());
			}

			if(existing.Count == 0)
				return;
		}

		sources = this.playerInventoryManager.GetStoreAllSources();
		BeginOp();

		for(int i=0; i < sources.Count; i++){
			limit = this.playerInventoryManager.GetInventoryLimit(sources[i]);

			for(ushort j=0; j < limit; j++){
				its = this.playerInventoryManager.GetItemStack(sources[i], j);

				if(its == null)
					continue;

				if(onlyExisting && !existing.Contains(its.GetID()))
					continue;

				moved = StoreInContainer(its);

				if(moved > 0)
					this.playerInventoryManager.RemoveFromSlot(sources[i], j, moved);
			}
		}

		CommitOp();
	}

	/*
	Changes
	*/

	private void BeginOp(){
		this.touchedSlots.Clear();
		this.touchedBefore.Clear();
	}

	// Records the contents of a slot before it's changed
	private void Touch(ushort slot){
		if(this.touchedBefore.ContainsKey(slot))
			return;

		this.touchedSlots.Add(slot);
		this.touchedBefore.Add(slot, InventorySlotCodec.ToArray(this.container.GetSlot(slot)));
	}

	// Sends the slots that really changed to the Server and redraws them
	private void CommitOp(){
		List<ContainerOpEntry> entries = new List<ContainerOpEntry>();
		byte[] before, after;
		ushort slot;

		for(int i=0; i < this.touchedSlots.Count; i++){
			slot = this.touchedSlots[i];
			before = this.touchedBefore[slot];
			after = InventorySlotCodec.ToArray(this.container.GetSlot(slot));

			DrawSlot(slot);

			if(InventorySlotCodec.AreEqual(before, 0, after, 0))
				continue;

			entries.Add(new ContainerOpEntry(slot, before, after));
		}

		BeginOp();
		UpdateCounter();

		// Held stack and actions may have changed even if no slot did
		this.playerInventoryManager.SendInventoryDataToServer();

		if(entries.Count == 0)
			return;

		PendingOp op = new PendingOp(this.nextOpID, this.key, entries);
		this.nextOpID++;
		this.pendingOps.Enqueue(op);

		NetMessage message = new NetMessage(NetCode.CONTAINEROP);
		message.ContainerOp(this.key, op.opID, entries);
		this.cl.client.Send(message);
	}

	/*
	Undoes the player side of a rejected change. The slot went from Before to After, so:
		same item, more items: the player gave the difference, which is given back
		same item, less items: the player received the difference, which is taken back
		different items: the player received Before and gave After
	*/
	private void Rollback(PendingOp op, ushort slot){
		ContainerOpEntry entry;
		ItemStack before, after;
		int bytesRead;

		if(!op.TryGetEntry(slot, out entry))
			return;

		before = InventorySlotCodec.Read(entry.before, 0, out bytesRead);
		after = InventorySlotCodec.Read(entry.after, 0, out bytesRead);

		if(before != null && after != null && IsStackable(before, after)){
			if(after.GetAmount() > before.GetAmount())
				this.playerInventoryManager.GiveBackItems(new ItemStack(after.GetItem(), (byte)(after.GetAmount() - before.GetAmount())));
			else if(before.GetAmount() > after.GetAmount())
				this.playerInventoryManager.TakeBackItems(before.GetID(), (byte)(before.GetAmount() - after.GetAmount()));

			return;
		}

		if(before != null)
			this.playerInventoryManager.TakeBackItems(before.GetID(), before.GetAmount());
		if(after != null)
			this.playerInventoryManager.GiveBackItems(after);
	}

	// Whether a slot of the open container has a change waiting for an answer
	private bool IsPendingSlot(ushort slot){
		ContainerOpEntry entry;

		foreach(PendingOp op in this.pendingOps){
			if(op.key == this.key && op.TryGetEntry(slot, out entry))
				return true;
		}

		return false;
	}

	/*
	Item movement
	*/

	// Sends as much of a container slot as possible to the player inventories
	private void TakeToPlayer(ushort slot){
		ItemStack current = this.container.GetSlot(slot);
		byte stored;

		if(current == null)
			return;

		stored = this.playerInventoryManager.StoreInPlayer(current);

		if(stored == 0)
			return;

		if(stored >= current.GetAmount())
			this.container.SetNull(slot);
		else
			current.SetAmount((byte)(current.GetAmount() - stored));
	}

	/*
	Puts as much of a stack as possible in the container, without changing it
	First tops up stacks of the same item, then uses the first empty slot
	Returns the amount of items stored
	*/
	private byte StoreInContainer(ItemStack its){
		ItemStack current;
		byte remaining = its.GetAmount();
		byte stacksize = its.GetStacksize();
		byte toAdd;

		if(remaining == 0 || !this.container.IsInGlobalWhitelist(its))
			return 0;

		if(stacksize > 1){
			for(ushort i=0; i < this.container.GetLimit() && remaining > 0; i++){
				current = this.container.GetSlot(i);

				if(current == null || current.GetID() != its.GetID() || current.IsFull())
					continue;

				Touch(i);
				toAdd = (byte)Mathf.Min(stacksize - current.GetAmount(), remaining);
				current.Add(toAdd);
				remaining -= toAdd;
			}
		}

		if(remaining > 0){
			for(ushort i=0; i < this.container.GetLimit(); i++){
				if(this.container.GetSlot(i) != null || !this.container.IsInLocalWhitelist(its, i))
					continue;

				Touch(i);
				this.container.ForceAddStack(new ItemStack(its.GetItem(), remaining), i);
				remaining = 0;
				break;
			}
		}

		return (byte)(its.GetAmount() - remaining);
	}

	// Whether the open container accepts an item in a slot
	public bool CanStore(ItemStack its, ushort slot){
		if(this.container == null || slot >= this.container.GetLimit())
			return false;

		return this.container.IsInGlobalWhitelist(its) && this.container.IsInLocalWhitelist(its, slot);
	}

	// Stacks of the same stackable item merge. Unstackable items (like weapons) have their own data, so they're swapped instead
	private bool IsStackable(ItemStack a, ItemStack b){
		return a.GetID() == b.GetID() && a.GetStacksize() > 1;
	}

	private void SetSlot(ushort slot, ItemStack its){
		if(its == null)
			this.container.SetNull(slot);
		else
			this.container.ForceAddStack(its, slot);
	}

	/*
	Drawing
	*/

	// Creates the slots of an inventory type
	private void BuildSlots(byte inventoryType){
		int size = this.container.GetLimit();
		Transform frame;

		for(int i=0; i < this.slotImages.Length; i++){
			frame = this.slotImages[i].transform.parent;
			frame.SetParent(null);
			Destroy(frame.gameObject);
		}

		this.grid.constraintCount = Mathf.Max(1, this.container.columnCount);
		this.slotImages = new Image[size];
		this.slotTexts = new TextMeshProUGUI[size];

		for(int i=0; i < size; i++)
			this.playerInventoryManager.CreateSlot(this.grid.transform, Constants.CONTAINER_INVENTORY_CODE, i, true, out this.slotImages[i], out this.slotTexts[i]);

		this.builtInventoryType = inventoryType;
	}

	private void DrawAll(){
		for(ushort i=0; i < this.container.GetLimit(); i++)
			DrawSlot(i);

		UpdateCounter();
	}

	private void DrawSlot(ushort slot){
		if(slot < this.slotImages.Length)
			PlayerInventoryManager.DrawItem(this.slotImages[slot], this.slotTexts[slot], this.container, slot);
	}

	private void UpdateCounter(){
		int used = 0;

		if(this.container == null)
			return;

		for(ushort i=0; i < this.container.GetLimit(); i++){
			if(this.container.GetSlot(i) != null)
				used++;
		}

		this.counterText.text = $"{used}/{this.container.GetLimit()}";
	}

	/*
	The opened block's name in the player's language. A block shares its item's translation (item.<codename>.name), since
	blocks and their items have the same codename; block.<codename>.name translates a block whose name differs from its item's
	*/
	private string GetVoxelName(ushort block){
		string codename, name;

		if(block <= ushort.MaxValue/2){
			codename = VoxelLoader.GetBlock(block).codename;
			name = VoxelLoader.GetBlock(block).name;
		}
		else{
			codename = VoxelLoader.GetObject(block).codename;
			name = VoxelLoader.GetObject(block).name;
		}

		return Localization.GetOr("block." + codename + ".name", Localization.GetOr("item." + codename + ".name", name));
	}


	// A change sent to the Server, kept until it's answered
	private class PendingOp{
		public ushort opID;
		public ContainerKey key;
		public List<ContainerOpEntry> entries;

		public PendingOp(ushort opID, ContainerKey key, List<ContainerOpEntry> entries){
			this.opID = opID;
			this.key = key;
			this.entries = entries;
		}

		public bool TryGetEntry(ushort slot, out ContainerOpEntry entry){
			for(int i=0; i < this.entries.Count; i++){
				if(this.entries[i].slot == slot){
					entry = this.entries[i];
					return true;
				}
			}

			entry = default(ContainerOpEntry);
			return false;
		}
	}
}
