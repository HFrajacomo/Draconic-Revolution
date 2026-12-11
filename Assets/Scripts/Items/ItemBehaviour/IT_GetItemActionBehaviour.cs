using System;
using UnityEngine;
using Unity.Mathematics;

[Serializable]
public class IT_GetItemActionBehaviour : ItemBehaviour {
	public string name;
	public Wrapper<ActionArgumentInjector> actionArguments;
	private EntityAction action;

	public override void PostDeserializationSetup(bool isClient){
		this.action = ActionLoader.GetCopy(this.name);

		if(actionArguments.data != null){
			EntityActionDeserializer.DeserializeKwargs(this.action, this.actionArguments);
		}
	}

	public override EntityAction OnCreateAction(ChunkLoader cl, ItemStack its){
		// Every action slot gets its own copy, since each one keeps its own item connection and cooldown
		EntityAction ea = this.action.Copy();
		ea.SetItemStack(its);
		return ea;
	}
}