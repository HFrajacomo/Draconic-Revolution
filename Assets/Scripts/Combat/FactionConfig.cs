using System;

/*
The factions and how they regard each other, read from Resources/Combat/FACTIONS.json by the AttackLoader
	Relations are directional: GOBLINS→PLAYERS can differ from PLAYERS→GOBLINS. mutual sets both directions
	Pairs that aren't listed are NEUTRAL, and a faction is ALLY to itself unless it's listed. Entities pick theirs with "faction"
	See FactionTable and Game Details/Combat.md
*/
[AIDocument("Factions", "Combat/FACTIONS.json")]
[AIDoc("The factions entities belong to and how they regard each other (Resources/Combat/FACTIONS.json)")]
[Serializable]
public class FactionConfig{
	[AIDoc("Every faction. Entities name one in their \"faction\"")]
	public string[] factions;
	[AIDoc("How one faction regards another. Pairs that aren't listed are NEUTRAL, and a faction is ALLY to itself")]
	public FactionRelationDef[] relations;
}
