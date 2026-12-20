using System;

// Fires when the body comes to rest
[AIDoc("The body came to rest on the ground or on a liquid surface")]
[Serializable]
public class TR_BodyLanded : AITrigger{
	public override EntityEventType GetEventType(){return EntityEventType.BODY_LANDED;}
}
