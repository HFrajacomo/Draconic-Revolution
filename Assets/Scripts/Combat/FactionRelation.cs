/*
How one entity regards another, decided by the TargetResolver
	HOSTILE: attacked on sight and hit by attacks against enemies. NEUTRAL: left alone, but attacks that list NEUTRAL hit it
	ALLY: only hit by attacks that list ALLY (heals). SELF: the entity itself, only hit by attacks with hitSelf
	The order is the bit of each relation in AttackDefinition.relationMask and EF_Relation
*/
public enum FactionRelation : byte{
	HOSTILE,
	NEUTRAL,
	ALLY,
	SELF
}
