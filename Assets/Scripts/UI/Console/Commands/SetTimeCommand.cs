/*
SetTime <HH:MM>: moves the clock to a time of the current day, forwards or backwards
	Only the clock jumps: Block Updates and dropped items keep their remaining delays and lifespans (see TimeOfDay.clockShiftTicks)
	Every player gets the new time at once, and their sky, lights, fog, weather and wind follow it in the same frame (see AmbientHandler.RefreshAfterTimeJump)
*/
public class SetTimeCommand : ConsoleCommand {
	public SetTimeCommand() : base("SetTime",
		"Moves the clock to a time of the current day, forwards or backwards. The sky, lights, fog, weather and wind follow at once. Block updates and dropped items are not fast-forwarded or rewound",
		true,
		new ConsoleParameter("HH:MM", "Time of the day: hour from 0 to 23 and minute from 00 to 59, like 21:30")){}

	protected override bool ValidateArguments(string[] args, out string error){
		byte hours, minutes;

		if(!TryParseTime(args[0], out hours, out minutes)){
			error = "\"" + args[0] + "\" is not a time of the day. Use HH:MM, from 00:00 to 23:59";
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		byte hours, minutes;

		TryParseTime(args[0], out hours, out minutes);
		context.server.JumpToTime(hours, minutes);

		return ConsoleCommandResult.Ok("Time set to " + context.cl.time.ToString() + " (day " + context.cl.time.days + ")");
	}

	// H:MM or HH:MM
	public static bool TryParseTime(string text, out byte hours, out byte minutes){
		int h, m;
		string[] parts = text.Split(':');

		hours = 0;
		minutes = 0;

		if(parts.Length != 2 || parts[0].Length < 1 || parts[0].Length > 2 || parts[1].Length != 2)
			return false;
		if(!int.TryParse(parts[0], out h) || !int.TryParse(parts[1], out m))
			return false;
		if(h < 0 || h > 23 || m < 0 || m > 59)
			return false;

		hours = (byte)h;
		minutes = (byte)m;
		return true;
	}
}
