using System;
using System.Collections.Generic;
using UnityEngine;

/*
Loads the crafting recipes registered in RECIPE_LIST, the places where they can be crafted (STATION_LIST) and the families of items
that general recipes use (FAMILIES.json). Needs the items
	The Client crafts, like it does every other change to the player's inventories. The Server only confirms that it has the recipe (IsRecipe)
	See Game Details/Crafting.md
*/
public class RecipeLoader : BaseLoader{
	private static readonly string RECIPE_RESPATH = "Crafting/";
	private static readonly string RECIPE_LIST_RESPATH = "Crafting/RECIPE_LIST";
	private static readonly string STATION_LIST_RESPATH = "Crafting/STATION_LIST";
	private static readonly string FAMILIES_RESPATH = "Crafting/FAMILIES";
	private static readonly string FAMILIES = "FAMILIES.json";

	// The Crafting tab of the journal
	public static readonly string FREE_CRAFTING = "Free Crafting";
	public static readonly int MAX_MATERIALS = 4; // What fits in a row of JournalCraftingPage
	public static readonly int MAX_KIND_MATERIALS = 3; // Of recipes with kinds to pick from. The kinds take the room of the other one
	public static readonly int MAX_KINDS = 9; // What fits in the right page of JournalCraftingPage
	private static readonly float MIN_CRAFTING_TIME = 0.1f; // Every craft sends the inventory to the Server

	private static Dictionary<string, List<RecipeGroup>> stations = new Dictionary<string, List<RecipeGroup>>(); // Tag -> its recipes
	private static Dictionary<string, ItemFamily> families = new Dictionary<string, ItemFamily>();
	private static HashSet<string> signatures = new HashSet<string>(); // Of every kind of every recipe

	private bool failed = false;


	public override bool Load(){
		HashSet<string> loaded = new HashSet<string>();
		TextAsset textAsset;
		CraftingRecipe recipe;
		RecipeGroup group;

		stations.Clear();
		signatures.Clear();
		LoadFamilies();

		foreach(string tag in LoaderList.Parse(STATION_LIST_RESPATH, "STATION_LIST"))
			stations[tag] = new List<RecipeGroup>();

		if(!stations.ContainsKey(FREE_CRAFTING))
			Error(FREE_CRAFTING, "must be in STATION_LIST: the journal shows its recipes");

		foreach(string name in LoaderList.Parse(RECIPE_LIST_RESPATH, "RECIPE_LIST")){
			if(!loaded.Add(name)){
				Error(name, "is registered twice in RECIPE_LIST");
				continue;
			}

			textAsset = Resources.Load<TextAsset>($"{RECIPE_RESPATH}{name}");

			if(textAsset == null){
				Error(name, $"has no JSON in Resources/{RECIPE_RESPATH} and wasn't loaded");
				continue;
			}

			try{
				recipe = JsonUtility.FromJson<CraftingRecipe>(JsonFormatter.RemoveComments(textAsset.text));
			}
			catch(Exception e){
				Error(name, $"isn't a valid JSON: {e.Message}");
				continue;
			}

			recipe.codename = name;

			if(!Validate(recipe))
				continue;

			group = Build(recipe);

			if(group == null)
				continue;

			foreach(string tag in recipe.stations)
				stations[tag].Add(group);

			for(int i=0; i < group.GetCount(); i++)
				signatures.Add(group.GetRecipe(i).GetSignature());
		}

		if(this.failed)
			Application.Quit();

		return !this.failed;
	}

	// The recipes of a place, in no particular order
	public static IReadOnlyList<RecipeGroup> GetRecipes(string station){
		List<RecipeGroup> recipes;

		return stations.TryGetValue(station, out recipes) ? recipes : new List<RecipeGroup>();
	}

	// If there's a recipe exactly like the one of a signature (CraftingRecipe.GetSignature)
	public static bool IsRecipe(string signature){return signatures.Contains(signature);}

