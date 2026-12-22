using System;
using UnityEngine;

/*
Stops the slash trail an AN_SlashTrailStartBehaviour of the same trailName started on this model, at normalizedTime of the clip
	The trail stops following the blade and fades out. Runs on every animator that plays the clip, like the start event
	trailName: the start event's trailName
*/
[Serializable]
public class AN_SlashTrailStopBehaviour : AnimationBehaviour {
	public const string TYPE = "AN_SlashTrailStopBehaviour";

	public string trailName;


	public override void Run(ChunkLoader cl, GameObject animatorParent, AnimationHandler animationHandler, ulong entityID, bool isPlayer){
		if(cl == null || cl.slashTrails == null)
			return;

		cl.slashTrails.StopTrail(AN_SlashTrailStartBehaviour.GetKey(entityID, this.firstPerson, this.trailName));
	}
}
