using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

/*
Tooltip shown next to the cursor while it hovers a slot of an inventory UI (bag, hotbars, equipment, containers and the action hotbar)
	Built in code by PlayerInventoryManager.Init (no scene objects), in the root Canvas of the game UI, with its own Canvas drawn above the inventory
	InventoryButton tells PlayerInventoryManager which slot is hovered. While one is, the slot's item or action is looked up every frame,
		so the tooltip follows clicks, container updates and equipment changes, but its text is only rebuilt when what it shows changes
	Items: the item's name, its ItemTooltipType and, for WEAPON items that are weapons in code, their damage, impact and durability
	Actions: what the action's onTooltip behaviour fills (ActionTooltip): a name (two joined with " & "), its ActionTooltipType and, for
		NORMAL_ATTACK, the damage of the attack with the player's Strength bonus (THROW also shows its range, in blocks). Actions without onTooltip show nothing
	Empty equipment slots: the name of the slot
	Parts of the journal that aren't slots (JournalHoverText) show the text they give instead, wrapped when it's long
	Each line has its own colour. Nothing in it is a raycast target, so it never blocks clicks
*/
public class ItemTooltip : MonoBehaviour {
	// Drawn above the inventory and container panels, below the Admin Console and the death screen
	private static readonly int SORTING_ORDER = 50;

	// Sizes in reference pixels (the Canvas scales from 1920x1080)
	private static readonly float FONT_SIZE = 22f;
	private static readonly string NAME_SIZE = "125%";
	private static readonly float PADDING = 16f; // Border included
	private static readonly float MAX_TEXT_WIDTH = 440f; // Longer lines wrap
	private static readonly Vector2 CURSOR_OFFSET = new Vector2(18f, 18f);
	private static readonly float LINE_SPACING = 4f;

	// Colours
	private static readonly string NAME_COLOR = "#FFFFFF";
	private static readonly string LABEL_COLOR = "#9A9A9A";
	public static readonly string DESCRIPTION_COLOR = "#D8CFC4";
	private static readonly string DAMAGE_COLOR = "#FF5A5A";
	private static readonly string IMPACT_COLOR = "#FFA040";
	private static readonly string RANGE_COLOR = "#7FC8FF";
	private static readonly string DURABILITY_COLOR = "#8FD694";
	private static readonly string LOW_DURABILITY_COLOR = "#FF3B3B"; // The alert color of some themes is too dark for the tooltip's background

	// Text key and colour of each ItemTooltipType, in the enum's order
	private static readonly string[] TYPE_KEYS = new string[]{"tooltip.type.block", "tooltip.type.material", "tooltip.type.ore", "tooltip.type.weapon", "tooltip.type.carry", "tooltip.type.container"};
	private static readonly string[] TYPE_COLORS = new string[]{
		"#C8A070", // BLOCK: earthy brown
		"#7FC8FF", // MATERIAL: light blue
		"#A8B4C8", // ORE: steel grey-blue
		"#FF7A50", // WEAPON: red-orange
		"#F2D060", // CARRY: warm yellow
		"#5FD3B0"  // CONTAINER: teal
	};

	// Text key and colour of each ActionTooltipType, in the enum's order
	private static readonly string[] ACTION_TYPE_KEYS = new string[]{"tooltip.action.place", "tooltip.action.normal_attack", "tooltip.action.skill", "tooltip.action.throw"};
	private static readonly string[] ACTION_TYPE_COLORS = new string[]{
		"#9ED36A", // PLACE: leafy green
		"#FFB347", // NORMAL_ATTACK: amber
		"#8FC7FF", // SKILL: light blue
		"#E0C9A0"  // THROW: sandy
	};
	// Joins the two names of an action (main hand & off-hand)
	private static readonly string NAME_JOINER = " & ";

	private PlayerInventoryManager manager;
	private RectTransform canvasRect;
	private Canvas rootCanvas;
	private RectTransform box;
	private TextMeshProUGUI text;
	private StringBuilder sb = new StringBuilder();