	private void LoadFamilies(){
		TextAsset textAsset = Resources.Load<TextAsset>(FAMILIES_RESPATH);
		ItemFamily.ItemFamilyList list;

		families.Clear();

		if(textAsset == null){
			Error(FAMILIES, $"wasn't found at Resources/{FAMILIES_RESPATH}");
			return;
		}

		try{
			list = JsonUtility.FromJson<ItemFamily.ItemFamilyList>(JsonFormatter.RemoveComments(textAsset.text));
		}
		catch(Exception e){
			Error(FAMILIES, $"isn't a valid JSON: {e.Message}");
			return;
		}

		if(list.families == null)
			return;

		foreach(ItemFamily family in list.families){
			if(!ValidateFamily(family))
				continue;

			family.Setup();
			families.Add(family.name, family);
		}
	}

	private bool ValidateFamily(ItemFamily family){
		HashSet<string> forms = new HashSet<string>();
		HashSet<string> items = new HashSet<string>();
		bool valid = true;

		if(string.IsNullOrEmpty(family.name) || families.ContainsKey(family.name)){
			Error(FAMILIES, $"has a family without a name, or two with the name \"{family.name}\"");
			return false;
		}

		if(family.forms == null || family.forms.Length == 0 || family.kinds == null || family.kinds.Length == 0){
			Error(FAMILIES, $"has the family \"{family.name}\" without forms or kinds");
			return false;
		}

		foreach(string form in family.forms){
			if(string.IsNullOrEmpty(form) || !forms.Add(form)){
				Error(FAMILIES, $"has an empty or repeated form \"{form}\" in the family \"{family.name}\"");
				valid = false;
			}
		}

		for(int i=0; i < family.kinds.Length; i++){
			string[] line = family.kinds[i].items;

			if(line == null || line.Length != family.forms.Length){
				Error(FAMILIES, $"has {(line == null ? 0 : line.Length)} items in line {i+1} of the family \"{family.name}\". It must have one for each of its {family.forms.Length} forms, or \"\"");
				valid = false;
				continue;
			}

			foreach(string item in line){
				if(string.IsNullOrEmpty(item))
					continue;

				if(!IsItem(item)){
					Error(FAMILIES, $"has the item \"{item}\" in the family \"{family.name}\", which isn't in ITEM_LIST");
					valid = false;
				}
				else if(!items.Add(item)){
					Error(FAMILIES, $"has the item \"{item}\" twice in the family \"{family.name}\"");
					valid = false;
				}
			}
		}

		return valid;
	}

	// What the JSON has. Also finds the family of its items
	private bool Validate(CraftingRecipe recipe){
		HashSet<string> tags = new HashSet<string>();
		bool valid = true;

		if(recipe.stations == null || recipe.stations.Length == 0){
			Error(recipe.codename, "has no stations, so it could never be crafted");
			valid = false;
		}
		else{
			foreach(string tag in recipe.stations){
				if(!stations.ContainsKey(tag)){
					Error(recipe.codename, $"has the station \"{tag}\", which isn't in STATION_LIST");
					valid = false;
				}
				else if(!tags.Add(tag)){
					Error(recipe.codename, $"has the station \"{tag}\" twice");
					valid = false;
				}
			}
		}

		if(recipe.craftingTime < MIN_CRAFTING_TIME){
			Error(recipe.codename, $"has a craftingTime of {recipe.craftingTime}. It must be at least {MIN_CRAFTING_TIME}");
			valid = false;
		}

		if(recipe.materials == null || recipe.materials.Length == 0 || recipe.materials.Length > MAX_MATERIALS){
			Error(recipe.codename, $"must have from 1 to {MAX_MATERIALS} materials");
			valid = false;
		}
		else{
			foreach(RecipeItem material in recipe.materials)
				valid &= ValidateItem(recipe, material, "material");
		}

		return ValidateItem(recipe, recipe.output, "output") && valid;
	}

