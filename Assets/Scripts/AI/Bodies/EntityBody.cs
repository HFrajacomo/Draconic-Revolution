using System;
using UnityEngine;

/*
How an entity moves through the world. Picked by the "body" of an EntityDefinition (see AITypeRegistry)
	Bodies are shared by every entity of a definition: everything that changes lives in AbstractAI.bodyState
	A body tells the brain what happened to it through events (BODY_LANDED, BODY_AIRBORNE)
*/
[Serializable]
public abstract class EntityBody{
	public string type;

	public virtual void PostDeserialize(EntityDefinition definition){}

	// Sets up the state of a new entity. launch is the movement it was created with
	public virtual void Initialize(AbstractAI ai, Vector3 launch){}

	// Runs one tick of movement
	public abstract void Step(AbstractAI ai);

	// Whether the next Step would do something. Entities whose body is inactive may sleep
	public abstract bool IsActive(AbstractAI ai);

	// Pushes the body (knockback of hits), velocity in blocks/s. Bodies that can't be pushed ignore it
	public virtual void AddImpulse(AbstractAI ai, Vector3 velocity){}
}
