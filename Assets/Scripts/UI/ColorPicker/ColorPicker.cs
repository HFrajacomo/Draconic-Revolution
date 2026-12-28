using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

using Object = UnityEngine.Object;

/*
Client only. A page that picks a color: a square of saturation (across) and brightness (up), a bar of hues, typed values, copy, paste and the
recently picked colors. See Game Details/Color_Picker.md
	It goes on an object of 960x680, which starts inactive and is shown only while the picker is open. The page is built in code, dressed by the
	player's UI theme, when it's first opened and again if the theme changed
	It knows nothing about what the color is for: whoever calls Open gets every change through onChange, while the player is still dragging
*/
public class ColorPicker : MonoBehaviour{
	// Layout, in units of the 1920x1080 canvas, from the top left corner of the page
	private static readonly Rect PAGE = new Rect(30f, 20f, 900f, 640f);
	private static readonly Rect SQUARE = new Rect(30f, 80f, 380f, 380f);
	private static readonly Rect HUE_BAR = new Rect(430f, 80f, 40f, 380f);
	private static readonly float FRAME = 4f; // Border around the colored shapes
	private static readonly float VALUES_X = 500f;
	private static readonly float VALUES_WIDTH = 370f;
	private static readonly float FIELDS_Y = 156f;
	private static readonly float FIELD_STEP = 44f;
	private static readonly float FIELD_HEIGHT = 40f;
	private static readonly float FIELD_WIDTH = 150f;
	private static readonly float BUTTONS_Y = 480f;
	private static readonly float BUTTON_HEIGHT = 56f;
	private static readonly float RECENT_Y = 559f;
	private static readonly float RECENT_X = 160f;
	private static readonly float RECENT_SIZE = 42f;
	private static readonly float RECENT_STEP = 50f;

	private static readonly float TITLE_SIZE = 52f;
	private static readonly float TEXT_SIZE = 30f;
	private static readonly float CAPTION_SIZE = 24f;

	// The square is drawn at half size and shown at 2x, like the rest of the UI's art
	private static readonly int SQUARE_PIXELS = 190;
	private static readonly int RECENT_AMOUNT = 10;

	// Fields, in the order Tab goes through them. HEX is the last one
	private const int RED = 0;
	private const int GREEN = 1;
	private const int BLUE = 2;
	private const int HUE = 3;
	private const int SATURATION = 4;
	private const int VALUE = 5;
	private const int HEX = 6;
	private static readonly string[] FIELD_KEYS = {"character.color.red", "character.color.green", "character.color.blue", "character.color.hue",
		"character.color.saturation", "character.color.value", "character.color.hex"};
	// Biggest value of each number field
	private static readonly int[] FIELD_MAX = {255, 255, 255, 360, 100, 100};

	// Newest first. Shared by every picker, until the game is closed
	private static List<Color32> recentColors = new List<Color32>();

	// What the page shows. Hue, saturation and value (0 to 1) are kept apart from the color, which can't tell the hue of a grey
	private bool isOpen = false;
	private float hue;
	private float saturation;
	private float value;
	private Color32 color;
	private Color originalColor; // As given to Open, to give the same color back
	private Action<Color> onChange;
	private Action onClose;

	// The page
	private GameObject page;
	private string builtTheme;
	private LocalizedText title;
	private Texture2D squareTexture;
	private Texture2D hueTexture;
	private Color32[] squarePixels;
	private float drawnHue;
	private RectTransform squareMarker;
	private Image squareMarkerColor;
	private RectTransform hueMarker;
	private Image beforeImage;
	private Image nowImage;
	private TMP_InputField[] fields;
	private TextMeshProUGUI message;
	private Button[] recentButtons;
	private Image[] recentImages;


