using UnityEngine;

/*
One effect of one hit on one target, queued in the CombatSystem and resolved at the end of the entity tick
	Made by an AttackEffect when an attack hits (AttackEffect.Build). amount is the raw amount of the attacker's terms, taken at the moment
	of the hit: the attacker may change or die before the packet is resolved. The target's defenses are only applied when it's resolved
	attacker is null for damage that has no source (console commands), or whose attacker is gone (projectiles)
	VOXEL packets have no target: they damage their voxel, and attackerType tells players from monsters for world rules (mobVoxelDamage)
	flags: room for the modifiers of future formulas (critical hits, ignored defense...). See the FLAG_ constants
*/
public struct DamagePacket{
	public DamagePacketKind kind;

	public AbstractAI attacker;
	public uint attackerIncarnation;
	public int attackerFaction;
	public EntityType attackerType;
	public AbstractAI target;
	public uint targetIncarnation;

	// Code of the attack in the AttackLoader. -1 when it didn't come from an attack
	public int attackCode;
	public AttackType attackType;
	public Element element;
	public float amount;
	public float poise;
	// KNOCKBACK: velocity added to the target, in blocks/s
	public Vector3 vector;
	public Vector3 hitPoint;
	// VOXEL: the voxel damaged
	public CastCoord voxel;
	public int flags;

	// Not reduced by the target's defense (still by its resistance)
	public static readonly int FLAG_IGNORE_DEFENSE = 1;
	// Reserved for critical hits
	public static readonly int FLAG_CRITICAL = 2;
	// VOXEL: a player held the Serial Mining key (SerialMining)
	public static readonly int FLAG_SERIAL_MINING = 4;


	public DamagePacket(DamagePacketKind kind, AbstractAI attacker, AbstractAI target, int attackCode, Vector3 hitPoint){
		this.kind = kind;
		this.attacker = attacker;
		this.attackerIncarnation = attacker != null ? attacker.incarnation : 0;
		this.attackerFaction = attacker != null ? attacker.definition.factionIndex : -1;
		this.attackerType = attacker != null ? attacker.type : EntityType.MOB;
		this.target = target;
		this.targetIncarnation = target != null ? target.incarnation : 0;
		this.attackCode = attackCode;
		this.attackType = AttackType.TRUE;
		this.element = Element.NONE;
		this.amount = 0f;
		this.poise = 0f;
		this.vector = Vector3.zero;
		this.hitPoint = hitPoint;
		this.voxel = new CastCoord(false);
		this.flags = 0;
	}

	// A VOXEL packet
	public DamagePacket(in VoxelHit hit){
		this = new DamagePacket(DamagePacketKind.VOXEL, hit.attacker, null, hit.attack != null ? hit.attack.code : -1, hit.hitPoint);
		this.attackerType = hit.attackerType;
		this.voxel = hit.voxel;

		if(hit.serialMining)
			this.flags |= FLAG_SERIAL_MINING;
	}

	// The target is still the same living entity
	public bool IsTargetValid(){
		return this.target != null && this.target.incarnation == this.targetIncarnation && !this.target.markedForDelete;
	}

	// The attacker is still the same living entity (it may have died during the tick)
	public bool IsAttackerValid(){
		return this.attacker != null && this.attacker.incarnation == this.attackerIncarnation && !this.attacker.markedForDelete;
	}
}
