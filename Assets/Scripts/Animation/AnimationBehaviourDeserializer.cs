using System;
using UnityEngine;

public static class AnimationBehaviourDeserializer {
	public static AnimationBehaviour Deserialize(AnimationEventData data, bool firstPerson){
		switch(data.type){
			case "AN_TestPrintBehaviour":
				return SetAnimatorType(JsonUtility.FromJson<AN_TestPrintBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case "AN_AnimatorSetBehaviour":
				return SetAnimatorType(JsonUtility.FromJson<AN_AnimatorSetBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case "AN_SwitchAttachmentAnchorBehaviour":
				return SetAnimatorType(JsonUtility.FromJson<AN_SwitchAttachmentAnchorBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case "AN_AnimationMomentumBehaviour":
				return SetAnimatorType(JsonUtility.FromJson<AN_AnimationMomentumBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case "AN_CreateVFXBehaviour":
				return SetAnimatorType(JsonUtility.FromJson<AN_CreateVFXBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case "AN_DestroyVFXBehaviour":
				return SetAnimatorType(JsonUtility.FromJson<AN_DestroyVFXBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case "AN_CreateSFXBehaviour":
				return SetAnimatorType(JsonUtility.FromJson<AN_CreateSFXBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case "AN_DestroySFXBehaviour":
				return SetAnimatorType(JsonUtility.FromJson<AN_DestroySFXBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case "AN_PointLightBehaviour":
				return SetAnimatorType(JsonUtility.FromJson<AN_PointLightBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case "AN_AttackHitBehaviour":
				return SetAnimatorType(JsonUtility.FromJson<AN_AttackHitBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case AN_SlashTrailStartBehaviour.TYPE:
				return SetAnimatorType(JsonUtility.FromJson<AN_SlashTrailStartBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case AN_SlashTrailStopBehaviour.TYPE:
				return SetAnimatorType(JsonUtility.FromJson<AN_SlashTrailStopBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case AN_SwingSoundBehaviour.TYPE:
				return SetAnimatorType(JsonUtility.FromJson<AN_SwingSoundBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			case AN_SheatheSoundBehaviour.TYPE:
				return SetAnimatorType(JsonUtility.FromJson<AN_SheatheSoundBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
			default:
				return SetAnimatorType(JsonUtility.FromJson<AN_TestPrintBehaviour>(JsonFormatter.RemoveComments(data.json)), firstPerson);
		}
	}

	private static AnimationBehaviour SetAnimatorType(AnimationBehaviour beh, bool firstPerson){
		beh.SetFirstPerson(firstPerson);
		return beh;
	}
}