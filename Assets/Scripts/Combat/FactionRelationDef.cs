using System;

// One line of FACTIONS.json: how the faction "from" regards the faction "to"
[AIDoc("How the faction \"from\" regards the faction \"to\"")]
[Serializable]
public class FactionRelationDef{
	[AIDoc("Faction that does the regarding (its members attack, or not)"), AIRef("FACTION")]
	public string from;
	[AIDoc("Faction it regards"), AIRef("FACTION")]
	public string to;
	[AIDoc("HOSTILE (attacked on sight), NEUTRAL (left alone) or ALLY"), AIEnum("HOSTILE", "NEUTRAL", "ALLY")]
	public string relation;
	[AIDoc("Also sets \"to\" → \"from\" to the same relation"), AIOptional]
	public bool mutual;
}
