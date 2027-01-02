/*
The stats every creature has: players (CharacterSheet) and monsters (MonsterSheet)
	Bars that deplete, the six attributes, resistances, speed, defenses, flags and the special effects on it
	Combat reads and changes creatures through this class, so it treats players and monsters alike
	Things only players have (identity, appearance, equipment, skills, hotbar) are in CharacterSheet
*/
public abstract class CreatureSheet{
	// Handler
	private SpecialEffectHandler specialEffectHandler;

	// Main Bars
	private DepletableAttribute health;
	private DepletableAttribute mana;
	private DepletableAttribute power;
	private DepletableAttribute sanity;
	private DepletableAttribute protection;
	private DepletableAttribute poise;

	// Base Attributes
	private Attribute strength;
	private Attribute precision;
	private Attribute vitality;
	private Attribute evasion;
	private Attribute magic;
	private Attribute charisma;

	// Secondary Attributes
	private Attribute fireResistance;
	private Attribute coldResistance;
	private Attribute lightningResistance;
	private Attribute poisonResistance;
	private Attribute curseResistance;
	private Attribute speed;

	// Defense values
	private ushort physicalDefense;
	private ushort magicalDefense;
	private float damageReductionMultiplier;

	// Flags
	private bool hasBlood;
	private bool isImortal;


	protected CreatureSheet(){
		this.specialEffectHandler = new SpecialEffectHandler();
	}

	// Getter

	public SpecialEffectHandler GetSpecialEffectHandler() {return this.specialEffectHandler;}
	public DepletableAttribute GetHealth() {return this.health;}
	public DepletableAttribute GetMana() {return this.mana;}
	public DepletableAttribute GetPower() {return this.power;}
	public DepletableAttribute GetSanity() {return this.sanity;}
	public DepletableAttribute GetProtection() {return this.protection;}
	public DepletableAttribute GetPoise() {return this.poise;}
	public Attribute GetStrength() {return this.strength;}
	public Attribute GetPrecision() {return this.precision;}
	public Attribute GetVitality() {return this.vitality;}
	public Attribute GetEvasion() {return this.evasion;}
	public Attribute GetMagic() {return this.magic;}
	public Attribute GetCharisma() {return this.charisma;}
	public Attribute GetFireResistance() {return this.fireResistance;}
	public Attribute GetColdResistance() {return this.coldResistance;}
	public Attribute GetLightningResistance() {return this.lightningResistance;}
	public Attribute GetPoisonResistance() {return this.poisonResistance;}
	public Attribute GetCurseResistance() {return this.curseResistance;}
	public Attribute GetSpeed() {return this.speed;}
	public ushort GetPhysicalDefense() {return this.physicalDefense;}
	public ushort GetMagicalDefense() {return this.magicalDefense;}
	public float GetDamageReductionMultiplier() {return this.damageReductionMultiplier;}
	public bool HasBlood() {return this.hasBlood;}
	public bool IsImortal() {return this.isImortal;}

	// Setter

	public void SetSpecialEffectHandler(SpecialEffectHandler s) {this.specialEffectHandler = s;}
	public void SetHealth(DepletableAttribute h) {this.health = h;}
	public void SetMana(DepletableAttribute m) {this.mana = m;}
	public void SetPower(DepletableAttribute p) {this.power = p;}
	public void SetSanity(DepletableAttribute s) {this.sanity = s;}
	public void SetProtection(DepletableAttribute p) {this.protection = p;}
	public void SetPoise(DepletableAttribute p) {this.poise = p;}
	public void SetStrength(Attribute s) {this.strength = s;}
	public void SetPrecision(Attribute p) {this.precision = p;}
	public void SetVitality(Attribute v) {this.vitality = v;}
	public void SetEvasion(Attribute e) {this.evasion = e;}
	public void SetMagic(Attribute m) {this.magic = m;}
	public void SetCharisma(Attribute c) {this.charisma = c;}
	public void SetFireResistance(Attribute f) {this.fireResistance = f;}
	public void SetColdResistance(Attribute c) {this.coldResistance = c;}
	public void SetLightningResistance(Attribute l) {this.lightningResistance = l;}
	public void SetPoisonResistance(Attribute p) {this.poisonResistance = p;}
	public void SetCurseResistance(Attribute c) {this.curseResistance = c;}
	public void SetSpeed(Attribute s) {this.speed = s;}
	public void SetPhysicalDefense(ushort p) {this.physicalDefense = p;}
	public void SetMagicalDefense(ushort m) {this.magicalDefense = m;}
	public void SetDamageReductionMultiplier(float d) {this.damageReductionMultiplier = d;}
	public void SetHasBlood(bool h) {this.hasBlood = h;}
	public void SetIsImortal(bool i) {this.isImortal = i;}

	public Attribute GetAttribute(AttributeName name){
		switch(name){
			case AttributeName.STRENGTH:
				return this.strength;
			case AttributeName.PRECISION:
				return this.precision;
			case AttributeName.VITALITY:
				return this.vitality;
			case AttributeName.EVASION:
				return this.evasion;
			case AttributeName.MAGIC:
				return this.magic;
			case AttributeName.CHARISMA:
				return this.charisma;
			case AttributeName.FIRE_RESISTANCE:
				return this.fireResistance;
			case AttributeName.ICE_RESISTANCE:
				return this.coldResistance;
			case AttributeName.LIGHTNING_RESISTANCE:
				return this.lightningResistance;
			case AttributeName.POISON_RESISTANCE:
				return this.poisonResistance;
			case AttributeName.CURSE_RESISTANCE:
				return this.curseResistance;
			case AttributeName.SPEED:
				return this.speed;
			default:
				return null;
		}
	}

	// Walking speed in blocks per second, from the Speed attribute (the same formula players move with)
	public float GetMoveSpeed(){
		if(this.speed == null)
			return SecondaryAttributeCalculator.CalculateMoveSpeed(0);

		return SecondaryAttributeCalculator.CalculateMoveSpeed(this.speed.GetFinal());
	}
}
