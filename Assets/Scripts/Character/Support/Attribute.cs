
/**
 * baseAtt: the base attribute the character has naturally
 * equipped: the additional bonus it gains from armor
 * effect: the additional bonus it gains from enhancements (e.g. music/leadership shouts, etc.)
 * skills: what the levels of the skills add to it (CharacterSheet.RefreshGrowth)
 * prodigies: what the Prodigies of the character add to it (CharacterSheet.RefreshGrowth)
 * multiplier: the multiplier of all the additional bonuses (e.g. like battle style perks, potions)
 */
public class Attribute{
	private short baseAtt; 
	private short equipped; // Not saved
	private short effect; // Not saved
	private short skills; // Not saved: it comes from the levels
	private short prodigies; // Not saved: it comes from the Prodigies
	private float multiplier;

	public Attribute(){}
	public Attribute(short baseAtt){
		this.baseAtt = baseAtt;
		this.multiplier = 1f;
	}
	public Attribute(short b, short e){
		this.baseAtt = b;
		this.equipped = e;
		this.multiplier = 1f;
	}
	public Attribute(short b, float m){
		this.baseAtt = b;
		this.multiplier = m;
	}
	public Attribute(short b, short e, float m){
		this.baseAtt = b;
		this.equipped = e;
		this.multiplier = m;
	}

	public short GetBase(){return this.baseAtt;}
	public short GetEquipped(){return this.equipped;}
	public short GetEffect(){return this.effect;}
	public short GetSkills(){return this.skills;}
	public short GetProdigies(){return this.prodigies;}
	public float GetMultiplier(){return this.multiplier;}

	public void AddBase(short add){this.baseAtt += add;}
	public void AddEquipped(short add){this.equipped += add;}
	public void AddEffect(short add){this.effect += add;}
	public void AddMultiplier(float add){this.multiplier += add;}

	public void HardSetBase(short val){this.baseAtt = val;}
	public void HardSetEquipped(short val){this.equipped = val;}
	public void HardSetEffect(short val){this.effect = val;}
	public void HardSetMultiplier(float val){this.multiplier = val;}

	public void SetGrowth(short skills, short prodigies){
		this.skills = skills;
		this.prodigies = prodigies;
	}

	// What the character always has, without equipment and effects. The requirements of Prodigies and the maximum of the bars go by it
	public short GetPermanent(){return (short)(this.baseAtt + this.skills + this.prodigies);}

	// Gets the calculates attribute
	public int GetFinal(){return (int)((this.baseAtt + this.skills + this.prodigies + this.equipped + this.effect)*multiplier);}

	public override string ToString(){
		return baseAtt + " | " + equipped + " | " + effect + " | " + multiplier;
	}
}