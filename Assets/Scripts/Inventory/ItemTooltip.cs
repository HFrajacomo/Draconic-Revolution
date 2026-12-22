using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

/*
Tooltip shown next to the cursor while it hovers an item slot of an inventory UI (bag, hotbars, equipment and containers)
	Built in code by PlayerInventoryManager.Init (no scene objects), in the root Canvas of the game UI, with its own Canvas drawn above the inventory
	InventoryButton tells PlayerInventoryManager which slot is hovered. While one is, the slot's item is looked up every frame,
		so the tooltip follows clicks and container updates, but its text is only rebuilt when the item changes
	Shows the item's name, its ItemTooltipType and, for WEAPON items that are weapons in code, their damage and impact. Each in its own colour
	Nothing in it is a raycast target, so it never blocks clicks
*/
public class ItemTooltip : MonoBehaviour {
	// Drawn above the inventory and container panels, below the Admin Console and the death screen
	private static readonly int SORTING_ORDER = 50;

	// Sizes in reference pixels (the Canvas scales from 1920x1080)
	private static readonly float FONT_SIZE = 22f;
	private static readonly string NAME_SIZE = "125%";
	private static readonly float PADDING = 12f;
	private static readonly float BORDER = 2f;
	private static readonly Vector2 CURSOR_OFFSET = new Vector2(18f, 18f);
	private static readonly float LINE_SPACING = 4f;

	// Colours
	private static readonly Color BORDER_COLOR = new Color(0.55f, 0.47f, 0.36f, 0.95f);
	private static readonly Color BACKGROUND_COLOR = new Color(0.07f, 0.06f, 0.05f, 0.92f);
	private static readonly string NAME_COLOR = "#FFFFFF";
	private static readonly string LABEL_COLOR = "#9A9A9A";
	private static readonly string DAMAGE_COLOR = "#FF5A5A";
	private static readonly string IMPACT_COLOR = "#FFA040";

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

	private void Build(RectTransform parent, TMP_FontAsset font){
		GameObject boxObject = new GameObject("Box", typeof(RectTransform));
		GameObject backgroundObject = new GameObject("Background", typeof(RectTransform));
		GameObject textObject = new GameObject("Text", typeof(RectTransform));
		RectTransform backgroundRect = (RectTransform)backgroundObject.transform;
		RectTransform textRect = (RectTransform)textObject.transform;
		Image border, background;

		// The box is the border; the background is inset by the border's width, and the text by the padding
		this.box = (RectTransform)boxObject.transform;
		this.box.SetParent(parent, false);
		this.box.anchorMin = new Vector2(0.5f, 0.5f);
		this.box.anchorMax = new Vector2(0.5f, 0.5f);
		border = boxObject.AddComponent<Image>();
		border.color = BORDER_COLOR;
		border.raycastTarget = false;

		backgroundRect.SetParent(this.box, false);
		backgroundRect.anchorMin = Vector2.zero;
		backgroundRect.anchorMax = Vector2.one;
		backgroundRect.offsetMin = new Vector2(BORDER, BORDER);
		backgroundRect.offsetMax = new Vector2(-BORDER, -BORDER);
		background = backgroundObject.AddComponent<Image>();
		background.color = BACKGROUND_COLOR;
		background.raycastTarget = false;

		textRect.SetParent(this.box, false);
		textRect.anchorMin = Vector2.zero;
		textRect.anchorMax = Vector2.one;
		textRect.offsetMin = new Vector2(PADDING, PADDING);
		textRect.offsetMax = new Vector2(-PADDING, -PADDING);
		this.text = textObject.AddComponent<TextMeshProUGUI>();
		if(font != null)
			this.text.font = font;
		this.text.fontSize = FONT_SIZE;
		this.text.richText = true;
		this.text.textWrappingMode = TextWrappingModes.NoWrap;
		this.text.alignment = TextAlignmentOptions.TopLeft;
		this.text.lineSpacing = LINE_SPACING;
		this.text.raycastTarget = false;

		boxObject.SetActive(false);
	}

	// The cursor entered an item slot
	public void SetHoveredSlot(byte inventoryCode, ushort slot){
		this.hovering = true;
		this.hoveredInventory = inventoryCode;
		this.hoveredSlot = slot;
		this.shownItem = null;
		Refresh();
	}

	// The cursor left an item slot. Ignored when it already entered another one
	public void ClearHoveredSlot(byte inventoryCode, ushort slot){
		if(!this.hovering || this.hoveredInventory != inventoryCode || this.hoveredSlot != slot)
			return;

		Hide();
	}

	// Hides it until the cursor enters a slot again (inventory closed, session reset)
	public void Hide(){
		this.hovering = false;
		this.shownItem = null;

		if(this.box != null)
			this.box.gameObject.SetActive(false);
	}

	void LateUpdate(){
		if(this.hovering)
			Refresh();
	}

	private void Refresh(){
		Item item = this.manager.GetTooltipItem(this.hoveredInventory, this.hoveredSlot);

		// Nothing to show: an empty or action slot, or a stack held by the cursor (the details panel shows it)
		if(item == null || this.manager.GetDraggedStack() != null){
			this.shownItem = null;
			this.box.gameObject.SetActive(false);
			return;
		}

		/*
		Shown before its text is measured: the text is built while the game UI is inactive, so TextMeshPro's Awake only runs at this first activation
			Before it, the text measures itself as a world-space text (a tenth of its real size), which made the first tooltip of a session too small
		*/
		if(!this.box.gameObject.activeSelf)
			this.box.gameObject.SetActive(true);

		if(item != this.shownItem){
			this.shownItem = item;
			SetText(item);
		}

		FollowCursor();
	}

	private void SetText(Item item){
		ItemTooltipType type = item.GetTooltipType();
		Vector2 size;

		this.sb.Clear();
		this.sb.Append("<size=").Append(NAME_SIZE).Append("><color=").Append(NAME_COLOR).Append("><noparse>").Append(item.GetDisplayName()).Append("</noparse></color></size>");
		this.sb.Append("\n<color=").Append(TYPE_COLORS[(int)type]).Append(">").Append(Localization.Get(TYPE_KEYS[(int)type])).Append("</color>");

		if(type == ItemTooltipType.WEAPON && item is BaseWeapon weapon){
			this.sb.Append("\n<color=").Append(LABEL_COLOR).Append(">").Append(Localization.Get("tooltip.damage")).Append("</color>  <color=").Append(DAMAGE_COLOR).Append(">").Append(weapon.damage).Append("</color>");
			this.sb.Append("\n<color=").Append(LABEL_COLOR).Append(">").Append(Localization.Get("tooltip.impact")).Append("</color>  <color=").Append(IMPACT_COLOR).Append(">").Append(weapon.impact).Append("</color>");
		}

		this.text.text = this.sb.ToString();
		size = this.text.GetPreferredValues(this.text.text);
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
