using System;
using UnityEngine;

/*
Plays the swing sound of an attack (Resources/Audio/COMBAT_SOUNDS.json), at normalizedTime of an Attack state's clip (see Game Details/Combat_Sounds.md)
	Each client plays it from the animations it already runs, so nothing is sent to the network
	Put it in the Third Person battle style and in its -FP copy: other players are heard from their Third Person model, and the local player
	from its First Person one, so its swing always matches what it sees. The local player's own Third Person model stays silent
	attack: name of an attack of Resources/Combat/Attacks, the same one its AN_AttackHitBehaviour lands
*/
[Serializable]
public class AN_SwingSoundBehaviour : AnimationBehaviour {
	public const string TYPE = "AN_SwingSoundBehaviour";

	public string attack;

	[NonSerialized] private int code = -1;

	// Blocks above the feet of a player its swing is heard from
	private static readonly float SWING_HEIGHT = 1.2f;


	public override void PostDeserializationSetup(){
		AttackDefinition definition;

		if(AttackLoader.TryGet(this.attack, out definition))
			this.code = definition.code;
		else
			Debug.LogError($"[AN_SwingSoundBehaviour] Attack {this.attack} isn't in ATTACK_LIST.txt");
	}

	public override void Run(ChunkLoader cl, GameObject animatorParent, AnimationHandler animationHandler, ulong entityID, bool isPlayer){
		bool isUser;

		if(this.code < 0 || cl == null || cl.combatSounds == null || animationHandler == null)
			return;

		isUser = animationHandler.IsUserCharacter();

		if(isUser && !this.firstPerson)
			return;

		cl.combatSounds.PlayPlayerSwing(entityID, this.code, animationHandler.transform.position + Vector3.up * SWING_HEIGHT, !isUser);
	}
}
