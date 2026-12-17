/*
A line of the Admin Console (see ConsoleLog)
	id is given once, when the entry is created. sequence changes every time the entry changes (a repeated log raises its repeat count),
	so readers fetch every entry whose sequence is newer than the last one they read
*/
public struct ConsoleLogEntry {
	public long id;
	public long sequence;
	public ConsoleEntryType type;
	public bool fromServer;
	public uint msOfDay; // Local time of the log, in milliseconds since midnight
	public string message;
	public string stackTrace; // Only kept for errors, null otherwise
	public int repeat; // How many times in a row this same log happened

	public ConsoleLogEntry(long id, long sequence, ConsoleEntryType type, bool fromServer, uint msOfDay, string message, string stackTrace, int repeat){
		this.id = id;
		this.sequence = sequence;
		this.type = type;
		this.fromServer = fromServer;
		this.msOfDay = msOfDay;
		this.message = message;
		this.stackTrace = stackTrace;
		this.repeat = repeat;
	}
}

// Sent through the network as a byte (SERVERLOG)
public enum ConsoleEntryType : byte {
	LOG,
	WARNING,
	ERROR, // Errors, Exceptions and Asserts
	COMMAND, // Echo of a command typed in the Admin Console
	COMMAND_OUTPUT, // Answer of a command that worked
	COMMAND_ERROR // Answer of a command that failed
}
