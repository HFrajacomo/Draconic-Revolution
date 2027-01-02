using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. The inventory screen, drawn as an open book. See Game Details/Journal_UI.md
	Built in code by PlayerInventoryManager.Init (no scene objects), in the inventory's Canvas. It only holds the layout: the slots, the held stack
	and every rule about items are still in PlayerInventoryManager and ContainerInventoryManager, which put their slots on these pages

	Sections (tabs over the book):
		Inventory: the equipment on the left page, or the open container, and the backpack on the right one. Both hotbars are under the book
		Crafting: JournalCraftingPage, on both pages, with the recipes of the Free Crafting station
		Character: JournalCharacterPage, on both pages
		Skills: JournalSkillsPage, on both pages. Clicking a skill shows its skill tree there instead (JournalSkillTreePage)
	Keys and tabs change sections through PlayerInventoryManager.ShowSection, which first puts away what the cursor holds

	Pages are only written again when something they show changed: MarkDirty sets a flag, checked once per frame while the journal is open
	The Canvas is always 1920 units wide, so ultrawide screens have less than 1080 units of height: the whole journal shrinks to fit them
	Behind it, the theme's background tints the world, which stays visible. It never shrinks, so it covers the whole screen
	Its look is the player's UI theme (UITheme). When the theme or the language changes, PlayerInventoryManager.Rebuild builds another one
*/
public class JournalUI : MonoBehaviour {
	// Size of the design. Everything is placed in these units, from the top left corner
	private static readonly Vector2 DESIGN_SIZE = new Vector2(1920f, 1080f);
	// The background covers screens from 21:9 to 4:3. Taller ones stretch it
	private static readonly Vector2 BACKGROUND_SIZE = new Vector2(1920f, 1440f);
	private static readonly float SHADOW_HEIGHT = 14f;

	public static readonly float PAGE_WIDTH = 684f;
	private static readonly float PAGE_HEIGHT = 694f;
	private static readonly float PAGE_Y = 128f;
	private static readonly float LEFT_PAGE_X = 228f;
	private static readonly float RIGHT_PAGE_X = 1008f;

	// Slots and buttons of a page
	private static readonly float SCROLL_Y = 68f;
	private static readonly float SCROLL_HEIGHT = 500f;
	private static readonly float BUTTONS_Y = 613f;
	private static readonly float BUTTON_HEIGHT = 60f;
	private static readonly float SORT_WIDTH = 240f;

	private static readonly float TAB_PADDING = 42f;
	private static readonly int SECTIONS = System.Enum.GetValues(typeof(JournalSection)).Length;

	private PlayerInventoryManager manager;
	private RectTransform rect;
	private RectTransform canvasRect;
	private RectTransform background;
	private float fittedHeight = -1f;
	private bool dirty = true;
	private JournalSection section = JournalSection.INVENTORY;

	private GameObject inventoryRoot;
	private GameObject craftingRoot;
	private GameObject characterRoot;
	private GameObject skillsRoot;
	private GameObject skillTreeRoot; // null until a skill tree is opened
	private GameObject trayRoot; // Both hotbars
	private RectTransform equipmentRoot;
	private RectTransform containerRoot;
	private RectTransform itemHotbar;
	private RectTransform actionHotbar;
	private ScrollRect bagScroll;
	private TextMeshProUGUI bagCounter;
	private JournalEquipmentPage equipmentPage;
	private JournalCraftingPage craftingPage;
	private JournalCharacterPage characterPage;
	private JournalSkillsPage skillsPage;
	private JournalSkillTreePage skillTreePage; // The last one opened
	private bool showsSkillTree = false; // In the Skills section: the skill tree, and not the list of skills

	// Tabs, in the order of JournalSection
	private Button[] tabs = new Button[SECTIONS];
	private TextMeshProUGUI[] tabTexts = new TextMeshProUGUI[SECTIONS];


