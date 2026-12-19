/*
The defense and resistances of a voxel against attacks (see DamageResolver.ResolveVoxel)
	Read from the optional fields of each block and object JSON (physicalDefense, magicalDefense and the resistances), all 0 by default
	Resistances are percentages like a CreatureSheet's: 100 is immune, -100 takes double. voxelBreak resists the VOXEL_BREAK element of tools
	VoxelLoader keeps one per voxel code (GetDefense), so the Server reads them with one array lookup
*/
public struct VoxelDefense{
	public float physical;
	public float magical;
	public float fire;
	public float cold;
	public float lightning;
	public float poison;
	public float curse;
	public float voxelBreak;

	public VoxelDefense(float physical, float magical, float fire, float cold, float lightning, float poison, float curse, float voxelBreak){
		this.physical = physical;
		this.magical = magical;
		this.fire = fire;
		this.cold = cold;
		this.lightning = lightning;
		this.poison = poison;
		this.curse = curse;
		this.voxelBreak = voxelBreak;
	}

	public float GetDefense(AttackType type){
		switch(type){
			case AttackType.SLASH:
			case AttackType.PIERCE:
			case AttackType.BLUNT:
				return this.physical;
			case AttackType.MAGIC:
				return this.magical;
			default:
				return 0f;
		}
	}

	public float GetResistance(Element element){
		switch(element){
			case Element.FIRE:
				return this.fire;
			case Element.COLD:
				return this.cold;
			case Element.LIGHTNING:
				return this.lightning;
			case Element.POISON:
				return this.poison;
			case Element.CURSE:
				return this.curse;
			case Element.VOXEL_BREAK:
				return this.voxelBreak;
			default:
				return 0f;
		}
	}
}
