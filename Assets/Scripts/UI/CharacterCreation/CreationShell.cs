using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. What the three screens of character creation share: the journal, the tabs of the steps over it, Back and Next under it, and the message that says
what is missing. Each CharacterCreationStep has its own, built in its Canvas. See Game Details/Character_Creation.md
	The Canvas is always 1920 units wide, so ultrawide screens have less than 1080 units of height: everything shrinks to fit them, like the inventory's journal
*/
public class CreationShell : MonoBehaviour{
	private static readonly Vector2 DESIGN_SIZE = new Vector2(1920f, 1080f);
	// The backdrop covers screens from 21:9 to 4:3. Taller ones stretch it
	private static readonly Vector2 BACKDROP_SIZE = new Vector2(1920f, 1440f);

	private static readonly float COVER_X = 180f;
	private static readonly float COVER_Y = 80f;
	private static readonly float COVER_HEIGHT = 790f;
	private static readonly float BOOK_WIDTH = 1560f;
	private static readonly float SHADOW_HEIGHT = 14f;
	// The closed journal is made of two pieces of the open book's picture, so themes don't need another one: its left page, and its right border
	private static readonly float LEFT_PIECE_WIDTH = 700f;
	private static readonly float RIGHT_PIECE_WIDTH = 80f;

	private static readonly float PAGE_Y = 128f;
	private static readonly float LEFT_PAGE_X = 228f;
	private static readonly float RIGHT_PAGE_X = 1008f;

	private static readonly float BUTTONS_Y = 908f;
	private static readonly Vector2 BUTTON_SIZE = new Vector2(300f, 72f);

	private static readonly float TAB_PADDING = 42f;
	private static readonly float TAB_HEIGHT = 60f;

	private static readonly float FLASH_TIME = 2.2f;
	private static readonly float FLASH_PERIOD = 0.55f;
	private static readonly float FLASH_BORDER = 6f;

	private CharacterCreationStep step;
	private RectTransform canvasRect;
	private RectTransform design;
	private RectTransform backdrop; // null on the closed journal
	private float fittedHeight = -1f;

	private Button[] tabs;
	private TextMeshProUGUI[] tabTexts;
	private GameObject[] tabChecks;
	private Image[] tabCheckImages;

	private GameObject message;
	private TextMeshProUGUI messageText;

	private RectTransform flash;
	private Image[] flashEdges = new Image[4];
	private float flashEnd = 0f;


	// openBook: two pages on a plain backdrop. Otherwise only the left page, with whatever is behind the menu at its right
	public static CreationShell Create(Transform canvas, CharacterCreationStep step, bool openBook, string nextKey){
		RectTransform root = JournalArt.CreateRect(canvas, "CreationUI");
		CreationShell shell = root.gameObject.AddComponent<CreationShell>();

		shell.step = step;
		shell.canvasRect = (RectTransform)canvas;

		if(openBook)
			shell.BuildBackdrop(root);

		shell.design = JournalArt.CreateRect(root, "Journal");
		Center(shell.design, DESIGN_SIZE);

		// The tabs are behind the journal, which covers their lower edge
		shell.BuildTabs();
		shell.BuildCover(openBook);
		shell.BuildButtons(openBook, nextKey);
		shell.FitToCanvas();
		return shell;
	}

	public RectTransform GetDesign(){return this.design;}
	public RectTransform CreateLeftPage(){return CreatePage("LeftPage", LEFT_PAGE_X);}
	public RectTransform CreateRightPage(){return CreatePage("RightPage", RIGHT_PAGE_X);}

