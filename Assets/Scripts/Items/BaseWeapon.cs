using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/*
Everything that can be equipped as a Weapon (Weapons and SubWeapons)
	Holds the data shared by both, such as damage, durability and the WeaponType that decides BattleStyles
	Durability is kept as wear: what was taken from maxDurability. 0 is a new weapon, so a change of maxDurability needs no change in saves
	Only the Server wears weapons out (Server.WearWeapon). At maxDurability the weapon is broken: it stays, but adds no damage and isn't a tool
	Refinement and Enchantments are exclusive to Weapons
*/
[Serializable]
public abstract class BaseWeapon : Item {
	/*
	Saved Fields:

	ItemID (2)
	Wear (4)
	*/

	// Below this fraction of its durability a weapon is shown as about to break
	private static readonly float LOW_DURABILITY = 0.2f;

	public ushort damage;
	public uint maxDurability;
	[System.NonSerialized]
	public uint wear;
	public ushort impact;
	public string weaponType;
	[System.NonSerialized]
	public Dictionary<SkillType, byte> requiredLevels;

	private WeaponType type;

	public virtual void SetDamage(ushort damage){this.damage = damage;}
	public virtual void SetMaxDurability(uint dur){this.maxDurability = dur;}
	public virtual void SetWear(uint wear){this.wear = wear;}
	public virtual void SetImpact(ushort imp){this.impact = imp;}
	public virtual void SetRequirements(Dictionary<SkillType, byte> requirements){this.requiredLevels = requirements;}
	public virtual void SetWeaponType(WeaponType type){this.type = type;}
	public virtual WeaponType GetWeaponType(){return this.type;}

	public virtual void ResolveWeaponType(){
		if(Enum.TryParse<WeaponType>(this.weaponType, false, out WeaponType parsed))
			this.type = parsed;
		else
			throw new DeserializationErrorException($"[{this.GetType().Name}] Failed on PostSerializationSetup because weaponType {this.weaponType} is invalid");
	}


	// Whether it has a durability at all. Torches don't
	public bool WearsOut(){return this.hasDurability && this.maxDurability > 0;}

	// What is left of its durability
	public uint GetDurability(){return GetDurabilityAt(this.wear);}
	public bool IsBroken(){return IsBrokenAt(this.wear);}
	public bool IsLow(){return IsLowAt(this.wear);}

	// The same for any wear, like the one of an inventory slot of the Server, which holds no item
	public uint GetDurabilityAt(uint wear){return wear >= this.maxDurability ? 0 : this.maxDurability - wear;}
	public bool IsBrokenAt(uint wear){return WearsOut() && wear >= this.maxDurability;}
	public bool IsLowAt(uint wear){return WearsOut() && GetDurabilityAt(wear) < this.maxDurability * LOW_DURABILITY;}

	// The wear after taking an amount of durability
	public uint AddWear(uint wear, uint amount){return amount >= GetDurabilityAt(wear) ? this.maxDurability : wear + amount;}

	// Subclasses pass their own empty instance so copies keep their concrete type
	protected BaseWeapon CopyFieldsTo(BaseWeapon copy){
		// Copy base Item fields
		copy.codename = this.codename;
		copy.name = this.name;
		copy.description = this.description;
		copy.id = this.id;
		copy.memoryType = this.memoryType;
		copy.memoryStorageType = this.memoryStorageType;
		copy.stacksize = this.stacksize;
		copy.hasDurability = this.hasDurability;
		copy.tooltipType = this.tooltipType;
		copy.tooltipTypeValue = this.tooltipTypeValue;
		copy.attachmentMaterials = this.attachmentMaterials;
		copy.onHoldPlayerBehaviour = this.onHoldPlayerBehaviour != null ? new List<ItemBehaviour>(this.onHoldPlayerBehaviour) : null;
		copy.onHoldClientBehaviour = this.onHoldClientBehaviour != null ? new List<ItemBehaviour>(this.onHoldClientBehaviour) : null;
		copy.onHoldServerBehaviour = this.onHoldServerBehaviour != null ? new List<ItemBehaviour>(this.onHoldServerBehaviour) : null;
		copy.onUnholdPlayerBehaviour = this.onUnholdPlayerBehaviour != null ? new List<ItemBehaviour>(this.onUnholdPlayerBehaviour) : null;
		copy.onUnholdClientBehaviour = this.onUnholdClientBehaviour != null ? new List<ItemBehaviour>(this.onUnholdClientBehaviour) : null;
		copy.onUnholdServerBehaviour = this.onUnholdServerBehaviour != null ? new List<ItemBehaviour>(this.onUnholdServerBehaviour) : null;
		copy.onUseClientBehaviour = this.onUseClientBehaviour != null ? new List<ItemBehaviour>(this.onUseClientBehaviour) : null;
		copy.onUseServerBehaviour = this.onUseServerBehaviour != null ? new List<ItemBehaviour>(this.onUseServerBehaviour) : null;

		copy.damage = this.damage;
		copy.maxDurability = this.maxDurability;
		copy.wear = this.wear;
		copy.impact = this.impact;
		copy.type = this.type;
		copy.requiredLevels = this.requiredLevels != null ? new Dictionary<SkillType, byte>(this.requiredLevels) : null;

		return copy;
	}
}

public enum WeaponType : byte{
	FIST,
	DAGGER,
	SHORTSWORD,
	BASTARDSWORD,
	LONGSWORD,
	RAPIER,
	AXE,
	PICKAXE,
	MACE,
	TORCH,
	BOW,
	GREATSWORD,
	SCYTHE,
	HAMMER,
	CLEAVER,
	SPEAR,
	SHIELD,
	ULTRASWORD,
	ULTRASCYTHE,
	ULTRAHAMMER,
	ULTRACLEAVER,
	BALLISTA
}
