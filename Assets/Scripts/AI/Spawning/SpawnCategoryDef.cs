using System;

/*
Settings of one spawn category in SPAWNING.json (see SpawningConfig)
	capPerCell: most MOBs of the category in a spawn cell. Every MOB of the category counts, also the ones spawned by commands
	attemptsPerCellPerMinute: spawn attempts per active cell per minute. Attempts that find no valid spot are lost, so this is the most
	the rate can be, not the rate MOBs appear at
	noiseScale: size of the noise that picks the tables of the category, in regions. Bigger values make larger areas with the same table
*/
[Serializable]
public class SpawnCategoryDef{
	public string name;
	public int capPerCell;
	public float attemptsPerCellPerMinute;
	public float noiseScale;

	[NonSerialized] public SpawnCategory category;
}