	// Marks the open step and the finished ones
	public void RefreshTabs(){
		for(int i=0; i < this.tabs.Length; i++){
			CharacterCreationStep other = this.step.GetStep(i);
			bool open = other == this.step;
			string hover = open ? JournalArt.TAB_OPEN : JournalArt.TAB_HOVER;

			this.tabs[i].image.sprite = JournalArt.GetSprite(open ? JournalArt.TAB_OPEN : JournalArt.TAB);
			JournalArt.SetButtonSprites(this.tabs[i], hover, hover);
			this.tabTexts[i].color = open ? JournalArt.OPEN_TAB_TEXT : JournalArt.LIGHT_TEXT;
			this.tabCheckImages[i].color = open ? JournalArt.BONUS : JournalArt.LIGHT_TEXT;
			this.tabChecks[i].SetActive(other.GetMissing() == null);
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

	private void FitToCanvas(){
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

	private static void Center(RectTransform rect, Vector2 size){
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = size;
		rect.anchoredPosition = Vector2.zero;
	}

	private RectTransform CreatePage(string name, float x){
		return JournalArt.CreateRect(this.design, name, x, PAGE_Y, CreationArt.PAGE_WIDTH, CreationArt.PAGE_HEIGHT);
	}

	// The theme's tint, which is see-through, over a plain color of the theme
	private void BuildBackdrop(RectTransform root){
		Image tint;

		this.backdrop = JournalArt.CreateBlock(root, "Backdrop", JournalArt.BAR_BACKGROUND, 0f, 0f, 0f, 0f).rectTransform;
		Center(this.backdrop, BACKDROP_SIZE);

		tint = JournalArt.CreatePicture(this.backdrop, "Tint", JournalArt.BACKGROUND, 0f, 0f, 0f, 0f);
		JournalArt.Fill(tint.rectTransform);
	}

	private void BuildCover(bool openBook){
		float width = LEFT_PIECE_WIDTH + RIGHT_PIECE_WIDTH;

		if(openBook){
			width = BOOK_WIDTH;
			JournalArt.CreatePicture(this.design, "Book", JournalArt.BOOK, COVER_X, COVER_Y, BOOK_WIDTH, COVER_HEIGHT);
		}
		else{
			CreateBookPiece("LeftPiece", COVER_X, 0f, LEFT_PIECE_WIDTH);
			CreateBookPiece("RightPiece", COVER_X + LEFT_PIECE_WIDTH, BOOK_WIDTH - RIGHT_PIECE_WIDTH, RIGHT_PIECE_WIDTH);
		}

		JournalArt.CreateBlock(this.design, "Shadow", JournalArt.SHADOW, COVER_X, COVER_Y + COVER_HEIGHT, width, SHADOW_HEIGHT);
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

	// Each tab is as wide as its word, which changes with the language
	private void BuildTabs(){
		RectTransform row = JournalArt.CreateRect(this.design, "Tabs", 240f, 24f, 1440f, TAB_HEIGHT);
		HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
		int amount = this.step.GetStepCount();

		SetLayout(layout, 8f);
		layout.childAlignment = TextAnchor.UpperLeft;

		this.tabs = new Button[amount];
		this.tabTexts = new TextMeshProUGUI[amount];
		this.tabChecks = new GameObject[amount];
		this.tabCheckImages = new Image[amount];

		for(int i=0; i < amount; i++)
			CreateTab(row, i);
	}

	private void CreateTab(RectTransform row, int index){
		Image image = JournalArt.CreatePicture(row, "StepTab", JournalArt.TAB, 0f, 0f, 0f, TAB_HEIGHT);
		HorizontalLayoutGroup layout = image.gameObject.AddComponent<HorizontalLayoutGroup>();
		TextMeshProUGUI text = JournalArt.CreateText(image.transform, "Label", 32f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Center);
		RectTransform check = JournalArt.CreateRect(image.transform, "CheckSpace");
		LayoutElement space = check.gameObject.AddComponent<LayoutElement>();

		SetLayout(layout, 4f);
		layout.padding = new RectOffset((int)TAB_PADDING, (int)TAB_PADDING, 0, 4);

		text.enableAutoSizing = false;
		text.overflowMode = TextOverflowModes.Overflow;
		text.text = Localization.Get(this.step.GetStep(index).GetTitleKey());

		space.minWidth = CreationArt.CHECK_SIZE.x;
		space.preferredWidth = CreationArt.CHECK_SIZE.x;

		this.tabs[index] = JournalArt.AddButton(image, JournalArt.TAB_HOVER, JournalArt.TAB_HOVER, () => this.step.GoTo(index));
		this.tabTexts[index] = text;
		this.tabChecks[index] = check.gameObject;
		this.tabCheckImages[index] = CreationArt.CreateCheck(check, 0f, 16f, JournalArt.LIGHT_TEXT);
		UIClickSound.AddTo(image.gameObject);
	}

	private static void SetLayout(HorizontalLayoutGroup layout, float spacing){
		layout.spacing = spacing;
		layout.childControlWidth = true;
		layout.childControlHeight = true;
		layout.childForceExpandWidth = false;
		layout.childForceExpandHeight = true;
	}

	private void BuildButtons(bool openBook, string nextKey){
		float nextX = COVER_X + (openBook ? BOOK_WIDTH : LEFT_PIECE_WIDTH + RIGHT_PIECE_WIDTH) - BUTTON_SIZE.x;
		RectTransform box;

		// The name of BackButton gives it the sound of going back (UI_SOUNDS.json)
		CreateButton("BackButton", "common.back", COVER_X, this.step.Back);
		CreateButton("NextButton", nextKey, nextX, this.step.Next);

		// Between the buttons, or under them when there is no space
		box = openBook ? CreationArt.CreateBox(this.design, "Message", 500f, 914f, 920f, 60f) : CreationArt.CreateBox(this.design, "Message", COVER_X, 992f, 780f, 60f);
		this.message = box.gameObject;
		this.messageText = JournalArt.CreateText(box, "Text", 32f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Center);
		this.messageText.rectTransform.offsetMin = new Vector2(20f, 4f);
		this.messageText.rectTransform.offsetMax = new Vector2(-20f, -4f);
		this.message.SetActive(false);
	}

	private void CreateButton(string name, string key, float x, UnityEngine.Events.UnityAction action){
		CreationOption.Create(this.design, name, CreationOptionStyle.BUTTON, x, BUTTONS_Y, BUTTON_SIZE.x, BUTTON_SIZE.y, action)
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
