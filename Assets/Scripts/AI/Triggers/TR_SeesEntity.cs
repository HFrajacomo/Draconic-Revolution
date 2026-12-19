using System;

// Fires when a perception finds an entity that passed its filters. perception limits it to one named perception (empty = any)
[AIDoc("A perception reported an entity (that passed its filters)")]
[Serializable]
public class TR_SeesEntity : AITrigger{
	[AIDoc("Perception that must have seen it"), AIRef("PERCEPTION")]
	public string perception;

	[NonSerialized] private int perceptionIndex = -1;

	public override void PostDeserialize(EntityDefinition definition){
		if(string.IsNullOrEmpty(this.perception))
			this.perceptionIndex = -1;
		else
			this.perceptionIndex = definition.GetPerceptionIndex(this.perception);
	}

	public override EntityEventType GetEventType(){return EntityEventType.SEES_ENTITY;}

	public override bool Evaluate(AbstractAI ai, in EntityEvent e){
		return this.perceptionIndex < 0 || e.sub == this.perceptionIndex;
	}
}
