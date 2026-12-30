using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using TMPro;

/*
Client only. The art of the journal and the building blocks it's made of. See Game Details/Journal_UI.md
	Sprites and colors come from the player's UI theme (UITheme, Resources/UI/Themes). Sprites are drawn at half size and imported at 50 pixels
	per unit, so the UI shows them at exactly 2x, the same scale as the 32x32 item icons. Pieces with any size (Stretch) have 6 pixel borders around
	a 32x32 middle that repeats
	Everything is placed from the top left corner of its parent, in the units of the 1920x1080 canvas
*/
public static class JournalArt{
	// Sprite names
	public static readonly string BACKGROUND = "background";
	public static readonly string BOOK = "book";
	public static readonly string TRAY = "tray";
	public static readonly string FIGURE = "figure";
	public static readonly string FIGURE_RING = "figure_ring";
	public static readonly string FIGURE_GUIDES = "figure_guides";
	public static readonly string PORTRAIT_FRAME = "portrait_frame";
	public static readonly string SLOT = "slot";
	public static readonly string SLOT_HOVER = "slot_hover";
	public static readonly string SLOT_LOCKED = "slot_locked";
	public static readonly string SLOT_REFUSED = "slot_refused";
	public static readonly string ACTION_SLOT = "slot_action";
	public static readonly string ACTION_SLOT_HOVER = "slot_action_hover";
	public static readonly string ACTION_SLOT_REFUSED = "slot_action_refused";
	public static readonly string TAB = "tab";
	public static readonly string TAB_HOVER = "tab_hover";
	public static readonly string TAB_OPEN = "tab_open";
	public static readonly string BUTTON = "button";
	public static readonly string BUTTON_HOVER = "button_hover";
	public static readonly string BUTTON_PRESSED = "button_pressed";
	public static readonly string TOOLTIP = "tooltip";
	public static readonly string BOOKMARK = "bookmark";
	public static readonly string BOOKMARK_HOVER = "bookmark_hover";

	// Sizes
	public static readonly float SLOT_SIZE = 80f;
	public static readonly float SLOT_SPACING = 4f;
	public static readonly float AMOUNT_FONT_SIZE = 28f; // Amounts of the stacks, also in the hotbar shown while playing
	public static readonly float ICON_SIZE = 64f; // The 32x32 icons at exactly 2x, inside the slot's 8 unit frame
	private static readonly float SMALLEST_TEXT = 0.6f; // Texts that don't fit shrink down to this fraction of their size
	private static readonly float SCROLL_SENSITIVITY = 100f;
	private static readonly float BAR_BORDER = 4f;
	private static readonly float PLACEHOLDER_ALPHA = 0.5f;

	// Colors of the UI theme (names of THEME.json)
	public static Color INK => UITheme.GetColor("text");
	public static Color LABEL => UITheme.GetColor("label");
	public static Color VALUE => UITheme.GetColor("value");
	public static Color FADED => UITheme.GetColor("faded");
	public static Color BONUS => UITheme.GetColor("bonus");
	public static Color LIGHT_TEXT => UITheme.GetColor("light_text");
	public static Color OPEN_TAB_TEXT => UITheme.GetColor("open_tab_text");
	public static Color LINE => UITheme.GetColor("line");
	public static Color HIGHLIGHT => UITheme.GetColor("highlight");
	public static Color BAR_FRAME => UITheme.GetColor("bar_frame");
	public static Color BAR_BACKGROUND => UITheme.GetColor("bar_background");
	public static Color PROGRESS => UITheme.GetColor("progress");
	public static Color SHADOW => UITheme.GetColor("shadow");
	public static Color POINTS => UITheme.GetColor("points");
	public static Color ALERT => UITheme.GetColor("alert");

	// The same in every theme
	private static readonly Color32 AMOUNT_OUTLINE = new Color32(0x20, 0x20, 0x20, 0xff);

	private static Material amountMaterial;


	// A sprite of the player's UI theme
	public static Sprite GetSprite(string name){return UITheme.GetSprite(name);}

	// Places a rect by its top left corner, x to the right and y down from the top left corner of its parent
	public static void Place(RectTransform rect, float x, float y, float width, float height){
		rect.anchorMin = new Vector2(0f, 1f);
		rect.anchorMax = new Vector2(0f, 1f);
		rect.pivot = new Vector2(0f, 1f);
		rect.anchoredPosition = new Vector2(x, -y);
		rect.sizeDelta = new Vector2(width, height);
	}

	// Makes a rect fill its parent, inset by the given units
	public static void Fill(RectTransform rect, float inset=0f){
		rect.anchorMin = Vector2.zero;
		rect.anchorMax = Vector2.one;
		rect.offsetMin = new Vector2(inset, inset);
		rect.offsetMax = new Vector2(-inset, -inset);
	}

	// An empty object that fills its parent until it's placed
	public static RectTransform CreateRect(Transform parent, string name){
		RectTransform rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;

		rect.SetParent(parent, false);
		Fill(rect);
		return rect;
	}

	public static RectTransform CreateRect(Transform parent, string name, float x, float y, float width, float height){
		RectTransform rect = CreateRect(parent, name);

		Place(rect, x, y, width, height);
		return rect;
	}

