using UnityEngine;

/*
Per-entity memory of the durative action that is running. Actions are shared and stateless, so they keep their progress here
	An entity runs a single durative action at a time (the action of its current state), so one context is enough
*/
public struct ActionContext{
	public int tick;
	public int duration;
	public Vector3 vector;
	public float value;
	public AbstractAI target;
	public uint targetIncarnation;

	public void Reset(){
		this.tick = 0;
		this.duration = 0;
		this.vector = Vector3.zero;
		this.value = 0f;
		this.target = null;
		this.targetIncarnation = 0;
	}
}
