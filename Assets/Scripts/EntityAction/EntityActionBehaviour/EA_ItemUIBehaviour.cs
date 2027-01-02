using System;
using UnityEngine;
using Unity.Mathematics;

/*
Draws an action as its item, over a colored square (the underlay) that tells what the action does with it
	symbol: the square, a picture of Resources. Left out: the blue one of actions that place blocks
	Inventory/item_action (blue): places it. Inventory/throw_action (red): throws it. Inventory/equipment_action (gold): uses the weapons
*/
[Serializable]
public class EA_ItemUIBehaviour : EntityActionBehaviour {
	private static string BASE_ITEM_SYMBOL = "Inventory/item_action";

	public string symbol;
	[NonSerialized] private Texture2D symbolTexture;

	public override EntityActionBehaviour Copy(){
		return new EA_ItemUIBehaviour(){symbol = this.symbol, symbolTexture = this.symbolTexture};
	}

	public override void OnIconDraw(ChunkLoader cl, EntityAction ea, ItemStack its, ref Texture2D symbol, ref Texture2D itemIcon){
		if(its == null){
			symbol = null;
			itemIcon = null;
			return;
		}
		
		itemIcon = ItemLoader.GetSprite(its);

		if(this.symbolTexture == null){
			this.symbolTexture = Resources.Load<Texture2D>(string.IsNullOrEmpty(this.symbol) ? BASE_ITEM_SYMBOL : this.symbol);

			if(this.symbolTexture == null)
				throw new DeserializationErrorException($"[EA_ItemUIBehaviour] The symbol {this.symbol} of the action {ea.GetID()} isn't a texture of Resources");
		}

		symbol = this.symbolTexture;
	}
	
	public override string OnStackDraw(ChunkLoader cl, EntityAction ea, ItemStack its){ 
		if(its == null)
			return "";

		int amount = cl.playerInventoryManager.GetItemCount(its.GetID());

		if(amount <= 1)
			return "";
		if(amount >= 1000)
			return "999+";
		return $"{amount}"; 
	}
}