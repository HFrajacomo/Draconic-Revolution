/*
SeeHitArea <true|false>: shows or hides the volume of every attack executed near you (within 128 blocks), by monsters and players
	The Server sends each attack it just executed (HITAREA) and your client draws its delivery's volume for a moment (HitAreaDisplay):
	red when it hit something, yellow when it didn't, with the hitbox points it hit as white cubes
	Lasts until you turn it off or leave the world
*/
public class SeeHitAreaCommand : ConsoleCommand {
	private static readonly string[] OPTIONS = {"true", "false"};

	public SeeHitAreaCommand() : base("SeeHitArea",
		"Shows the area every attack near you hits",
		true,
		new ConsoleParameter("show", "true to show attack areas, false to hide them", OPTIONS)){}

	protected override bool ValidateArguments(string[] args, out string error){
		bool show;

		if(!TryParse(args[0], out show)){
			error = "\"" + args[0] + "\" is not true or false";
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		bool show;

		TryParse(args[0], out show);
		context.server.entityHandler.combat.SetHitAreaViewer(context.accountID, show);

		return ConsoleCommandResult.Ok(show ? "Showing attack areas" : "Hiding attack areas");
	}

	// true/false, also on/off and 1/0
	private static bool TryParse(string value, out bool show){
		switch(value.ToLowerInvariant()){
			case "true":
			case "on":
			case "1":
				show = true;
				return true;
			case "false":
			case "off":
			case "0":
				show = false;
				return true;
		}

		show = false;
		return false;
	}
}
