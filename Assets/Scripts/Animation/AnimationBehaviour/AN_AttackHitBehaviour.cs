using System;
using UnityEngine;

/*
The moment a swing of a battle style lands (an event of an Attack state, at normalizedTime of its clip)
	Only the local player's own animator sends it: PLAYERATTACK with the attack's code, the combo hit and where the player aims.
	The Server checks that the attack is one of the swings of the player's battle style, and resolves the hit (Server.PlayerAttack)
	It also carries the voxel of the crosshair (PlayerRaycast): a swing that hits no entity damages it, which is how players mine.
	The Server checks that voxel's reach itself
	It says as well if the Serial Mining key is held (SerialMining)
	Put it in the third-person battle style only: the third-person animator also runs in first person, so it would be sent twice.
	A copy in a first-person style (-FP) is ignored for the same reason
	attack: name of an attack of Resources/Combat/Attacks (see SOPs/add_new_attack.md)
*/
[Serializable]
public class AN_AttackHitBehaviour : AnimationBehaviour {
	public const string TYPE = "AN_AttackHitBehaviour";

	public string attack;

	[NonSerialized] private int code = -1;


	public override void PostDeserializationSetup(){
		AttackDefinition definition;

		if(AttackLoader.TryGet(this.attack, out definition))
			this.code = definition.code;
		else
			Debug.LogError($"[AN_AttackHitBehaviour] Attack {this.attack} isn't in ATTACK_LIST.txt");
	}

	public override void Run(ChunkLoader cl, GameObject animatorParent, AnimationHandler animationHandler, ulong entityID, bool isPlayer){
		NetMessage message;
		bool hasVoxel;
		CastCoord voxel;

		if(!isPlayer || this.firstPerson || this.code < 0 || cl.client == null)
			return;

		hasVoxel = cl.playerRaycast != null && cl.playerRaycast.Raycast();
		voxel = hasVoxel ? cl.playerRaycast.GetCurrentHitCoords() : new CastCoord(false);

		message = new NetMessage(NetCode.PLAYERATTACK);
		message.PlayerAttack((ushort)this.code, (byte)Mathf.Clamp(cl.playerActionController.GetComboHit(), 0, byte.MaxValue),
			cl.playerPositionHandler.GetAimPitch(), cl.playerPositionHandler.GetAimYaw(), NetMessage.GetTimestamp(), hasVoxel && voxel.active, voxel, MainControllerManager.serialMining);
		cl.client.Send(message);
	}
}
