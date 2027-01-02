using UnityEngine;

/*
One voxel hit by one attack, handed by a delivery to the CombatSystem (HitVoxel) and to every effect of the attack (AttackEffect.BuildVoxel)
	Deliveries only make one when the attack hit no entity and its voxelDamage is FALLBACK
	attacker is null when it's gone (a projectile whose thrower died) or for hits with no source. attackerType still says who made it,
	so world rules (mobVoxelDamage) can tell players from monsters
	snapshot: the amounts of the effects taken at launch (projectiles, see AttackEffect.Snapshot). null: taken from the attacker now
	serialMining: if it breaks the voxel, the ones connected to it may break too (SerialMining). Only for melee swings of players
*/
public struct VoxelHit{
	public AttackDefinition attack;
	public AbstractAI attacker;
	public EntityType attackerType;
	public CastCoord voxel;
	public Vector3 hitPoint;
	public float[] snapshot;
	public bool serialMining;

	public VoxelHit(AttackDefinition attack, AbstractAI attacker, EntityType attackerType, CastCoord voxel, Vector3 hitPoint, float[] snapshot, bool serialMining=false){
		this.attack = attack;
		this.attacker = attacker;
		this.attackerType = attackerType;
		this.voxel = voxel;
		this.hitPoint = hitPoint;
		this.snapshot = snapshot;
		this.serialMining = serialMining;
	}
}
