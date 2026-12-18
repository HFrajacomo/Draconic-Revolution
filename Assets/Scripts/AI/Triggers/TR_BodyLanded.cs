using System;

// Fires when the body comes to rest
[Serializable]
public class TR_BodyLanded : AITrigger{
	public override EntityEventType GetEventType(){return EntityEventType.BODY_LANDED;}
}
