/*
Heal [amount]: heals you through the damage pipeline (resolved at the end of the next entity tick). Fully if amount is left out
	Works while God is on
*/
public class HealCommand : ConsoleCommand {
	private static readonly float MAX_AMOUNT = 65535f;

	public HealCommand() : base("Heal",
		"Heals you",
		true,
		new ConsoleParameter("amount", "Health to heal. Full health if left out", optional:true)){}

	protected override bool ValidateArguments(string[] args, out string error){
		float amount;

		if(args.Length > 0 && (!float.TryParse(args[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out amount) || amount <= 0f || amount > MAX_AMOUNT)){
			error = "\"" + args[0] + "\" is not an amount from 1 to " + MAX_AMOUNT;
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		string error;
		AbstractAI player = CombatCommandTargets.FindPlayer(context, out error);
		CreatureSheet sheet;
		float amount;

		if(player == null)
			return ConsoleCommandResult.Fail(error);

		sheet = player.GetSheet();

		if(sheet == null)
			return ConsoleCommandResult.Fail("Your character sheet isn't loaded");

		amount = args.Length > 0 ? float.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture) : MAX_AMOUNT;

		context.server.entityHandler.combat.QueueHeal(player, amount);
		return ConsoleCommandResult.Ok("Healing you (health " + sheet.GetHealth() + ")");
	}
}
