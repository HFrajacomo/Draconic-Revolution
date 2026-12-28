using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/*
Rewrites the files of a region (see Game Details/World_Save.md) with its chunks one right after the other, without the holes left by chunks that moved.
No Server can be running the world
	Every Step copies one chunk to a new file, so a menu can do it over many frames. The region's own files are only replaced at the very end: until then,
	Cancel leaves it as it was. So does a region with chunks that can't be read
*/
public class RegionDefragmenter{
	private static readonly string DATA_FORMAT = ".rdf";
	private static readonly string INDEX_FORMAT = ".ind";
	private static readonly string HOLE_FORMAT = ".hle";
	private static readonly string[] FORMATS = new string[]{DATA_FORMAT, INDEX_FORMAT, HOLE_FORMAT};
	private static readonly string NEW_FORMAT = ".new"; // Added to the files being written
	private static readonly string OLD_FORMAT = ".old"; // Added to the files being replaced

	private static readonly int INDEX_ENTRY_SIZE = 16; // [Chunk Code 8][Position 8]
	private static readonly int HOLE_ENTRY_SIZE = 12; // [Position 8][Size 4]

	private readonly string path; // Of the region's files, without their format
	private readonly long size; // Of the data file, before
	private long newSize;

	private FileStream data; // null until the first Step
	private FileStream newData;
	private List<KeyValuePair<long, long>> chunks; // Chunk codes and their positions, in the order they have in the data file
	private byte[] newIndex;
	private byte[] buffer = new byte[65536]; // Grows to fit the biggest chunk

	private int copied = 0; // Chunks
	private long readEnd = 0; // Where the last copied chunk ends in the data file


	// worldFolder ends in a slash. name is the one of the region's files, without their format
	public RegionDefragmenter(string worldFolder, string name){
		this.path = worldFolder + name;
		this.size = new FileInfo(this.path + DATA_FORMAT).Length;
		this.newSize = this.size;
	}

	// Names of the regions of a world, without their format
	public static List<string> GetRegions(string worldFolder){
		List<string> regions = new List<string>();

		foreach(string file in Directory.GetFiles(worldFolder)){
			if(Path.GetFileName(file).StartsWith("r") && Path.GetExtension(file) == DATA_FORMAT)
				regions.Add(Path.GetFileNameWithoutExtension(file));
		}

		return regions;
	}

	// Bytes of the data file with no chunk in them, as its hole file says. Throws an IOException if a Server is using the region
	public long GetFreeSize(){
		byte[] holes;
		long total = 0;
		long position;
		int hole;

		if(!File.Exists(this.path + HOLE_FORMAT))
			return 0;

		holes = File.ReadAllBytes(this.path + HOLE_FORMAT);

		for(int i=0; i + HOLE_ENTRY_SIZE <= holes.Length; i += HOLE_ENTRY_SIZE){
			position = NetDecoder.ReadLong(holes, i);
			hole = (holes[i+8] << 24) | (holes[i+9] << 16) | (holes[i+10] << 8) | holes[i+11];

			if(hole > 0)
				total += hole;
			// The infinite hole starts where the chunks end, and the file may be longer
			else if(position > 0)
				total += Math.Max(0L, this.size - position);
		}

		return total;
	}

	public long GetSize(){return this.size;}

	// What was gained, once Step returned true
	public long GetFreedSize(){return this.size - this.newSize;}

	// Bytes of the data file already gone through
	public long GetReadSize(){return Math.Min(this.readEnd, this.size);}

	// Copies the next chunk, or replaces the files after the last one. Returns true when the region is finished
	public bool Step(){
		if(this.data == null)
			Open();

		if(this.copied < this.chunks.Count){
			if(CopyChunk(this.chunks[this.copied]))
				return false;

			Debug.LogWarning($"[RegionDefragmenter] {this.path}{DATA_FORMAT} has chunks that can't be read, so it was left as it was");
			Cancel();
			return true;
		}

		// A region with data but no chunks lost its index
		if(this.chunks.Count == 0){
			Cancel();
			return true;
		}

		ReplaceFiles();
		return true;
	}

	// Stops, and leaves the region as it was
	public void Cancel(){
		CloseFiles();

		foreach(string format in FORMATS)
			TryDelete(this.path + format + NEW_FORMAT);
	}