	// A picture shown whole
	public static Image CreatePicture(Transform parent, string name, string sprite, float x, float y, float width, float height){
		Image image = CreateRect(parent, name, x, y, width, height).gameObject.AddComponent<Image>();

		image.sprite = GetSprite(sprite);
		image.raycastTarget = false;
		return image;
	}

	// Lets a tab, button or tooltip picture have any size. Its borders stay at the edges and its middle repeats, since stretching it would smear its grain
	public static void Stretch(Image image){
		image.type = Image.Type.Tiled;
	}

	// A plain rectangle of one color
	public static Image CreateBlock(Transform parent, string name, Color color, float x, float y, float width, float height){
		Image image = CreateRect(parent, name, x, y, width, height).gameObject.AddComponent<Image>();

		image.color = color;
		image.raycastTarget = false;
		return image;
	}

	// An empty bar with a frame. To fill it, move the right anchor (anchorMax.x) of the rect it returns from 0 to 1. lightColor is the top edge of the fill
	public static RectTransform CreateBar(Transform parent, float x, float y, float width, float height, Color color, Color lightColor){
		Image frame = CreateBlock(parent, "Bar", BAR_FRAME, x, y, width, height);
		Image background = CreateBlock(frame.transform, "Background", BAR_BACKGROUND, 0f, 0f, 0f, 0f);
		Image fill = CreateBlock(background.transform, "Fill", color, 0f, 0f, 0f, 0f);
		Image light = CreateBlock(fill.transform, "Light", lightColor, 0f, 0f, 0f, 0f);

		Fill(background.rectTransform, BAR_BORDER);
		Fill(fill.rectTransform);
		fill.rectTransform.anchorMax = new Vector2(0f, 1f);

		light.rectTransform.anchorMin = new Vector2(0f, 1f);
		light.rectTransform.anchorMax = new Vector2(1f, 1f);
		light.rectTransform.sizeDelta = new Vector2(0f, BAR_BORDER);
		return fill.rectTransform;
	}

	// One line of text. Sizes are the ones of the design, which the TMP font assets already scale up (GameFonts.*_SIZE_SCALE)
	public static TextMeshProUGUI CreateText(Transform parent, string name, float size, Color color, TextAlignmentOptions alignment, bool title=false){
		TextMeshProUGUI text = CreateRect(parent, name).gameObject.AddComponent<TextMeshProUGUI>();
		float fontSize = size / (title ? GameFonts.TITLE_SIZE_SCALE : GameFonts.BODY_SIZE_SCALE);

		text.font = title ? GameFonts.Title() : GameFonts.Body();
		text.fontSize = fontSize;
		text.fontSizeMax = fontSize;
		text.fontSizeMin = fontSize * SMALLEST_TEXT;
		text.enableAutoSizing = true;
		text.color = color;
		text.alignment = alignment;
		text.textWrappingMode = TextWrappingModes.NoWrap;
		text.overflowMode = TextOverflowModes.Ellipsis;
		text.raycastTarget = false;
		return text;
	}

	public static TextMeshProUGUI CreateText(Transform parent, string name, float x, float y, float width, float height, float size, Color color, TextAlignmentOptions alignment, bool title=false){
		TextMeshProUGUI text = CreateText(parent, name, size, color, alignment, title:title);

		Place(text.rectTransform, x, y, width, height);
		return text;
	}

	// The amount of a stack, in the bottom right corner of its slot. White with a dark outline, to be read over any icon
	public static TextMeshProUGUI CreateAmountText(Transform parent, string name){
		TextMeshProUGUI text = CreateText(parent, name, AMOUNT_FONT_SIZE, Color.white, TextAlignmentOptions.BottomRight);

		text.enableAutoSizing = false;
		text.overflowMode = TextOverflowModes.Overflow;
		text.fontSharedMaterial = GetAmountMaterial();
		return text;
	}

	// A picture button that calls an action when clicked
	public static Button CreateButton(Transform parent, string name, string label, float x, float y, float width, float height, UnityAction action){
		Image image = CreatePicture(parent, name, BUTTON, x, y, width, height);
		Button button = AddButton(image, BUTTON_HOVER, BUTTON_PRESSED, action);
		TextMeshProUGUI text = CreateText(image.transform, "Label", 30f, LIGHT_TEXT, TextAlignmentOptions.Center);

		Fill(text.rectTransform, 12f);
		text.text = label;
		return button;
	}

	// Turns a tab or button picture into a button that swaps sprites
	public static Button AddButton(Image image, string hoverSprite, string pressedSprite, UnityAction action){
		Button button = image.gameObject.AddComponent<Button>();
		Navigation navigation = button.navigation;

		Stretch(image);
		image.raycastTarget = true;
		navigation.mode = Navigation.Mode.None;
		button.navigation = navigation;
		button.targetGraphic = image;
		button.transition = Selectable.Transition.SpriteSwap;
		SetButtonSprites(button, hoverSprite, pressedSprite);
		button.onClick.AddListener(action);
		return button;
	}

