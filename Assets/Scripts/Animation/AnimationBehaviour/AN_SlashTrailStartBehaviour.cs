using System;
using UnityEngine;

/*
Starts a slash trail on a weapon or a bone of a player model, at normalizedTime of an Attack state's clip (see Game Details/Slash_Trails.md)
	Stopped by an AN_SlashTrailStopBehaviour with the same trailName, or by itself after its profile's maxSeconds
	Runs on every animator that plays the clip: the local player's First Person and Third Person models and other players' models.
	Each client builds its own trails, so nothing is sent to the network. Put it in the Third Person battle style and in its -FP copy
	trailName: names the trail, so a stop event finds it. Different names let two trails run at once (two weapons)
	anchor: BoneAnchorType the weapon hangs from (BASE_CHARACTER_HAND_RIGHT)
	useAttachment: true follows the weapon attachment on the anchor. false follows the anchor's bone itself (punches)
	profile: a trail of Resources/VFX/Trails/TRAIL_LIST.txt (how it looks)
	baseX/Y/Z and tipX/Y/Z: the blade's base and tip, in blocks along the axes of the weapon (or bone). Left out (tip at 0,0,0):
	a weapon's points are found from its mesh (SlashTrail.GetBladePoints), with the base baseFraction of the way from the tip to the grip.
	A bone always needs them
*/
[Serializable]
public class AN_SlashTrailStartBehaviour : AnimationBehaviour {
	public const string TYPE = "AN_SlashTrailStartBehaviour";

	public string trailName;
	public string anchor;
	public bool useAttachment = true;
	public string profile;
	public float baseX, baseY, baseZ;
	public float tipX, tipY, tipZ;
	public float baseFraction = DEFAULT_BASE_FRACTION;

	[NonSerialized] private BoneAnchorType anchorType;
	[NonSerialized] private bool valid;
	[NonSerialized] private bool reportedNoPoints;

	private static readonly float DEFAULT_BASE_FRACTION = 0.35f;
	// The local player's models: First Person arms, and the Third Person body only the death camera shows
	private static readonly int FIRST_PERSON_LAYER = 12;
	private static readonly int THIRD_PERSON_LAYER = 9;


	public override void PostDeserializationSetup(){
		this.valid = Enum.TryParse<BoneAnchorType>(this.anchor, false, out this.anchorType);

		if(!this.valid)
			Debug.LogError($"[AN_SlashTrailStartBehaviour] Trail {this.trailName}: anchor {this.anchor} isn't a BoneAnchorType");
		if(this.baseFraction <= 0f)
			this.baseFraction = DEFAULT_BASE_FRACTION;
	}

	public override void Run(ChunkLoader cl, GameObject animatorParent, AnimationHandler animationHandler, ulong entityID, bool isPlayer){
		Transform source;
		Vector3 basePoint, tipPoint;
		bool inBlocks;
		int layer;
		GameObject attachment;

		if(!this.valid || cl == null || cl.slashTrails == null || animationHandler == null || animatorParent == null)
			return;

		basePoint = new Vector3(this.baseX, this.baseY, this.baseZ);
		tipPoint = new Vector3(this.tipX, this.tipY, this.tipZ);
		inBlocks = tipPoint != Vector3.zero;

		if(this.useAttachment){
			attachment = animationHandler.GetAttachment(this.anchorType, this.firstPerson);

			// Unarmed while the event plays (the weapon was just unequipped)
			if(attachment == null)
				return;
			if(!inBlocks && !SlashTrail.GetBladePoints(attachment, this.baseFraction, out basePoint, out tipPoint))
				return;

			source = attachment.transform;
		}
		else{
			if(!inBlocks){
				if(!this.reportedNoPoints)
					Debug.LogError($"[AN_SlashTrailStartBehaviour] Trail {this.trailName} follows a bone, so it needs tipX/Y/Z (and baseX/Y/Z)");

				this.reportedNoPoints = true;
				return;
			}

			source = animationHandler.GetAnchorBone(this.anchorType, this.firstPerson);
		}

		if(source == null)
			return;

		if(animationHandler.IsUserCharacter())
			layer = this.firstPerson ? FIRST_PERSON_LAYER : THIRD_PERSON_LAYER;
		else
			layer = animatorParent.layer;

		cl.slashTrails.StartTrail(GetKey(entityID, this.firstPerson, this.trailName), this.profile, source, animatorParent.transform, animationHandler.transform, basePoint, tipPoint, inBlocks, layer);
	}

	public static SlashTrailKey GetKey(ulong entityID, bool firstPerson, string trailName){
		return new SlashTrailKey(entityID, firstPerson ? SlashTrailKey.PLAYER_FP : SlashTrailKey.PLAYER_TP, trailName);
	}
}
