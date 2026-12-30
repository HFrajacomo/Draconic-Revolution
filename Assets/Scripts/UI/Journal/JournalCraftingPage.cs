using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. Both pages where recipes are crafted: their list on the left one, and the picked recipe on the right one, with how many to craft,
the Craft button and the progress bar. See Game Details/Crafting.md
	It shows the recipes of one station (a tag of STATION_LIST). Free Crafting is the Crafting section of the journal
	Craft first asks the Server if it has the recipe (CraftingPermission), and then starts a CraftingProcess. The bar fills once per craft. Until it's over, no other recipe or amount can be picked and Craft becomes Stop
	A general recipe, like the pebbles of any rock, has a line of slots to pick its kind (KindPicker). See RecipeGroup
	The search over the list only hides rows. The picked recipe stays on the right page, even if its row is hidden
	While the player types in the search or in the amount, the keys of the game are off (MainControllerManager.SetTyping)
	Hiding the page in any way stops it (OnDisable): closing the journal, another section, a container or dying
	What it shows is only written again by Refresh, when the inventories changed (JournalUI)
*/
public class JournalCraftingPage : MonoBehaviour{
	// List of recipes
	private static readonly float LIST_Y = 68f;
	private static readonly float LIST_HEIGHT = 626f;
	private static readonly float LIST_WIDTH = 664f; // The scroll bar is at its right

	// Search, at the right end of the title
	private static readonly float SEARCH_WIDTH = 340f;
	private static readonly float SEARCH_HEIGHT = 56f;
	private static readonly float SEARCH_MARGIN = 14f;
	private static readonly float CLEAR_SIZE = 44f; // Button inside the field, which empties it
	private static readonly int SEARCH_LENGTH = 40;

	// Picked recipe
	private static readonly float OUTPUT_Y = 72f;
	private static readonly float OUTPUT_SCALE = 2f;
	private static readonly float OUTPUT_TEXT_X = 188f;
	private static readonly float MATERIALS_Y = 244f;
	private static readonly float MATERIAL_HEIGHT = 54f;
	private static readonly float MATERIAL_SLOT = 48f;
	private static readonly float COUNT_WIDTH = 190f;

	// Kinds of a general recipe, between the output and the materials, which move down
	private static readonly float KINDS_HEIGHT = 64f;
	private static readonly float KINDS_LABEL_WIDTH = 144f;
	private static readonly float KIND_SIZE = 60f; // RecipeLoader.MAX_KINDS of them fit in the page
	private static readonly float KIND_SLOT = 48f;
	private static readonly float KIND_SLOT_Y = 4f;
	private static readonly float KIND_MARK_HEIGHT = 4f; // Under the picked one
	private static readonly float HOVER_ALPHA = 0.5f;

	// Order
	private static readonly float ORDER_Y = 506f;
	private static readonly float BUTTONS_Y = 550f;
	private static readonly float BUTTON_HEIGHT = 60f;
	private static readonly float SPACING = 8f;
	private static readonly float SIGN_WIDTH = 60f;
	private static readonly float QUANTITY_WIDTH = 112f;
	private static readonly float MAX_WIDTH = 120f;
	private static readonly float BAR_Y = 622f;
	private static readonly float TIME_WIDTH = 160f;
	private static readonly float DISABLED_ALPHA = 0.5f;
	private static readonly float ASKING_DELAY = 0.5f; // Seconds until the page shows that it's waiting for the Server, so it doesn't flicker

	private PlayerInventoryManager manager;
	private CraftingInventory inventory;
	private CraftingProcess process; // null when nothing is being crafted
	private CraftingEffects effects; // Animation and sounds of the player

	// List
	private List<JournalRecipeRow> rows = new List<JournalRecipeRow>(); // In the order they're shown
	private RectTransform content;
	private JournalRecipeRow picked;
	private TMP_InputField searchField;
	private Button clearButton;
	private TextMeshProUGUI noMatches;
	private string search = ""; // What was typed, simplified by SearchText. Empty shows every recipe
	private bool wasLeft = false; // The page was hidden, so the next time it's shown the search starts empty and no kind is kept