	private void Open(){
		Dictionary<long, long> index = new Dictionary<long, long>();
		byte[] entries = File.ReadAllBytes(this.path + INDEX_FORMAT);

		// Like in RegionFile, the last entry of a chunk is the one that counts
		for(int i=0; i + INDEX_ENTRY_SIZE <= entries.Length; i += INDEX_ENTRY_SIZE)
			index[NetDecoder.ReadLong(entries, i)] = NetDecoder.ReadLong(entries, i+8);

		this.chunks = new List<KeyValuePair<long, long>>(index);
		this.chunks.Sort((a, b) => a.Value.CompareTo(b.Value));
		this.newIndex = new byte[this.chunks.Count * INDEX_ENTRY_SIZE];

		this.data = new FileStream(this.path + DATA_FORMAT, FileMode.Open, FileAccess.Read, FileShare.None);
		this.newData = new FileStream(this.path + DATA_FORMAT + NEW_FORMAT, FileMode.Create, FileAccess.Write, FileShare.None);
	}

	// Returns false if what is in that position can't be a chunk
	private bool CopyChunk(KeyValuePair<long, long> chunk){
		int header = RegionFileHandler.chunkHeaderSize;
		int blockSize, hpSize, stateSize;
		long total;

		// Chunks never overlap
		if(chunk.Value < this.readEnd || chunk.Value + header > this.size)
			return false;

		this.data.Seek(chunk.Value, SeekOrigin.Begin);

		if(!Read(0, header))
			return false;

		RegionFileHandler.ReadChunkDataSizes(this.buffer, out blockSize, out hpSize, out stateSize);

		if(blockSize <= 0 || hpSize <= 0 || stateSize <= 0)
			return false;

		total = (long)header + blockSize + hpSize + stateSize;

		if(chunk.Value + total > this.size)
			return false;

		if(total > this.buffer.Length)
			Array.Resize(ref this.buffer, (int)total);

		if(!Read(header, (int)total - header))
			return false;

		// The index has where each chunk starts
		NetDecoder.WriteLong(chunk.Key, this.newIndex, this.copied * INDEX_ENTRY_SIZE);
		NetDecoder.WriteLong(this.newData.Position, this.newIndex, this.copied * INDEX_ENTRY_SIZE + 8);
		this.newData.Write(this.buffer, 0, (int)total);

		this.readEnd = chunk.Value + total;
		this.copied++;
		return true;
	}

	// Reads the next bytes of the data file to the buffer. Returns false if the file ends before
	private bool Read(int offset, int amount){
		int read;

		while(amount > 0){
			read = this.data.Read(this.buffer, offset, amount);

			if(read <= 0)
				return false;

			offset += read;
			amount -= read;
		}

		return true;
	}

	private void ReplaceFiles(){
		byte[] hole = new byte[HOLE_ENTRY_SIZE];
		long end = this.newData.Position;
		int moved = 0;

		// Everything after the last chunk is free. This is the only hole left
		new DataHole(end, -1, infinite:true).Bytefy(hole, 0);
		this.newData.Flush(true);
		CloseFiles();
		File.WriteAllBytes(this.path + INDEX_FORMAT + NEW_FORMAT, this.newIndex);
		File.WriteAllBytes(this.path + HOLE_FORMAT + NEW_FORMAT, hole);

		// The three files only work together, so if one of them can't be replaced, the old ones come back
		try{
			foreach(string format in FORMATS){
				File.Delete(this.path + format + OLD_FORMAT);
				File.Move(this.path + format, this.path + format + OLD_FORMAT);
				moved++;
				File.Move(this.path + format + NEW_FORMAT, this.path + format);
			}
		}
		catch(Exception){
			for(int i=0; i < moved; i++){
				File.Delete(this.path + FORMATS[i]);
				File.Move(this.path + FORMATS[i] + OLD_FORMAT, this.path + FORMATS[i]);
			}

			throw;
		}

		foreach(string format in FORMATS)
			TryDelete(this.path + format + OLD_FORMAT);

		this.newSize = end;
	}

	private void CloseFiles(){
		this.data?.Dispose();
		this.newData?.Dispose();
	}

	private static void TryDelete(string file){
		try{
			File.Delete(file);
		}
		catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){
			Debug.LogWarning($"[RegionDefragmenter] {e.Message}");
		}
	}
}
