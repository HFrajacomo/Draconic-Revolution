using System;
using System.Collections.Generic;

/*
An attack (Resources/Combat/Attacks/<name>.json, listed in ATTACK_LIST.txt), shared by every entity that uses it
	Monsters use attacks through the Attack action of their brain (AA_Attack), players through the AN_AttackHitBehaviour events of
	their battle style's swings. Timing that depends on a rig (windup, the frame that hits) lives with the animation, not here,
	so one attack serves every rig. releaseSeconds is the exception: only players throw items, and always with the same animation
	delivery: how it reaches its targets. targets and relations: what it may hit (TargetResolver). effects: what it does to each one
	voxelDamage: FALLBACK (default) damages the voxel it reaches when it hit no entity (its Damage effects, reduced by the voxel's
	defenses). NEVER: voxels are never damaged. Players mine this way: there is no other way to break voxels
	wearsWeapon: false for attacks of players that don't use the weapon they hold, like throwing a pebble, so it doesn't lose durability
	Its code is its line in ATTACK_LIST.txt (client and Server load the same list, so PLAYERATTACK carries the code)
	See Game Details/Combat.md and SOPs/add_new_attack.md
*/
[AIDocument("Attacks", "Combat/Attacks/", "ATTACK_LIST.txt")]
[AIDoc("An attack shared by monsters and battle styles: how it reaches its targets, what it may hit and what it does. One file per attack in Resources/Combat/Attacks, listed in ATTACK_LIST.txt")]
[Serializable]
public class AttackDefinition{
	[AIDoc("Must match the file's name and its line in ATTACK_LIST.txt")]
	public string name;
	[AIDoc("EntityTypes it can hit"), AIEnum("PLAYER", "MOB", "NPC")]
	public string[] targets;
	[AIDoc("Relations of the attacker to the target that it hits (see FACTIONS.json). Left out: HOSTILE only"), AIEnum("HOSTILE", "NEUTRAL", "ALLY"), AIOptional]
	public string[] relations;
	[AIDoc("It can hit the attacker itself (heals on self)"), AIOptional]
	public bool hitSelf;
	[AIDoc("Least time between two uses by the same entity, in seconds")]
	public float cooldownSeconds;
	[AIDoc("FALLBACK: when it hits no entity, it damages the voxel it reaches (how players mine). NEVER: voxels are never damaged. Left out: FALLBACK"), AIEnum("FALLBACK", "NEVER"), AIOptional]
	public string voxelDamage;
	[AIDoc("What it damages wears out the weapon of the player who used it. False for attacks that don't use the weapon, like thrown items. Left out: true"), AIOptional]
	public bool wearsWeapon = true;
	[AIDoc("Only for the throwAttack of items: seconds from the click until the item leaves the player's hand, in their Throw animation. Can't be longer than cooldownSeconds. Left out: it leaves at once"), AIOptional]
	public float releaseSeconds;

	[AIDoc("How it reaches its targets"), AIChild("delivery")]
	[NonSerialized] public AttackDelivery delivery;
	[AIDoc("What it does to each target it hits, in order"), AIChild("attackEffect")]
	[NonSerialized] public AttackEffect[] effects;

	[NonSerialized] public int code;
	[NonSerialized] public EntityType[] targetTypes;
	[NonSerialized] public int cooldownTicks;
	[NonSerialized] public bool damagesVoxels;
	[NonSerialized] private int typeMask;
	[NonSerialized] private int relationMask;


	public static AttackDefinition Deserialize(string rawJson, string fileName){
		string json = JsonFormatter.RemoveComments(rawJson);
		AttackDefinition attack = UnityEngine.JsonUtility.FromJson<AttackDefinition>(json);
		List<string> elements;
		string value;

		PolymorphicJson.WarnUnknownKeys(json, typeof(AttackDefinition), fileName, "delivery", "effects");

		value = PolymorphicJson.GetValue(json, "delivery");

		if(value == null)
			throw new DeserializationErrorException($"[AttackDefinition] {fileName} has no delivery");

		attack.delivery = AITypeRegistry.CreateDelivery(value, fileName + ".delivery");

		elements = PolymorphicJson.SplitArray(PolymorphicJson.GetValue(json, "effects"));
		attack.effects = new AttackEffect[elements.Count];

		for(int i=0; i < elements.Count; i++)
			attack.effects[i] = AITypeRegistry.CreateAttackEffect(elements[i], $"{fileName}.effects[{i}]");

		return attack;
	}