	// Hovered slot
	private bool hovering;
	private byte hoveredInventory;
	private ushort hoveredSlot;
	private Item shownItem;
	private uint shownWear; // A hovered weapon can lose durability
	private bool showingAction;
	private ActionTooltip shownAction;
	private bool showingText; // An empty slot's name or a hovered text

	// Hovered part of the journal that isn't a slot. null when there's none
	private Object textSource;
	private string hoveredText;


	/*
	Builds the hidden tooltip in the root Canvas of the game UI
		Called from PlayerInventoryManager.Init, maybe while the inventory is inactive, so the Canvas is found through the parents
	*/
	public static ItemTooltip Create(PlayerInventoryManager manager){
		Canvas[] canvases = manager.GetComponentsInParent<Canvas>(true);
		Canvas root = canvases[canvases.Length - 1];
		GameObject go = new GameObject("ItemTooltip", typeof(RectTransform));
		RectTransform rect = (RectTransform)go.transform;
		ItemTooltip tooltip;
		Canvas canvas;

		rect.SetParent(root.transform, false);
		rect.anchorMin = Vector2.zero;
		rect.anchorMax = Vector2.one;
		rect.offsetMin = Vector2.zero;
		rect.offsetMax = Vector2.zero;

		canvas = go.AddComponent<Canvas>();
		canvas.overrideSorting = true;
		canvas.sortingOrder = SORTING_ORDER;

		tooltip = go.AddComponent<ItemTooltip>();
		tooltip.manager = manager;
		tooltip.rootCanvas = root;
		tooltip.canvasRect = (RectTransform)root.transform;
		tooltip.Build(rect, GameFonts.Body());

		return tooltip;
	}

	// The box is the picture; the text is inset by the padding
	private void Build(RectTransform parent, TMP_FontAsset font){
		Image background;

		this.box = JournalArt.CreateRect(parent, "Box");
		this.box.anchorMin = new Vector2(0.5f, 0.5f);
		this.box.anchorMax = new Vector2(0.5f, 0.5f);
		background = this.box.gameObject.AddComponent<Image>();
		background.sprite = JournalArt.GetSprite(JournalArt.TOOLTIP);
		JournalArt.Stretch(background);
		background.raycastTarget = false;

		this.text = JournalArt.CreateRect(this.box, "Text").gameObject.AddComponent<TextMeshProUGUI>();
		JournalArt.Fill(this.text.rectTransform, PADDING);
		if(font != null)
			this.text.font = font;
		this.text.fontSize = FONT_SIZE;
		this.text.richText = true;
		this.text.textWrappingMode = TextWrappingModes.NoWrap;
		this.text.alignment = TextAlignmentOptions.TopLeft;
		this.text.lineSpacing = LINE_SPACING;
		this.text.raycastTarget = false;

		this.box.gameObject.SetActive(false);
	}

	// A name and, under it, a description, in the tooltip's style. For SetHoveredText and empty slots
	public static string BuildText(string name, string description=null){
		string output = "<size=" + NAME_SIZE + "><color=" + NAME_COLOR + "><noparse>" + name + "</noparse></color></size>";

		if(string.IsNullOrEmpty(description))
			return output;

		return output + "\n<color=" + DESCRIPTION_COLOR + ">" + description + "</color>";
	}

	// An item, its type and its stats and, under them, a description. Also for slots that aren't in an inventory (JournalItemSlot)
	public static string BuildText(Item item, string description=null){
		StringBuilder sb = new StringBuilder();
		ItemTooltipType type = item.GetTooltipType();

		sb.Append("<size=").Append(NAME_SIZE).Append("><color=").Append(NAME_COLOR).Append("><noparse>").Append(item.GetDisplayName()).Append("</noparse></color></size>");
		sb.Append("\n<color=").Append(TYPE_COLORS[(int)type]).Append(">").Append(GetTypeName(item)).Append("</color>");

		if(type == ItemTooltipType.WEAPON && item is BaseWeapon weapon){
			AppendStat(sb, "tooltip.damage", DAMAGE_COLOR, weapon.damage);
			AppendStat(sb, "tooltip.impact", IMPACT_COLOR, weapon.impact);

			if(weapon.WearsOut())
				AppendStat(sb, "tooltip.durability", weapon.IsLow() ? LOW_DURABILITY_COLOR : DURABILITY_COLOR,
					weapon.IsBroken() ? Localization.Get("tooltip.broken") : weapon.GetDurability() + " / " + weapon.maxDurability);
		}

		if(!string.IsNullOrEmpty(description))
			sb.Append("\n<color=").Append(DESCRIPTION_COLOR).Append(">").Append(description).Append("</color>");

		return sb.ToString();
	}

