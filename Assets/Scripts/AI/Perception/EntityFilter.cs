using System;

/*
Decides if an entity found by a perception is reported to the brain. Picked by the "filters" of a PerceptionProfile
	meta is passed along in the SEES_ENTITY event, so a filter can hand a value it already calculated to the actions
*/
[Serializable]
public abstract class EntityFilter{
	public string type;

	public virtual void PostDeserialize(EntityDefinition definition){}

	public abstract bool Accept(AbstractAI self, AbstractAI other, ref int meta);
}
