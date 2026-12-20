using System;

/*
Height (type "Height"): passes when the feet are between min and max (both included), counted inside the layer:
	0 is the bottom voxel of the layer and 255 its top. A rule whose own conditions have a Height also starts its search inside it
*/
[AIDoc("Passes when the feet are between min and max (both included), counted inside the layer (0 to 255)")]
[Serializable]
public class SC_Height : SpawnCondition{
	[AIDoc("Lowest height, inside the layer")]
	public int min;
	[AIDoc("Highest height, inside the layer")]
	public int max;


	public override void PostDeserialize(string context){
		if(this.min < 0 || this.max >= Chunk.chunkDepth || this.min > this.max)
			throw new DeserializationErrorException($"[SC_Height] {context}: min and max must be between 0 and {Chunk.chunkDepth - 1}, with min <= max");
	}

	public override bool Test(SpawnContext candidate){
		return candidate.layerY >= this.min && candidate.layerY <= this.max;
	}
}
