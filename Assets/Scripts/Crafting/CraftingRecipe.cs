using System;
using System.Globalization;
using System.Text;

/*
A recipe of Resources/Crafting, read from its JSON and checked by RecipeLoader
	Everything in it is for one craft
	One that makes a form of a family becomes a recipe for each kind of it (ForKind). See RecipeGroup
*/
[Serializable]
public class CraftingRecipe{
	public string name; // English. Empty uses the name of the output. Required if the output has a family
	public string[] stations; // Tags of STATION_LIST
	public float craftingTime; // Seconds
	public RecipeItem[] materials;
	public RecipeItem output;

	[NonSerialized]
	public string codename;

	// The name in the player's language
	public string GetDisplayName(){
		if(string.IsNullOrEmpty(this.name))
			return this.output.GetItem().GetDisplayName();

		return Localization.GetOr("recipe." + this.codename + ".name", this.name);
	}

	/*
	Everything that matters in it, like "BASE_Torch|Free Crafting|1|BASE_Wood_Stick/BASE_Pine_Stick:1|BASE_Torch:1". The Client and the Server compare it
		Has codenames, as IDs are positions in ITEM_LIST and can change between versions. The name isn't in it, since it's only shown
		Only of recipes made by ForKind
	*/
	public string GetSignature(){
		StringBuilder sb = new StringBuilder();

		sb.Append(this.codename).Append('|');
		sb.Append(string.Join(",", this.stations)).Append('|');
		sb.Append(this.craftingTime.ToString("R", CultureInfo.InvariantCulture)).Append('|');

		for(int i=0; i < this.materials.Length; i++){
			if(i > 0)
				sb.Append(',');

			this.materials[i].AppendSignature(sb);
		}

		sb.Append('|');
		this.output.AppendSignature(sb);
		return sb.ToString();
	}

	// A copy with its items, for a kind of a family (see RecipeItem.ForKind). Returns null if the kind doesn't have a form that the recipe uses
	public CraftingRecipe ForKind(ItemFamily tied, int kind){
		CraftingRecipe recipe = new CraftingRecipe{
			name = this.name,
			stations = this.stations,
			craftingTime = this.craftingTime,
			materials = new RecipeItem[this.materials.Length],
			output = this.output.ForKind(tied, kind),
			codename = this.codename
		};

		if(recipe.output == null)
			return null;

		for(int i=0; i < this.materials.Length; i++){
			recipe.materials[i] = this.materials[i].ForKind(tied, kind);

			if(recipe.materials[i] == null)
				return null;
		}

		return recipe;
	}
}
