using System;

/*
The global settings of combat, read from Resources/Combat/COMBAT.json by the AttackLoader
	Poise: a hit takes the attack's poise from the target's poise bar. It starts refilling poiseRegenDelaySeconds after the last hit.
	At 0 it refills at once and a monster is staggered for staggerSeconds: its durative action stops and restarts afterwards
	Voxels take voxelNonBreakMultiplier of damage that isn't VOXEL_BREAK, and voxelMissingLevelMultiplier of damage by players without the skill level they need
	(DamageResolver.ResolveVoxel)
	Death: the defaults of every killable MOB's death (DeathSettings): fall animation, lying, sinking into the ground
	Players: a dead player lies for playerRespawnSeconds (or until it clicks Quick Respawn), then respawns at the world spawn (PlayerAI)
	Health bars (client only): the player's HUD (PlayerBarsHUD) and the bars above monsters (EnemyHealthBars)
	See Game Details/Combat.md
*/
[AIDocument("Combat settings", "Combat/COMBAT.json")]
[AIDoc("The global settings of combat (Resources/Combat/COMBAT.json)")]
[Serializable]
public class CombatConfig{
	[AIDoc("Seconds a dead player lies before respawning at the world spawn by itself (Quick Respawn respawns sooner)")]
	public float playerRespawnSeconds;
	[AIDoc("Seconds after the last hit before poise starts refilling")]
	public float poiseRegenDelaySeconds;
	[AIDoc("Poise refilled per second, once it started refilling")]
	public float poiseRegenPerSecond;
	[AIDoc("Seconds a monster stays staggered when its poise breaks")]
	public float staggerSeconds;
	[AIDoc("Fraction of damage that isn't VOXEL_BREAK that voxels take, rounded up (0 to 1). VOXEL_BREAK (pickaxes) is never reduced by it")]
	public float voxelNonBreakMultiplier;
	[AIDoc("Fraction of damage that voxels take from players without the skill level they need to drop (the skill trees), rounded up (0 to 1). It's on top of voxelNonBreakMultiplier")]
	public float voxelMissingLevelMultiplier;

	[AIDoc("Seconds a dying monster plays its death animation before lying in its fallen pose (default of an entity's death.fallSeconds)")]
	public float deathFallSeconds;
	[AIDoc("Seconds a dead monster lies in its fallen pose before sinking (default of an entity's death.corpseSeconds)")]
	public float corpseSeconds;
	[AIDoc("Seconds a dead monster takes to sink into the ground before it's removed (default of an entity's death.sinkSeconds)")]
	public float sinkSeconds;
	[AIDoc("Blocks a dead monster sinks below its hitbox height (default of an entity's death.sinkDepth: hitbox height + this)")]
	public float sinkExtraDepth;

	[AIDoc("Blocks from the camera within which monsters show their health bar")]
	public float enemyBarDistance;
	[AIDoc("Seconds a monster's health bar stays after it was hurt (it also shows while the monster targets you)")]
	public float enemyBarHurtSeconds;
	[AIDoc("Seconds a monster's health bar takes to fade in or out")]
	public float enemyBarFadeSeconds;
	[AIDoc("Seconds the lost part of a health bar waits before draining away (HUD and monster bars)")]
	public float damageTrailDelaySeconds;
	[AIDoc("Seconds the lost part of a health bar takes to drain away (HUD and monster bars)")]
	public float damageTrailSeconds;
	[AIDoc("Fraction of maximum health under which the HUD's health bar pulses (0 to 1)")]
	public float lowHealthFraction;
	[AIDoc("Seconds the HUD's poise bar stays after it became full, before fading out")]
	public float poiseHideSeconds;

	[NonSerialized] public int poiseRegenDelayTicks;
	[NonSerialized] public float poiseRegenPerTick;
	[NonSerialized] public int staggerTicks;
	[NonSerialized] public int playerRespawnTicks;


	public void PostDeserialize(){
		if(!(this.playerRespawnSeconds > 0f))
			throw new DeserializationErrorException("[CombatConfig] COMBAT.json: playerRespawnSeconds must be more than 0");
		if(this.poiseRegenDelaySeconds < 0f || this.poiseRegenPerSecond < 0f || this.staggerSeconds < 0f)
			throw new DeserializationErrorException("[CombatConfig] COMBAT.json: poiseRegenDelaySeconds, poiseRegenPerSecond and staggerSeconds can't be negative");
		if(this.enemyBarDistance < 0f || this.enemyBarHurtSeconds < 0f || this.enemyBarFadeSeconds < 0f || this.damageTrailDelaySeconds < 0f || this.damageTrailSeconds < 0f || this.poiseHideSeconds < 0f)
			throw new DeserializationErrorException("[CombatConfig] COMBAT.json: enemyBarDistance, enemyBarHurtSeconds, enemyBarFadeSeconds, damageTrailDelaySeconds, damageTrailSeconds and poiseHideSeconds can't be negative");
		if(this.lowHealthFraction < 0f || this.lowHealthFraction > 1f)
			throw new DeserializationErrorException("[CombatConfig] COMBAT.json: lowHealthFraction must be between 0 and 1");
		if(this.voxelNonBreakMultiplier < 0f || this.voxelNonBreakMultiplier > 1f)
			throw new DeserializationErrorException("[CombatConfig] COMBAT.json: voxelNonBreakMultiplier must be between 0 and 1");
		if(this.voxelMissingLevelMultiplier < 0f || this.voxelMissingLevelMultiplier > 1f)
			throw new DeserializationErrorException("[CombatConfig] COMBAT.json: voxelMissingLevelMultiplier must be between 0 and 1");
		if(this.deathFallSeconds < 0f || this.corpseSeconds < 0f || this.sinkSeconds < 0f || this.sinkExtraDepth < 0f)
			throw new DeserializationErrorException("[CombatConfig] COMBAT.json: deathFallSeconds, corpseSeconds, sinkSeconds and sinkExtraDepth can't be negative");

		this.poiseRegenDelayTicks = EntityDefinition.SecondsToTicks(this.poiseRegenDelaySeconds);
		this.poiseRegenPerTick = this.poiseRegenPerSecond / TimeOfDay.tickRate;
		this.staggerTicks = EntityDefinition.SecondsToTicks(this.staggerSeconds);
		this.playerRespawnTicks = Math.Max(1, EntityDefinition.SecondsToTicks(this.playerRespawnSeconds));
	}
}