	// "Block", "Weapon"... in the player's language
	public static string GetTypeName(Item item){return Localization.Get(TYPE_KEYS[(int)item.GetTooltipType()]);}

	// The cursor entered an item slot
	public void SetHoveredSlot(byte inventoryCode, ushort slot){
		this.textSource = null;
		this.hovering = true;
		this.hoveredInventory = inventoryCode;
		this.hoveredSlot = slot;
		ForgetShown();
		Refresh();
	}

	// The cursor left an item slot. Ignored when it already entered another one
	public void ClearHoveredSlot(byte inventoryCode, ushort slot){
		if(!this.hovering || this.hoveredInventory != inventoryCode || this.hoveredSlot != slot)
			return;

		Hide();
	}

	// The cursor entered a part of the journal with its own text
	public void SetHoveredText(Object source, string newText){
		this.hovering = false;
		this.textSource = source;
		this.hoveredText = newText;
		ForgetShown();
		Refresh();
	}

	// The cursor left it. Ignored when it already entered something else
	public void ClearHoveredText(Object source){
		if(!ReferenceEquals(this.textSource, source))
			return;

		Hide();
	}

	// Hides it until the cursor enters a slot again (inventory closed, session reset)
	public void Hide(){
		this.hovering = false;
		this.textSource = null;
		ForgetShown();

		if(this.box != null)
			this.box.gameObject.SetActive(false);
	}

	void LateUpdate(){
		if(this.hovering || this.textSource != null)
			Refresh();
	}

	private void Refresh(){
		Item item;
		EntityAction action;
		ActionTooltip actionTooltip;

		// A stack or action is held by the cursor: it would be in the way
		if(this.manager.GetDraggedStack() != null){
			HideBox();
			return;
		}

		if(this.textSource != null){
			ShowText(this.hoveredText);
			FollowCursor();
			return;
		}

		item = this.manager.GetTooltipItem(this.hoveredInventory, this.hoveredSlot);

		if(item != null){
			ShowBox();

			if(item != this.shownItem || GetWear(item) != this.shownWear){
				ForgetShown();
				this.shownItem = item;
				this.shownWear = GetWear(item);
				ApplyText(BuildText(item));
			}
		}
		else{
			action = this.manager.GetTooltipAction(this.hoveredInventory, this.hoveredSlot);

			if(action == null){
				// Once written, the name of an empty slot stays until something else is shown
				if(!this.showingText)
					this.hoveredText = this.manager.GetEmptySlotText(this.hoveredInventory, this.hoveredSlot);

				if(this.hoveredText == null){
					HideBox();
					return;
				}

				ShowText(this.hoveredText);
				FollowCursor();
				return;
			}

			/*
			Nothing to show: an action without a tooltip
				The action's connected stack is read without reconnecting it (GetItemStack(null)): drawing the slot already keeps it connected,
				and reconnecting searches the inventories, which isn't needed every frame
			*/
			if(!action.OnTooltip(this.manager.cl, action.GetItemStack(null), out actionTooltip)){
				HideBox();
				return;
			}

			ShowBox();

			if(!this.showingAction || !actionTooltip.Equals(this.shownAction)){
				ForgetShown();
				this.showingAction = true;
				this.shownAction = actionTooltip;
				SetText(in actionTooltip);
			}
		}

		FollowCursor();
	}

	/*
	Shown before its text is measured: the text is built while the game UI is inactive, so TextMeshPro's Awake only runs at this first activation
		Before it, the text measures itself as a world-space text (a tenth of its real size), which made the first tooltip of a session too small
	*/
	private void ShowBox(){
		if(!this.box.gameObject.activeSelf)
			this.box.gameObject.SetActive(true);
	}

