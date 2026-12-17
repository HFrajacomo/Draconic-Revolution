using System;
using System.Collections.Generic;

/*
Sends the logs of a local (singleplayer) Server to the Admin Console of its player (SERVERLOG)
	Only exists in local Servers, and only sends after the player asks for it (REQUESTSERVERLOGS, sent in Debug Mode), so Multiplayer never sends Server logs
	The first Tick sends the backlog kept by ConsoleLog since the Server started (Loader scene and world loading included)

	Entries are sent in the order they happened, MAX_ENTRIES_PER_TICK per frame at most. A log repeated after it was sent only sends how many more
	times it happened, and the Client adds it to the same entry. Entries the ring buffer dropped before they were sent are reported with a warning
*/
public class ServerLogForwarder {
	private static readonly int MAX_ENTRIES_PER_TICK = 128;
	private static readonly int MAX_MESSAGE_BYTES = 64*1024;
	private static readonly ulong NO_SUBSCRIBER = ulong.MaxValue;

	private Server server;
	private ulong subscriber = NO_SUBSCRIBER;

	// Entries read from ConsoleLog. Those after pendingIndex weren't sent yet
	private List<ConsoleLogEntry> pending = new List<ConsoleLogEntry>();
	private int pendingIndex = 0;
	private long lastSequence = 0;

	// Newest entry sent and how many of its repeats the Client already has
	private long lastSentID = 0;
	private int lastSentRepeat = 0;

	// Cache
	private List<ConsoleLogEntry> outgoing = new List<ConsoleLogEntry>();

	public ServerLogForwarder(Server server){
		this.server = server;
	}

	public void Subscribe(ulong id){
		this.subscriber = id;
	}

	public void Unsubscribe(ulong id){
		if(this.subscriber == id)
			this.subscriber = NO_SUBSCRIBER;
	}

	// Called once per frame, before the messages are flushed
	public void Tick(){
		if(this.subscriber == NO_SUBSCRIBER)
			return;

		// A Client that can't keep up gets its logs later
		if(this.server.GetPendingBytes(this.subscriber) > Constants.NET_STREAM_MAX_PENDING_BYTES)
			return;

		if(this.pendingIndex >= this.pending.Count){
			this.pending.Clear();
			this.pendingIndex = 0;
			this.lastSequence = ConsoleLog.Read(this.lastSequence, this.pending);

			if(this.pending.Count == 0)
				return;
		}

		this.outgoing.Clear();

		while(this.pendingIndex < this.pending.Count && this.outgoing.Count < MAX_ENTRIES_PER_TICK){
			AddOutgoing(this.pending[this.pendingIndex]);
			this.pendingIndex++;
		}

		Send();
	}

	private void AddOutgoing(ConsoleLogEntry entry){
		int skipped;

		// Repeats of the newest entry sent: only the new ones
		if(entry.id == this.lastSentID){
			int repeats = Math.Min(entry.repeat - this.lastSentRepeat, ushort.MaxValue);

			if(repeats <= 0)
				return;

			this.lastSentRepeat += repeats;
			entry.repeat = repeats;
			this.outgoing.Add(entry);
			return;
		}

		// An older copy of an entry that was already sent
		if(entry.id < this.lastSentID)
			return;

		// Entry IDs are consecutive, so a gap is made of entries the ring buffer dropped before they were sent
		skipped = (int)(entry.id - this.lastSentID - 1);

		if(skipped > 0)
			this.outgoing.Add(new ConsoleLogEntry(0, 0, ConsoleEntryType.WARNING, true, entry.msOfDay, skipped + " Server logs were dropped before reaching the console", null, 1));

		this.lastSentID = entry.id;
		this.lastSentRepeat = Math.Min(entry.repeat, ushort.MaxValue);
		entry.repeat = this.lastSentRepeat;
		this.outgoing.Add(entry);
	}

	private void Send(){
		int sent = 0;

		while(sent < this.outgoing.Count){
			NetMessage message = new NetMessage(NetCode.SERVERLOG);
			sent += message.ServerLog(this.outgoing, sent, MAX_MESSAGE_BYTES);
			this.server.Send(message.GetMessage(), message.size, this.subscriber);
		}
	}
}
