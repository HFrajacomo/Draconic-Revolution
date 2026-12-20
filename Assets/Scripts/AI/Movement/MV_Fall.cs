using System;

/*
Drops down into holes (type "Fall")
	maxHeight is the deepest drop it accepts, in whole blocks
	Pathfinder: walks off an edge onto the 4 straight neighbours when there is ground at most maxHeight blocks below
	Body: walks off edges and falls with its gravity. It never walks off an edge deeper than maxHeight, even when it isn't following a path
	Entities whose pathing enters liquids also drop into them this way (a liquid within maxHeight counts as ground)
*/
[AIDoc("Drops down into holes. It never walks off deeper edges")]
[Serializable]
public class MV_Fall : MovementCapability{
	[AIDoc("Deepest drop it accepts, in blocks")]
	public int maxHeight;

	public override void PostDeserialize(EntityDefinition definition){
		if(this.maxHeight <= 0)
			throw new DeserializationErrorException($"[MV_Fall] Entity {definition.name}: maxHeight must be at least 1");
	}
}