	public static JournalUI Create(PlayerInventoryManager manager){
		RectTransform background = JournalArt.CreatePicture(manager.transform, "JournalBackground", JournalArt.BACKGROUND, 0f, 0f, 0f, 0f).rectTransform;
		RectTransform rect = JournalArt.CreateRect(manager.transform, "Journal");
		JournalUI journal = rect.gameObject.AddComponent<JournalUI>();

		Center(background, BACKGROUND_SIZE);
		Center(rect, DESIGN_SIZE);

		journal.manager = manager;
		journal.rect = rect;
		journal.background = background;
		journal.canvasRect = (RectTransform)manager.transform;
		journal.Build();
		journal.SetSection(JournalSection.INVENTORY);
		return journal;
	}

	// Destroyed at the end of the frame, with everything on its pages
	public void Remove(){
		Destroy(this.background.gameObject);
		Destroy(this.gameObject);
	}

	// Places a rect in the middle of the screen
	private static void Center(RectTransform rect, Vector2 size){
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = size;
		rect.anchoredPosition = Vector2.zero;
	}

	// The title of a page
	public static TextMeshProUGUI CreateHeader(RectTransform page, float y, string title){
		TextMeshProUGUI text = JournalArt.CreateText(page, "Title", 0f, y, PAGE_WIDTH, 56f, 54f, JournalArt.INK, TextAlignmentOptions.Left, title:true);

		text.text = title;
		return text;
	}

	// The "used/total" of a page with slots, at the right end of its title
	public static TextMeshProUGUI CreateCounter(RectTransform page){
		return JournalArt.CreateText(page, "Counter", PAGE_WIDTH - 140f, 0f, 140f, 56f, 32f, JournalArt.LABEL, TextAlignmentOptions.Right);
	}

	// The scrolling area for the slots of a page
	public static ScrollRect CreatePageScroll(RectTransform page){
		return JournalArt.CreateSlotScroll(page, "ScrollArea", 0f, SCROLL_Y, PAGE_WIDTH, SCROLL_HEIGHT);
	}

	// A button under the slots of a page
	public static Button CreatePageButton(RectTransform page, string name, string label, float x, float width, UnityEngine.Events.UnityAction action){
		return JournalArt.CreateButton(page, name, label, x, BUTTONS_Y, width, BUTTON_HEIGHT, action);
	}

	private void Build(){
		RectTransform inventory, crafting, character, skills, bag, hotbars, tray;

		// The tabs are behind the book, which covers their lower edge
		BuildTabs();
		JournalArt.CreatePicture(this.rect, "Book", JournalArt.BOOK, 180f, 80f, 1560f, 790f);
		JournalArt.CreateBlock(this.rect, "BookShadow", JournalArt.SHADOW, 180f, 870f, 1560f, SHADOW_HEIGHT);

		// Inventory section
		inventory = JournalArt.CreateRect(this.rect, "InventorySection");
		this.inventoryRoot = inventory.gameObject;

		this.equipmentRoot = CreatePage(inventory, "EquipmentPage", LEFT_PAGE_X);
		this.equipmentPage = new JournalEquipmentPage(this.manager, this.equipmentRoot);

		this.containerRoot = CreatePage(inventory, "ContainerPage", LEFT_PAGE_X);
		this.containerRoot.gameObject.SetActive(false);

		bag = CreatePage(inventory, "BagPage", RIGHT_PAGE_X);
		CreateHeader(bag, 0f, Localization.Get("journal.backpack"));
		this.bagCounter = CreateCounter(bag);
		this.bagScroll = CreatePageScroll(bag);
		CreatePageButton(bag, "Sort", Localization.Get("journal.sort"), (PAGE_WIDTH - SORT_WIDTH) / 2f, SORT_WIDTH, this.manager.SortBag);

		// Both hotbars, also shown under the skill trees with ACTIVE nodes
		hotbars = JournalArt.CreateRect(this.rect, "Hotbars");
		this.trayRoot = hotbars.gameObject;
		tray = JournalArt.CreatePicture(hotbars, "HotbarTray", JournalArt.TRAY, 556f, 880f, 808f, 190f).rectTransform;
		this.itemHotbar = JournalArt.CreateRect(tray, "HotbarSlots", 28f, 10f, 752f, JournalArt.SLOT_SIZE);
		JournalArt.CreateBlock(hotbars, "HotbarTrayShadow", JournalArt.SHADOW, 556f, 1070f, 808f, SHADOW_HEIGHT);
		this.actionHotbar = JournalArt.CreateRect(tray, "ActionHotbarSlots", 28f, 98f, 752f, JournalArt.SLOT_SIZE);

		// Crafting section
		crafting = JournalArt.CreateRect(this.rect, "CraftingSection");
		this.craftingRoot = crafting.gameObject;
		this.craftingPage = JournalCraftingPage.Create(this.manager, this.craftingRoot, CreatePage(crafting, "LeftPage", LEFT_PAGE_X), CreatePage(crafting, "RightPage", RIGHT_PAGE_X), RecipeLoader.FREE_CRAFTING);

		// Character section
		character = JournalArt.CreateRect(this.rect, "CharacterSection");
		this.characterRoot = character.gameObject;
		this.characterPage = new JournalCharacterPage(this.manager, CreatePage(character, "LeftPage", LEFT_PAGE_X), CreatePage(character, "RightPage", RIGHT_PAGE_X));

		// Skills section
		skills = JournalArt.CreateRect(this.rect, "SkillsSection");
		this.skillsRoot = skills.gameObject;
		this.skillsPage = new JournalSkillsPage(this.manager, CreatePage(skills, "LeftPage", LEFT_PAGE_X), CreatePage(skills, "RightPage", RIGHT_PAGE_X));
	}

