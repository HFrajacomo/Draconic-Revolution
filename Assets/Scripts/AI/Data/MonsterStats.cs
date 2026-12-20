using System;
using UnityEngine;

/*
The stats of a monster (the "stats" of a MOB EntityDefinition). Every MOB of the definition starts with a MonsterSheet built from these
	Attributes and resistances are base values, like a player's. speed is the Speed attribute: walking speed = 2 + speed/5 blocks per second
	health and poise are derived from vitality with the player formulas (SecondaryAttributeCalculator) unless the JSON gives them
	mana, power, sanity and protection are maximums, 0 when absent: monsters have no skills to derive them from
	damageReductionMultiplier is 1 and hasBlood is true when absent
	"Absent" means the key isn't in the JSON at all, so 0 can still be given on purpose
*/
[AIDoc("The stats every MOB of the kind starts with (its MonsterSheet). Attributes and resistances are base values, like a player's")]
[Serializable]
public class MonsterStats{
	[AIDoc("Base Strength attribute")]
	public int strength;
	[AIDoc("Base Precision attribute")]
	public int precision;
	[AIDoc("Base Vitality attribute. Health (20 x vitality + 20) and poise come from it unless they're given")]
	public int vitality;
	[AIDoc("Base Evasion attribute")]
	public int evasion;
	[AIDoc("Base Magic attribute")]
	public int magic;
	[AIDoc("Base Charisma attribute")]
	public int charisma;

	[AIDoc("Base fire resistance")]
	public int fireResistance;
	[AIDoc("Base cold resistance")]
	public int coldResistance;
	[AIDoc("Base lightning resistance")]
	public int lightningResistance;
	[AIDoc("Base poison resistance")]
	public int poisonResistance;
	[AIDoc("Base curse resistance")]
	public int curseResistance;
	[AIDoc("Speed attribute: walks at 2 + speed/5 blocks/s, runs at that x runMultiplier of Walk")]
	public int speed;

	[AIDoc("Maximum health. Left out: derived from vitality like a player's"), AIOptional]
	public int health;
	[AIDoc("Maximum poise. Left out: derived from vitality like a player's"), AIOptional]
	public int poise;
	[AIDoc("Maximum mana. Monsters have no skills, so it's given here (0 when absent)")]
	public int mana;
	[AIDoc("Maximum power (0 when absent)")]
	public int power;
	[AIDoc("Maximum sanity (0 when absent)")]
	public int sanity;
	[AIDoc("Maximum protection (0 when absent)")]
	public int protection;

	[AIDoc("Defense against physical damage")]
	public int physicalDefense;
	[AIDoc("Defense against magical damage")]
	public int magicalDefense;
	[AIDoc("Multiplier of the damage it takes. Left out: 1"), AIOptional]
	public float damageReductionMultiplier;

	[AIDoc("Bleeds when hit. Left out: true"), AIOptional]
	public bool hasBlood;
	[AIDoc("Never dies when true")]
	public bool isImmortal;

	// Maximums of the bars, after deriving the absent ones
	[NonSerialized] public ushort maxHealth;
	[NonSerialized] public ushort maxPoise;
	[NonSerialized] public ushort maxMana;
	[NonSerialized] public ushort maxPower;
	[NonSerialized] public ushort maxSanity;
	[NonSerialized] public ushort maxProtection;

	// Which keys the JSON had (JsonUtility can't tell an absent key from 0 or false)
	[NonSerialized] private bool hasHealth;
	[NonSerialized] private bool hasPoise;
	[NonSerialized] private bool hasDamageReduction;
	[NonSerialized] private bool hasBloodKey;


	// Called with the raw "stats" object, right after JsonUtility filled the fields
	public void ReadPresentKeys(string statsJson){
		this.hasHealth = PolymorphicJson.GetValue(statsJson, "health") != null;
		this.hasPoise = PolymorphicJson.GetValue(statsJson, "poise") != null;
		this.hasDamageReduction = PolymorphicJson.GetValue(statsJson, "damageReductionMultiplier") != null;
		this.hasBloodKey = PolymorphicJson.GetValue(statsJson, "hasBlood") != null;
	}

	public void PostDeserialize(EntityDefinition definition){
		string context = definition.name + ".stats";

		CheckAttribute(this.strength, "strength", context);
		CheckAttribute(this.precision, "precision", context);
		CheckAttribute(this.vitality, "vitality", context);
		CheckAttribute(this.evasion, "evasion", context);
		CheckAttribute(this.magic, "magic", context);
		CheckAttribute(this.charisma, "charisma", context);
		CheckAttribute(this.fireResistance, "fireResistance", context);
		CheckAttribute(this.coldResistance, "coldResistance", context);
		CheckAttribute(this.lightningResistance, "lightningResistance", context);
		CheckAttribute(this.poisonResistance, "poisonResistance", context);
		CheckAttribute(this.curseResistance, "curseResistance", context);
		CheckAttribute(this.speed, "speed", context);

		this.maxHealth = this.hasHealth ? ToBar(this.health, "health", context) : SecondaryAttributeCalculator.CalculateHealth((short)this.vitality);
		this.maxPoise = this.hasPoise ? ToBar(this.poise, "poise", context) : SecondaryAttributeCalculator.CalculatePoise((short)this.vitality);
		this.maxMana = ToBar(this.mana, "mana", context);
		this.maxPower = ToBar(this.power, "power", context);
		this.maxSanity = ToBar(this.sanity, "sanity", context);
		this.maxProtection = ToBar(this.protection, "protection", context);

		if(this.maxHealth == 0)
			throw new DeserializationErrorException($"[MonsterStats] {context}: health must be bigger than 0");

		ToBar(this.physicalDefense, "physicalDefense", context);
		ToBar(this.magicalDefense, "magicalDefense", context);

		if(!this.hasDamageReduction)
			this.damageReductionMultiplier = 1f;
		else if(this.damageReductionMultiplier < 0f)
			throw new DeserializationErrorException($"[MonsterStats] {context}: damageReductionMultiplier can't be negative");

		if(!this.hasBloodKey)
			this.hasBlood = true;
	}

	// Attributes are stored as shorts
	private static void CheckAttribute(int value, string name, string context){
		if(value < short.MinValue || value > short.MaxValue)
			throw new DeserializationErrorException($"[MonsterStats] {context}: {name} must be between {short.MinValue} and {short.MaxValue}");
	}

	// Bars and defenses are stored as ushorts
	private static ushort ToBar(int value, string name, string context){
		if(value < 0 || value > ushort.MaxValue)
			throw new DeserializationErrorException($"[MonsterStats] {context}: {name} must be between 0 and {ushort.MaxValue}");

		return (ushort)value;
	}
}
