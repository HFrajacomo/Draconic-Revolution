using System;
using UnityEngine;

/*
Plays the sound of a weapon being drawn or put away (styles of Resources/Audio/COMBAT_SOUNDS.json), at normalizedTime of the clip (see Game Details/Combat_Sounds.md)
	Each client plays it from the animations it already runs, so nothing is sent to the network
	Put it in Weapon Unsheathe and Weapon Sheathe of battle styles, and in Carry Draw and Carry Stow of Carry Styles, in the Third Person file and in its -FP copy
	Like AN_SwingSoundBehaviour, the local player is only heard from its First Person model
	style: name of an entry of styles in COMBAT_SOUNDS.json
	sheathe: true when it's put away, false when it's drawn
	offHand: true in Carry Styles
*/
[Serializable]
public class AN_SheatheSoundBehaviour : AnimationBehaviour {
	public const string TYPE = "AN_SheatheSoundBehaviour";

	public string style;
	public bool sheathe;
	public bool offHand;

	// Blocks above the feet of a player it's heard from: the belt
	private static readonly float SHEATHE_HEIGHT = 1f;


	public override void PostDeserializationSetup(){
		if(string.IsNullOrEmpty(this.style)){
			Debug.LogError("[AN_SheatheSoundBehaviour] An event has no style");
			this.style = "";
		}
	}

	public override void Run(ChunkLoader cl, GameObject animatorParent, AnimationHandler animationHandler, ulong entityID, bool isPlayer){
		bool isUser;

		if(cl == null || cl.combatSounds == null || animationHandler == null)
			return;

		isUser = animationHandler.IsUserCharacter();

		if(isUser && !this.firstPerson)
			return;

		cl.combatSounds.PlaySheathe(entityID, this.style, this.sheathe, this.offHand, animationHandler.transform.position + Vector3.up * SHEATHE_HEIGHT, !isUser);
	}
}
