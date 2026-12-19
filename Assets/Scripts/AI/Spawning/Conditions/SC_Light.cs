using System;

/*
Light (type "Light"): passes when the light at the feet is inside the ranges (0 to 15, both ends included)
	naturalMin/naturalMax: light from the sky. It doesn't change with the time of day: use TimeOfDay for day and night
	extraMin/extraMax: light from light blocks (luminosity)
	Leaving a key out keeps the whole range (0 or 15)
	The Server has no voxel light, so the levels are an estimate that ignores walls (see SpawnLight)
*/
[AIDoc("Passes when the light at the feet is inside the ranges (0 to 15, both ends included). An estimate that ignores walls")]
[Serializable]
public class SC_Light : SpawnCondition{
	[AIDoc("Least light from the sky. Left out: 0"), AIOptional]
	public int naturalMin;
	[AIDoc("Most light from the sky. Left out: 15"), AIOptional]
	public int naturalMax;
	[AIDoc("Least light from light blocks. Left out: 0"), AIOptional]
	public int extraMin;
	[AIDoc("Most light from light blocks. Left out: 15"), AIOptional]
	public int extraMax;

	private static readonly int MAX_LEVEL = 15;


	public override void Parse(string json, string context){
		if(PolymorphicJson.GetValue(json, "naturalMin") == null)
			this.naturalMin = 0;
		if(PolymorphicJson.GetValue(json, "naturalMax") == null)
			this.naturalMax = MAX_LEVEL;
		if(PolymorphicJson.GetValue(json, "extraMin") == null)
			this.extraMin = 0;
		if(PolymorphicJson.GetValue(json, "extraMax") == null)
			this.extraMax = MAX_LEVEL;
	}

	public override void PostDeserialize(string context){
		if(!IsRange(this.naturalMin, this.naturalMax) || !IsRange(this.extraMin, this.extraMax))
			throw new DeserializationErrorException($"[SC_Light] {context}: light ranges go from 0 to {MAX_LEVEL}, with min <= max");
	}

	public override int GetCost(){return COST_LIGHT;}

	public override bool Test(SpawnContext candidate){
		int natural = candidate.GetNaturalLight();
		int extra;

		if(natural < this.naturalMin || natural > this.naturalMax)
			return false;

		extra = candidate.GetExtraLight();
		return extra >= this.extraMin && extra <= this.extraMax;
	}

	private static bool IsRange(int min, int max){
		return min >= 0 && max <= MAX_LEVEL && min <= max;
	}
}
