using System;

// A body moved from outside the simulation (players, whose position comes from their client). It never simulates
[Serializable]
public class ExternalBody : EntityBody{
	public override void Step(AbstractAI ai){}

	public override bool IsActive(AbstractAI ai){return false;}
}