	private static RectTransform CreatePage(RectTransform parent, string name, float x){
		return JournalArt.CreateRect(parent, name, x, PAGE_Y, PAGE_WIDTH, PAGE_HEIGHT);
	}

	// Each tab is as wide as its word, which changes with the language
	private void BuildTabs(){
		RectTransform row = JournalArt.CreateRect(this.rect, "Tabs", 240f, 24f, 1440f, 60f);
		HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();

		layout.spacing = 8f;
		layout.childAlignment = TextAnchor.UpperLeft;
		layout.childControlWidth = true;
		layout.childControlHeight = true;
		layout.childForceExpandWidth = false;
		layout.childForceExpandHeight = true;

		CreateTab(row, JournalSection.INVENTORY, "journal.tab.inventory");
		CreateTab(row, JournalSection.CRAFTING, "journal.tab.crafting");
		CreateTab(row, JournalSection.CHARACTER, "journal.tab.character");
		CreateTab(row, JournalSection.SKILLS, "journal.tab.skills");
	}

	private void CreateTab(RectTransform row, JournalSection tabSection, string key){
		Image image = JournalArt.CreatePicture(row, tabSection.ToString(), JournalArt.TAB, 0f, 0f, 0f, 60f);
		HorizontalLayoutGroup layout = image.gameObject.AddComponent<HorizontalLayoutGroup>();
		TextMeshProUGUI text = JournalArt.CreateText(image.transform, "Label", 32f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Center);

		layout.padding = new RectOffset((int)TAB_PADDING, (int)TAB_PADDING, 0, 4);
		layout.childControlWidth = true;
		layout.childControlHeight = true;
		layout.childForceExpandWidth = true;
		layout.childForceExpandHeight = true;

		text.enableAutoSizing = false;
		text.overflowMode = TextOverflowModes.Overflow;
		text.text = Localization.Get(key);

		this.tabs[(int)tabSection] = JournalArt.AddButton(image, JournalArt.TAB_HOVER, JournalArt.TAB_HOVER, () => this.manager.ShowSection(tabSection));
		this.tabTexts[(int)tabSection] = text;
	}

	void OnEnable(){
		this.dirty = true;
	}

	void LateUpdate(){
		FitToCanvas();

		if(!this.dirty)
			return;

		this.dirty = false;

		if(this.section == JournalSection.CRAFTING){
			this.craftingPage.Refresh();
			return;
		}
		if(this.section == JournalSection.CHARACTER){
			this.characterPage.Refresh();
			return;
		}
		if(this.section == JournalSection.SKILLS){
			if(this.showsSkillTree)
				this.skillTreePage.Refresh();
			else
				this.skillsPage.Refresh();
			return;
		}

		this.bagCounter.text = this.manager.GetUsedSlots(PlayerInventoryManager.BAG_CODE) + "/" + this.manager.GetInventoryLimit(PlayerInventoryManager.BAG_CODE);

		if(this.equipmentRoot.gameObject.activeSelf)
			this.equipmentPage.Refresh();
	}

