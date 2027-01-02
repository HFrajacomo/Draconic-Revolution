using System;
using UnityEngine;

/*
Look of an action that comes from an ACTIVE node of a skill tree, instead of from an item: the icon and the name of its node (SkillTreeLoader.GetActionNode)
*/
[Serializable]
public class EA_SkillBehaviour : EntityActionBehaviour {
	private static readonly string SYMBOL_RESPATH = "Inventory/equipment_action";
	private static Texture2D SYMBOL;

	public override EntityActionBehaviour Copy(){
		return new EA_SkillBehaviour();
	}

	public override void OnIconDraw(ChunkLoader cl, EntityAction ea, ItemStack its, ref Texture2D symbol, ref Texture2D itemIcon){
		SkillNode node = SkillTreeLoader.GetActionNode(ea.GetID());

		if(node == null)
			return;

		itemIcon = ItemLoader.GetSprite(ItemLoader.GetID(node.icon));

		if(SYMBOL == null){
			SYMBOL = Resources.Load<Texture2D>(SYMBOL_RESPATH);

			if(SYMBOL == null)
				throw new DeserializationErrorException($"[EA_SkillBehaviour] Failed to load default Skill Symbol");
		}

		symbol = SYMBOL;
	}

	public override bool OnTooltip(ChunkLoader cl, EntityAction ea, ItemStack its, ref ActionTooltip tooltip){
		SkillNode node = SkillTreeLoader.GetActionNode(ea.GetID());

		if(node == null)
			return false;

		tooltip.type = ActionTooltipType.SKILL;
		tooltip.name = SkillUI.GetNodeName(node);
		return true;
	}
}