	public void PostDeserialize(int code){
		EntityType parsedType;
		FactionRelation parsedRelation;
		List<EntityType> types = new List<EntityType>();

		this.code = code;
		this.typeMask = 0;
		this.relationMask = 0;

		if(this.targets == null || this.targets.Length == 0)
			throw new DeserializationErrorException($"[AttackDefinition] {this.name}: targets needs at least one EntityType");

		foreach(string target in this.targets){
			if(!Enum.TryParse(target, out parsedType) || (parsedType != EntityType.PLAYER && parsedType != EntityType.MOB && parsedType != EntityType.NPC))
				throw new DeserializationErrorException($"[AttackDefinition] {this.name}: target {target} isn't PLAYER, MOB or NPC");

			if((this.typeMask & (1 << (int)parsedType)) == 0)
				types.Add(parsedType);

			this.typeMask |= 1 << (int)parsedType;
		}

		this.targetTypes = types.ToArray();

		if(this.relations == null || this.relations.Length == 0)
			this.relationMask = 1 << (int)FactionRelation.HOSTILE;
		else{
			foreach(string relation in this.relations){
				if(!Enum.TryParse(relation, out parsedRelation) || !Enum.IsDefined(typeof(FactionRelation), parsedRelation) || parsedRelation == FactionRelation.SELF)
					throw new DeserializationErrorException($"[AttackDefinition] {this.name}: relation {relation} isn't HOSTILE, NEUTRAL or ALLY (use hitSelf for the attacker itself)");

				this.relationMask |= 1 << (int)parsedRelation;
			}
		}

		if(this.cooldownSeconds < 0f)
			throw new DeserializationErrorException($"[AttackDefinition] {this.name}: cooldownSeconds can't be negative");
		if(this.releaseSeconds < 0f || this.releaseSeconds > this.cooldownSeconds)
			throw new DeserializationErrorException($"[AttackDefinition] {this.name}: releaseSeconds must be between 0 and cooldownSeconds");
		if(this.effects.Length == 0)
			throw new DeserializationErrorException($"[AttackDefinition] {this.name} has no effects: it would do nothing");

		if(string.IsNullOrEmpty(this.voxelDamage) || this.voxelDamage == "FALLBACK")
			this.damagesVoxels = true;
		else if(this.voxelDamage == "NEVER")
			this.damagesVoxels = false;
		else
			throw new DeserializationErrorException($"[AttackDefinition] {this.name}: voxelDamage {this.voxelDamage} isn't FALLBACK or NEVER");

		this.cooldownTicks = EntityDefinition.SecondsToTicks(this.cooldownSeconds);
		this.delivery.PostDeserialize(this, this.name + ".delivery");

		for(int i=0; i < this.effects.Length; i++){
			this.effects[i].index = i;
			this.effects[i].PostDeserialize(this, $"{this.name}.effects[{i}]");
		}
	}

	public bool HitsType(EntityType type){return (this.typeMask & (1 << (int)type)) != 0;}
	public bool HitsRelation(FactionRelation relation){return (this.relationMask & (1 << (int)relation)) != 0;}

	// Runs the attack from an entity, aimed by aim. Returns how many targets it hit now (projectiles hit later: 0)
	public int Execute(AbstractAI attacker, in AttackAim aim){
		return this.delivery.Execute(this, attacker, in aim);
	}

	// The amounts of every effect from the attacker's stats now, by effect index (projectiles carry it until they land)
	public float[] TakeSnapshot(AbstractAI attacker){
		float[] snapshot = new float[this.effects.Length];

		for(int i=0; i < this.effects.Length; i++)
			snapshot[i] = this.effects[i].Snapshot(attacker);

		return snapshot;
	}

	/*
	A copy of this attack for one kind of entity, whose Damage effects take the override's attackType and element (AttackOverride)
		It keeps the code, name, delivery and the other effects (shared, they hold no state), so cooldowns and clients see the same attack
	*/
	public AttackDefinition CreateVariant(AttackOverride attackOverride, string context){
		AttackDefinition variant = (AttackDefinition)MemberwiseClone();
		bool changed = false;

		variant.effects = new AttackEffect[this.effects.Length];

		for(int i=0; i < this.effects.Length; i++){
			variant.effects[i] = this.effects[i].CreateVariant(attackOverride);
			changed |= variant.effects[i] != this.effects[i];
		}

		if(!changed)
			throw new DeserializationErrorException($"[AttackDefinition] {context}: {this.name} has no Damage effect, so attackType and element can't be overridden");

		return variant;
	}

	/*
	Damage of the attack before the target's defenses, for the local player (client): the sum of its Damage effects, rounded like a hit
		sheet: the player's sheet (null before it's received). mainWeapon: the weapon in their main hand (null when unarmed). Used by action tooltips
	*/
	public int EstimateDamage(CreatureSheet sheet, BaseWeapon mainWeapon){
		float total = 0f;

		for(int i=0; i < this.effects.Length; i++)
			total += this.effects[i].EstimateDamage(sheet, mainWeapon);

		return UnityEngine.Mathf.RoundToInt(total);
	}
}