	/*
	Shows the picker with a color. titleKey is the key of its title
	onChange is called with every new color, and onClose once, when the picker closes or is opened for something else
	*/
	public void Open(string titleKey, Color color, Action<Color> onChange, Action onClose=null){
		Close();

		// Before building, so the texts of the page can find their words as they're created
		this.gameObject.SetActive(true);

		if(this.page == null || this.builtTheme != UITheme.GetCurrent())
			Build();

		this.isOpen = true;
		this.originalColor = color;
		this.color = Opaque(color);
		this.hue = 0f;
		this.saturation = 0f;
		SetHSVFromColor();

		this.title.SetKey(titleKey);
		this.beforeImage.color = this.color;
		this.message.text = "";
		RefreshRecent();
		RefreshColor();

		// Last, so nothing above changes the color of who opened it
		this.onChange = onChange;
		this.onClose = onClose;
	}

	// Keeps the picked color. Does nothing if the picker is closed
	public void Close(){
		Action closed = this.onClose;

		if(!this.isOpen)
			return;

		if(!SameColor(this.color, Opaque(this.originalColor)))
			AddRecent(this.color);

		this.isOpen = false;
		this.onChange = null;
		this.onClose = null;
		this.gameObject.SetActive(false);

		if(closed != null)
			closed();
	}

	void Update(){
		Keyboard keyboard = Keyboard.current;
		int focused;

		if(!this.isOpen || keyboard == null || AdminConsole.IsOpen())
			return;

		focused = GetFocusedField();

		if(focused >= 0){
			if(keyboard.tabKey.wasPressedThisFrame)
				FocusField((focused + (keyboard.shiftKey.isPressed ? this.fields.Length - 1 : 1)) % this.fields.Length);
			return;
		}

		if(!keyboard.ctrlKey.isPressed)
			return;

		if(keyboard.cKey.wasPressedThisFrame)
			Copy();
		else if(keyboard.vKey.wasPressedThisFrame)
			Paste();
	}

	void OnDestroy(){
		DestroyTextures();
	}


	/*
	=========================================================================
	Changing the color
	*/

	// From the square, the bar and the Hue, Saturation and Value fields
	private void SetHSV(float newHue, float newSaturation, float newValue){
		this.hue = newHue;
		this.saturation = newSaturation;
		this.value = newValue;
		ApplyColor(Color.HSVToRGB(newHue, newSaturation, newValue));
	}

	// From everything that gives a whole color. The color is kept as given, never calculated again from its hue, saturation and value
	private void SetColor(Color newColor){
		Color32 opaque = Opaque(newColor);

		if(!SameColor(opaque, this.color)){
			this.color = opaque;
			SetHSVFromColor();
			SendColor(newColor);
		}

		RefreshColor();
	}

	private void ApplyColor(Color newColor){
		Color32 opaque = Opaque(newColor);

		if(!SameColor(opaque, this.color)){
			this.color = opaque;
			SendColor(opaque);
		}

		RefreshColor();
	}

	private void SendColor(Color newColor){
		this.message.text = "";

		if(this.onChange != null)
			this.onChange(newColor);
	}

	// Greys have no hue and black has no saturation either: those stay where the player left them
	private void SetHSVFromColor(){
		float newHue, newSaturation, newValue;

		Color.RGBToHSV(this.color, out newHue, out newSaturation, out newValue);
		this.value = newValue;

		if(newValue > 0f)
			this.saturation = newSaturation;
		if(newValue > 0f && newSaturation > 0f)
			this.hue = newHue;
	}

	private void Copy(){
		string hex = ColorText.ToHex(this.color);

		GUIUtility.systemCopyBuffer = hex;
		this.message.text = Localization.Format("character.color.copied", hex);
	}

	private void Paste(){
		Color32 pasted;

		if(ColorText.TryParse(GUIUtility.systemCopyBuffer, out pasted)){
			this.message.text = "";
			SetColor(pasted);
		}
		else
			this.message.text = Localization.Get("character.color.nothing_to_paste");
	}

	private void Revert(){
		SetColor(this.originalColor);
	}


	/*
	=========================================================================
	Typed values
	*/