	// Picked recipe
	private CraftingRecipe shownRecipe; // Of the kind that the picked row shows
	private TextMeshProUGUI title;
	private JournalItemSlot output;
	private TextMeshProUGUI outputName;
	private TextMeshProUGUI outputType;
	private TextMeshProUGUI outputTime;
	private KindPicker kinds;
	private RectTransform materialsArea;
	private MaterialLine[] materials = new MaterialLine[RecipeLoader.MAX_MATERIALS];

	// Order
	private int quantity = 1;
	private bool showsAsking = false; // The Server is taking long to answer
	private TextMeshProUGUI info;
	private TextMeshProUGUI time;
	private TMP_InputField quantityField;
	private Button lessButton;
	private Button moreButton;
	private Button maxButton;
	private Button craftButton;
	private TextMeshProUGUI craftText;
	private JournalProgressBar bar;
	private int shownSeconds = -1;

	// How the last order ended, until something else is picked. null when there's nothing to say
	private string message;
	private bool messageAlert;


	public static JournalCraftingPage Create(PlayerInventoryManager manager, GameObject root, RectTransform left, RectTransform right, string station){
		JournalCraftingPage page = root.AddComponent<JournalCraftingPage>();

		page.manager = manager;
		page.inventory = new CraftingInventory(manager);
		page.effects = new CraftingEffects(manager.cl);
		page.BuildList(left, station);

		// Without recipes there's nothing to pick, so the right page stays empty
		if(page.rows.Count > 0)
			page.BuildRecipe(right);

		return page;
	}

	// "2.5 s", or "1:30 min"
	public static string GetTimeText(float seconds){
		int whole;

		if(seconds < 60f)
			return Localization.Format("crafting.seconds", seconds);

		whole = Mathf.CeilToInt(seconds);
		return Localization.Format("crafting.minutes", whole / 60, whole % 60);
	}

	void Update(){
		CraftingResult result;

		// Without recipes there are no fields
		if(this.rows.Count > 0)
			this.manager.mainControllerManager.SetTyping(this.searchField.isFocused || this.quantityField.isFocused);

		if(this.manager.craftingPermission.IsWaiting()){
			this.manager.craftingPermission.Tick(Time.deltaTime);

			if(!this.showsAsking && this.manager.craftingPermission.IsWaiting() && this.manager.craftingPermission.GetSecondsWaited() >= ASKING_DELAY){
				this.showsAsking = true;
				RefreshRecipe();
			}
		}

		if(this.process == null)
			return;

		if(this.process.Advance(Time.deltaTime, out result))
			End(result);
		else
			ShowProgress();
	}

	void OnDisable(){
		this.message = null;
		this.wasLeft = true;
		this.showsAsking = false;
		this.manager.craftingPermission.Cancel();

		// Destroyed before the page when the session ends
		if(this.manager.mainControllerManager != null)
			this.manager.mainControllerManager.SetTyping(false);

		if(this.process != null)
			Stop();
	}

	// The inventories, the pick or the order changed. While crafting, the rows stay where they are
	public void Refresh(){
		if(this.rows.Count == 0)
			return;

		// Rows can't be shown or hidden while the page itself is being hidden, so it's done here
		if(this.wasLeft){
			this.wasLeft = false;
			ClearSearch();

			foreach(JournalRecipeRow row in this.rows)
				row.ForgetKind();
		}

		this.inventory.Recount();

		foreach(JournalRecipeRow row in this.rows)
			row.Refresh(this.inventory);

		if(!IsBusy())
			Sort();
		if(this.picked == null)
			Pick(this.rows[0]);
		// The row went to another kind on its own
		else if(this.picked.GetRecipe() != this.shownRecipe)
			ShowRecipe();

		RefreshRecipe();
	}

	private void Sort(){
		bool moved = false;

		// List.Sort isn't stable, but no two rows are equal for Compare
		for(int i=1; i < this.rows.Count && !moved; i++)
			moved = JournalRecipeRow.Compare(this.rows[i-1], this.rows[i]) > 0;

		if(!moved)
			return;

		this.rows.Sort(JournalRecipeRow.Compare);
		PlaceRows();
		Reveal();
	}

