// What a Server command can act on: the Server, its session and the player that typed the command
public class ServerCommandContext {
	public Server server;
	public ChunkLoader_Server cl;
	public ulong accountID;

	public ServerCommandContext(Server server, ChunkLoader_Server cl, ulong accountID){
		this.server = server;
		this.cl = cl;
		this.accountID = accountID;
	}
}