	public static void SetButtonSprites(Button button, string hoverSprite, string pressedSprite){
		SpriteState state = new SpriteState();

		state.highlightedSprite = GetSprite(hoverSprite);
		state.pressedSprite = GetSprite(pressedSprite);
		button.spriteState = state;
	}

	// A dark box to type in. margin is the space at the sides of the text
	public static TMP_InputField CreateInputField(Transform parent, string name, float x, float y, float width, float height, float size, TextAlignmentOptions alignment, float margin){
		RectTransform rect = CreateRect(parent, name, x, y, width, height);
		Navigation navigation = new Navigation();
		Color selection = LIGHT_TEXT;
		RectTransform viewport;
		TextMeshProUGUI text;
		TMP_InputField field;
		Image background;

		// Input fields set themselves up when they're enabled, so they need all of their parts before that
		rect.gameObject.SetActive(false);

		background = rect.gameObject.AddComponent<Image>();
		background.sprite = GetSprite(TOOLTIP);
		Stretch(background);

		viewport = CreateRect(rect, "Viewport");
		viewport.offsetMin = new Vector2(margin, 6f);
		viewport.offsetMax = new Vector2(-margin, -6f);
		viewport.gameObject.AddComponent<RectMask2D>();

		text = CreateText(viewport, "Text", size, LIGHT_TEXT, alignment);
		text.enableAutoSizing = false;
		text.overflowMode = TextOverflowModes.Overflow;

		selection.a = 0.35f;
		navigation.mode = Navigation.Mode.None;

		field = rect.gameObject.AddComponent<TMP_InputField>();
		field.textViewport = viewport;
		field.textComponent = text;
		field.fontAsset = text.font;
		field.pointSize = text.fontSize;
		field.targetGraphic = background;
		field.transition = Selectable.Transition.None;
		field.navigation = navigation;
		field.lineType = TMP_InputField.LineType.SingleLine;
		field.richText = false;
		field.customCaretColor = true;
		field.caretColor = LIGHT_TEXT;
		field.selectionColor = selection;

		rect.gameObject.SetActive(true);
		return field;
	}

	// A text that shows in a field while it's empty
	public static void AddPlaceholder(TMP_InputField field, string text){
		TextMeshProUGUI placeholder = CreateText(field.textViewport, "Placeholder", 1f, LIGHT_TEXT, field.textComponent.alignment);

		placeholder.enableAutoSizing = false;
		placeholder.fontSize = field.textComponent.fontSize;
		placeholder.alpha = PLACEHOLDER_ALPHA;
		placeholder.text = text;
		field.placeholder = placeholder;
	}

	// A list of slot grids on a page that scrolls when it doesn't fit. Grids are added to its content
	public static ScrollRect CreateSlotScroll(Transform parent, string name, float x, float y, float width, float height){
		RectTransform rect = CreateRect(parent, name, x, y, width, height);
		RectTransform content = CreateRect(rect, "Content");
		ScrollRectNoDrag scroll = rect.gameObject.AddComponent<ScrollRectNoDrag>();
		Image catcher = rect.gameObject.AddComponent<Image>();
		VerticalLayoutGroup layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
		ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();

		// Receives the scroll wheel between the slots
		catcher.color = Color.clear;
		rect.gameObject.AddComponent<RectMask2D>();

		content.anchorMin = new Vector2(0f, 1f);
		content.anchorMax = new Vector2(1f, 1f);
		content.pivot = new Vector2(0.5f, 1f);
		content.anchoredPosition = Vector2.zero;
		content.sizeDelta = Vector2.zero;

		layout.spacing = 32f;
		layout.childAlignment = TextAnchor.UpperCenter;
		layout.childControlWidth = true;
		layout.childControlHeight = true;
		layout.childForceExpandWidth = false;
		layout.childForceExpandHeight = false;
		fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		scroll.viewport = rect;
		scroll.content = content;
		scroll.horizontal = false;
		scroll.movementType = ScrollRect.MovementType.Clamped;
		scroll.scrollSensitivity = SCROLL_SENSITIVITY;
		return scroll;
	}

	// Lays its children out as slots
	public static GridLayoutGroup CreateSlotGrid(Transform parent, string name, int columns){
		GridLayoutGroup grid = CreateRect(parent, name).gameObject.AddComponent<GridLayoutGroup>();

		grid.cellSize = new Vector2(SLOT_SIZE, SLOT_SIZE);
		grid.spacing = new Vector2(SLOT_SPACING, SLOT_SPACING);
		grid.childAlignment = TextAnchor.UpperCenter;
		grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
		grid.constraintCount = Mathf.Max(1, columns);
		return grid;
	}

	// Shared by every amount, so they're drawn together
	private static Material GetAmountMaterial(){
		if(amountMaterial == null){
			amountMaterial = new Material(GameFonts.Body().material);
			amountMaterial.name = "Journal Amount";
			amountMaterial.SetFloat("_FaceDilate", 0.2f);
			amountMaterial.SetFloat("_OutlineWidth", 0.25f);
			amountMaterial.SetColor("_OutlineColor", AMOUNT_OUTLINE);
		}

		return amountMaterial;
	}
}
