using System;

/*
Set_Level <skill> <level>: puts one of the player's skills at the start of a level, higher or lower than the one it has
	The attributes, the health and the other bars follow, as in a normal level up (CharacterSheet.RefreshGrowth). Prodigies already taken stay
*/
public class SetLevelCommand : ConsoleCommand {
	private static readonly string[] SKILLS = GetSkillNames();

	public SetLevelCommand() : base("Set_Level",
		"Sets the level of one of your skills, and the attributes it gives",
		true,
		new ConsoleParameter("skill", "Skill to change", SKILLS),
		new ConsoleParameter("level", "New level, from 1 to " + SkillExp.MAX_LEVEL)){}

	protected override bool ValidateArguments(string[] args, out string error){
		int level;

		if(FindSkill(args[0]) < 0){
			error = "\"" + args[0] + "\" is not a skill. Use one of: " + string.Join(", ", SKILLS);
			return false;
		}

		if(!int.TryParse(args[1], out level) || level < 1 || level > SkillExp.MAX_LEVEL){
			error = "\"" + args[1] + "\" is not a level from 1 to " + SkillExp.MAX_LEVEL;
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		string error;
		AbstractAI player = CombatCommandTargets.FindPlayer(context, out error);
		int index = FindSkill(args[0]);
		byte level = byte.Parse(args[1]);

		if(player == null)
			return ConsoleCommandResult.Fail(error);
		if(!context.server.entityHandler.ContainsSheet(context.accountID))
			return ConsoleCommandResult.Fail("Your character sheet isn't loaded");

		context.server.SetSkillLevel(player, (SkillType)Enum.Parse(typeof(SkillType), SKILLS[index], true), level);
		return ConsoleCommandResult.Ok(SKILLS[index] + " is now at level " + level);
	}

	// Position of a skill in SKILLS, ignoring case. -1 if it isn't one
	private static int FindSkill(string name){
		for(int i=0; i < SKILLS.Length; i++){
			if(string.Equals(SKILLS[i], name, StringComparison.OrdinalIgnoreCase))
				return i;
		}

		return -1;
	}

	// The skills of SkillType, like "Mining"
	private static string[] GetSkillNames(){
		string[] names = Enum.GetNames(typeof(SkillType));

		for(int i=0; i < names.Length; i++)
			names[i] = names[i].Substring(0, 1) + names[i].Substring(1).ToLowerInvariant();

		return names;
	}
}