	// Something the pages show changed. Closed journals are refreshed when they open
	public void MarkDirty(){
		this.dirty = true;
	}

	public JournalSection GetSection(){return this.section;}

	// Shows a section. Use PlayerInventoryManager.ShowSection, which also deals with the held stack and the open container
	public void SetSection(JournalSection newSection){
		this.section = newSection;
		this.showsSkillTree = false;
		this.inventoryRoot.SetActive(newSection == JournalSection.INVENTORY);
		this.craftingRoot.SetActive(newSection == JournalSection.CRAFTING);
		this.characterRoot.SetActive(newSection == JournalSection.CHARACTER);
		this.skillsRoot.SetActive(newSection == JournalSection.SKILLS);
		this.trayRoot.SetActive(newSection == JournalSection.INVENTORY);

		if(this.skillTreeRoot != null)
			this.skillTreeRoot.SetActive(false);

		this.dirty = true;

		for(int i=0; i < this.tabs.Length; i++){
			bool open = i == (int)newSection;

			this.tabs[i].image.sprite = JournalArt.GetSprite(open ? JournalArt.TAB_OPEN : JournalArt.TAB);
			this.tabTexts[i].color = open ? JournalArt.OPEN_TAB_TEXT : JournalArt.LIGHT_TEXT;

			if(open)
				JournalArt.SetButtonSprites(this.tabs[i], JournalArt.TAB_OPEN, JournalArt.TAB_OPEN);
			else
				JournalArt.SetButtonSprites(this.tabs[i], JournalArt.TAB_HOVER, JournalArt.TAB_HOVER);
		}
	}

	/*
	Shows the skill tree of a skill in place of the list of skills, until SetSection. Use PlayerInventoryManager.ShowSkillTree
		Its pages are only built when it's opened, and kept until the tree of another skill is
	*/
	public void ShowSkillTree(SkillType skill){
		RectTransform tree;

		if(this.skillTreePage == null || this.skillTreePage.GetSkill() != skill){
			if(this.skillTreeRoot != null)
				Destroy(this.skillTreeRoot);

			tree = JournalArt.CreateRect(this.rect, "SkillTree");
			this.skillTreeRoot = tree.gameObject;
			this.skillTreePage = new JournalSkillTreePage(this.manager, skill, CreatePage(tree, "LeftPage", LEFT_PAGE_X), CreatePage(tree, "RightPage", RIGHT_PAGE_X));
		}

		this.showsSkillTree = true;
		this.skillsRoot.SetActive(false);
		this.skillTreeRoot.SetActive(true);
		this.trayRoot.SetActive(this.skillTreePage.HasActiveNodes());
		this.skillTreePage.Open();
	}

	// Swaps the left page of the Inventory section between the equipment and the open container
	public void ShowContainer(bool active){
		this.containerRoot.gameObject.SetActive(active);
		this.equipmentRoot.gameObject.SetActive(!active);
		this.dirty = true;
	}

	// Where PlayerInventoryManager and ContainerInventoryManager put their slots
	public RectTransform GetContainerPage(){return this.containerRoot;}
	public RectTransform GetItemHotbar(){return this.itemHotbar;}
	public RectTransform GetActionHotbar(){return this.actionHotbar;}
	public Transform GetBagContent(){return this.bagScroll.content;}
	public Transform GetEquipmentPage(){return this.equipmentRoot;}
	public void PlaceHandSlot(RectTransform slot, int hand){this.equipmentPage.PlaceHandSlot(slot, hand);}

	// How much the journal shrank to fit the screen. The stack held by the cursor shrinks with it
	public float GetScale(){return this.rect.localScale.x;}

	private void FitToCanvas(){
		float height = this.canvasRect.rect.height;
		float scale;

		if(height == this.fittedHeight)
			return;

		this.fittedHeight = height;
		scale = Mathf.Min(1f, height / DESIGN_SIZE.y);
		this.rect.localScale = new Vector3(scale, scale, 1f);

		scale = Mathf.Max(1f, height / BACKGROUND_SIZE.y);
		this.background.localScale = new Vector3(scale, scale, 1f);
	}
}
