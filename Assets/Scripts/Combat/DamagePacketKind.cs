// What a DamagePacket does to its target when the CombatSystem resolves it. VOXEL damages a voxel instead of an entity
public enum DamagePacketKind : byte{
	DAMAGE,
	HEAL,
	KNOCKBACK,
	VOXEL
}
