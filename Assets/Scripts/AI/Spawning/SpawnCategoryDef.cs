using System;

/*
Settings of one spawn category in SPAWNING.json (see SpawningConfig)
	capPerCell: most MOBs of the category in a spawn cell. Every MOB of the category counts, also the ones spawned by commands
	attemptsPerCellPerMinute: spawn attempts per active cell per minute. Attempts that find no valid spot are lost, so this is the most
	the rate can be, not the rate MOBs appear at
	noiseScale: size of the noise that picks the tables of the category, in regions. Bigger values make larger areas with the same table
*/
[AIDoc("Settings of one spawn category")]
[Serializable]
public class SpawnCategoryDef{
	[AIDoc("The category"), AIEnum(typeof(SpawnCategory))]
	public string name;
	[AIDoc("Most MOBs of the category in a cell (natural or not). Attempts stop at the cap")]
	public int capPerCell;
	[AIDoc("Spawn attempts per active cell per minute. Failed attempts are lost, so this is the most")]
	public float attemptsPerCellPerMinute;
	[AIDoc("Regions per noise unit: bigger makes larger areas with the same table")]
	public float noiseScale;

	[NonSerialized] public SpawnCategory category;
}
