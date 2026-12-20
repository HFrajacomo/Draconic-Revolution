/*
How a voxel changes the movement of walking bodies, as multipliers of the body's own values (1 changes nothing)
	Read from the movement behaviours of the voxel by VoxelMoveEffects, the same numbers that change the player's movement
	speed: top walking speed. acceleration: how fast momentum grows. drag: how fast it's lost. stopMomentum: the momentum it stops dead at
	gravity: gravity and the fastest fall. onlyOnce: a body in two voxels of this code (feet and head) counts it once
*/
public struct VoxelMoveEffect{
	public float speed;
	public float acceleration;
	public float drag;
	public float stopMomentum;
	public float gravity;
	public bool onlyOnce;


	public static VoxelMoveEffect Identity(){
		return new VoxelMoveEffect{speed = 1f, acceleration = 1f, drag = 1f, stopMomentum = 1f, gravity = 1f, onlyOnce = false};
	}

	public void Multiply(float speed, float acceleration, float drag, float stopMomentum, float gravity){
		this.speed *= speed;
		this.acceleration *= acceleration;
		this.drag *= drag;
		this.stopMomentum *= stopMomentum;
		this.gravity *= gravity;
	}

	public bool SameAs(VoxelMoveEffect other){
		return this.speed == other.speed && this.acceleration == other.acceleration && this.drag == other.drag &&
			this.stopMomentum == other.stopMomentum && this.gravity == other.gravity && this.onlyOnce == other.onlyOnce;
	}
}
