using System;
using UnityEngine;

/*
Throws one of the connected item where the player aims, with the attack in the item's throwAttack (Item.GetThrowAttack)
	Works for every item with a throwAttack. Only the local player runs it: PlayerThrow plays the throw and sends it when the item leaves the hand,
	then the Server checks it, takes the item and flies it (Server.ThrowItem)
	Holding the Use key raises the arm and shows where it lands (PlayerThrow, ThrowAimLine)
*/
[Serializable]
public class EA_ThrowItemBehaviour : EntityActionBehaviour {
	public override EntityActionBehaviour Copy(){return new EA_ThrowItemBehaviour();}

	public override void OnPrimaryPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){
		if(cl.playerThrow != null)
			cl.playerThrow.Throw();
	}

	public override AttackDefinition GetThrowAttack(ItemStack its){
		return its == null ? null : its.GetItem().GetThrowAttack();
	}

	// Throw: the item, its damage and how far it goes with the player's attributes. No tooltip while no stack is connected
	public override bool OnTooltip(ChunkLoader cl, EntityAction ea, ItemStack its, ref ActionTooltip tooltip){
		AttackDefinition attack = GetThrowAttack(its);
		CharacterSheet sheet = cl.playerSheetController.GetSheet();

		if(attack == null)
			return false;

		tooltip.type = ActionTooltipType.THROW;
		tooltip.name = its.GetItem().GetDisplayName();
		tooltip.hasDamage = true;
		tooltip.damage = attack.EstimateDamage(sheet, null);
		tooltip.range = ((AD_Projectile)attack.delivery).GetThrowRange(sheet);
		tooltip.hasRange = tooltip.range > 0f;
		return true;
	}
}
