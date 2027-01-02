/*
Where an attack is aimed when it's executed (AttackDefinition.Execute)
	yaw and pitch (degrees, positive pitch looks down) are the attacker's aim: a player's look direction, a monster's aim at its target
	target: the brain's target of a monster (AA_Attack), so projectiles can lob onto it. null for players
	Voxel: the voxel a player's crosshair was on when the swing landed (PLAYERATTACK), hit when the swing hits no entity.
	The Server checks it before using it (AD_Melee). Monsters have none: their melee finds the voxel itself
	serialMining: the player held the Serial Mining key (SerialMining)
*/
public struct AttackAim{
	public float yaw;
	public float pitch;
	public AbstractAI target;

	public bool hasVoxel;
	public CastCoord voxel;
	public bool serialMining;


	public AttackAim(float yaw, float pitch, AbstractAI target){
		this.yaw = yaw;
		this.pitch = pitch;
		this.target = target;
		this.hasVoxel = false;
		this.voxel = new CastCoord(false);
		this.serialMining = false;
	}

	public AttackAim(float yaw, float pitch, CastCoord voxel, bool serialMining){
		this.yaw = yaw;
		this.pitch = pitch;
		this.target = null;
		this.hasVoxel = true;
		this.voxel = voxel;
		this.serialMining = serialMining;
	}
}