	private bool ValidateItem(CraftingRecipe recipe, RecipeItem recipeItem, string role){
		if(recipeItem == null || string.IsNullOrEmpty(recipeItem.item) != recipeItem.HasFamily()){
			Error(recipe.codename, $"has the {role} without an item, or with both an item and a family. It must have one of them");
			return false;
		}

		if(recipeItem.HasFamily()){
			if(!families.TryGetValue(recipeItem.family, out recipeItem.source)){
				Error(recipe.codename, $"has the {role} family \"{recipeItem.family}\", which isn't in {FAMILIES}");
				return false;
			}

			recipeItem.formIndex = recipeItem.source.GetForm(recipeItem.form);

			if(recipeItem.formIndex < 0){
				Error(recipe.codename, $"has the {role} form \"{recipeItem.form}\", which the family \"{recipeItem.family}\" doesn't have");
				return false;
			}
		}
		else if(!IsItem(recipeItem.item)){
			Error(recipe.codename, $"has the {role} \"{recipeItem.item}\", which isn't in ITEM_LIST");
			return false;
		}

		if(recipeItem.amount < 1){
			Error(recipe.codename, $"has the {role} \"{recipeItem.item}{recipeItem.form}\" with an amount of {recipeItem.amount}. It must be at least 1");
			return false;
		}

		return true;
	}

	/*
	Finds the items of a valid recipe. If it makes a form of a family, there's a recipe for each kind that has every form it uses, and the player picks one
		Otherwise there's only one, and its materials with a family accept every kind of it, mixed. Returns null if something is wrong
	*/
	private RecipeGroup Build(CraftingRecipe recipe){
		ItemFamily tied = recipe.output.source;
		int kinds = tied == null ? 1 : tied.GetKindCount();
		int kindMaterial = tied == null ? 0 : Array.FindIndex(recipe.materials, material => material.source == tied);
		List<CraftingRecipe> recipes = new List<CraftingRecipe>();

		if(kindMaterial < 0){
			Error(recipe.codename, $"makes a form of the family \"{tied.name}\", but none of its materials is of that family");
			return null;
		}

		if(tied != null && string.IsNullOrEmpty(recipe.name)){
			Error(recipe.codename, "must have a name, since what it makes depends on a family");
			return null;
		}

		for(int i=0; i < kinds; i++){
			CraftingRecipe built = recipe.ForKind(tied, i);

			if(built == null)
				continue;
			if(!ValidateDistinct(built))
				return null;

			recipes.Add(built);
		}

		if(recipes.Count == 0){
			Error(recipe.codename, "uses forms that no kind of the family has");
			return null;
		}

		if(recipes.Count > MAX_KINDS){
			Error(recipe.codename, $"has {recipes.Count} kinds to pick from. The page only has room for {MAX_KINDS}");
			return null;
		}

		if(recipes.Count > 1 && recipe.materials.Length > MAX_KIND_MATERIALS){
			Error(recipe.codename, $"has {recipe.materials.Length} materials. A recipe with kinds to pick from can have up to {MAX_KIND_MATERIALS}");
			return null;
		}

		return new RecipeGroup(recipes.ToArray(), kindMaterial);
	}

	// The same items can't count for two materials
	private bool ValidateDistinct(CraftingRecipe recipe){
		HashSet<ushort> materials = new HashSet<ushort>();

		foreach(RecipeItem material in recipe.materials){
			foreach(ushort id in material.GetIDs()){
				if(!materials.Add(id)){
					Error(recipe.codename, $"accepts \"{ItemLoader.GetItem(id).codename}\" in two of its materials");
					return false;
				}
			}
		}

		return true;
	}

	// 0 is the null item
	private static bool IsItem(string codename){return ItemLoader.Contains(codename) && ItemLoader.GetID(codename) != 0;}

	private void Error(string name, string message){
		Debug.LogError($"[RecipeLoader] {name} {message}");
		this.failed = true;
	}
}
