/*
SeeHitboxes <client|both|off>: shows the hitbox of every MOB, other player and dropped item as a wireframe box (from the feet up)
	client: where your client shows them, so the boxes sit on the models (green MOBs, cyan players, yellow dropped items)
	both: also where the Server has them (magenta), within 48 blocks, which is where combat tests them. Their gap to the client boxes
	is the interpolation lag. The Server sends them 20 times a second while it's on
	off: hides them
	Runs on the Server, so only admins can use it. It keeps the "both" viewers (HitboxViewers) and tells your client what to show
	(HITBOXVIEW). Lasts until you turn it off or leave the world
*/
public class SeeHitboxesCommand : ConsoleCommand {
	private static readonly string[] OPTIONS = {"client", "both", "off"};

	public SeeHitboxesCommand() : base("SeeHitboxes",
		"Shows the hitboxes of MOBs, other players and dropped items",
		true,
		new ConsoleParameter("mode", "client: where your client shows them. both: also where the Server has them (magenta). off: hides them", OPTIONS)){}

	protected override bool ValidateArguments(string[] args, out string error){
		HitboxViewMode mode;

		if(!TryParse(args[0], out mode)){
			error = "\"" + args[0] + "\" is not client, both or off";
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		HitboxViewMode mode;
		NetMessage message;

		TryParse(args[0], out mode);
		context.server.entityHandler.hitboxes.SetViewer(context.accountID, mode == HitboxViewMode.BOTH);

		message = new NetMessage(NetCode.HITBOXVIEW);
		message.HitboxView(mode);
		context.server.Send(message.GetMessage(), message.size, context.accountID);

		switch(mode){
			case HitboxViewMode.CLIENT:
				return ConsoleCommandResult.Ok("Showing hitboxes where your client has them: green MOBs, cyan players, yellow dropped items");
			case HitboxViewMode.BOTH:
				return ConsoleCommandResult.Ok("Showing hitboxes where your client has them (green MOBs, cyan players, yellow dropped items) and where the Server has them (magenta)");
			default:
				return ConsoleCommandResult.Ok("Hiding hitboxes");
		}
	}

	private static bool TryParse(string value, out HitboxViewMode mode){
		switch(value.ToLowerInvariant()){
			case "client":
				mode = HitboxViewMode.CLIENT;
				return true;
			case "both":
				mode = HitboxViewMode.BOTH;
				return true;
			case "off":
				mode = HitboxViewMode.OFF;
				return true;
		}

		mode = HitboxViewMode.OFF;
		return false;
	}
}