	// Puts the rows that the search finds one under the other
	private void PlaceRows(){
		int shown = 0;

		foreach(JournalRecipeRow row in this.rows){
			if(row.IsShown())
				row.SetIndex(shown++);
		}

		this.content.sizeDelta = new Vector2(LIST_WIDTH, shown * JournalRecipeRow.HEIGHT);
		this.noMatches.gameObject.SetActive(shown == 0);
	}

	// Scrolls until the whole picked row is seen
	private void Reveal(){
		float top = 0f;
		float y;

		if(this.picked == null || !this.picked.IsShown())
			return;

		for(int i=0; this.rows[i] != this.picked; i++){
			if(this.rows[i].IsShown())
				top += JournalRecipeRow.HEIGHT;
		}

		y = Mathf.Clamp(this.content.anchoredPosition.y, top + JournalRecipeRow.HEIGHT - LIST_HEIGHT, top);
		this.content.anchoredPosition = new Vector2(0f, Mathf.Max(0f, y));
	}

	// ------------------------- Search --------------------------------

	private void OnSearchTyped(string text){
		string typed = SearchText.Simplify(text);

		this.clearButton.gameObject.SetActive(text.Length > 0);

		// Only spaces, accents or upper case changed
		if(typed == this.search)
			return;

		this.search = typed;

		foreach(JournalRecipeRow row in this.rows)
			row.SetShown(row.Matches(this.search));

		PlaceRows();

		// The results are read from the top. The whole list goes back to the picked recipe
		this.content.anchoredPosition = Vector2.zero;

		if(this.search.Length == 0)
			Reveal();
	}

	private void ClearSearch(){
		this.searchField.SetTextWithoutNotify("");
		OnSearchTyped("");
	}

	// ------------------------- Picked recipe --------------------------------

	// Shows a recipe on the right page. RefreshRecipe has to be called after it
	private void Pick(JournalRecipeRow row){
		if(this.picked != null)
			this.picked.SetPicked(false);

		this.picked = row;
		this.picked.SetPicked(true);
		this.kinds.SetGroup(row.GetGroup());
		this.materialsArea.anchoredPosition = new Vector2(0f, -(MATERIALS_Y + (row.GetGroup().HasKinds() ? KINDS_HEIGHT : 0f)));
		ShowRecipe();
	}

	// Writes the recipe of the picked row, or of another kind of it. RefreshRecipe has to be called after it
	private void ShowRecipe(){
		CraftingRecipe recipe = this.picked.GetRecipe();
		Item item = recipe.output.GetItem();

		this.shownRecipe = recipe;
		this.quantity = 1;
		this.message = null;

		this.title.text = recipe.GetDisplayName();
		this.output.SetItem(item, recipe.output.amount);
		this.outputName.text = recipe.output.amount > 1 ? recipe.output.amount + " " + item.GetDisplayName() : item.GetDisplayName();
		this.outputType.text = ItemTooltip.GetTypeName(item);
		this.outputTime.text = Localization.Format("crafting.each", GetTimeText(recipe.craftingTime));

		for(int i=0; i < this.materials.Length; i++)
			this.materials[i].SetMaterial(i < recipe.materials.Length ? recipe.materials[i] : null);
	}

