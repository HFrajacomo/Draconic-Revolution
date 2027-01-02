using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class PlayerHotbarHandler : MonoBehaviour
{
	// Unity Reference
	public ChunkLoader cl;

	// Animation
	public Animator animator;
	public static bool IS_SWITCHING = false;
	public static bool IS_NORMAL_HOTBAR = true;
	private float animationTime = 0.25f;
	private static readonly string TO_NORMAL_STATE = "HotbarSwitch-AttackToNormal";
	private static readonly string TO_ATTACK_STATE = "HotbarSwitch-NormalToAttack";
	// The switch happened while the HUD was hidden, so the hotbars must be placed once it's shown again
	private bool hotbarPoseOutdated = false;

	// Inventory
	public Inventory hotbar = InventoryLoader.GetInventory("HOTBAR");
	public ActionInventory actionHotbar = InventoryLoader.GetActionInventory("ACTION_HOTBAR");

	// UI
	public Image hotbarImage;
	public Image attackHotbarImage;
	public Image[] hotbarIcon;
	public Image[] attackHotbarIcon;
	public TextMeshProUGUI[] hotbarText;
	public TextMeshProUGUI[] attackHotbarText;
	public RectTransform hotbar_selected;
	public RectTransform attackHotbar_selected;
	public PlayerInventoryManager playerInventoryManager;

	// What each slot of the item hotbar shows, so it's only drawn again when that changes
	private int[] drawnItems;
	private int[] drawnAmounts;
	private uint[] drawnWears;
	private static readonly int NOT_DRAWN = -2;
	private static readonly int EMPTY_SLOT = -1;

	public Material hotbarMaterial;
	public Material actionMaterial;

	// Constant colors
	private readonly Color HIDDEN = new Color(.7f, .7f, .7f, .7f);
	private readonly Color TRANSPARENT = new Color(1f, 1f, 1f, 0f);
	private readonly Color WHITE = new Color(1f, 1f, 1f, 1f);

	// Pictures of the UI theme: both bars and the frame of the selected slot
	private static readonly string HOTBAR_SPRITE = "hotbar";
	private static readonly string ACTION_HOTBAR_SPRITE = "hotbar_action";
	private static readonly string SELECTED_SPRITE = "hotbar_selected";
	private static readonly string ACTION_SELECTED_SPRITE = "hotbar_action_selected";

	// Slots are drawn in the bar's picture, 96 units wide and 108 apart. Icons fill the slot up to its 8 unit frame
	private static readonly int SLOT_DISTANCE = 108;
	private static readonly int FIRST_SLOT_X = -432;
	private static readonly float ICON_SIZE = 80f;

	// Hotbar
	public static byte hotbarSlot = 0;
	public static byte attackHotbarSlot = 0;
	private static ClickableSlot previousSlot = null;
	private static bool IS_HOLD_PENDING = false;

	private static bool STARTED = false;
	private static float HOTBAR_SELECTION_CHANGE_DOWNTIME = 0.08f;
	private static bool HOTBAR_SELECTED_VALID = false;
	private static float HOTBAR_SELECTION_TIME = 0f;
	private static byte LAST_HOTBAR_SENT = 9;
	private static byte LAST_ATTACK_HOTBAR_SENT = 9;



	// Start is called before the first frame update
	void Start()
	{
		ResetSessionState();

		foreach(Image img in hotbarIcon){
			img.material = Instantiate(this.hotbarMaterial);
		}

		foreach(Image img in attackHotbarIcon){
			img.material = Instantiate(this.actionMaterial);
		}

		this.animator.keepAnimatorStateOnDisable = true;
		InitiateHotbar();
		// The new materials have no pictures yet, and an inventory may have been drawn on the old ones
		ForgetDrawnSlots();
		this.DrawHotbar();
	}

	void Update(){
		RefreshItemEffects();
		ApplyOutdatedHotbarPose();

		if(PlayerHotbarHandler.HOTBAR_SELECTED_VALID){
			PlayerHotbarHandler.HOTBAR_SELECTION_TIME += Time.deltaTime;

			if(PlayerHotbarHandler.HOTBAR_SELECTION_TIME >= PlayerHotbarHandler.HOTBAR_SELECTION_CHANGE_DOWNTIME){
				SendHotbarInfoToServer();
				PlayerHotbarHandler.HOTBAR_SELECTED_VALID = false;
				PlayerHotbarHandler.HOTBAR_SELECTION_TIME = 0f;
			}
		}
	}

	void OnDisable(){
		PlayerHotbarHandler.STARTED = false;
		PlayerHotbarHandler.HOTBAR_SELECTED_VALID = false;
		PlayerHotbarHandler.HOTBAR_SELECTION_TIME = 0f;
	}

	/*
	Players always join a world with the Normal Hotbar selected
	Must run before the CharacterSheet is received, since this object is only activated after the world is drawn
	*/
	public static void ResetSessionState(){
		IS_SWITCHING = false;
		IS_NORMAL_HOTBAR = true;
		previousSlot = null;
		IS_HOLD_PENDING = false;
	}

	public void SwitchHotbars(){
		IS_NORMAL_HOTBAR = !IS_NORMAL_HOTBAR;
		IS_SWITCHING = true;

		SendHotbarInfoToServer();
		StartCoroutine(SwitchCoroutine());
	}
	/*
	Hold/Unhold events of the switch are handled by RefreshItemEffects
		The Animator is in the HUD, which may be hidden (HUD toggle). An inactive Animator can't play, so the switch is shown once the HUD is visible
	*/
	private IEnumerator SwitchCoroutine(){
		if(this.animator.isActiveAndEnabled){
			this.animator.Play(GetSwitchState());
			this.hotbarPoseOutdated = false;
		}
		else{
			this.hotbarPoseOutdated = true;
		}

		yield return new WaitForSeconds(this.animationTime/2);

		if(IS_NORMAL_HOTBAR){
			SetHotbarParameterToHidden(false);
		}
		else{
			SetHotbarParameterToHidden(true);
		}

		yield return new WaitForSeconds(this.animationTime/2);

		IS_SWITCHING = false;
	}

	private string GetSwitchState(){return IS_NORMAL_HOTBAR ? TO_NORMAL_STATE : TO_ATTACK_STATE;}

	// Jumps to the end of the last switch, placing the hotbars as if it had played while the HUD was hidden
	private void ApplyOutdatedHotbarPose(){
		if(!this.hotbarPoseOutdated || !this.animator.isActiveAndEnabled)
			return;

		this.animator.Play(GetSwitchState(), 0, 1f);
		this.hotbarPoseOutdated = false;
	}

	/*
	Checks if the current slot selected has a different item from the last and runs the Unhold/Hold events
		This is the single place where hotbar Hold/Unhold events are dispatched
		Item OnHold is deferred while a Sheathe animation is pending, so that the animation's events (e.g. removing the weapon's light) resolve first
		If the slot changes before a deferred OnHold runs, its OnUnhold is skipped
	*/
	public void RefreshItemEffects(){
		ClickableSlot current = GetSlotStack();

		if(!ClickableSlot.IsEqual(current, previousSlot)){
			if(previousSlot != null && !IS_HOLD_PENDING)
				RunUnholdEvent(previousSlot);

			previousSlot = current;
			IS_HOLD_PENDING = current != null;
		}

		if(IS_HOLD_PENDING && CanRunHoldEvent(previousSlot)){
			IS_HOLD_PENDING = false;
			RunHoldEvent(previousSlot);
		}
	}

	private bool CanRunHoldEvent(ClickableSlot slot){
		if(!slot.IsItemStack())
			return true;

		return !this.cl.playerActionController.IsSheathePending();
	}

	private void RunHoldEvent(ClickableSlot slot){
		if(slot.IsItemStack())
			((ItemStack)slot).GetItem().OnHoldPlayer(this.cl, (ItemStack)slot, Configurations.accountID);
		else
			((EntityAction)slot).OnHoldPlayer(this.cl, ((EntityAction)slot).GetItemStack(playerInventoryManager), Configurations.accountID);
	}

	private void RunUnholdEvent(ClickableSlot slot){
		if(slot.IsItemStack())
			((ItemStack)slot).GetItem().OnUnholdPlayer(this.cl, (ItemStack)slot, Configurations.accountID);
		else
			((EntityAction)slot).OnUnholdPlayer(this.cl, ((EntityAction)slot).GetItemStack(playerInventoryManager), Configurations.accountID);
	}

	// Sets both hotbars and draws them once
	public void SetHotbars(Inventory hotbar, ActionInventory actionHotbar){
		this.hotbar = hotbar;
		this.actionHotbar = actionHotbar;
		this.DrawHotbar();
	}

	// Selects a new item in hotbar
	public void Scroll1(){ChangeSlot(0);}
	public void Scroll2(){ChangeSlot(1);}
	public void Scroll3(){ChangeSlot(2);}
	public void Scroll4(){ChangeSlot(3);}
	public void Scroll5(){ChangeSlot(4);}
	public void Scroll6(){ChangeSlot(5);}
	public void Scroll7(){ChangeSlot(6);}
	public void Scroll8(){ChangeSlot(7);}
	public void Scroll9(){ChangeSlot(8);}
	public void MouseScroll(int val){
		if(PlayerHotbarHandler.IS_NORMAL_HOTBAR){
			if(val < 0){
				if(PlayerHotbarHandler.hotbarSlot == 8)
					ChangeSlot(0);
				else
					ChangeSlot((byte)(PlayerHotbarHandler.hotbarSlot + 1));
			}
			else if(val > 0){
				if(PlayerHotbarHandler.hotbarSlot == 0)
					ChangeSlot(8);
				else
					ChangeSlot((byte)(PlayerHotbarHandler.hotbarSlot - 1));
			}
		}
		else{
			if(val < 0){
				if(PlayerHotbarHandler.attackHotbarSlot == 8)
					ChangeSlot(0);
				else
					ChangeSlot((byte)(PlayerHotbarHandler.attackHotbarSlot + 1));
			}
			else if(val > 0){
				if(PlayerHotbarHandler.attackHotbarSlot == 0)
					ChangeSlot(8);
				else
					ChangeSlot((byte)(PlayerHotbarHandler.attackHotbarSlot - 1));
			}
		}
		
		TriggerHotbarDelay();
	}
	private void ChangeSlot(byte newSlot){
		if(PlayerHotbarHandler.IS_SWITCHING)
			return;
		// Check if already on the requested slot
		if(PlayerHotbarHandler.IS_NORMAL_HOTBAR && PlayerHotbarHandler.hotbarSlot == newSlot)
			return;
		if(!PlayerHotbarHandler.IS_NORMAL_HOTBAR && PlayerHotbarHandler.attackHotbarSlot == newSlot)
			return;

		// Hold/Unhold events are run by RefreshItemEffects
		if(PlayerHotbarHandler.IS_NORMAL_HOTBAR){
			PlayerHotbarHandler.hotbarSlot = newSlot;
			this.hotbar_selected.anchoredPosition = new Vector2(GetSelectionX(newSlot), 48);
		}
		else{
			PlayerHotbarHandler.attackHotbarSlot = newSlot;
			this.attackHotbar_selected.anchoredPosition = new Vector2(GetSelectionX(newSlot), 48);
		}

		TriggerHotbarDelay();
	}

	// Scrolls to a given slot. Only works once when receiving Player Character information to set the hotbar position
	public void ScrollToNormalSlot(byte slot){
		if(!PlayerHotbarHandler.STARTED){
			PlayerHotbarHandler.hotbarSlot = slot;
			this.hotbar_selected.anchoredPosition = new Vector2(GetSelectionX(slot), 48);
			
			SendHotbarInfoToServer();
			PlayerHotbarHandler.STARTED = true;
		}
	}

	public void ScrollToActionSlot(byte slot){
		if(!PlayerHotbarHandler.STARTED){
			PlayerHotbarHandler.attackHotbarSlot = slot;
			this.attackHotbar_selected.anchoredPosition = new Vector2(GetSelectionX(slot), 48);
			
			SendHotbarInfoToServer();
			PlayerHotbarHandler.STARTED = true;
		}
	}

	private void TriggerHotbarDelay(){
		PlayerHotbarHandler.HOTBAR_SELECTION_TIME = 0f;
		PlayerHotbarHandler.HOTBAR_SELECTED_VALID = true;
	}

	// Returns the ItemStack selected in hotbar
	public ClickableSlot GetSlotStack(){
		if(PlayerHotbarHandler.IS_NORMAL_HOTBAR){
			if(PlayerHotbarHandler.hotbarSlot == 9)
				return null;

			return (ItemStack)hotbar.GetSlot(PlayerHotbarHandler.hotbarSlot);
		}
		else{
			if(PlayerHotbarHandler.attackHotbarSlot == 9){

				return null;
			}

			return (EntityAction)actionHotbar.GetPos(PlayerHotbarHandler.attackHotbarSlot);
		}
		
	}

	// Calculates correct X position for the selected hotbar spot
	public int GetSelectionX(int pos){
		return SLOT_DISTANCE*pos + FIRST_SLOT_X;
	}

	private void ForgetDrawnSlots(){
		if(this.drawnItems == null){
			this.drawnItems = new int[this.hotbarIcon.Length];
			this.drawnAmounts = new int[this.hotbarIcon.Length];
			this.drawnWears = new uint[this.hotbarIcon.Length];
		}

		for(int i=0; i < this.drawnItems.Length; i++)
			this.drawnItems[i] = NOT_DRAWN;
	}

	// Draws a hotbar slot, if it doesn't show its item, amount and wear already
	public void DrawHotbarSlot(byte slot){
		ItemStack its = hotbar.GetSlot(slot);
		int id = its == null ? EMPTY_SLOT : its.GetID();
		int amount = its == null ? 0 : its.GetAmount();
		BaseWeapon weapon = its == null ? null : its.GetItem() as BaseWeapon;
		uint wear = weapon == null ? 0 : weapon.wear;

		if(this.drawnItems == null)
			ForgetDrawnSlots();

		if(this.drawnItems[slot] == id && this.drawnAmounts[slot] == amount && this.drawnWears[slot] == wear)
			return;

		this.drawnItems[slot] = id;
		this.drawnAmounts[slot] = amount;
		this.drawnWears[slot] = wear;
		DurabilityBar.Show(hotbarIcon[slot], weapon);

		if(its == null){
			hotbarIcon[slot].material.SetTexture("_Texture", null);
			hotbarIcon[slot].color = TRANSPARENT;
			hotbarText[slot].text = "";
		}
		else{
			hotbarIcon[slot].material.SetTexture("_Texture", ItemLoader.GetSprite(its));
			hotbarIcon[slot].color = WHITE;

			if(its.GetStacksize() > 1)		
				hotbarText[slot].text = its.GetAmount().ToString();
			else
				hotbarText[slot].text = "";
		}
	}

	// Draws an action hotbar slot
	public void DrawActionSlot(byte slot){
		EntityAction ea = actionHotbar.GetPos(slot);
		Texture2D icon, underlay;
		string text;

		if(ea == null){
			attackHotbarIcon[slot].color = TRANSPARENT;
			attackHotbarIcon[slot].material.SetTexture("_ItemIcon", null);
			attackHotbarIcon[slot].material.SetTexture("_Underlay", null);
			attackHotbarText[slot].text = "";
		}
		else{
			ea.OnIconDraw(this.cl, ea.GetItemStack(playerInventoryManager), out underlay, out icon);
			text = ea.OnStackDraw(this.cl, ea.GetItemStack(playerInventoryManager));
			attackHotbarIcon[slot].color = WHITE;
			attackHotbarIcon[slot].material.SetTexture("_ItemIcon", icon);
			attackHotbarIcon[slot].material.SetTexture("_Underlay", underlay);
			attackHotbarText[slot].text = text;
		}

		DurabilityBar.Show(attackHotbarIcon[slot], ea == null ? null : ea.GetShownWeapon(this.cl));
	}

	// Draws only the durability of the weapons used by actions
	public void RefreshActionBars(){
		EntityAction ea;

		for(byte i=0; i < actionHotbar.GetLimit(); i++){
			ea = actionHotbar.GetPos(i);
			DurabilityBar.Show(attackHotbarIcon[i], ea == null ? null : ea.GetShownWeapon(this.cl));
		}
	}

	// Redraws the entire hotbar
	public void DrawHotbar(){
		for(byte i=0; i < hotbar.GetLimit(); i++){
			this.DrawHotbarSlot(i);
			this.DrawActionSlot(i);
		}
	}

	// Redraws the Action hotbar
	public void DrawActionHotbar(){
		for(byte i=0; i < actionHotbar.GetLimit(); i++){
			this.DrawActionSlot(i);
		}
	}

	private void SendHotbarInfoToServer(){
		if(PlayerHotbarHandler.IS_NORMAL_HOTBAR && PlayerHotbarHandler.hotbarSlot == PlayerHotbarHandler.LAST_HOTBAR_SENT)
			return;
		if(!PlayerHotbarHandler.IS_NORMAL_HOTBAR && PlayerHotbarHandler.attackHotbarSlot == PlayerHotbarHandler.LAST_ATTACK_HOTBAR_SENT)
			return;

		NetMessage message = new NetMessage(NetCode.SENDHOTBARPOSITION);
		message.SendHotbarPosition(PlayerHotbarHandler.IS_NORMAL_HOTBAR, (byte)(PlayerHotbarHandler.hotbarSlot + InventoryLoader.GetInventorySize("ACTION_HOTBAR")), PlayerHotbarHandler.attackHotbarSlot);
		this.cl.client.Send(message);
		PlayerHotbarHandler.LAST_HOTBAR_SENT = PlayerHotbarHandler.hotbarSlot;
	}

	// The UI theme changed
	public void RefreshTheme(){
		SetHotbarSprites(this.hotbarImage, HOTBAR_SPRITE, this.hotbar_selected, SELECTED_SPRITE);
		SetHotbarSprites(this.attackHotbarImage, ACTION_HOTBAR_SPRITE, this.attackHotbar_selected, ACTION_SELECTED_SPRITE);
		ForgetDrawnSlots(); // Durability bars have colors of the theme
		DrawHotbar();
	}

	private void InitiateHotbar(){
		DressHotbar(this.hotbarImage, HOTBAR_SPRITE, this.hotbar_selected, SELECTED_SPRITE, hotbarSlot);
		DressHotbar(this.attackHotbarImage, ACTION_HOTBAR_SPRITE, this.attackHotbar_selected, ACTION_SELECTED_SPRITE, attackHotbarSlot);
		PlaceIcons(this.hotbarIcon);
		PlaceIcons(this.attackHotbarIcon);

		foreach(TextMeshProUGUI text in this.hotbarText)
			text.fontSize = JournalArt.AMOUNT_FONT_SIZE;

		SetHotbarParameterToHidden(false);
	}

	// Gives a hotbar the pictures of the player's UI theme. The material is the one that dims the bar while the other one is in use
	private void DressHotbar(Image bar, string barSprite, RectTransform selected, string selectedSprite, byte slot){
		bar.material = Instantiate(this.hotbarMaterial);
		SetHotbarSprites(bar, barSprite, selected, selectedSprite);
		selected.anchoredPosition = new Vector2(GetSelectionX(slot), 48);
	}

	private static void SetHotbarSprites(Image bar, string barSprite, RectTransform selected, string selectedSprite){
		Sprite sprite = UITheme.GetSprite(barSprite);

		if(sprite != null)
			bar.material.SetTexture("_Texture", sprite.texture);

		selected.GetComponent<Image>().sprite = UITheme.GetSprite(selectedSprite);
	}

	// Centers each icon on its slot of the bar's picture. The scene's layout spaces them evenly, but not on whole pixels
	private void PlaceIcons(Image[] icons){
		LayoutGroup layout = icons[0].transform.parent.GetComponent<LayoutGroup>();

		if(layout != null)
			layout.enabled = false;

		for(int i=0; i < icons.Length; i++){
			RectTransform rect = icons[i].rectTransform;

			rect.anchorMin = new Vector2(0.5f, 0.5f);
			rect.anchorMax = new Vector2(0.5f, 0.5f);
			rect.pivot = new Vector2(0.5f, 0.5f);
			rect.sizeDelta = new Vector2(ICON_SIZE, ICON_SIZE);
			rect.anchoredPosition = new Vector2(GetSelectionX(i), 0f);
		}
	}

	private void SetHotbarParameterToHidden(bool normalHotbar){
		if(normalHotbar){
			this.hotbarImage.material.SetFloat("_Hidden", 1f);
			this.attackHotbarImage.material.SetFloat("_Hidden", 0f);

			for(int i=0; i < this.hotbarIcon.Length; i++){
				this.hotbarIcon[i].material.SetFloat("_Hidden", 1f);
				this.hotbarText[i].color = HIDDEN;
				this.attackHotbarIcon[i].material.SetFloat("_Hidden", 0f);
				this.attackHotbarText[i].color = WHITE;
			}
		}
		else{
			this.hotbarImage.material.SetFloat("_Hidden", 0f);
			this.attackHotbarImage.material.SetFloat("_Hidden", 1f);

			for(int i=0; i < this.hotbarIcon.Length; i++){
				this.hotbarIcon[i].material.SetFloat("_Hidden", 0f);
				this.hotbarText[i].color = WHITE;
				this.attackHotbarIcon[i].material.SetFloat("_Hidden", 1f);
				this.attackHotbarText[i].color = HIDDEN;
			}
		}
	}
}
