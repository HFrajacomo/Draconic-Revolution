using System;
using UnityEngine;
using Unity.Mathematics;

[Serializable]
public class EA_EquipmentBehaviour : EntityActionBehaviour {
	private static string BASE_ITEM_SYMBOL = "Inventory/equipment_action";
	private static readonly string UNARMED_KEY = "tooltip.action.unarmed";
	private static Texture2D SYMBOL;

	public override EntityActionBehaviour Copy(){
		return new EA_EquipmentBehaviour();
	}

	public override void OnIconDraw(ChunkLoader cl, EntityAction ea, ItemStack its, ref Texture2D symbol, ref Texture2D itemIcon){
		// PLACEHOLDER
		itemIcon = ItemLoader.GetSprite(ItemLoader.GetItem("BASE_Bastard_Sword").GetID());

		if(SYMBOL == null){
			SYMBOL = Resources.Load<Texture2D>(BASE_ITEM_SYMBOL);

			if(SYMBOL == null)
				throw new DeserializationErrorException($"[EA_EquipmentBehaviour] Failed to load default Equipment Symbol");
		}

		symbol = SYMBOL;
	}

	public override BaseWeapon GetShownWeapon(ChunkLoader cl){
		return BattleStyleDeterminator.GetLocalMainWeapon(cl.playerInventoryManager);
	}
	
	/*
	Normal Attack: named after the equipped weapons (main hand & off-hand, or "Unarmed"), with the damage of the first swing of their battle style
	*/
	public override bool OnTooltip(ChunkLoader cl, EntityAction ea, ItemStack its, ref ActionTooltip tooltip){
		AttachmentItems items;
		int damage;
		bool hasDamage = EstimateNormalAttack(cl, out items, out damage);

		tooltip.type = ActionTooltipType.NORMAL_ATTACK;

		if(items.rightHand != 0 && items.leftHand != 0){
			tooltip.name = ItemLoader.GetItem(items.rightHand).GetDisplayName();
			tooltip.secondName = ItemLoader.GetItem(items.leftHand).GetDisplayName();
		}
		else if(items.rightHand != 0 || items.leftHand != 0)
			tooltip.name = ItemLoader.GetItem(items.rightHand != 0 ? items.rightHand : items.leftHand).GetDisplayName();
		else
			tooltip.name = Localization.Get(UNARMED_KEY);

		if(hasDamage){
			tooltip.hasDamage = true;
			tooltip.damage = damage;
		}

		return true;
	}

	/*
	Estimates the first swing of the battle style of what's equipped now. Also used by the journal's equipment page
		The style is resolved from the client's own equipment, like the Server does it, and the damage is the attack's terms over the player's
		sheet (DamageTerm.Estimate): weapon damage (0 when it's broken) plus the Strength bonus, before the target's defenses
		items receives the main hand (rightHand) and off-hand items, 0 when empty. Returns false if the style has no attack
	*/
	public static bool EstimateNormalAttack(ChunkLoader cl, out AttachmentItems items, out int damage){
		string style;
		BaseWeapon mainWeapon;
		int attackCode;

		damage = 0;
		BattleStyleDeterminator.ResolveLocal(cl.playerInventoryManager, out style, out items);
		mainWeapon = BattleStyleDeterminator.GetLocalMainWeapon(cl.playerInventoryManager);
		attackCode = AnimationLoader.GetBattleStyle(style).GetFirstAttackCode();

		if(!AttackLoader.IsValidCode(attackCode))
			return false;

		damage = AttackLoader.Get(attackCode).EstimateDamage(cl.playerSheetController.GetSheet(), mainWeapon);
		return true;
	}

	public override void OnPrimaryPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){}

	public override void OnHoldPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){
		cl.playerActionController.Sheathe(false);
	}

	public override void OnUnholdPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){
		cl.playerActionController.Sheathe(true);
	}

	public override bool SheathesOnUnhold(){ return true; }

	public override void OnHoldServer(ChunkLoader_Server cl, EntityAction ea, ItemStack its, ulong code){
		int styleCode = BattleStyleDeterminator.Resolve(cl, code);
		cl.server.SendBattleStyle(code, styleCode);
	}

	public override void OnEquipChangeServer(ChunkLoader_Server cl, EntityAction ea, ulong code){ OnHoldServer(cl, ea, null, code); }
}