	// What the right page says about the inventories and the order
	private void RefreshRecipe(){
		CraftingRecipe recipe = this.picked.GetRecipe();
		bool running = this.process != null;
		bool canChange = !running && !this.showsAsking;
		int max = this.inventory.GetMaxCrafts(recipe);
		bool hasMaterials = max > 0;
		bool fits;
		int total;

		if(!running)
			this.quantity = Mathf.Clamp(this.quantity, 1, Mathf.Max(1, max));

		total = running ? this.process.GetTotal() : this.quantity;
		fits = running || !hasMaterials || this.inventory.Fits(recipe, this.quantity);

		// While crafting, what the current craft needs
		for(int i=0; i < recipe.materials.Length; i++)
			this.materials[i].Refresh(this.inventory, running ? 1 : this.quantity);

		this.kinds.Refresh(this.inventory, this.picked.GetKind(), canChange);

		SetEnabled(this.lessButton, canChange && this.quantity > 1);
		SetEnabled(this.moreButton, canChange && this.quantity < max);
		SetEnabled(this.maxButton, canChange && this.quantity < max);
		SetEnabled(this.craftButton, running || (canChange && hasMaterials && fits));
		this.craftText.text = Localization.Get(running ? "crafting.stop" : "crafting.craft");
		this.quantityField.interactable = canChange && hasMaterials;

		// The number being typed is left alone until the player is done with it (OnQuantityEdited)
		if(!this.quantityField.isFocused)
			this.quantityField.SetTextWithoutNotify(total.ToString());

		this.info.color = JournalArt.INK;

		if(running)
			this.info.text = GetItemsText("crafting.running", recipe, total);
		else if(this.showsAsking)
			this.info.text = Localization.Get("crafting.asking");
		else if(this.message != null){
			this.info.text = this.message;
			this.info.color = this.messageAlert ? JournalArt.ALERT : JournalArt.INK;
		}
		else if(!hasMaterials || !fits){
			this.info.text = Localization.Get(hasMaterials ? "crafting.no_room" : "crafting.no_materials");
			this.info.color = JournalArt.ALERT;
		}
		else
			this.info.text = GetItemsText("crafting.makes", recipe, total);

		if(running){
			this.bar.SetText(Localization.Format("crafting.progress", this.process.GetDone() + 1, total));
			ShowProgress();
		}
		else{
			this.time.text = hasMaterials ? GetTimeText(total * recipe.craftingTime) : "";
			this.shownSeconds = -1;
			this.bar.SetExact(0f);
			this.bar.SetText("");
		}
	}

	// The text with how many items an amount of crafts makes, and their name
	private static string GetItemsText(string key, CraftingRecipe recipe, int crafts){
		return Localization.Format(key, crafts * recipe.output.amount, recipe.output.GetItem().GetDisplayName());
	}

	// The bar of the current craft, and the time left for the whole order
	private void ShowProgress(){
		int seconds = Mathf.CeilToInt(this.process.GetSecondsLeft());

		this.bar.SetExact(this.process.GetProgress());

		if(seconds == this.shownSeconds)
			return;

		this.shownSeconds = seconds;
		this.time.text = GetTimeText(seconds);
	}

	// ------------------------- Order --------------------------------

	// Something is being crafted, or the Server is being asked. Nothing else can be picked
	private bool IsBusy(){return this.process != null || this.manager.craftingPermission.IsWaiting();}

	private void OnRowClicked(JournalRecipeRow row){
		if(IsBusy() || row == this.picked)
			return;

		Pick(row);
		RefreshRecipe();
		Reveal();
	}

	private void OnKindClicked(int kind){
		if(IsBusy())
			return;

		this.picked.PickKind(kind);

		if(this.picked.GetRecipe() == this.shownRecipe)
			return;

		this.picked.Refresh(this.inventory);
		ShowRecipe();
		RefreshRecipe();
	}

	private void SetQuantity(int value){
		if(IsBusy())
			return;

		this.quantity = value;
		this.message = null;
		// An amount is of the kind it was picked for
		this.picked.PickKind(this.picked.GetKind());
		RefreshRecipe();
	}

	private void OnQuantityTyped(string text){
		int value;

		if(int.TryParse(text, out value))
			SetQuantity(value);
	}

	// Writes the amount that is really going to be crafted
	private void OnQuantityEdited(string text){
		this.quantityField.SetTextWithoutNotify(this.quantity.ToString());
	}

	private void OnCraftClicked(){
		if(this.process != null)
			Stop();
		else if(!IsBusy()){
			CraftingRecipe recipe = this.picked.GetRecipe();
			int amount = this.quantity;

			this.inventory.Recount();

			// The inventories could have changed since the button was refreshed
			if(CanOrder(recipe, amount)){
				this.message = null;
				// What was ordered stays on the page, even when its materials run out
				this.picked.PickKind(this.picked.GetKind());
				this.manager.craftingPermission.Ask(this.manager.cl.client, recipe, answer => OnAnswer(recipe, amount, answer));
				return;
			}
		}

		this.manager.RefreshJournal();
	}

