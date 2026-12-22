/*
SeeTrailPoints <true|false>: shows where slash trails sample the blades, to tune their points and timings (see Game Details/Slash_Trails.md)
	Every trail also draws the base to tip segment of each of its samples (magenta), and a trail that was stopped stays frozen on screen
	for a few seconds, so the whole swing can be looked at
	Runs on your client only (SlashTrailRenderer.showPoints) and lasts until you turn it off or close the game
*/
public class SeeTrailPointsCommand : ConsoleCommand {
	private static readonly string[] OPTIONS = {"true", "false"};

	public SeeTrailPointsCommand() : base("SeeTrailPoints",
		"Shows the blade points slash trails follow, and keeps finished trails frozen for a few seconds",
		false,
		new ConsoleParameter("show", "true to show trail points, false to hide them", OPTIONS)){}

	protected override bool ValidateArguments(string[] args, out string error){
		bool show;

		if(!bool.TryParse(args[0], out show)){
			error = "\"" + args[0] + "\" is not true or false";
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteClient(string[] args){
		bool show;

		bool.TryParse(args[0], out show);
		SlashTrailRenderer.showPoints = show;

		if(show)
			return ConsoleCommandResult.Ok("Showing slash trail points (magenta). Finished trails stay frozen for 3 seconds");

		return ConsoleCommandResult.Ok("Hiding slash trail points");
	}
}
