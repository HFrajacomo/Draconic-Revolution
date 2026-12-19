/*
The voxel effects on a walking body in one step, multiplied together by VoxelMoveEffects.Combine (1 changes nothing)
	See VoxelMoveEffect for what each multiplier changes
*/
public struct MoveModifiers{
	public float speed;
	public float acceleration;
	public float drag;
	public float stopMomentum;
	public float gravity;


	public void Reset(){
		this.speed = 1f;
		this.acceleration = 1f;
		this.drag = 1f;
		this.stopMomentum = 1f;
		this.gravity = 1f;
	}

	public void Apply(VoxelMoveEffect effect){
		this.speed *= effect.speed;
		this.acceleration *= effect.acceleration;
		this.drag *= effect.drag;
		this.stopMomentum *= effect.stopMomentum;
		this.gravity *= effect.gravity;
	}
}