	// The player left a field, with Enter, Tab or a click somewhere else
	private void OnFieldEdited(int field, string text){
		Color32 newColor = this.color;
		int number;

		if(!this.isOpen)
			return;

		if(field == HEX){
			if(ColorText.TryParse(text, out newColor))
				SetColor(newColor);
			else
				RefreshFields();
			return;
		}

		// A field that wasn't changed does nothing: it shows a rounded value, and applying it would move the color a bit
		if(!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) || number == GetFieldNumber(field)){
			RefreshFields();
			return;
		}

		number = Mathf.Clamp(number, 0, FIELD_MAX[field]);

		switch(field){
			case RED:
				newColor.r = (byte)number;
				SetColor(newColor);
				return;
			case GREEN:
				newColor.g = (byte)number;
				SetColor(newColor);
				return;
			case BLUE:
				newColor.b = (byte)number;
				SetColor(newColor);
				return;
			case HUE:
				SetHSV((float)number / FIELD_MAX[field], this.saturation, this.value);
				return;
			case SATURATION:
				SetHSV(this.hue, (float)number / FIELD_MAX[field], this.value);
				return;
			case VALUE:
				SetHSV(this.hue, this.saturation, (float)number / FIELD_MAX[field]);
				return;
		}
	}

	private int GetFieldNumber(int field){
		switch(field){
			case RED:
				return this.color.r;
			case GREEN:
				return this.color.g;
			case BLUE:
				return this.color.b;
			case HUE:
				return Mathf.RoundToInt(this.hue * FIELD_MAX[field]);
			case SATURATION:
				return Mathf.RoundToInt(this.saturation * FIELD_MAX[field]);
			default:
				return Mathf.RoundToInt(this.value * FIELD_MAX[field]);
		}
	}

	// -1 if no field is being edited
	private int GetFocusedField(){
		for(int i=0; i < this.fields.Length; i++){
			if(this.fields[i].isFocused)
				return i;
		}

		return -1;
	}

	private void FocusField(int field){
		// Leaving the current field applies it
		EventSystem.current.SetSelectedGameObject(this.fields[field].gameObject);
		this.fields[field].ActivateInputField();
	}


	/*
	=========================================================================
	Recent colors
	*/

	private static void AddRecent(Color32 color){
		recentColors.RemoveAll(other => SameColor(other, color));
		recentColors.Insert(0, color);

		if(recentColors.Count > RECENT_AMOUNT)
			recentColors.RemoveAt(recentColors.Count - 1);
	}

	private void PickRecent(int index){
		if(index < recentColors.Count)
			SetColor(recentColors[index]);
	}


	/*
	=========================================================================
	Showing the color
	*/

	private void RefreshColor(){
		Color pure = Color.HSVToRGB(this.hue, 1f, 1f);

		if(this.drawnHue != this.hue)
			DrawSquare(pure);

		PlaceMarker(this.squareMarker, new Vector2(this.saturation, this.value), new Vector2(this.saturation, this.value));
		PlaceMarker(this.hueMarker, new Vector2(0f, this.hue), new Vector2(1f, this.hue));
		this.squareMarkerColor.color = this.color;
		this.nowImage.color = this.color;
		RefreshFields();
	}

	private void RefreshFields(){
		for(int i=0; i < HEX; i++)
			this.fields[i].SetTextWithoutNotify(GetFieldNumber(i).ToString(CultureInfo.InvariantCulture));

		this.fields[HEX].SetTextWithoutNotify(ColorText.ToHex(this.color));
	}

	private void RefreshRecent(){
		for(int i=0; i < RECENT_AMOUNT; i++){
			bool used = i < recentColors.Count;

			this.recentButtons[i].interactable = used;
			this.recentImages[i].enabled = used;

			if(used)
				this.recentImages[i].color = recentColors[i];
		}
	}

	private static void PlaceMarker(RectTransform marker, Vector2 anchorMin, Vector2 anchorMax){
		marker.anchorMin = anchorMin;
		marker.anchorMax = anchorMax;
	}

	// White to the pure hue across, black to full brightness up: the same as HSVToRGB for every pixel, but much cheaper
	private void DrawSquare(Color pure){
		float last = SQUARE_PIXELS - 1;

		for(int y=0; y < SQUARE_PIXELS; y++){
			float brightness = 255f * y / last;

			for(int x=0; x < SQUARE_PIXELS; x++){
				float amount = x / last;

				this.squarePixels[y*SQUARE_PIXELS + x] = new Color32(
					(byte)(brightness * (1f + (pure.r - 1f) * amount) + 0.5f),
					(byte)(brightness * (1f + (pure.g - 1f) * amount) + 0.5f),
					(byte)(brightness * (1f + (pure.b - 1f) * amount) + 0.5f),
					255);
			}
		}

		this.squareTexture.SetPixels32(this.squarePixels);
		this.squareTexture.Apply(false);
		this.drawnHue = this.hue;
	}

	private void DrawHueBar(){
		Color32[] pixels = new Color32[SQUARE_PIXELS];

		for(int y=0; y < SQUARE_PIXELS; y++)
			pixels[y] = Color.HSVToRGB(y / (float)(SQUARE_PIXELS - 1), 1f, 1f);

		this.hueTexture.SetPixels32(pixels);
		this.hueTexture.Apply(false);
	}

	private static Color32 Opaque(Color color){
		color.a = 1f;
		return color;
	}

	private static bool SameColor(Color32 a, Color32 b){
		return a.r == b.r && a.g == b.g && a.b == b.b;
	}


	/*
	=========================================================================
	Building the page
	*/

	private void Build(){
		Image background;

		if(this.page != null){
			this.page.SetActive(false);
			Object.Destroy(this.page);
		}

		DestroyTextures();
		this.builtTheme = UITheme.GetCurrent();
		this.drawnHue = -1f;

		// The page of an open tab: the only picture of the themes made to have their text color over it
		background = JournalArt.CreatePicture(this.transform, "Page", JournalArt.TAB_OPEN, PAGE.x, PAGE.y, PAGE.width, PAGE.height);
		background.type = Image.Type.Sliced;
		background.raycastTarget = true;
		this.page = background.gameObject;

		this.title = AddKey(JournalArt.CreateText(this.page.transform, "Title", SQUARE.x, 14f, PAGE.width - 2f*SQUARE.x, 60f, TITLE_SIZE, JournalArt.INK, TextAlignmentOptions.Center, title:true), null);

		BuildShapes();
		BuildValues();
		BuildButtons();
		BuildRecent();
	}

	private void BuildShapes(){
		this.squarePixels = new Color32[SQUARE_PIXELS*SQUARE_PIXELS];
		this.squareTexture = CreateTexture("Color Picker Square", SQUARE_PIXELS, SQUARE_PIXELS);
		this.hueTexture = CreateTexture("Color Picker Hues", 1, SQUARE_PIXELS);
		DrawHueBar();

		RectTransform square = CreateArea("Square", SQUARE, this.squareTexture, point => SetHSV(this.hue, point.x, point.y));
		RectTransform bar = CreateArea("Hue Bar", HUE_BAR, this.hueTexture, point => SetHSV(point.y, this.saturation, this.value));

		// Black around white, to be seen over any color
		this.squareMarker = CreateMarker(square, new Vector2(22f, 22f));
		this.squareMarkerColor = AddLayer(AddLayer(this.squareMarker, Color.white, 2f).rectTransform, Color.white, 3f);
		this.hueMarker = CreateMarker(bar, new Vector2(8f, 10f));
		AddLayer(this.hueMarker, Color.white, 2f);
	}

	private void BuildValues(){
		float half = (VALUES_WIDTH - 10f) / 2f;

		this.beforeImage = CreateSwatch("Before", "character.color.before", VALUES_X, half);
		this.nowImage = CreateSwatch("Now", "character.color.now", VALUES_X + half + 10f, half);
		this.fields = new TMP_InputField[FIELD_KEYS.Length];

		for(int i=0; i < FIELD_KEYS.Length; i++){
			int field = i; // Each listener keeps its own
			float y = FIELDS_Y + i*FIELD_STEP;

			AddKey(JournalArt.CreateText(this.page.transform, "Label", VALUES_X, y, VALUES_WIDTH - FIELD_WIDTH - 10f, FIELD_HEIGHT, TEXT_SIZE, JournalArt.LABEL, TextAlignmentOptions.MidlineLeft), FIELD_KEYS[i]);
			this.fields[i] = CreateField(VALUES_X + VALUES_WIDTH - FIELD_WIDTH, y, field == HEX);
			this.fields[i].onEndEdit.AddListener(text => OnFieldEdited(field, text));
		}
	}

	private void BuildButtons(){
		CreateButton("CopyButton", "character.color.copy", 30f, BUTTONS_Y, 160f, Copy);
		CreateButton("PasteButton", "character.color.paste", 200f, BUTTONS_Y, 160f, Paste);
		CreateButton("RevertButton", "character.color.revert", 370f, BUTTONS_Y, 180f, Revert);
		CreateButton("DoneButton", "character.color.done", 690f, RECENT_Y - 7f, 180f, Close);

		this.message = JournalArt.CreateText(this.page.transform, "Message", 565f, BUTTONS_Y, 305f, BUTTON_HEIGHT, TEXT_SIZE, JournalArt.VALUE, TextAlignmentOptions.MidlineLeft);
		this.message.textWrappingMode = TextWrappingModes.Normal; // Some languages need two lines
	}

	private void BuildRecent(){
		ColorBlock colors = ColorBlock.defaultColorBlock;
		Navigation navigation = new Navigation();

		// The button tints the frame around the color
		colors.normalColor = JournalArt.BAR_FRAME;
		colors.selectedColor = JournalArt.BAR_FRAME;
		colors.highlightedColor = JournalArt.VALUE;
		colors.pressedColor = JournalArt.VALUE;
		colors.disabledColor = JournalArt.LINE;
		navigation.mode = Navigation.Mode.None;

		AddKey(JournalArt.CreateText(this.page.transform, "Label", 30f, RECENT_Y, RECENT_X - 40f, RECENT_SIZE, TEXT_SIZE, JournalArt.LABEL, TextAlignmentOptions.MidlineLeft), "character.color.recent");

		this.recentButtons = new Button[RECENT_AMOUNT];
		this.recentImages = new Image[RECENT_AMOUNT];

		for(int i=0; i < RECENT_AMOUNT; i++){
			int index = i; // Each listener keeps its own
			Image frame = JournalArt.CreateBlock(this.page.transform, "RecentColor", Color.white, RECENT_X + i*RECENT_STEP, RECENT_Y, RECENT_SIZE, RECENT_SIZE);
			Button button = frame.gameObject.AddComponent<Button>();

			frame.raycastTarget = true;
			button.targetGraphic = frame;
			button.colors = colors;
			button.navigation = navigation;
			button.onClick.AddListener(() => PickRecent(index));
			UIClickSound.AddTo(frame.gameObject);

			this.recentButtons[i] = button;
			this.recentImages[i] = AddLayer(frame.rectTransform, Color.white, FRAME);
		}
	}

	private static Texture2D CreateTexture(string name, int width, int height){
		Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);

		texture.name = name;
		texture.filterMode = FilterMode.Point;
		texture.wrapMode = TextureWrapMode.Clamp;
		return texture;
	}

	// A framed texture that reports where it's pressed
	private RectTransform CreateArea(string name, Rect place, Texture2D texture, Action<Vector2> onMoved){
		RectTransform rect;
		RawImage image;

		JournalArt.CreateBlock(this.page.transform, name + " Frame", JournalArt.BAR_FRAME, place.x - FRAME, place.y - FRAME, place.width + 2f*FRAME, place.height + 2f*FRAME);
		rect = JournalArt.CreateRect(this.page.transform, name, place.x, place.y, place.width, place.height);
		image = rect.gameObject.AddComponent<RawImage>();
		image.texture = texture;
		rect.gameObject.AddComponent<ColorPickerArea>().onMoved = onMoved;
		return rect;
	}

	// Placed by its anchors, so its position is the 0 to 1 value it marks. size is what it adds to the space between them
	private static RectTransform CreateMarker(Transform parent, Vector2 size){
		RectTransform rect = JournalArt.CreateRect(parent, "Marker");
		Image image = rect.gameObject.AddComponent<Image>();

		image.color = Color.black;
		image.raycastTarget = false;
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.anchoredPosition = Vector2.zero;
		rect.sizeDelta = size;
		return rect;
	}

	// A plain color over its parent, leaving a border of it
	private static Image AddLayer(Transform parent, Color color, float border){
		RectTransform rect = JournalArt.CreateRect(parent, "Color");
		Image image = rect.gameObject.AddComponent<Image>();

		JournalArt.Fill(rect, border);
		image.color = color;
		image.raycastTarget = false;
		return image;
	}

	private Image CreateSwatch(string name, string key, float x, float width){
		Image frame;

		AddKey(JournalArt.CreateText(this.page.transform, name + " Label", x, 74f, width, 26f, CAPTION_SIZE, JournalArt.LABEL, TextAlignmentOptions.Center), key);
		frame = JournalArt.CreateBlock(this.page.transform, name, JournalArt.BAR_FRAME, x, 102f, width, 46f);
		return AddLayer(frame.rectTransform, Color.white, FRAME);
	}

	private void CreateButton(string name, string key, float x, float y, float width, UnityEngine.Events.UnityAction action){
		Button button = JournalArt.CreateButton(this.page.transform, name, "", x, y, width, BUTTON_HEIGHT, action);

		AddKey(button.GetComponentInChildren<TextMeshProUGUI>(), key);
		UIClickSound.AddTo(button.gameObject);
	}

	private TMP_InputField CreateField(float x, float y, bool isHex){
		RectTransform rect = JournalArt.CreateRect(this.page.transform, "Field", x, y, FIELD_WIDTH, FIELD_HEIGHT);
		Navigation navigation = new Navigation();
		Color selection = JournalArt.LIGHT_TEXT;
		RectTransform viewport;
		TextMeshProUGUI text;
		TMP_InputField field;
		Image background;

		// Input fields set themselves up when they're enabled, so they need all of their parts before that
		rect.gameObject.SetActive(false);

		background = rect.gameObject.AddComponent<Image>();
		background.sprite = JournalArt.GetSprite(JournalArt.TOOLTIP);
		background.type = Image.Type.Sliced;

		viewport = JournalArt.CreateRect(rect, "Viewport");
		JournalArt.Fill(viewport, 6f);
		viewport.gameObject.AddComponent<RectMask2D>();

		text = JournalArt.CreateText(viewport, "Text", TEXT_SIZE, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Center);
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
		field.caretColor = JournalArt.LIGHT_TEXT;
		field.selectionColor = selection;

		// The Hex field has no limit: it also takes the other ways of writing a color (see ColorText)
		if(!isHex){
			field.contentType = TMP_InputField.ContentType.IntegerNumber;
			field.characterLimit = 3;
		}

		rect.gameObject.SetActive(true);
		return field;
	}

	// Shows the text of a key, in the player's language even if it changes later
	private static LocalizedText AddKey(TextMeshProUGUI text, string key){
		LocalizedText localized = text.gameObject.AddComponent<LocalizedText>();

		if(key != null)
			localized.SetKey(key);

		return localized;
	}

	private void DestroyTextures(){
		if(this.squareTexture != null)
			Object.Destroy(this.squareTexture);
		if(this.hueTexture != null)
			Object.Destroy(this.hueTexture);

		this.squareTexture = null;
		this.hueTexture = null;
	}
}
