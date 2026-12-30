using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using TMPro;

/*
Client only. The journal as the frame of a screen of the Menu scene, and of Options inside a world: the book, the backdrop behind it, the buttons under it, the message that says what is
missing and the border that blinks around it. It can have tabs over it, like the ones of Options (JournalMenu) and Character Creation (CreationShell)
	The Canvas is always 1920 units wide, so ultrawide screens have less than 1080 units of height: everything shrinks to fit them, like the inventory's journal
*/
public class JournalShell : MonoBehaviour{
	protected static readonly Vector2 DESIGN_SIZE = new Vector2(1920f, 1080f);
	// The backdrop covers screens from 21:9 to 4:3. Taller ones stretch it
	private static readonly Vector2 BACKDROP_SIZE = new Vector2(1920f, 1440f);

	protected static readonly float COVER_X = 180f; // Of the open book, and of the closed one when it's at the left side
	private static readonly float COVER_Y = 80f;
	private static readonly float COVER_HEIGHT = 790f;
	private static readonly float BOOK_WIDTH = 1560f;
	private static readonly float SHADOW_HEIGHT = 14f;
	// The closed journal is made of two pieces of the open book's picture, so themes don't need another one: its left page, and its right border
	private static readonly float LEFT_PIECE_WIDTH = 700f;
	private static readonly float RIGHT_PIECE_WIDTH = 80f;
	private static readonly float CLOSED_WIDTH = LEFT_PIECE_WIDTH + RIGHT_PIECE_WIDTH;

	// From the left side of the cover
	private static readonly float LEFT_PAGE_X = 48f;
	private static readonly float RIGHT_PAGE_X = 828f;
	private static readonly float PAGE_Y = 128f;

	private static readonly float BUTTONS_Y = 908f;
	private static readonly Vector2 BUTTON_SIZE = new Vector2(300f, 72f);

	private static readonly Rect TABS = new Rect(240f, 24f, 1440f, 60f);
	private static readonly float TAB_PADDING = 42f;
	private static readonly float TAB_SPACING = 8f;

	private static readonly float FLASH_TIME = 2.2f;
	private static readonly float FLASH_PERIOD = 0.55f;
	private static readonly float FLASH_BORDER = 6f;

	private RectTransform canvasRect;
	private RectTransform design;
	private RectTransform backdrop; // null when the menu shows what is behind it
	private float coverX = COVER_X;
	private bool openBook;
	private float fittedHeight = -1f;

	protected Button[] tabs; // null without them
	private TextMeshProUGUI[] tabTexts;

	private GameObject message;
	private TextMeshProUGUI messageText;

	private RectTransform flash;
	private Image[] flashEdges = new Image[4];
	private float flashEnd = 0f;


	// A journal in the middle of the screen, over the backdrop, with its pages filled by the menu and two buttons under it. Closed, it only has the left page
	// tabKeys: text keys of its tabs, if it has them. onTab is told which one was clicked
	// seeThrough: the backdrop only tints what is behind it, like the journal inside a world
	public static JournalShell Create(Transform canvas, string name, bool openBook, string[] tabKeys=null, Action<int> onTab=null, bool seeThrough=false){
		JournalShell shell = JournalArt.CreateRect(canvas, name).gameObject.AddComponent<JournalShell>();

		shell.Setup(canvas, openBook, openBook ? COVER_X : (DESIGN_SIZE.x - CLOSED_WIDTH) / 2f, true, seeThrough:seeThrough);

		// The tabs are behind the journal, which covers their lower edge
		if(tabKeys != null)
			shell.BuildTabs(tabKeys, onTab);

		shell.BuildCover();
		shell.BuildMessage();
		shell.FitToCanvas();
		return shell;
	}

	public RectTransform GetDesign(){return this.design;}
	public RectTransform CreateLeftPage(){return CreatePage("LeftPage", LEFT_PAGE_X);}
	public RectTransform CreateRightPage(){return CreatePage("RightPage", RIGHT_PAGE_X);}

	// The button under the left side of the journal, which goes back. The names of the objects choose their click sounds (UI_SOUNDS.json)
	public CreationOption AddLeftButton(string name, string key, UnityAction action){
		return CreateButton(name, key, this.coverX, action);
	}

	// The button under the right side of the journal, which goes on
	public CreationOption AddRightButton(string name, string key, UnityAction action){
		return CreateButton(name, key, this.coverX + GetCoverWidth() - BUTTON_SIZE.x, action);
	}

