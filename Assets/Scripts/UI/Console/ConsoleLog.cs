using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/*
Every log of this process, kept for the Admin Console (see Game Details/Admin_Console.md)
	Captures Application.logMessageReceivedThreaded, since jobs and network IO threads log too. Runs in the Client and in a local (singleplayer) Server,
	whose logs are sent to the Client by the ServerLogForwarder. Dedicated Servers capture nothing

	Entries are kept in a ring buffer of MAX_ENTRIES. A log equal to the newest entry (same type, source, message and stack trace)
	only raises its repeat count, so a log that happens every frame can't push the rest of the history out
	Sequences grow from the oldest to the newest entry, so readers only scan the entries they didn't read yet
*/
public static class ConsoleLog {
	public static readonly int MAX_ENTRIES = 1000;
	public static readonly int MAX_TEXT_CHARS = 4096; // Longer messages and stack traces are cut

	private static readonly string SERVER_SCENE = "Assets/Scenes/Server.unity";
	private static readonly string TRUNCATION_MARK = " [...]";
	private static readonly object LOCK = new object();

	private static ConsoleLogEntry[] entries = new ConsoleLogEntry[MAX_ENTRIES];
	private static int start = 0; // Index of the oldest entry
	private static int count = 0;
	private static long nextID = 1;
	private static long nextSequence = 1;
	private static bool capturing = false;

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	private static void Init(){
		if(capturing || !ShouldCapture())
			return;

		capturing = true;
		Application.logMessageReceivedThreaded += OnLogReceived;
	}

	// Same test as GameLoader: Server builds have the Server scene right after the Loader
	public static bool IsServerProcess(){
		return SceneUtility.GetScenePathByBuildIndex(1) == SERVER_SCENE;
	}

	// The Client, or a Server started by a singleplayer Client
	private static bool ShouldCapture(){
		if(!IsServerProcess())
			return true;

		foreach(string arg in Environment.GetCommandLineArgs()){
			if(arg == "-Local")
				return true;
		}

		return false;
	}

	// Called by Unity from any thread
	private static void OnLogReceived(string condition, string stackTrace, LogType logType){
		ConsoleEntryType type = ToEntryType(logType);

		Add(type, condition, type == ConsoleEntryType.ERROR ? stackTrace : null, GetMsOfDay(), false, 1);
	}

	private static ConsoleEntryType ToEntryType(LogType logType){
		switch(logType){
			case LogType.Warning:
				return ConsoleEntryType.WARNING;
			case LogType.Error:
			case LogType.Exception:
			case LogType.Assert:
				return ConsoleEntryType.ERROR;
			default:
				return ConsoleEntryType.LOG;
		}
	}

	// Logs of the local Server, received by the Client (SERVERLOG)
	public static void AddRemote(ConsoleEntryType type, string message, string stackTrace, uint msOfDay, int repeat){
		Add(type, message, stackTrace, msOfDay, true, repeat);
	}

	// Commands typed in the Admin Console and their answers
	public static void AddConsole(ConsoleEntryType type, string message){
		Add(type, message, null, GetMsOfDay(), false, 1);
	}

	private static void Add(ConsoleEntryType type, string message, string stackTrace, uint msOfDay, bool fromServer, int repeat){
		int index;

		message = Truncate(message);
		stackTrace = Truncate(stackTrace);

		if(message == null)
			message = "";

		lock(LOCK){
			if(count > 0 && CanCollapse(type)){
				index = (start + count - 1) % MAX_ENTRIES;

				if(entries[index].type == type && entries[index].fromServer == fromServer && entries[index].message == message && entries[index].stackTrace == stackTrace){
					entries[index].repeat += repeat;
					entries[index].msOfDay = msOfDay;
					entries[index].sequence = nextSequence++;
					return;
				}
			}

			if(count < MAX_ENTRIES){
				index = (start + count) % MAX_ENTRIES;
				count++;
			}
			// Full: the oldest entry is replaced
			else{
				index = start;
				start = (start + 1) % MAX_ENTRIES;
			}

			entries[index] = new ConsoleLogEntry(nextID++, nextSequence++, type, fromServer, msOfDay, message, stackTrace, repeat);
		}
	}

	// Typed commands are always shown, even if repeated
	private static bool CanCollapse(ConsoleEntryType type){
		return type == ConsoleEntryType.LOG || type == ConsoleEntryType.WARNING || type == ConsoleEntryType.ERROR;
	}

	/*
	Adds to output, from the oldest to the newest, every entry that changed after afterSequence. Returns the newest sequence, to be given in the next read
	An entry that only had its repeat count raised is read again, with the same id
	*/
	public static long Read(long afterSequence, List<ConsoleLogEntry> output){
		lock(LOCK){
			int first = count;

			while(first > 0 && entries[(start + first - 1) % MAX_ENTRIES].sequence > afterSequence)
				first--;

			for(int i=first; i < count; i++)
				output.Add(entries[(start + i) % MAX_ENTRIES]);

			return nextSequence - 1;
		}
	}

	// Empty strings are kept as null, so equal logs compare equal no matter where they came from
	private static string Truncate(string text){
		if(string.IsNullOrEmpty(text))
			return null;

		if(text.Length <= MAX_TEXT_CHARS)
			return text;

		return text.Substring(0, MAX_TEXT_CHARS) + TRUNCATION_MARK;
	}

	public static uint GetMsOfDay(){
		return (uint)DateTime.Now.TimeOfDay.TotalMilliseconds;
	}
}
