using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/*
Client only. A recipe in the list of JournalCraftingPage: its name and time, its materials, an arrow and what it makes. The whole row can be clicked
	A general recipe has one row, which shows one of its kinds: the one that the player picked on the right page or, before that, the first one
	that can be crafted. It counts as craftable if any of its kinds is
	Rows of recipes that can't be crafted are faded, and the slots of the missing materials are red
*/
public class JournalRecipeRow : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler{
	public static readonly float HEIGHT = 108f; // Line included

	private static readonly float PADDING = 12f;
	private static readonly float SLOT_Y = 13f;
	private static readonly float SLOT_STEP = JournalArt.SLOT_SIZE + JournalArt.SLOT_SPACING;
	private static readonly float ARROW_WIDTH = 48f;
	private static readonly float MARK_WIDTH = 6f; // Of the picked row
	private static readonly float HOVER_ALPHA = 0.5f;
	private static readonly float FADED_ALPHA = 0.5f; // Of the arrow, when it can't be crafted
	private static readonly string TIME_SIZE = "82%"; // Compared to the name

	private RecipeGroup group;
	private int kind = 0; // The recipe of the group that is shown
	private bool kindKept = false; // The player picked it, so it doesn't change on its own
	private string displayName;
	private string searchText; // The names a search finds it by, one per line (see SearchText)
	private Image background;
	private Image mark;
	private Image arrow;
	private TextMeshProUGUI nameText;
	private JournalItemSlot[] materials;
	private JournalItemSlot output;
	private bool picked = false;
	private bool hovered = false;
	private bool craftable = true;
	private bool shown = true;


	public static JournalRecipeRow Create(Transform parent, PlayerInventoryManager manager, RecipeGroup group, float width, Action<JournalRecipeRow> onClick){
		Image background = JournalArt.CreateBlock(parent, "Recipe", Color.clear, 0f, 0f, width, HEIGHT);
		JournalRecipeRow row = background.gameObject.AddComponent<JournalRecipeRow>();
		Button button = background.gameObject.AddComponent<Button>();
		Navigation navigation = button.navigation;

		background.raycastTarget = true;
		navigation.mode = Navigation.Mode.None;
		button.navigation = navigation;
		button.transition = Selectable.Transition.None;
		button.onClick.AddListener(() => onClick(row));

		row.background = background;
		row.group = group;
		row.displayName = group.GetDisplayName();
		row.searchText = GetSearchText(group);
		row.Build(manager, width);
		return row;
	}

	private void Build(PlayerInventoryManager manager, float width){
		CraftingRecipe recipe = GetRecipe(); // Every kind has as many materials and the same time
		float x = width - PADDING - JournalArt.SLOT_SIZE;

		this.output = JournalItemSlot.Create(this.transform, manager, x, SLOT_Y, JournalArt.SLOT_SIZE);

		x -= ARROW_WIDTH;
		this.arrow = CreationArt.CreateLongArrow(JournalArt.CreateRect(this.transform, "ArrowSpace", x, SLOT_Y, ARROW_WIDTH, JournalArt.SLOT_SIZE), JournalArt.LABEL);

		x -= recipe.materials.Length * SLOT_STEP - JournalArt.SLOT_SPACING;
		this.materials = new JournalItemSlot[recipe.materials.Length];

		for(int i=0; i < this.materials.Length; i++)
			this.materials[i] = JournalItemSlot.Create(this.transform, manager, x + i * SLOT_STEP, SLOT_Y, JournalArt.SLOT_SIZE);

		ShowOutput();

		for(int i=0; i < this.materials.Length; i++)
			this.materials[i].SetMaterial(recipe.materials[i], recipe.materials[i].GetItem(), recipe.materials[i].amount);

		// One text for both, so they're centered together whether the name takes one line or two
		this.nameText = CreationArt.Wrap(JournalArt.CreateText(this.transform, "Name", PADDING, 4f, x - 2f * PADDING, HEIGHT - 10f, 32f, JournalArt.INK, TextAlignmentOptions.Left));
		this.nameText.text = this.displayName + "\n<size=" + TIME_SIZE + ">" + CreationArt.Colored(JournalCraftingPage.GetTimeText(recipe.craftingTime), "#" + ColorUtility.ToHtmlStringRGB(JournalArt.LABEL)) + "</size>";

		CreationArt.CreateLine(this.transform, 0f, HEIGHT - 2f, width);
		this.mark = JournalArt.CreateBlock(this.transform, "Mark", JournalArt.VALUE, 0f, 0f, MARK_WIDTH, HEIGHT - 2f);
		RefreshColors();
	}

