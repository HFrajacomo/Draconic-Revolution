using System;
using System.Text;

/*
An item of a CraftingRecipe and how many of it. In the JSON it's either an item, or a form of a family (see ItemFamily)
	RecipeLoader finds the items it stands for. Only a material can accept several: then any mix of them adds up to the amount
*/
[Serializable]
public class RecipeItem{
	public string item; // Codename. Empty if it has a family
	public string family;
	public string form;
	public int amount;

	[NonSerialized]
	public ItemFamily source; // Set by RecipeLoader. null without a family
	[NonSerialized]
	public int formIndex;
	[NonSerialized]
	private ushort[] ids; // Every item it accepts


	public bool HasFamily(){return !string.IsNullOrEmpty(this.family);}
	public bool IsMixed(){return this.ids.Length > 1;}
	public ushort[] GetIDs(){return this.ids;}

	// The first one, when it accepts several
	public ushort GetID(){return this.ids[0];}
	public Item GetItem(){return ItemLoader.GetItem(this.ids[0]);}

	public bool Accepts(ushort id){
		for(int i=0; i < this.ids.Length; i++){
			if(this.ids[i] == id)
				return true;
		}

		return false;
	}

	// The name of the item, or one like "Any planks" when it accepts several
	public string GetDisplayName(){
		if(!IsMixed())
			return GetItem().GetDisplayName();

		return Localization.Get("crafting.any." + Localization.KeyName(this.family) + "." + Localization.KeyName(this.form));
	}

	// See CraftingRecipe.GetSignature
	public void AppendSignature(StringBuilder sb){
		for(int i=0; i < this.ids.Length; i++){
			if(i > 0)
				sb.Append('/');

			sb.Append(ItemLoader.GetItem(this.ids[i]).codename);
		}

		sb.Append(':').Append(this.amount);
	}

	/*
	A copy with its items, for a kind of the family that the output of the recipe depends on (tied)
		Forms of any other family accept every kind, and so do all of them when tied is null. Returns null if no item has the form
	*/
	public RecipeItem ForKind(ItemFamily tied, int kind){
		ushort[] found;
		ushort id;

		if(this.source == null)
			found = new ushort[]{ItemLoader.GetID(this.item)};
		else if(this.source == tied){
			id = tied.GetID(kind, this.formIndex);
			found = id == 0 ? new ushort[0] : new ushort[]{id};
		}
		else
			found = this.source.GetIDs(this.formIndex);

		if(found.Length == 0)
			return null;

		return new RecipeItem{
			item = this.item,
			family = this.family,
			form = this.form,
			amount = this.amount,
			source = this.source,
			formIndex = this.formIndex,
			ids = found
		};
	}
}