	// Marks a tab as the open one
	public void ShowOpenTab(int index){
		for(int i=0; i < this.tabs.Length; i++){
			bool open = i == index;
			string hover = open ? JournalArt.TAB_OPEN : JournalArt.TAB_HOVER;

			this.tabs[i].image.sprite = JournalArt.GetSprite(open ? JournalArt.TAB_OPEN : JournalArt.TAB);
			JournalArt.SetButtonSprites(this.tabs[i], hover, hover);
			this.tabTexts[i].color = open ? JournalArt.OPEN_TAB_TEXT : JournalArt.LIGHT_TEXT;
		}
	}

	public void ShowMessage(string text){
		this.messageText.text = text;
		this.message.SetActive(true);
	}

	public void HideMessage(){
		this.message.SetActive(false);
	}

	// Blinks a border around something, to show where to look
	public void Flash(RectTransform target){
		if(target == null)
			return;

		// It was inside of something that was rebuilt since
		if(this.flash == null)
			BuildFlash();

		this.flash.SetParent(target, false);
		this.flash.SetAsLastSibling();
		JournalArt.Fill(this.flash, -FLASH_BORDER);
		this.flash.gameObject.SetActive(true);
		this.flashEnd = Time.unscaledTime + FLASH_TIME;
		RefreshFlash();
	}

	void LateUpdate(){
		FitToCanvas();
		RefreshFlash();
	}

	void OnDisable(){
		this.flashEnd = 0f;
	}

	private void RefreshFlash(){
		Color color;

		if(this.flash == null || !this.flash.gameObject.activeSelf)
			return;

		if(Time.unscaledTime >= this.flashEnd){
			this.flash.gameObject.SetActive(false);
			return;
		}

		color = JournalArt.ALERT;
		color.a = Mathf.PingPong((this.flashEnd - Time.unscaledTime) / FLASH_PERIOD, 1f);

		foreach(Image edge in this.flashEdges)
			edge.color = color;
	}

	protected void FitToCanvas(){
		float height = this.canvasRect.rect.height;
		float scale;

		if(height == this.fittedHeight)
			return;

		this.fittedHeight = height;
		scale = Mathf.Min(1f, height / DESIGN_SIZE.y);
		this.design.localScale = new Vector3(scale, scale, 1f);

		if(this.backdrop != null){
			scale = Mathf.Max(1f, height / BACKDROP_SIZE.y);
			this.backdrop.localScale = new Vector3(scale, scale, 1f);
		}
	}


	/*
	=========================================================================
	Building
	*/

	// The first thing to call. openBook: two pages, otherwise only the left one. x is where the cover starts
	protected void Setup(Transform canvas, bool openBook, float x, bool hasBackdrop, bool seeThrough=false){
		this.canvasRect = (RectTransform)canvas;
		this.openBook = openBook;
		this.coverX = x;

		if(hasBackdrop)
			BuildBackdrop(seeThrough);

		this.design = JournalArt.CreateRect(this.transform, "Journal");
		Center(this.design, DESIGN_SIZE);
	}

	protected void BuildCover(){
		if(this.openBook)
			JournalArt.CreatePicture(this.design, "Book", JournalArt.BOOK, this.coverX, COVER_Y, BOOK_WIDTH, COVER_HEIGHT);
		else{
			CreateBookPiece("LeftPiece", this.coverX, 0f, LEFT_PIECE_WIDTH);
			CreateBookPiece("RightPiece", this.coverX + LEFT_PIECE_WIDTH, BOOK_WIDTH - RIGHT_PIECE_WIDTH, RIGHT_PIECE_WIDTH);
		}

		JournalArt.CreateBlock(this.design, "Shadow", JournalArt.SHADOW, this.coverX, COVER_Y + COVER_HEIGHT, GetCoverWidth(), SHADOW_HEIGHT);
	}

	// Before the cover. Each tab is as wide as its word, which changes with the language
	protected void BuildTabs(string[] keys, Action<int> onTab){
		RectTransform row = JournalArt.CreateRect(this.design, "Tabs", TABS.x, TABS.y, TABS.width, TABS.height);
		HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();

		SetTabLayout(layout, TAB_SPACING);
		layout.childAlignment = TextAnchor.UpperLeft;
		this.tabs = new Button[keys.Length];
		this.tabTexts = new TextMeshProUGUI[keys.Length];

		for(int i=0; i < keys.Length; i++)
			CreateTab(row, i, keys[i], onTab);
	}