	// Hidden while the cursor stays on the slot: the text is rebuilt once there's something to show again
	private void HideBox(){
		ForgetShown();
		this.box.gameObject.SetActive(false);
	}

	// The next refresh writes the text again
	private void ForgetShown(){
		this.shownItem = null;
		this.showingAction = false;
		this.showingText = false;
	}

	private void ShowText(string newText){
		ShowBox();

		if(this.showingText)
			return;

		ForgetShown();
		this.showingText = true;
		ApplyText(newText);
	}

	private void SetText(in ActionTooltip tooltip){
		this.sb.Clear();
		this.sb.Append("<size=").Append(NAME_SIZE).Append("><color=").Append(NAME_COLOR).Append("><noparse>").Append(tooltip.name);

		if(tooltip.secondName != null)
			this.sb.Append(NAME_JOINER).Append(tooltip.secondName);

		this.sb.Append("</noparse></color></size>");
		this.sb.Append("\n<color=").Append(ACTION_TYPE_COLORS[(int)tooltip.type]).Append(">").Append(Localization.Get(ACTION_TYPE_KEYS[(int)tooltip.type])).Append("</color>");

		if(tooltip.hasDamage)
			AppendStat(this.sb, "tooltip.damage", DAMAGE_COLOR, tooltip.damage);
		if(tooltip.hasRange)
			AppendStat(this.sb, "tooltip.range", RANGE_COLOR, tooltip.range.ToString("0.#", Localization.CurrentCulture()));

		ApplyText(this.sb.ToString());
	}

	private static uint GetWear(Item item){
		BaseWeapon weapon = item as BaseWeapon;

		return weapon == null ? 0 : weapon.wear;
	}

	private static void AppendStat(StringBuilder sb, string labelKey, string valueColor, int value){
		AppendStat(sb, labelKey, valueColor, value.ToString());
	}

	// A stat line: its label, then its value in the stat's colour
	private static void AppendStat(StringBuilder sb, string labelKey, string valueColor, string value){
		sb.Append("\n<color=").Append(LABEL_COLOR).Append(">").Append(Localization.Get(labelKey)).Append("</color>  <color=").Append(valueColor).Append(">").Append(value).Append("</color>");
	}

	// Writes a text and fits the box around it
	private void ApplyText(string newText){
		Vector2 size;

		this.text.textWrappingMode = TextWrappingModes.NoWrap;
		this.text.text = newText;
		size = this.text.GetPreferredValues(newText);

		if(size.x > MAX_TEXT_WIDTH){
			this.text.textWrappingMode = TextWrappingModes.Normal;
			size = this.text.GetPreferredValues(newText, MAX_TEXT_WIDTH, 0f);
			size.x = MAX_TEXT_WIDTH;
		}

		this.box.sizeDelta = new Vector2(Mathf.Ceil(size.x) + 2f * PADDING, Mathf.Ceil(size.y) + 2f * PADDING);
	}

	// Below and to the right of the cursor, flipped to the other side where it would leave the screen
	private void FollowCursor(){
		Vector2 local;
		Rect bounds = this.canvasRect.rect;
		Vector2 size = this.box.sizeDelta;
		Vector2 pivot = new Vector2(0f, 1f);
		Vector2 offset = new Vector2(CURSOR_OFFSET.x, -CURSOR_OFFSET.y);
		Camera camera = this.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : this.rootCanvas.worldCamera;

		if(Mouse.current == null)
			return;

		RectTransformUtility.ScreenPointToLocalPointInRectangle(this.canvasRect, Mouse.current.position.ReadValue(), camera, out local);

		if(local.x + offset.x + size.x > bounds.xMax){
			pivot.x = 1f;
			offset.x = -CURSOR_OFFSET.x;
		}
		if(local.y + offset.y - size.y < bounds.yMin){
			pivot.y = 0f;
			offset.y = CURSOR_OFFSET.y;
		}

		this.box.pivot = pivot;
		this.box.position = this.canvasRect.TransformPoint(local + offset);
	}
}
