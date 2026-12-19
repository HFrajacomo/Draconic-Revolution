using System;

/*
A box in the two noises of a spawn category, as [min, max] pairs from 0 to 1 (like ClimateBox of biomes)
	A region whose noise values are inside the box can take the table. With several boxes holding the values, the highest priority wins
*/
[AIDoc("A box in the two noises of a spawn category, as [min, max] pairs from 0 to 1")]
[Serializable]
public class SpawnNoiseBox{
	[AIDoc("[min, max] of the danger noise (1 is included)")]
	public float[] danger;
	[AIDoc("[min, max] of the wildness noise")]
	public float[] wildness;
	[AIDoc("When several boxes hold a region's values, the highest priority wins")]
	public int priority;


	public void Validate(string context){
		if(!IsRange(this.danger) || !IsRange(this.wildness))
			throw new DeserializationErrorException($"[SpawnNoiseBox] {context}: danger and wildness must be [min, max] between 0 and 1, with min <= max");
	}

	// The top of a box is inclusive at 1, so values of exactly 1 fall in some box
	public bool Contains(float dangerValue, float wildnessValue){
		return InRange(this.danger, dangerValue) && InRange(this.wildness, wildnessValue);
	}

	// Squared distance from the values to the box (0 inside it)
	public float DistanceSquared(float dangerValue, float wildnessValue){
		float dx = Outside(this.danger, dangerValue);
		float dy = Outside(this.wildness, wildnessValue);
		return dx*dx + dy*dy;
	}

	private static bool InRange(float[] range, float value){
		return value >= range[0] && (value < range[1] || (range[1] >= 1f && value <= 1f));
	}

	private static float Outside(float[] range, float value){
		if(value < range[0])
			return range[0] - value;
		if(value > range[1])
			return value - range[1];
		return 0f;
	}

	private static bool IsRange(float[] range){
		return range != null && range.Length == 2 && range[0] >= 0f && range[1] <= 1f && range[0] <= range[1];
	}
}