	private bool CanOrder(CraftingRecipe recipe, int amount){
		return amount <= this.inventory.GetMaxCrafts(recipe) && this.inventory.Fits(recipe, amount);
	}

	// The Server answered, or it took too long. Never called after the page is hidden
	private void OnAnswer(CraftingRecipe recipe, int amount, CraftingAnswer answer){
		this.showsAsking = false;

		switch(answer){
			case CraftingAnswer.ALLOWED:
				this.inventory.Recount();

				// The inventories could have changed while waiting. The page then says what is missing
				if(CanOrder(recipe, amount)){
					this.process = new CraftingProcess(this.inventory, recipe, amount);
					this.effects.Start();
				}
				break;
			case CraftingAnswer.DENIED:
				SetMessage(Localization.Get("crafting.denied"), true);
				break;
			case CraftingAnswer.NO_ANSWER:
				SetMessage(Localization.Get("crafting.no_answer"), true);
				break;
		}

		this.manager.RefreshJournal();
	}

	// The player stopped it, or left the page
	private void Stop(){
		this.effects.Stop(false);
		SetMessage(Localization.Format("crafting.stopped", this.process.GetDone(), this.process.GetTotal()), false);
	}

	private void End(CraftingResult result){
		this.effects.Stop(result == CraftingResult.DONE);

		switch(result){
			case CraftingResult.DONE:
				SetMessage(GetItemsText("crafting.done", this.picked.GetRecipe(), this.process.GetTotal()), false);
				break;
			case CraftingResult.NO_MATERIALS:
				SetMessage(Localization.Get("crafting.stopped_materials"), true);
				break;
			case CraftingResult.NO_ROOM:
				SetMessage(Localization.Get("crafting.stopped_room"), true);
				break;
		}

		this.manager.RefreshJournal();
	}

	// The order is over, or it never started
	private void SetMessage(string text, bool alert){
		this.process = null;
		this.message = text;
		this.messageAlert = alert;
	}

	// ------------------------- Building --------------------------------

	private void BuildList(RectTransform page, string station){
		IReadOnlyList<RecipeGroup> recipes = RecipeLoader.GetRecipes(station);
		RectTransform area;
		float height = recipes.Count * JournalRecipeRow.HEIGHT;
		TextMeshProUGUI header = JournalUI.CreateHeader(page, 0f, Localization.Get("crafting.station." + Localization.KeyName(station)));

		if(recipes.Count == 0){
			JournalArt.CreateText(page, "Empty", 0f, LIST_Y, JournalUI.PAGE_WIDTH, 60f, 32f, JournalArt.FADED, TextAlignmentOptions.Left).text = Localization.Get("crafting.no_recipes");
			return;
		}

		// Long titles get smaller instead of going under the search
		JournalArt.Place(header.rectTransform, 0f, 0f, JournalUI.PAGE_WIDTH - SEARCH_WIDTH - SPACING, SEARCH_HEIGHT);
		BuildSearch(page);

		area = JournalArt.CreateRect(page, "Recipes", 0f, LIST_Y, JournalUI.PAGE_WIDTH, LIST_HEIGHT);
		this.content = JournalArt.CreateRect(area, "Content", 0f, 0f, LIST_WIDTH, height);

		foreach(RecipeGroup recipe in recipes)
			this.rows.Add(JournalRecipeRow.Create(this.content, this.manager, recipe, LIST_WIDTH, OnRowClicked));

		PlaceRows();

		// The bar hides when a search leaves few enough rows
		if(height > LIST_HEIGHT)
			CreationArt.AddScroll(area, this.content, JournalUI.PAGE_WIDTH, LIST_HEIGHT).verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
	}

