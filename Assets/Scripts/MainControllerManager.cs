using System.Collections;
using System.Collections.Generic;
using UnityEngine.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class MainControllerManager : MonoBehaviour {
	// Public passed variables
	public float movementX = 0f;
	public float movementZ = 0f;
	public bool jumping = false;
	public float mouseX = 0f;
	public float mouseY = 0f;

    public bool gravityHack = false;
    public bool freecam = false;
    private bool HUDActive = true;

    // Static
    public static bool shifting = false;
    public static bool inventory = false;
    public static bool ctrl = false;
    public static bool aiming = false; // The Use key is held. Shows where a throw lands (ThrowAimLine)
    public static bool serialMining = false; // Its key is held. The Server decides if the player can use it (SerialMining)

    // Player State
    public static bool InUI = false;

    // Unity Reference
    public GameObject mainHUD;
    public PlayerHotbarHandler hotbarHandler;
    public GameObject inventoryGUI;
    public PlayerInventoryManager playerInventoryManager;
    public GameObject hotbar;
    public PlayerRaycast raycast;
    public Transform playerCamera;
    public ChunkLoader cl;
    public PlayerMovement playerMovement;
    public PlayerActionController playerActionController;


    // Locks
    private bool LOCK_MOUSE1 = false;
    private bool LOCK_MOUSE2 = false;
    private bool LOCK_INTERACT = false;
    private bool LOCK_DROP = false;
    private bool leaving = false; // Leaving the world, waiting for the frame of the world screenshot (see LeaveWorld)
    public static bool DEBUG = false;
    private bool typing = false; // The player is writing in a text field of the journal
    private bool inputOwed = false; // Typing turned the player's input off, and it must be given back
    private bool inGameMenu = false; // The menu of Esc is open: the player stands still and the journal can't open
    private static readonly byte EQUIPMENT_INVENTORY_CODE = 3; // Position of the equipment in PlayerInventoryManager's inventories

    // Movement keys being held, kept while the player stands still so walking goes on when the menu of Esc closes
    private Vector2 heldMovement = Vector2.zero;
    private bool heldJump = false;
    private bool heldShifting = false;

    // Every Game session starts with no UI open, even if the last one was left with an open UI or a held key
    void Awake(){
        ResetSessionState();
        ApplyKeys();
    }

    // Uses the keys of Options > Controls
    public void ApplyKeys(){
        PlayerInput input = GetComponent<PlayerInput>();

        KeyBinds.Apply(input);
        this.cl.gameMenu.SetCloseAction(input.actions.FindAction("CloseUI", throwIfNotFound:true));
    }

    void OnEnable(){
        AdminConsole.onToggled += OnAdminConsoleToggled;
    }

    void OnDisable(){
        AdminConsole.onToggled -= OnAdminConsoleToggled;
    }

    // The Admin Console deactivates the PlayerInput while open. Keys held meanwhile are released here
    private void OnAdminConsoleToggled(bool open){
        if(open)
            ReleaseHeldInputs();
    }

    public void ReleaseHeldInputs(){
        this.heldMovement = Vector2.zero;
        this.heldJump = false;
        this.heldShifting = false;
        this.mouseX = 0f;
        this.mouseY = 0f;
        MainControllerManager.ctrl = false;
        MainControllerManager.aiming = false;
        MainControllerManager.serialMining = false;
        ApplyHeldInputs();
    }

    private void ApplyHeldInputs(){
        this.movementX = this.inGameMenu ? 0f : this.heldMovement.x;
        this.movementZ = this.inGameMenu ? 0f : this.heldMovement.y;
        this.jumping = !this.inGameMenu && this.heldJump;
        MainControllerManager.shifting = !this.inGameMenu && this.heldShifting;
    }

    // The menu of Esc opened or closed (see GameMenu, which also deals with the cursor)
    public void SetGameMenu(bool open){
        this.inGameMenu = open;
        MainControllerManager.InUI = open;
        ApplyHeldInputs();
    }

    // Turns every key and button of the player off or on. Keys held meanwhile are released, and the ones still held are read again when it's turned on
    public void SetInputActive(bool active){
        PlayerInput input = GetComponent<PlayerInput>();

        if(input.inputIsActive == active)
            return;

        if(active)
            input.ActivateInput();
        else{
            input.DeactivateInput();
            ReleaseHeldInputs();
        }
    }

    // A text field of the journal has the keyboard, or lost it. The keys would also walk, drop items and close the journal, so they're off until then
    public void SetTyping(bool typing){
        this.typing = typing;
    }

    public bool IsTyping(){return this.typing;}

    // The Admin Console and the death screen also turn the input off, and turn it on again by themselves. It isn't changed under them
    private void UpdateTyping(){
        if(AdminConsole.IsOpen() || (this.cl.playerDeathHandler != null && this.cl.playerDeathHandler.IsDead()))
            return;

        if(this.typing){
            this.inputOwed = true;
            SetInputActive(false);
        }
        else if(this.inputOwed){
            this.inputOwed = false;
            SetInputActive(true);
        }
    }

    // Hides the HUD behind something that covers it, and shows it again unless the player had hidden it
    public void SetHUDHidden(bool hidden){
        this.mainHUD.SetActive(!hidden && this.HUDActive);
    }

    // Shows the HUD even if the player had hidden it
    public void ShowHUD(){
        this.HUDActive = true;
        this.mainHUD.SetActive(true);
    }

    public bool IsLeaving(){return this.leaving;}

    public void Update(){
        LOCK_DROP = false;
        LOCK_INTERACT = false;
        LOCK_MOUSE2 = false;
        LOCK_MOUSE1 = false;
        UpdateTyping();
    }

    // Static input and UI state outlives scenes, so it's reset when a session ends (ChunkLoader.Cleanup) and when one starts
    public static void ResetSessionState(){
        MainControllerManager.InUI = false;
        MainControllerManager.shifting = false;
        MainControllerManager.ctrl = false;
        MainControllerManager.aiming = false;
        MainControllerManager.serialMining = false;
        MainControllerManager.inventory = false;
    }

	/*
	Actions that are held (Jump, Shifting, Ctrl and SerialMining) are Value actions in PlayerControls, which send a message when they're pressed and another when
	they're released. With two keys, that is when the first one goes down and the last one goes up
	Secondary Action (Use) is a Button that also sends both (Press with behavior=2), and only acts when it's pressed
	*/
    public void OnJump(InputValue val){
        this.heldJump = val.isPressed;
        ApplyHeldInputs();
    }

    // Mouse Camera Look
    public void OnMouseLook(InputValue val){
        mouseX = val.Get<Vector2>().x;
        mouseY = val.Get<Vector2>().y;
    }

    public void OnMovement(InputValue val){
        this.heldMovement = val.Get<Vector2>();
        ApplyHeldInputs();
    }

    public void OnPrimaryAction(){
    	if(!MainControllerManager.InUI && !LOCK_MOUSE1){
            // Swings mine: a swing that hits no entity damages the voxel of the crosshair (AN_AttackHitBehaviour)
            playerActionController.RegisterPrimaryAction();
            RunSelectedAction();
            LOCK_MOUSE1 = true;
        }
    }

    // What the selected action of the action hotbar does by itself, like throwing its item
    private void RunSelectedAction(){
        EntityAction action;

        if(PlayerHotbarHandler.IS_NORMAL_HOTBAR || PlayerHotbarHandler.IS_SWITCHING)
            return;

        action = this.hotbarHandler.GetSlotStack() as EntityAction;

        if(action != null)
            action.OnPrimaryPlayer(this.cl, action.GetItemStack(this.playerInventoryManager), Configurations.accountID);
    }

    public void OnSecondaryAction(InputValue val){
        MainControllerManager.aiming = val.isPressed;

        if(!val.isPressed)
            return;

    	if(!MainControllerManager.InUI && !LOCK_MOUSE2){
            raycast.UseItem();
            LOCK_MOUSE2 = true;
        }
    }

    public void OnSheathe(){
        if(!MainControllerManager.InUI){
            if(!this.playerActionController.HasRestriction(PlayerActionRestriction.SHEATHE) && !this.playerActionController.HasRestriction(PlayerActionRestriction.STUNNED) && !PlayerHotbarHandler.IS_SWITCHING){
                this.hotbarHandler.SwitchHotbars();
            }
        }
    }

    public void OnInteract(){
        if(!MainControllerManager.InUI && !LOCK_INTERACT){
            raycast.Interact();
            LOCK_INTERACT = true;
        }
    }

    // Test keys only work in Debug Mode
    public void OnToggleGravity(){
        if(!Configurations.DEBUG_MODE)
            return;

        gravityHack = !gravityHack;
    }

    public void OnPrefabRead(){
        if(Configurations.DEBUG_MODE)
            raycast.PrefabRead(true);
    }

    public void OnPrefabReadAir(){
        if(Configurations.DEBUG_MODE)
            raycast.PrefabRead(false);
    }

    public void OnToggleFreeCam(){
        if(!Configurations.DEBUG_MODE)
            return;

        freecam = !freecam;

        if(freecam)
            this.playerMovement.ChangeMoveset(Moveset.FREECAM);
        else
            this.playerMovement.ChangeMoveset(Moveset.NORMAL);
    }

    public void OnShifting(InputValue val){
        this.heldShifting = val.isPressed;
        ApplyHeldInputs();
    }

    // Numpad 0, in Debug Mode. Players leave with the Quit of GameMenu
    public void OnLeaveWorld(){
        if(Configurations.DEBUG_MODE)
            Leave();
    }

    // Leaves the world and goes back to the Main Menu
    public void Leave(){
        if(this.leaving)
            return;

        this.leaving = true;
        StartCoroutine(LeaveWorld());
    }

    /*
    The world screenshot is taken from the frame the player actually saw, captured once it's fully drawn (see PlayerRaycast.SaveWorldScreenshot).
    A camera rendered by hand misses whatever is queued for the frame's cameras, like the grass of the FoliageRenderer,
    which is only queued later in the frame than input runs. So the UI is hidden first and the capture waits for the end of the frame
    */
    private IEnumerator LeaveWorld(){
        if(World.isClient){
            this.raycast.HideGameUI();
            this.cl.gameMenu.Hide();

            yield return new WaitForEndOfFrame();

            // Disconnected during the frame (the session was already cleaned up)
            if(this.cl == null)
                yield break;

            Texture2D frame = ScreenCapture.CaptureScreenshotAsTexture();
            this.raycast.SaveWorldScreenshot(frame);
            Destroy(frame);
        }

        this.cl.Cleanup();
        DebugCube.Clear();
        SceneManager.LoadScene("Blank");
    }

    // Numpad 1, in Debug Mode: replaces the player inventory with a test kit
    public void OnDebugKey2(){
        if(Configurations.DEBUG_MODE)
            GiveTestInventory();
    }

    /*
    DEBUG: replaces the player inventory with a test kit (weapons, tools, torches, stone and chests in the hotbar)
    The new inventory is sent to the Server like any other inventory change
    */
    public void GiveTestInventory(){
        if(MainControllerManager.InUI)
            return;

        byte actionHotbarID = InventoryLoader.GetActionInventoryID("ACTION_HOTBAR");
        byte hotbarID = InventoryLoader.GetInventoryID("HOTBAR");
        byte playerID = InventoryLoader.GetInventoryID("PLAYER");
        byte equipmentID = InventoryLoader.GetInventoryID("EQUIPMENT");
        byte[] buffer = new byte[4096];
        List<ItemStack> previousEquipment = new List<ItemStack>();
        int length = 0;

        for(ushort i=0; i < InventoryLoader.GetInventorySize(equipmentID); i++)
            previousEquipment.Add(this.playerInventoryManager.GetItemStack(EQUIPMENT_INVENTORY_CODE, i));

        // Action Hotbar
        buffer[length++] = actionHotbarID;
        length += new ActionInventorySlot(ActionLoader.GetID("BASE_EquipmentAttack"), false, 0, 0, 0, 0, actionHotbarID, 0).SaveToBuffer(buffer, length);

        for(int i=1; i < InventoryLoader.GetInventorySize(actionHotbarID); i++)
            length += EmptyPlayerInventorySlot.WriteBlank(buffer, length);

        // Hotbar
        buffer[length++] = hotbarID;
        length += EmptyPlayerInventorySlot.WriteBlank(buffer, length);
        length += new WeaponPlayerInventorySlot(ItemLoader.GetID("BASE_Bastard_Sword"), 1000, 0, EnchantmentType.NONE, hotbarID, 1).SaveToBuffer(buffer, length);
        length += new WeaponPlayerInventorySlot(ItemLoader.GetID("BASE_Iron_Pickaxe"), 1000, 0, EnchantmentType.NONE, hotbarID, 2).SaveToBuffer(buffer, length);
        length += new SubWeaponPlayerInventorySlot(ItemLoader.GetID("BASE_Torch"), 0, 50, hotbarID, 3).SaveToBuffer(buffer, length);
        length += new ItemPlayerInventorySlot(ItemLoader.GetID("BASE_Stone"), 50, hotbarID, 4).SaveToBuffer(buffer, length);
        length += new ItemPlayerInventorySlot(ItemLoader.GetID("BASE_Chest"), 50, hotbarID, 5).SaveToBuffer(buffer, length);

        for(int i=6; i < InventoryLoader.GetInventorySize(hotbarID); i++)
            length += EmptyPlayerInventorySlot.WriteBlank(buffer, length);

        // Bag
        buffer[length++] = playerID;

        for(int i=0; i < InventoryLoader.GetInventorySize(playerID); i++)
            length += EmptyPlayerInventorySlot.WriteBlank(buffer, length);

        // Equipment
        buffer[length++] = equipmentID;

        for(int i=0; i < InventoryLoader.GetInventorySize(equipmentID); i++)
            length += EmptyPlayerInventorySlot.WriteBlank(buffer, length);

        // Applied like an inventory received from the Server
        this.playerInventoryManager.LoadFromBytes(buffer, 0, length);
        this.hotbarHandler.SetHotbars(this.playerInventoryManager.GetMainInventory(), this.playerInventoryManager.GetActionInventory());

        this.playerInventoryManager.SendInventoryDataToServer();

        for(int i=0; i < previousEquipment.Count; i++){
            if(previousEquipment[i] != null)
                this.playerInventoryManager.SendEquipDataToServer(EQUIPMENT_INVENTORY_CODE, previousEquipment[i], null);
        }
    }

    public void OnToggleHUD(){
        if(MainControllerManager.InUI)
            return;

        this.HUDActive = !this.HUDActive;
        this.mainHUD.SetActive(this.HUDActive);
    }

    public void OnScroll1(){
        if(MainControllerManager.InUI)
            return;
        hotbarHandler.Scroll1();
    }
    public void OnScroll2(){
        if(MainControllerManager.InUI)
            return;
        hotbarHandler.Scroll2();
    }
    public void OnScroll3(){
        if(MainControllerManager.InUI)
            return;
        hotbarHandler.Scroll3();
    }
    public void OnScroll4(){
        if(MainControllerManager.InUI)
            return;
        hotbarHandler.Scroll4();
    }
    public void OnScroll5(){
        if(MainControllerManager.InUI)
            return;
        hotbarHandler.Scroll5();
    }
    public void OnScroll6(){
        if(MainControllerManager.InUI)
            return;
        hotbarHandler.Scroll6();
    }
    public void OnScroll7(){
        if(MainControllerManager.InUI)
            return;
        hotbarHandler.Scroll7();
    }
    public void OnScroll8(){
        if(MainControllerManager.InUI)
            return;
        hotbarHandler.Scroll8();
    }
    public void OnScroll9(){
        if(MainControllerManager.InUI)
            return;
        hotbarHandler.Scroll9();
    }
    public void OnNextSlot(){
        if(MainControllerManager.InUI)
            return;
        hotbarHandler.MouseScroll(-1);
    }
    public void OnPreviousSlot(){
        if(MainControllerManager.InUI)
            return;
        hotbarHandler.MouseScroll(1);
    }
    // Each one opens and closes the journal on its own section. With another section open, they switch to theirs
    public void OnOpenInventory(){ToggleJournal(JournalSection.INVENTORY);}
    public void OnOpenCrafting(){ToggleJournal(JournalSection.CRAFTING);}
    public void OnOpenCharacter(){ToggleJournal(JournalSection.CHARACTER);}
    public void OnOpenSkills(){ToggleJournal(JournalSection.SKILLS);}

    private void ToggleJournal(JournalSection section){
        if(this.inGameMenu)
            return;

        if(!MainControllerManager.InUI){
            OpenUI();
            this.playerInventoryManager.ShowSection(section);
        }
        else if(this.playerInventoryManager.GetSection() == section)
            CloseUI();
        else
            this.playerInventoryManager.ShowSection(section);
    }

    private void OpenUI(){
        this.inventoryGUI.SetActive(true);
        MainControllerManager.InUI = true;
        this.playerInventoryManager.ReloadInventory();
        this.playerInventoryManager.ResetSelection();
        MouseLook.ToggleMouseCursor(true);

        this.HUDActive = false;
        this.mainHUD.SetActive(this.HUDActive);
    }

    // Closes the inventory and the container being looked at, if they're open. The Close key calls it through GameMenu
    public void CloseUI(){
        if(!MainControllerManager.InUI || this.inGameMenu)
            return;

        // Closing the inventory also closes the container being looked at
        if(this.playerInventoryManager.containerManager != null)
            this.playerInventoryManager.containerManager.Close(notifyServer:true);

        this.inventoryGUI.SetActive(false);
        MainControllerManager.InUI = false;

        this.playerInventoryManager.ResetSelection();

        MouseLook.ToggleMouseCursor(false);

        this.HUDActive = true;
        this.mainHUD.SetActive(this.HUDActive);
        hotbarHandler.DrawHotbar();
    }

    // Opens the inventory with the container panel, after the Server sent the contents of a container the player interacted with
    // If the inventory was already open, the held stack is kept
    public void OpenContainer(){
        // It was opened right after interacting, before the Server answered
        this.cl.gameMenu.Close();

        if(!MainControllerManager.InUI)
            OpenUI();

        this.playerInventoryManager.SetContainerMode(true);
    }

    public void OnCtrl(InputValue val){
        MainControllerManager.ctrl = val.isPressed;
    }

    // Sent with every swing that lands while it's held (AN_AttackHitBehaviour)
    public void OnSerialMining(InputValue val){
        MainControllerManager.serialMining = val.isPressed;
    }

    // Drops from the picked slot of the hotbar, or from the slot under the cursor in the journal. Holding Ctrl drops the whole stack
    public void OnDrop(){
        if(LOCK_DROP || this.inGameMenu)
            return;

        if(MainControllerManager.InUI){
            LOCK_DROP = true;
            this.playerInventoryManager.DropHovered(MainControllerManager.ctrl);
            return;
        }

        if(!PlayerHotbarHandler.IS_NORMAL_HOTBAR || PlayerHotbarHandler.IS_SWITCHING)
            return;

        LOCK_DROP = true;

        if(hotbarHandler.hotbar.GetSlot(PlayerHotbarHandler.hotbarSlot) == null)
            return;

        Item item = hotbarHandler.hotbar.GetSlot(PlayerHotbarHandler.hotbarSlot).GetItem();
        ItemStack its;
        byte amount;

        if(!MainControllerManager.ctrl){
            amount = 1;
            playerInventoryManager.SubToCounter(hotbarHandler.hotbar.GetSlot(PlayerHotbarHandler.hotbarSlot).GetID(), amount);

            if(hotbarHandler.hotbar.GetSlot(PlayerHotbarHandler.hotbarSlot).Decrement()){
                playerInventoryManager.SetNull(1, PlayerHotbarHandler.hotbarSlot);
            }
            else{
                hotbarHandler.DrawHotbarSlot(PlayerHotbarHandler.hotbarSlot);
            }

            its = new ItemStack(item, amount);
            hotbarHandler.DrawActionHotbar();
        }
        else{
            amount = hotbarHandler.hotbar.GetSlot(PlayerHotbarHandler.hotbarSlot).GetAmount();
            playerInventoryManager.SubToCounter(hotbarHandler.hotbar.GetSlot(PlayerHotbarHandler.hotbarSlot).GetID(), amount);
            playerInventoryManager.SetNull(1, PlayerHotbarHandler.hotbarSlot);

            its = new ItemStack(item, amount);
            hotbarHandler.DrawActionHotbar();
        }

        playerInventoryManager.SendInventoryDataToServer();

        DropItem(its, (byte)(PlayerHotbarHandler.hotbarSlot + InventoryLoader.GetInventorySize("ACTION_HOTBAR")));
    }

    public void DropItem(ItemStack its, byte hotbarSlot){
        Vector3 force = this.playerCamera.forward / 5f;
        Vector3 origin = WorldOrigin.ToAbsolute(this.playerCamera.position);

        NetMessage message = new NetMessage(NetCode.DROPITEM);
        message.DropItem(origin.x, origin.y, origin.z, force.x, force.y, force.z, its, hotbarSlot);       
        this.cl.client.Send(message);

        if(hotbarSlot != byte.MaxValue){
            hotbarSlot = (byte)(hotbarSlot - InventoryLoader.GetInventorySize("ACTION_HOTBAR"));
            hotbarHandler.DrawHotbarSlot(hotbarSlot);
            hotbarHandler.playerInventoryManager.DrawSlot(1, hotbarSlot);
        }
    }
    public void DropItem(ItemStack its){DropItem(its, byte.MaxValue);}
}
