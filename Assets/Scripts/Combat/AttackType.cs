/*
How an attack hits, which decides the defense that reduces it (DamageResolver.Mitigate)
	SLASH, PIERCE, BLUNT: physical defense. MAGIC: magical defense. TRUE: ignores every defense
	Voxels (Phase C3) will also have a multiplier per type
*/
public enum AttackType : byte{
	SLASH,
	PIERCE,
	BLUNT,
	MAGIC,
	TRUE
}