	private void BuildSearch(RectTransform page){
		float inset = (SEARCH_HEIGHT - CLEAR_SIZE) / 2f;

		this.searchField = JournalArt.CreateInputField(page, "Search", JournalUI.PAGE_WIDTH - SEARCH_WIDTH, 0f, SEARCH_WIDTH, SEARCH_HEIGHT, 32f, TextAlignmentOptions.Left, SEARCH_MARGIN);
		this.searchField.characterLimit = SEARCH_LENGTH;
		// Esc closes the journal, and what was typed isn't undone before it
		this.searchField.restoreOriginalTextOnEscape = false;
		this.searchField.onValueChanged.AddListener(OnSearchTyped);
		JournalArt.AddPlaceholder(this.searchField, Localization.Get("crafting.search"));

		// The text ends before the button
		this.searchField.textViewport.offsetMax = new Vector2(-(CLEAR_SIZE + 2f * inset), this.searchField.textViewport.offsetMax.y);
		this.clearButton = JournalArt.CreateButton(page, "ClearSearch", "x", JournalUI.PAGE_WIDTH - CLEAR_SIZE - inset, inset, CLEAR_SIZE, CLEAR_SIZE, ClearSearch);
		// The margins of a bigger button would leave a tiny letter
		JournalArt.Fill(this.clearButton.GetComponentInChildren<TextMeshProUGUI>(true).rectTransform, 4f);
		this.clearButton.gameObject.SetActive(false);

		this.noMatches = JournalArt.CreateText(page, "NoMatches", 0f, LIST_Y, JournalUI.PAGE_WIDTH, 60f, 32f, JournalArt.FADED, TextAlignmentOptions.Left);
		this.noMatches.text = Localization.Get("crafting.no_matches");
	}

	private void BuildRecipe(RectTransform page){
		float textWidth = JournalUI.PAGE_WIDTH - OUTPUT_TEXT_X;
		float x = 0f;

		this.title = JournalUI.CreateHeader(page, 0f, "");
		this.output = JournalItemSlot.Create(page, this.manager, 0f, OUTPUT_Y, JournalArt.SLOT_SIZE * OUTPUT_SCALE, scale:OUTPUT_SCALE);
		this.outputName = JournalArt.CreateText(page, "OutputName", OUTPUT_TEXT_X, OUTPUT_Y + 14f, textWidth, 50f, 44f, JournalArt.INK, TextAlignmentOptions.Left);
		this.outputType = JournalArt.CreateText(page, "OutputType", OUTPUT_TEXT_X, OUTPUT_Y + 68f, textWidth, 38f, 32f, JournalArt.LABEL, TextAlignmentOptions.Left);
		this.outputTime = JournalArt.CreateText(page, "OutputTime", OUTPUT_TEXT_X, OUTPUT_Y + 106f, textWidth, 38f, 32f, JournalArt.LABEL, TextAlignmentOptions.Left);

		this.kinds = new KindPicker(page, this.manager, OnKindClicked);

		this.materialsArea = JournalArt.CreateRect(page, "Materials", 0f, MATERIALS_Y, JournalUI.PAGE_WIDTH, 32f + this.materials.Length * MATERIAL_HEIGHT);
		CreationArt.CreateLabel(this.materialsArea, 0f, 0f, JournalUI.PAGE_WIDTH / 2f, 32f, 28f, "crafting.materials");
		CreationArt.CreateLabel(this.materialsArea, JournalUI.PAGE_WIDTH / 2f, 0f, JournalUI.PAGE_WIDTH / 2f, 32f, 28f, "crafting.have_need").alignment = TextAlignmentOptions.Right;

		for(int i=0; i < this.materials.Length; i++)
			this.materials[i] = new MaterialLine(this.materialsArea, this.manager, 32f + i * MATERIAL_HEIGHT);

		this.info = JournalArt.CreateText(page, "Info", 0f, ORDER_Y, JournalUI.PAGE_WIDTH - TIME_WIDTH, 36f, 30f, JournalArt.INK, TextAlignmentOptions.Left);
		this.time = JournalArt.CreateText(page, "Time", JournalUI.PAGE_WIDTH - TIME_WIDTH, ORDER_Y, TIME_WIDTH, 36f, 30f, JournalArt.LABEL, TextAlignmentOptions.Right);

		this.lessButton = CreateButton(page, "Less", "-", ref x, SIGN_WIDTH, () => SetQuantity(this.quantity - 1));

		this.quantityField = JournalArt.CreateInputField(page, "Quantity", x, BUTTONS_Y, QUANTITY_WIDTH, BUTTON_HEIGHT, 36f, TextAlignmentOptions.Center, 12f);
		this.quantityField.contentType = TMP_InputField.ContentType.IntegerNumber;
		this.quantityField.characterLimit = CraftingInventory.MAX_ORDER.ToString().Length;
		this.quantityField.onValueChanged.AddListener(OnQuantityTyped);
		this.quantityField.onEndEdit.AddListener(OnQuantityEdited);
		x += QUANTITY_WIDTH + SPACING;

		this.moreButton = CreateButton(page, "More", "+", ref x, SIGN_WIDTH, () => SetQuantity(this.quantity + 1));
		this.maxButton = CreateButton(page, "Max", Localization.Get("crafting.max"), ref x, MAX_WIDTH, () => SetQuantity(CraftingInventory.MAX_ORDER));
		this.craftButton = CreateButton(page, "Craft", "", ref x, JournalUI.PAGE_WIDTH - x, OnCraftClicked);
		this.craftText = this.craftButton.GetComponentInChildren<TextMeshProUGUI>(true);

		this.bar = JournalProgressBar.Create(page, "Progress", 0f, BAR_Y, JournalUI.PAGE_WIDTH);
	}