	// Writes what the inventories have. They must be counted already
	public void Refresh(CraftingInventory inventory){
		CraftingRecipe recipe;
		int first = -1; // Kind that can be crafted

		for(int i=0; i < this.group.GetCount() && first < 0; i++){
			if(inventory.GetMaxCrafts(this.group.GetRecipe(i)) > 0)
				first = i;
		}

		this.craftable = first >= 0;

		if(!this.kindKept)
			SetKind(Mathf.Max(0, first));

		recipe = GetRecipe();
		this.output.SetDimmed(inventory.GetMaxCrafts(recipe) == 0);

		for(int i=0; i < this.materials.Length; i++){
			RecipeItem material = recipe.materials[i];
			int count = inventory.GetCount(material);

			this.materials[i].SetMaterial(material, inventory.GetShownItem(material), material.amount);
			this.materials[i].SetMissing(count < material.amount);
			this.materials[i].SetCounts(material.amount, count);
		}

		RefreshColors();
	}

	// The player wants a kind, so the row stays on it. Refresh has to be called after it
	public void PickKind(int newKind){
		this.kindKept = true;
		SetKind(newKind);
	}

	// Goes back to the first kind that can be crafted, on the next Refresh
	public void ForgetKind(){
		this.kindKept = false;
	}

	private void SetKind(int newKind){
		if(this.kind == newKind)
			return;

		this.kind = newKind;
		ShowOutput();
	}

	private void ShowOutput(){
		RecipeItem made = GetRecipe().output;

		this.output.SetItem(made.GetItem(), made.amount);
	}

	public void SetPicked(bool isPicked){
		this.picked = isPicked;
		RefreshColors();
	}

	// Its position in the list, from the top
	public void SetIndex(int index){
		((RectTransform)this.transform).anchoredPosition = new Vector2(0f, -index * HEIGHT);
	}

	// Rows that a search doesn't find are hidden
	public void SetShown(bool isShown){
		if(this.shown == isShown)
			return;

		this.shown = isShown;
		this.gameObject.SetActive(isShown);
	}

	// If what the player searched, already simplified by SearchText, is in the name of the recipe, of what it makes or of a material
	public bool Matches(string search){return this.searchText.Contains(search, StringComparison.Ordinal);}

	public bool IsShown(){return this.shown;}
	public RecipeGroup GetGroup(){return this.group;}
	public int GetKind(){return this.kind;}
	public CraftingRecipe GetRecipe(){return this.group.GetRecipe(this.kind);} // Of the kind that is shown
	public bool IsCraftable(){return this.craftable;}

	// Recipes that can be crafted first, then in the alphabetical order of the player's language
	public static int Compare(JournalRecipeRow a, JournalRecipeRow b){
		int result = b.craftable.CompareTo(a.craftable);

		if(result == 0)
			result = string.Compare(a.displayName, b.displayName, Localization.CurrentCulture(), System.Globalization.CompareOptions.IgnoreCase);
		if(result == 0)
			result = string.CompareOrdinal(a.group.GetCodename(), b.group.GetCodename());

		return result;
	}

	public void OnPointerEnter(PointerEventData eventData){
		SetHovered(true);
	}

	public void OnPointerExit(PointerEventData eventData){
		SetHovered(false);
	}

	// Hidden under the cursor, which then never leaves it
	void OnDisable(){
		SetHovered(false);
	}

	// Of every kind, and every item that its materials accept
	private static string GetSearchText(RecipeGroup group){
		string text = SearchText.Simplify(group.GetDisplayName());

		for(int i=0; i < group.GetCount(); i++){
			CraftingRecipe recipe = group.GetRecipe(i);

			text += "\n" + SearchText.Simplify(recipe.output.GetItem().GetDisplayName());

			foreach(RecipeItem material in recipe.materials){
				text += "\n" + SearchText.Simplify(material.GetDisplayName());

				foreach(ushort id in material.GetIDs())
					text += "\n" + SearchText.Simplify(ItemLoader.GetItem(id).GetDisplayName());
			}
		}

		return text;
	}

	private void SetHovered(bool isHovered){
		this.hovered = isHovered;
		RefreshColors();
	}

	private void RefreshColors(){
		Color color = JournalArt.HIGHLIGHT;
		Color arrowColor = JournalArt.LABEL;

		color.a = this.picked ? 1f : this.hovered ? HOVER_ALPHA : 0f;
		arrowColor.a = this.craftable ? 1f : FADED_ALPHA;

		this.background.color = color;
		this.mark.enabled = this.picked;
		this.arrow.color = arrowColor;
		this.nameText.color = this.craftable ? JournalArt.INK : JournalArt.FADED;
	}
}