	private void CreateTab(RectTransform row, int index, string key, Action<int> onTab){
		Image image = JournalArt.CreatePicture(row, "Tab", JournalArt.TAB, 0f, 0f, 0f, TABS.height);
		HorizontalLayoutGroup layout = image.gameObject.AddComponent<HorizontalLayoutGroup>();
		TextMeshProUGUI text = JournalArt.CreateText(image.transform, "Label", 32f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Center);

		SetTabLayout(layout, 4f);
		layout.padding = new RectOffset((int)TAB_PADDING, (int)TAB_PADDING, 0, 4);

		text.enableAutoSizing = false;
		text.overflowMode = TextOverflowModes.Overflow;
		text.text = Localization.Get(key);

		this.tabs[index] = JournalArt.AddButton(image, JournalArt.TAB_HOVER, JournalArt.TAB_HOVER, () => onTab(index));
		this.tabTexts[index] = text;
		UIClickSound.AddTo(image.gameObject);
	}

	private static void SetTabLayout(HorizontalLayoutGroup layout, float spacing){
		layout.spacing = spacing;
		layout.childControlWidth = true;
		layout.childControlHeight = true;
		layout.childForceExpandWidth = false;
		layout.childForceExpandHeight = true;
	}

	// Between the buttons, or under them when there is no space
	protected void BuildMessage(){
		RectTransform box = this.openBook ? CreationArt.CreateBox(this.design, "Message", this.coverX + 320f, 914f, 920f, 60f)
			: CreationArt.CreateBox(this.design, "Message", this.coverX, 992f, CLOSED_WIDTH, 60f);

		this.message = box.gameObject;
		this.messageText = JournalArt.CreateText(box, "Text", 32f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Center);
		this.messageText.rectTransform.offsetMin = new Vector2(20f, 4f);
		this.messageText.rectTransform.offsetMax = new Vector2(-20f, -4f);
		this.message.SetActive(false);
	}

	private float GetCoverWidth(){return this.openBook ? BOOK_WIDTH : CLOSED_WIDTH;}

	private static void Center(RectTransform rect, Vector2 size){
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = size;
		rect.anchoredPosition = Vector2.zero;
	}

	private RectTransform CreatePage(string name, float x){
		return JournalArt.CreateRect(this.design, name, this.coverX + x, PAGE_Y, CreationArt.PAGE_WIDTH, CreationArt.PAGE_HEIGHT);
	}

	// The theme's tint, which is see-through, over a plain color of the theme or over what is behind the menu
	private void BuildBackdrop(bool seeThrough){
		Image tint;

		this.backdrop = JournalArt.CreateRect(this.transform, "Backdrop");

		if(!seeThrough)
			JournalArt.Fill(JournalArt.CreateBlock(this.backdrop, "Color", JournalArt.BAR_BACKGROUND, 0f, 0f, 0f, 0f).rectTransform);

		Center(this.backdrop, BACKDROP_SIZE);

		tint = JournalArt.CreatePicture(this.backdrop, "Tint", JournalArt.BACKGROUND, 0f, 0f, 0f, 0f);
		JournalArt.Fill(tint.rectTransform);
	}

	// Part of the book's picture, from "from" units after its left side
	private void CreateBookPiece(string name, float x, float from, float width){
		RawImage image = JournalArt.CreateRect(this.design, name, x, COVER_Y, width, COVER_HEIGHT).gameObject.AddComponent<RawImage>();
		Sprite book = JournalArt.GetSprite(JournalArt.BOOK);

		if(book != null)
			image.texture = book.texture;

		image.uvRect = new Rect(from / BOOK_WIDTH, 0f, width / BOOK_WIDTH, 1f);
		image.raycastTarget = false;
	}

	private CreationOption CreateButton(string name, string key, float x, UnityAction action){
		return CreationOption.Create(this.design, name, CreationOptionStyle.BUTTON, x, BUTTONS_Y, BUTTON_SIZE.x, BUTTON_SIZE.y, action)
			.AddLabel(Localization.Get(key), 38f, TextAlignmentOptions.Center, margin:16f);
	}

	private void BuildFlash(){
		// Left, right, bottom and top
		Vector2[] mins = new Vector2[]{new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(0f, 1f)};
		Vector2[] maxs = new Vector2[]{new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f), new Vector2(1f, 1f)};

		this.flash = JournalArt.CreateRect(this.design, "Flash");

		for(int i=0; i < this.flashEdges.Length; i++){
			this.flashEdges[i] = JournalArt.CreateBlock(this.flash, "Edge", JournalArt.ALERT, 0f, 0f, 0f, 0f);

			RectTransform rect = this.flashEdges[i].rectTransform;
			rect.anchorMin = mins[i];
			rect.anchorMax = maxs[i];
			rect.pivot = new Vector2(maxs[i].x, mins[i].y == 1f ? 1f : 0f);
			rect.anchoredPosition = Vector2.zero;
			rect.sizeDelta = i < 2 ? new Vector2(FLASH_BORDER, 0f) : new Vector2(0f, FLASH_BORDER);
		}
	}
}