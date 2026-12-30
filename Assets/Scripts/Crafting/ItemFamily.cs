using System;
using System.Collections.Generic;

/*
Items that are the same thing made of different kinds of material, like the block, the bricks and the pebble of every rock
	Read from Resources/Crafting/FAMILIES.json and checked by RecipeLoader. General recipes use it to work with every kind (see Game Details/Crafting.md)
	It's a table: a column for each form and a line for each kind
*/
[Serializable]
public class ItemFamily{
	public string name;
	public string[] forms;
	public ItemKind[] kinds;

	[NonSerialized]
	private ushort[][] ids; // [kind][form]. 0 when the kind doesn't have the form


	// Finds the IDs of its items, which must be registered already
	public void Setup(){
		this.ids = new ushort[this.kinds.Length][];

		for(int kind=0; kind < this.kinds.Length; kind++){
			this.ids[kind] = new ushort[this.forms.Length];

			for(int form=0; form < this.forms.Length; form++){
				string item = this.kinds[kind].items[form];

				this.ids[kind][form] = string.IsNullOrEmpty(item) ? (ushort)0 : ItemLoader.GetID(item);
			}
		}
	}

	// -1 if it doesn't have it
	public int GetForm(string form){return Array.IndexOf(this.forms, form);}

	public int GetKindCount(){return this.kinds.Length;}

	// 0 when the kind doesn't have the form
	public ushort GetID(int kind, int form){return this.ids[kind][form];}

	// The item of every kind that has the form, in the order of the table
	public ushort[] GetIDs(int form){
		List<ushort> found = new List<ushort>();

		for(int kind=0; kind < this.ids.Length; kind++){
			if(this.ids[kind][form] != 0)
				found.Add(this.ids[kind][form]);
		}

		return found.ToArray();
	}


	// A line of the table: codenames in the order of the forms. Empty when the kind doesn't have one
	[Serializable]
	public class ItemKind{
		public string[] items;
	}

	// FAMILIES.json
	[Serializable]
	public class ItemFamilyList{
		public ItemFamily[] families;
	}
}
