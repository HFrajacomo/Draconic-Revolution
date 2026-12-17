using UnityEngine;

public struct MovementFlags{
	public bool isGrounded;
	public bool isShifting;
	public bool isJumping;
	public bool isControlling;
	// False while an action (like attacking) restricts running. Shifting then only lets the run momentum decay
	public bool canRun;
	public CollisionFlags collision;
}