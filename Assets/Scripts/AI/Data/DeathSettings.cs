using System;
using UnityEngine;

/*
How a killable MOB dies (the optional "death" of a MOB EntityDefinition). See AbstractAI.TickDeath
	Every MOB dies the same way: it plays its death animation (fallSeconds), lies in its fallen pose (corpseSeconds),
	then sinks sinkDepth blocks into the ground (sinkSeconds) and is removed. Clients show it from its model's deathAnimation and fallenAnimation
	Each value left out uses the default of Resources/Combat/COMBAT.json. sinkDepth's default is the hitbox height + sinkExtraDepth
	"Left out" means the key isn't in the JSON at all, so 0 can still be given on purpose
*/
[AIDoc("How it dies: its death animation plays, it lies, then it sinks into the ground and is removed. Values left out use COMBAT.json")]
[Serializable]
public class DeathSettings{
	[AIDoc("Seconds its death animation lasts, before it lies in its fallen pose. Left out: COMBAT.json deathFallSeconds"), AIOptional]
	public float fallSeconds;
	[AIDoc("Seconds it lies in its fallen pose before sinking. Left out: COMBAT.json corpseSeconds"), AIOptional]
	public float corpseSeconds;
	[AIDoc("Seconds it takes to sink into the ground. Left out: COMBAT.json sinkSeconds"), AIOptional]
	public float sinkSeconds;
	[AIDoc("Blocks it sinks before it's removed. Left out: the hitbox height + COMBAT.json sinkExtraDepth"), AIOptional]
	public float sinkDepth;

	[NonSerialized] public int fallTicks;
	[NonSerialized] public int corpseTicks;
	[NonSerialized] public int sinkTicks;
	[NonSerialized] private bool hasFall;
	[NonSerialized] private bool hasCorpse;
	[NonSerialized] private bool hasSink;
	[NonSerialized] private bool hasSinkDepth;


	public void ReadPresentKeys(string deathJson){
		this.hasFall = deathJson != null && PolymorphicJson.GetValue(deathJson, "fallSeconds") != null;
		this.hasCorpse = deathJson != null && PolymorphicJson.GetValue(deathJson, "corpseSeconds") != null;
		this.hasSink = deathJson != null && PolymorphicJson.GetValue(deathJson, "sinkSeconds") != null;
		this.hasSinkDepth = deathJson != null && PolymorphicJson.GetValue(deathJson, "sinkDepth") != null;
	}

	// Fills what was left out from COMBAT.json and converts seconds to ticks. Runs after the AttackLoader
	public void PostDeserialize(EntityDefinition definition){
		CombatConfig config = AttackLoader.GetConfig();

		if(!this.hasFall)
			this.fallSeconds = config.deathFallSeconds;
		if(!this.hasCorpse)
			this.corpseSeconds = config.corpseSeconds;
		if(!this.hasSink)
			this.sinkSeconds = config.sinkSeconds;
		if(!this.hasSinkDepth)
			this.sinkDepth = definition.hitbox.y + config.sinkExtraDepth;

		if(this.fallSeconds < 0f || this.corpseSeconds < 0f || this.sinkSeconds < 0f || this.sinkDepth < 0f)
			throw new DeserializationErrorException($"[EntityDefinition] {definition.name}.death: fallSeconds, corpseSeconds, sinkSeconds and sinkDepth can't be negative");

		this.fallTicks = EntityDefinition.SecondsToTicks(this.fallSeconds);
		this.corpseTicks = EntityDefinition.SecondsToTicks(this.corpseSeconds);
		this.sinkTicks = EntityDefinition.SecondsToTicks(this.sinkSeconds);
	}
}
