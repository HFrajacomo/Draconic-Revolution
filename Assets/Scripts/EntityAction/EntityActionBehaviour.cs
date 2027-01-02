using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;


[Serializable]
public abstract class EntityActionBehaviour {
	public abstract EntityActionBehaviour Copy();
	public override string ToString(){return GetType().Name;}

	public virtual void SetArguments(DualString[] kwargs){ return; }
	public virtual void PostDeserializationSetup(){ return; }

	// UI
	public virtual void OnIconDraw(ChunkLoader cl, EntityAction ea, ItemStack its, ref Texture2D symbol, ref Texture2D itemIcon){Debug.Log("Running generic"); return; }
	// The weapon whose durability is drawn next to the icon. Asked to the onIconDraw behaviour
	public virtual BaseWeapon GetShownWeapon(ChunkLoader cl){ return null; }
	public virtual string OnStackDraw(ChunkLoader cl, EntityAction ea, ItemStack its){ return ""; }
	// Fills the tooltip of the action's slot (client only, every frame while hovered). Returns false to show no tooltip
	public virtual bool OnTooltip(ChunkLoader cl, EntityAction ea, ItemStack its, ref ActionTooltip tooltip){ return false; }

	// Hold
	public virtual void OnHoldPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnHoldClient(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnHoldServer(ChunkLoader_Server cl, EntityAction ea, ItemStack its, ulong code){ return; }

	// Unhold
	public virtual void OnUnholdPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnUnholdClient(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnUnholdServer(ChunkLoader_Server cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual bool SheathesOnUnhold(){ return false; }

	// EquipChange
	public virtual void OnEquipChangePlayer(ChunkLoader cl, EntityAction ea){ return; }
	public virtual void OnEquipChangeServer(ChunkLoader_Server cl, EntityAction ea, ulong code) { return; }

	// Primary
	public virtual void OnPrimaryPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnPrimaryClient(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnPrimaryServer(ChunkLoader_Server cl, EntityAction ea, ItemStack its, ulong code){ return; }
	// The attack that the action throws its item with. null when it throws nothing. Asked to the onPrimaryPlayer behaviours
	public virtual AttackDefinition GetThrowAttack(ItemStack its){ return null; }

	// Primary Hold
	public virtual void OnPrimaryHoldPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnPrimaryHoldClient(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnPrimaryHoldServer(ChunkLoader_Server cl, EntityAction ea, ItemStack its, ulong code){ return; }

	// Secondary
	public virtual void OnSecondaryPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnSecondaryClient(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnSecondaryServer(ChunkLoader_Server cl, EntityAction ea, ItemStack its, ulong code){ return; }

	// Secondary Hold
	public virtual void OnSecondaryHoldPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnSecondaryHoldClient(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnSecondaryHoldServer(ChunkLoader_Server cl, EntityAction ea, ItemStack its, ulong code){ return; }

	// Terciary
	public virtual void OnTerciaryPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnTerciaryClient(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){ return; }
	public virtual void OnTerciaryServer(ChunkLoader_Server cl, EntityAction ea, ItemStack its, ulong code){ return; }
}