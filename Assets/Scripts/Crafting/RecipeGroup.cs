/*
What a row of the Crafting tab shows: a recipe, or a general one with a CraftingRecipe for every kind of a family, like the pebbles of every rock
	Every recipe in it has the same name, time and amounts. Only the items of the family change. Built by RecipeLoader
*/
public class RecipeGroup{
	private readonly CraftingRecipe[] recipes;
	private readonly int kindMaterial; // Position of the material that tells the kinds apart


	public RecipeGroup(CraftingRecipe[] recipes, int kindMaterial){
		this.recipes = recipes;
		this.kindMaterial = kindMaterial;
	}

	public int GetCount(){return this.recipes.Length;}
	public CraftingRecipe GetRecipe(int kind){return this.recipes[kind];}

	// If the player has to pick a kind
	public bool HasKinds(){return this.recipes.Length > 1;}

	// What a kind is made from, like Basalt
	public RecipeItem GetKindMaterial(int kind){return this.recipes[kind].materials[this.kindMaterial];}

	public string GetCodename(){return this.recipes[0].codename;}
	public string GetDisplayName(){return this.recipes[0].GetDisplayName();}
}
