using System;

/*
The global settings of combat, read from Resources/Combat/COMBAT.json by the AttackLoader
	Poise: a hit takes the attack's poise from the target's poise bar. It starts refilling poiseRegenDelaySeconds after the last hit.
	At 0 it refills at once and a monster is staggered for staggerSeconds: its durative action stops and restarts afterwards
	See Game Details/Combat.md
*/
[AIDocument("Combat settings", "Combat/COMBAT.json")]
[AIDoc("The global settings of combat (Resources/Combat/COMBAT.json)")]
[Serializable]
public class CombatConfig{
	[AIDoc("Players' health never goes below this (player death isn't designed yet)")]
	public int playerMinimumHealth;
	[AIDoc("Seconds after the last hit before poise starts refilling")]
	public float poiseRegenDelaySeconds;
	[AIDoc("Poise refilled per second, once it started refilling")]
	public float poiseRegenPerSecond;
	[AIDoc("Seconds a monster stays staggered when its poise breaks")]
	public float staggerSeconds;

	[NonSerialized] public int poiseRegenDelayTicks;
	[NonSerialized] public float poiseRegenPerTick;
	[NonSerialized] public int staggerTicks;


	public void PostDeserialize(){
		if(this.playerMinimumHealth < 0)
			throw new DeserializationErrorException("[CombatConfig] COMBAT.json: playerMinimumHealth can't be negative");
		if(this.poiseRegenDelaySeconds < 0f || this.poiseRegenPerSecond < 0f || this.staggerSeconds < 0f)
			throw new DeserializationErrorException("[CombatConfig] COMBAT.json: poiseRegenDelaySeconds, poiseRegenPerSecond and staggerSeconds can't be negative");

		this.poiseRegenDelayTicks = EntityDefinition.SecondsToTicks(this.poiseRegenDelaySeconds);
		this.poiseRegenPerTick = this.poiseRegenPerSecond / TimeOfDay.tickRate;
		this.staggerTicks = EntityDefinition.SecondsToTicks(this.staggerSeconds);
	}
}