	// Moves x to the place of the next one
	private static Button CreateButton(RectTransform page, string name, string label, ref float x, float width, UnityEngine.Events.UnityAction action){
		Button button = JournalArt.CreateButton(page, name, label, x, BUTTONS_Y, width, BUTTON_HEIGHT, action);

		button.gameObject.AddComponent<CanvasGroup>();
		x += width + SPACING;
		return button;
	}

	private static void SetEnabled(Button button, bool enabled){
		button.interactable = enabled;
		button.GetComponent<CanvasGroup>().alpha = enabled ? 1f : DISABLED_ALPHA;
	}


	// A material of the picked recipe: its slot, its name, and how many there are and are needed
	private class MaterialLine{
		private readonly GameObject root;
		private readonly JournalItemSlot slot;
		private readonly TextMeshProUGUI name;
		private readonly TextMeshProUGUI count;
		private RecipeItem material;

		public MaterialLine(RectTransform parent, PlayerInventoryManager manager, float y){
			RectTransform rect = JournalArt.CreateRect(parent, "Material", 0f, y, JournalUI.PAGE_WIDTH, MATERIAL_HEIGHT);
			float nameX = MATERIAL_SLOT + 16f;

			this.root = rect.gameObject;
			this.slot = JournalItemSlot.Create(rect, manager, 0f, 2f, MATERIAL_SLOT);
			this.name = JournalArt.CreateText(rect, "Name", nameX, 0f, JournalUI.PAGE_WIDTH - nameX - COUNT_WIDTH, MATERIAL_HEIGHT, 32f, JournalArt.INK, TextAlignmentOptions.Left);
			this.count = JournalArt.CreateText(rect, "Count", JournalUI.PAGE_WIDTH - COUNT_WIDTH, 0f, COUNT_WIDTH, MATERIAL_HEIGHT, 36f, JournalArt.VALUE, TextAlignmentOptions.Right);
			CreationArt.CreateLine(rect, 0f, MATERIAL_HEIGHT - 2f, JournalUI.PAGE_WIDTH);
		}

		// null hides the line
		public void SetMaterial(RecipeItem newMaterial){
			this.root.SetActive(newMaterial != null);
			this.material = newMaterial;

			if(newMaterial != null)
				this.name.text = newMaterial.GetDisplayName();
		}

		public void Refresh(CraftingInventory inventory, int crafts){
			int owned = inventory.GetCount(this.material);
			int needed = this.material.amount * crafts;
			bool missing = owned < needed;

			this.slot.SetMaterial(this.material, inventory.GetShownItem(this.material), 0);
			this.slot.SetMissing(missing);
			this.name.color = missing ? JournalArt.ALERT : JournalArt.INK;
			this.count.color = missing ? JournalArt.ALERT : JournalArt.VALUE;
			this.count.text = owned + " / " + needed;
		}
	}


	// The kinds of a general recipe, like every rock that makes pebbles: what each one is made from, and how many of it the player has
	private class KindPicker{
		private readonly GameObject root;
		private readonly Kind[] cells = new Kind[RecipeLoader.MAX_KINDS];
		private RecipeGroup group;

