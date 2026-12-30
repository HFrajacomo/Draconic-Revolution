/*
ChunkCulling <on|off>: turns the hiding of chunks that can't be seen on or off (see "Chunk Visibility" in Game Details/Chunk_Renderer.md)
	Also prints how many chunks are drawn, so both can be compared from the same spot
	Runs on your client only (ChunkVisibility.cullingOn) and lasts until you change it or close the game
*/
public class ChunkCullingCommand : ConsoleCommand {
	private static readonly string ON = "on";
	private static readonly string OFF = "off";

	public ChunkCullingCommand() : base("ChunkCulling",
		"Turns the hiding of chunks that can't be seen on or off, and prints how many chunks are drawn",
		false,
		new ConsoleParameter("state", "on to hide chunks that can't be seen, off to draw every chunk", new string[]{ON, OFF})){}

	protected override bool ValidateArguments(string[] args, out string error){
		if(!IsState(args[0], ON) && !IsState(args[0], OFF)){
			error = "\"" + args[0] + "\" is not on or off";
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteClient(string[] args){
		return ConsoleCommandResult.Ok(ChunkVisibility.SetCulling(IsState(args[0], ON)));
	}

	private static bool IsState(string value, string state){
		return string.Equals(value, state, System.StringComparison.OrdinalIgnoreCase);
	}
}
