using System;
using System.Collections.Generic;
using System.Diagnostics;

/*
Server-side streaming state of a single client
*/
public class ClientStreamState
{
	public ulong id;
	public StreamWindow window;

	// Chunks sent to the client that are still inside its window
	public HashSet<ChunkPos> sent = new HashSet<ChunkPos>();
	// Chunks inside the window that weren't sent yet, nearest first
	public ChunkPriorityQueue pending = new ChunkPriorityQueue(DistanceMetric.STREAMING);
	// Chunks that should be sent before pending ones: freshly generated or requested again by the client
	public Queue<ChunkPos> front = new Queue<ChunkPos>();

	// Amount of streamed chunks that the client didn't acknowledge yet and the adaptive limit for it
	public int inFlight = 0;
	public int sendWindow;
	public bool windowLimited = false;

	/*
	Bytes sent to the client that it didn't acknowledge yet (dedicated Servers only)
		Chunks share the connection with every other message, so whatever is queued in it delays the gameplay
		The bytes in flight are limited to what the connection delivers in its round trip plus NET_STREAM_TARGET_DELAY_MS, which is the most
		that chunks can add to the delay of other messages. That extra time is also what makes the limit grow when the connection can take more
	*/
	private Queue<SentChunk> sentChunks = new Queue<SentChunk>();
	private long bytesInFlight = 0;
	private long bytesDelivered = 0;
	private double deliveryRate = 0; // Bytes per second. 0 until the first CHUNKACK
	private double roundTrip = 0; // Seconds. The lowest one measured since nothing was in flight, so it doesn't include time spent in queues
	private bool measureRoundTrip = true; // Nothing was in flight, so the next measure replaces roundTrip
	private bool byteLimited = false;

	// Fraction of the difference that deliveryRate moves per measure. It drops slowly, so it doesn't react to a few late frames
	private static readonly double RATE_RISE = 0.25;
	private static readonly double RATE_FALL = 0.1;

	// Amount of chunks of this client in the generation queue
	public int waitingCount = 0;

	public ClientStreamState(ulong id, StreamWindow window, int sendWindow){
		this.id = id;
		this.window = window;
		this.sendWindow = sendWindow;
		this.pending.SetPlayerPosition(window.center);
	}

	// Registers a streamed chunk sent to the client
	public void OnChunkSent(ChunkPos pos, int bytes){
		this.sentChunks.Enqueue(new SentChunk(pos, bytes, Stopwatch.GetTimestamp(), this.bytesDelivered));
		this.bytesInFlight += bytes;
		this.inFlight++;
	}

	// Registers chunks consumed by the client, in the order they were sent, and measures the connection with the newest of them
	public void OnChunksAcknowledged(int consumed){
		SentChunk chunk = new SentChunk();
		int acknowledged = 0;

		this.inFlight = Math.Max(0, this.inFlight - consumed);

		while(acknowledged < consumed && this.sentChunks.Count > 0){
			chunk = this.sentChunks.Dequeue();
			this.bytesInFlight -= chunk.bytes;
			this.bytesDelivered += chunk.bytes;
			acknowledged++;
		}

		if(acknowledged > 0)
			Measure(chunk);

		if(this.sentChunks.Count == 0)
			this.measureRoundTrip = true;

		this.byteLimited = false;
	}

	// Forgets a sent chunk that will never be acknowledged
	public void ForgetSentChunk(ChunkPos pos){
		int count = this.sentChunks.Count;
		bool found = false;
		SentChunk chunk;

		this.inFlight = Math.Max(0, this.inFlight - 1);

		// Goes around the whole queue, so the order of the others is kept
		for(int i=0; i < count; i++){
			chunk = this.sentChunks.Dequeue();

			if(!found && chunk.pos == pos){
				this.bytesInFlight -= chunk.bytes;
				found = true;
				continue;
			}

			this.sentChunks.Enqueue(chunk);
		}
	}

	// Returns true if more chunks would only wait in the queues of the connection. CHUNK_STREAM_WINDOW_MIN chunks can always be in flight
	public bool IsByteLimited(){
		if(this.inFlight < Constants.CHUNK_STREAM_WINDOW_MIN)
			return false;
		if(this.bytesInFlight < this.deliveryRate * (this.roundTrip + Constants.NET_STREAM_TARGET_DELAY_MS / 1000.0))
			return false;

		this.byteLimited = true;
		return true;
	}

	// Updates the round trip and delivery rate with the newest acknowledged chunk
	private void Measure(SentChunk chunk){
		double elapsed = Math.Max(0.001, (Stopwatch.GetTimestamp() - chunk.timestamp) / (double)Stopwatch.Frequency);
		double rate = (this.bytesDelivered - chunk.deliveredWhenSent) / elapsed;

		if(this.measureRoundTrip || elapsed < this.roundTrip){
			this.roundTrip = elapsed;
			this.measureRoundTrip = false;
		}

		if(rate > this.deliveryRate)
			this.deliveryRate += (rate - this.deliveryRate) * RATE_RISE;
		// A lower rate only means a slower connection if chunks were held back. Otherwise, there was just less to send
		else if(this.byteLimited || this.windowLimited)
			this.deliveryRate += (rate - this.deliveryRate) * RATE_FALL;
	}

	private struct SentChunk{
		public ChunkPos pos;
		public int bytes;
		public long timestamp;
		public long deliveredWhenSent; // bytesDelivered when it was sent

		public SentChunk(ChunkPos pos, int bytes, long timestamp, long deliveredWhenSent){
			this.pos = pos;
			this.bytes = bytes;
			this.timestamp = timestamp;
			this.deliveredWhenSent = deliveredWhenSent;
		}
	}
}
