using System;
using System.Collections.Generic;
using UnityEngine;

/*
How an attack reaches its targets. Picked by "type" from an AttackDefinition's "delivery" (see AITypeRegistry.DELIVERIES)
	Execute runs on the Server when the attack lands (AA_Attack after its windup, or a player's PLAYERATTACK): it finds the targets,
	keeps the ones the attack can hit (TargetResolver.CanHit) and hands each one to CombatSystem.Hit
	Melee now. Direct, Projectile and Area come in Phase C3
*/
[Serializable]
public abstract class AttackDelivery{
	public string type;

	public virtual void PostDeserialize(AttackDefinition attack, string context){}

	// Farthest it hits, in blocks from the attacker's middle. Brains wait until their target is this close (AA_Attack)
	public abstract float GetRange();

	// Finds and hits the targets. yaw and pitch (degrees) are where the attacker aims. Returns how many targets were hit
	public abstract int Execute(AttackDefinition attack, AbstractAI attacker, float yaw, float pitch);

	/*
	Debug (SeeHitArea command, clients only): the volume Execute tests, as triangles around the origin it was executed from (0, 0, 0)
		Triangles are added with both windings, so the mesh is seen from inside and outside. False when the delivery has no shape to show
	*/
	public virtual bool BuildHitAreaMesh(float yaw, float pitch, List<Vector3> vertices, List<int> triangles){return false;}

	// Adds a triangle seen from both sides
	protected static void AddDoubleSidedTriangle(List<Vector3> vertices, List<int> triangles, Vector3 a, Vector3 b, Vector3 c){
		int first = vertices.Count;

		vertices.Add(a);
		vertices.Add(b);
		vertices.Add(c);
		triangles.Add(first);
		triangles.Add(first + 1);
		triangles.Add(first + 2);
		triangles.Add(first);
		triangles.Add(first + 2);
		triangles.Add(first + 1);
	}
}
