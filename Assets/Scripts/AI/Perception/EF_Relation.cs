using System;

/*
Accepts the entities this entity regards with one of the listed relations (TargetResolver.GetRelation, from FACTIONS.json)
	Brains decide who to chase with it: NEUTRAL entities can be hit but aren't attacked on sight. Left out: HOSTILE only
	Also skips dead entities and the ones without stats (dropped items). Invulnerable ones are still accepted (spawn protection, God)
*/
[AIDoc("Only living entities with stats that it regards with one of these relations (FACTIONS.json)")]
[Serializable]
public class EF_Relation : EntityFilter{
	[AIDoc("Relations accepted. Left out: HOSTILE"), AIEnum("HOSTILE", "NEUTRAL", "ALLY"), AIOptional]
	public string[] relations;

	[NonSerialized] private int mask;


	public override void PostDeserialize(EntityDefinition definition){
		FactionRelation relation;

		this.mask = 0;

		if(this.relations == null || this.relations.Length == 0){
			this.mask = 1 << (int)FactionRelation.HOSTILE;
			return;
		}

		foreach(string name in this.relations){
			if(!Enum.TryParse(name, out relation) || !Enum.IsDefined(typeof(FactionRelation), relation) || relation == FactionRelation.SELF)
				throw new DeserializationErrorException($"[EF_Relation] Entity {definition.name}: relation {name} isn't HOSTILE, NEUTRAL or ALLY");

			this.mask |= 1 << (int)relation;
		}
	}

	public override bool Accept(AbstractAI self, AbstractAI other, ref int meta){
		if(other.GetSheet() == null || other.brainState.dead)
			return false;

		return (this.mask & (1 << (int)TargetResolver.GetRelation(self, other))) != 0;
	}
}