		public KindPicker(RectTransform page, PlayerInventoryManager manager, System.Action<int> onClick){
			RectTransform rect = JournalArt.CreateRect(page, "Kinds", 0f, MATERIALS_Y, JournalUI.PAGE_WIDTH, KINDS_HEIGHT);

			this.root = rect.gameObject;
			CreationArt.CreateLabel(rect, 0f, 0f, KINDS_LABEL_WIDTH - SPACING, KIND_SIZE, 28f, "crafting.made_from");

			for(int i=0; i < this.cells.Length; i++){
				int kind = i;

				this.cells[i] = new Kind(rect, manager, KINDS_LABEL_WIDTH + i * KIND_SIZE, () => onClick(kind));
			}
		}

		// Hidden when there's nothing to pick
		public void SetGroup(RecipeGroup newGroup){
			this.group = newGroup;
			this.root.SetActive(newGroup.HasKinds());

			for(int i=0; i < this.cells.Length; i++)
				this.cells[i].SetMaterial(i < newGroup.GetCount() ? newGroup.GetKindMaterial(i) : null);
		}

		public void Refresh(CraftingInventory inventory, int picked, bool canPick){
			if(!this.group.HasKinds())
				return;

			for(int i=0; i < this.group.GetCount(); i++)
				this.cells[i].Refresh(inventory, i == picked, canPick);
		}
	}


	// A kind in the KindPicker. The whole cell can be clicked. It's faded when the player doesn't have enough for one craft
	private class Kind{
		private readonly Image background; // Lit by the button under the cursor
		private readonly Image light; // Lit when it's the picked one
		private readonly Image mark;
		private readonly Button button;
		private readonly JournalItemSlot slot;
		private RecipeItem material;

		public Kind(RectTransform parent, PlayerInventoryManager manager, float x, UnityEngine.Events.UnityAction onClick){
			Navigation navigation;
			ColorBlock colors;

			this.background = JournalArt.CreateBlock(parent, "Kind", JournalArt.HIGHLIGHT, x, 0f, KIND_SIZE, KIND_SIZE);
			this.background.raycastTarget = true;
			this.button = this.background.gameObject.AddComponent<Button>();
			this.button.onClick.AddListener(onClick);

			navigation = this.button.navigation;
			navigation.mode = Navigation.Mode.None;
			this.button.navigation = navigation;

			colors = this.button.colors;
			colors.normalColor = new Color(1f, 1f, 1f, 0f);
			colors.selectedColor = colors.normalColor;
			colors.disabledColor = colors.normalColor;
			colors.highlightedColor = new Color(1f, 1f, 1f, HOVER_ALPHA);
			colors.pressedColor = Color.white;
			colors.fadeDuration = 0f;
			this.button.colors = colors;

			this.light = JournalArt.CreateBlock(this.background.transform, "Light", JournalArt.HIGHLIGHT, 0f, 0f, KIND_SIZE, KIND_SIZE);
			this.slot = JournalItemSlot.Create(this.background.transform, manager, (KIND_SIZE - KIND_SLOT) / 2f, KIND_SLOT_Y, KIND_SLOT);
			this.mark = JournalArt.CreateBlock(this.background.transform, "Mark", JournalArt.VALUE, 0f, KIND_SIZE - KIND_MARK_HEIGHT, KIND_SIZE, KIND_MARK_HEIGHT);
		}

		// null hides it
		public void SetMaterial(RecipeItem newMaterial){
			this.background.gameObject.SetActive(newMaterial != null);
			this.material = newMaterial;

			if(newMaterial != null)
				this.slot.SetMaterial(newMaterial, newMaterial.GetItem(), 0);
		}

		public void Refresh(CraftingInventory inventory, bool isPicked, bool canPick){
			int owned = inventory.GetCount(this.material);

			this.slot.SetAmount(owned);
			this.slot.SetCounts(this.material.amount, owned);
			this.slot.SetDimmed(owned < this.material.amount);
			this.light.enabled = isPicked;
			this.mark.enabled = isPicked;
			this.button.interactable = canPick;
		}
	}
}
