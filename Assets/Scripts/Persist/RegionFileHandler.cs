using System;
using System.Text;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;
using Random = System.Random;

/*
Region Data File Format (.rdf)

| RDF File                                                                      |
| Chunk Header (20 bytes)  || Chunk Data (compressed)                             |
-> | Biome (1 byte) LastDay(4 bytes) LastHour(1 byte) LastMinute(1 byte) LastTick(1 byte) |     -> | BlockData || HPData || StateData |
-> | BlockDataSize (4 bytes) | HPDataSize (4 bytes) | StateDataSize (4 bytes)
*/

public class RegionFileHandler{
	private string worldName;
	private static readonly string fileFormat = ".rdf";
	private int seed;
	public TimeOfDay globalTime;

	// Unity Reference
	private ChunkLoader_Server cl;

	// Data
	private string saveDir;
	private string worldDir;

	// File Data
	public Stream worldFile;
	public Stream playerFile;

	// Player Data
	public Dictionary<ulong, PlayerData> allPlayerData = new Dictionary<ulong, PlayerData>();

	// World Spawn: column where new players spawn (see SpawnFinder)
	private bool hasWorldSpawn = false;
	private int2 worldSpawn;

	// Cache Information
	private byte[] nullMetadata = new byte[]{255,255};

	// Region Pool
	private Dictionary<ChunkPos, RegionFile> pool = new Dictionary<ChunkPos, RegionFile>();

	// Write-behind Saves
	// Saved chunks are written to disk over the next ticks. Reading a chunk that wasn't written yet writes it first
	private Dictionary<ChunkPos, Chunk> pendingSaves = new Dictionary<ChunkPos, Chunk>();
	private Queue<ChunkPos> pendingSaveOrder = new Queue<ChunkPos>();
	private HashSet<ChunkPos> dirtyHoles = new HashSet<ChunkPos>(); // Regions whose hole file must be rewritten
	private HashSet<ChunkPos> dirtyIndex = new HashSet<ChunkPos>(); // Regions whose index file must be rewritten
	private System.Diagnostics.Stopwatch saveStopwatch = new System.Diagnostics.Stopwatch();

	// Chunks being read by the ChunkReader. They can't be rewritten until the read finishes, since saving may move them
	private HashSet<ChunkPos> readLocks = new HashSet<ChunkPos>();

	// Handlers that weren't closed yet, so their queued saves can be written before static native data is freed on quit
	private static List<RegionFileHandler> openHandlers = new List<RegionFileHandler>();

	// Sizes
	public static int chunkHeaderSize = 20; // Size (in bytes) of header
	private static readonly int HEADER_SIZES_OFFSET = 8; // Position of the compressed data sizes in the header
	public static int chunkSize = Chunk.chunkWidth * Chunk.chunkWidth * Chunk.chunkDepth * 8; // Size in bytes of Chunk payload
	public static int pdatEntrySize = 32;
	private static readonly int WEATHER_BLOCK_SIZE = 18; // HASWEATHER, WEATHERSTATE, WEATHERSTART and WEATHEREND of the World Data File

	// Cache
	private byte[] byteArray = new byte[1];
	private byte[] intArray = new byte[4];
	private byte[] timeArray = new byte[7];
	private byte[] spawnArray = new byte[9];
	private byte[] weatherArray = new byte[WEATHER_BLOCK_SIZE];
	private byte[] longArray = new byte[8];
	private byte[] indexArray = new byte[16];
	private byte[] headerBuffer = new byte[RegionFileHandler.chunkHeaderSize];
	private byte[] nameBuffer = new byte[256];
	private byte[] chunkBuffer = new byte[Compression.MAX_COMPRESSED_SIZE * 3]; // Compressed blocks, HP and states of a chunk
	private byte[] playerBuffer = new byte[RegionFileHandler.pdatEntrySize];

	public RegionFileHandler(ChunkLoader_Server cl){
		InitWorldFiles(cl);
		openHandlers.Add(this);
	}

	// Writes the queued saves of every open handler
	public static void FlushAllHandlers(){
		for(int i=0; i < openHandlers.Count; i++)
			openHandlers[i].FlushAllSaves();
	}

	// Folder of the world's files, ending in /
	public string GetWorldDir(){return this.worldDir;}

	// Initializes all files after received first player
	public void InitDataFiles(ChunkPos pos){
		LoadRegionFile(pos);
	}

	// Initializes World Files
	public void InitWorldFiles(ChunkLoader_Server cl){
		try{
			this.cl = cl;
			this.worldName = World.worldName;

			this.globalTime = GameObject.Find("/Time Counter").GetComponent<TimeOfDay>();


			this.saveDir = EnvironmentVariablesCentral.saveDir;
			this.worldDir = this.saveDir + this.worldName + "/";

			// If "Worlds/" dir doesn't exist
			if(!Directory.Exists(this.saveDir)){
				Directory.CreateDirectory(this.saveDir);
			}

			// If current world doesn't exist
			if(!Directory.Exists(this.worldDir)){
				Directory.CreateDirectory(this.worldDir);
			}

			// If already has a world data file
			if(File.Exists(this.worldDir + "world.wdat")){
				this.worldFile = File.Open(this.worldDir + "world.wdat", FileMode.Open);
				LoadWorld();
				World.SetWorldSeed(this.seed);
			}
			else{
				Random rnd = new Random((int)(DateTime.Now.Ticks % 999999));
				this.seed = rnd.Next(1,999999);

				this.worldFile = File.Open(this.worldDir + "world.wdat", FileMode.Create);	
				SaveWorld();
				World.SetWorldSeed(this.seed);
			}

			// If already has a player data file
			if(File.Exists(this.worldDir + "player.pdat")){
				this.playerFile = File.Open(this.worldDir + "player.pdat", FileMode.Open);
				LoadAllPlayers();
			}
			else{
				this.playerFile = File.Open(this.worldDir + "player.pdat", FileMode.Create);	
			}	
		}
		catch{
			while(true){}
		}
	}

	// Returns initialized seed if world was just generated or returns saved seed if world exists
	public int GetRealSeed(){
		return this.seed;
	}

	// Checks if RegionFile represents ChunkPos, and loads correct RegionFile if not
	public void GetCorrectRegion(ChunkPos pos){
		if(!CheckUsage(pos)){
			LoadRegionFile(pos);
		}
	}

	// Saves World Data to wdat File
	/*
	WDAT FORMAT
	SEED(4): int representing seed
	TIME(7): time data day(4)/hour(1)/minute(1)/tick(1)
	HASSPAWN(1): 1 if the world spawn was already found
	SPAWNX(4): int, world X of the world spawn column
	SPAWNZ(4): int, world Z of the world spawn column
	HASWEATHER(1): 1 if a weather is forced (SetWeather, see WeatherOverride)
	WEATHERSTATE(1): the forced WeatherState
	WEATHERSTART(8): long, world minute the forced weather started
	WEATHEREND(8): long, world minute the forced weather ends
	CLOCKSHIFT(8): long, sum of every clock jump in ticks (see TimeOfDay.clockShiftTicks)
	Worlds created before the spawn existed (and by CreateWorldFile) only have SEED and TIME. Blocks missing at the end of older files keep their defaults
	*/
	public void SaveWorld(){
		intArray[0] = (byte)(this.seed >> 24);
		intArray[1] = (byte)(this.seed >> 16);
		intArray[2] = (byte)(this.seed >> 8);
		intArray[3] = (byte)this.seed;

		this.worldFile.SetLength(0);
		this.worldFile.Write(intArray, 0, 4);

		globalTime.TimeHeader(timeArray);

		this.worldFile.Write(timeArray, 0, 7);

		spawnArray[0] = (byte)(this.hasWorldSpawn ? 1 : 0);
		WriteInt(spawnArray, 1, this.worldSpawn.x);
		WriteInt(spawnArray, 5, this.worldSpawn.y);

		this.worldFile.Write(spawnArray, 0, 9);

		// A forced weather that already eased out is forgotten
		if(this.cl.weatherOverride.IsExpired(globalTime.GetWorldMinute()))
			this.cl.weatherOverride = default(WeatherOverride);

		weatherArray[0] = (byte)(this.cl.weatherOverride.active ? 1 : 0);
		weatherArray[1] = (byte)this.cl.weatherOverride.state;
		NetDecoder.WriteLong(this.cl.weatherOverride.startMinute, weatherArray, 2);
		NetDecoder.WriteLong(this.cl.weatherOverride.endMinute, weatherArray, 10);

		this.worldFile.Write(weatherArray, 0, WEATHER_BLOCK_SIZE);

		NetDecoder.WriteLong(globalTime.GetClockShift(), longArray, 0);
		this.worldFile.Write(longArray, 0, 8);
	}

	// Loads data from WDAT file
	public void LoadWorld(){
		int seed = 0;

		this.worldFile.Read(intArray, 0, 4);

		seed += intArray[0];
		seed = seed << 8;
		seed += intArray[1];
		seed = seed << 8;
		seed += intArray[2];
		seed = seed << 8;
		seed += intArray[3];

		if(seed == 0)
			this.seed = 1;
		else
			this.seed = seed;


		this.worldFile.Read(timeArray, 0, 7);

		globalTime.SetTime(timeArray);

		if(this.worldFile.Length - this.worldFile.Position >= 9){
			this.worldFile.Read(spawnArray, 0, 9);

			this.hasWorldSpawn = spawnArray[0] == 1;
			this.worldSpawn = new int2(ReadInt(spawnArray, 1), ReadInt(spawnArray, 5));
		}

		if(this.worldFile.Length - this.worldFile.Position >= WEATHER_BLOCK_SIZE){
			this.worldFile.Read(weatherArray, 0, WEATHER_BLOCK_SIZE);

			if(weatherArray[0] == 1)
				this.cl.weatherOverride = new WeatherOverride((WeatherState)weatherArray[1], NetDecoder.ReadLong(weatherArray, 2), NetDecoder.ReadLong(weatherArray, 10));
		}

		if(this.worldFile.Length - this.worldFile.Position >= 8){
			this.worldFile.Read(longArray, 0, 8);
			globalTime.SetClockShift(NetDecoder.ReadLong(longArray, 0));
		}
	}

	public bool TryGetWorldSpawn(out int2 spawn){
		spawn = this.worldSpawn;
		return this.hasWorldSpawn;
	}

	// Sets the world spawn column and saves it right away
	public void SetWorldSpawn(int2 spawn){
		this.hasWorldSpawn = true;
		this.worldSpawn = spawn;

		SaveWorld();
	}

	private void WriteInt(byte[] buffer, int pos, int value){
		buffer[pos] = (byte)(value >> 24);
		buffer[pos+1] = (byte)(value >> 16);
		buffer[pos+2] = (byte)(value >> 8);
		buffer[pos+3] = (byte)value;
	}

	private int ReadInt(byte[] buffer, int pos){
		return (buffer[pos] << 24) | (buffer[pos+1] << 16) | (buffer[pos+2] << 8) | buffer[pos+3];
	}

	// Saved data to pdat file
	/*
	ACCOUNTID(8): The account's ulong ID
	POSITION(12): 3 floats containing x, y, z
	DIRECTION(12): 3 floats containing x, y, z
	*/
	public void SavePlayers(){
		int count = 0;
		this.playerFile.SetLength(0);

		foreach(PlayerData pdat in this.allPlayerData.Values){
			this.playerFile.Write(pdat.ToByteArray(), 0, RegionFileHandler.pdatEntrySize);
			count++;
		}
	}

	// Loads data from PDAT file
	public PlayerData LoadPlayer(ulong ID){
		if(!this.allPlayerData.ContainsKey(ID)){
			this.allPlayerData.Add(ID, new PlayerData(ID, this.cl.spawnFinder.GetNewPlayerSpawn(), new float3(0, 0, 0)));
		}

		return this.allPlayerData[ID];
	}

	// Loads all data from PDAT file and puts into the allPlayerData dict
	private void LoadAllPlayers(){
		for(int i=0; i < this.playerFile.Length / RegionFileHandler.pdatEntrySize; i++){
			this.playerFile.Seek(i*RegionFileHandler.pdatEntrySize, SeekOrigin.Begin);
			this.playerFile.Read(playerBuffer, 0, RegionFileHandler.pdatEntrySize);

			PlayerData pdata = new PlayerData(playerBuffer);
			this.allPlayerData.Add(pdata.ID, pdata);
		}
	}

	private float ReadPos(byte[] buffer, int pos){
		int f = 0;

		f = f ^ buffer[pos];
		f = f << 8;
		f = f ^ buffer[pos+1];
		f = f << 8;
		f = f ^ buffer[pos+2];
		f = f << 8;
		f = f ^ buffer[pos+3];

		return f;
	}


	// Loads RegionFile related to given Chunk
	public void LoadRegionFile(ChunkPos pos){
		int rfx;
		int rfz;
		string name;

		rfx = Mathf.FloorToInt(pos.x / Constants.CHUNKS_IN_REGION_FILE);
		rfz = Mathf.FloorToInt(pos.z / Constants.CHUNKS_IN_REGION_FILE);
		name = "r" + rfx.ToString() + "x" + rfz.ToString() + "_" + pos.y;

		ChunkPos newPos = new ChunkPos(rfx, rfz, pos.y);

		// If Pool already has that region
		if(this.pool.ContainsKey(newPos))
			return;

		// If Pool is not full
		if(this.pool.Count < Constants.MAXIMUM_REGION_FILE_POOL){
			this.pool.Add(newPos, new RegionFile(name, fileFormat, newPos, Constants.CHUNKS_IN_REGION_FILE));
		}
		// If Pool is full
		else{
			FreePool(newPos); // Takes a RegionFile away from Pool
			this.pool.Add(newPos, new RegionFile(name, fileFormat, newPos, Constants.CHUNKS_IN_REGION_FILE));			
		}
	}

	// Finds which RegionPos to take away from the pool if full
	private void FreePool(ChunkPos pos){
		foreach(ChunkPos p in this.pool.Keys){
			if(Mathf.Abs(p.x - pos.x) + Mathf.Abs(p.z - pos.z) >= 2){
				this.pool[p].Close();
				this.pool.Remove(p);
				return;
			}
		}
	}

	// Creates a world folder with only a .wdat file inside
	public static bool CreateWorldFile(string worldName, int seed){
		string worldFolder = EnvironmentVariablesCentral.saveDir + worldName + "\\";
		Stream file;
		byte[] byteArray = new byte[11];


		if(Directory.Exists(worldFolder)){
			return false;
		}

		byteArray[0] = (byte)(seed >> 24);
		byteArray[1] = (byte)(seed >> 16);
		byteArray[2] = (byte)(seed >> 8);
		byteArray[3] = (byte)seed;

		byteArray[4] = 0;
		byteArray[5] = 0;
		byteArray[6] = 0;
		byteArray[7] = 0;
		byteArray[8] = TimeOfDay.START_HOUR;
		byteArray[9] = 0;
		byteArray[10] = 0;

		Directory.CreateDirectory(worldFolder);
		file = File.Open(worldFolder + "world.wdat", FileMode.Create);
		file.Write(byteArray, 0, 11);
		file.Close();

		return true;
	}

	// Closes all streams in pool
	public void CloseAll(){
		FlushAllSaves();
		openHandlers.Remove(this);

		foreach(ChunkPos pos in this.pool.Keys){
			this.pool[pos].Close();
		}

		SavePlayers();
		this.playerFile.Close();
		this.worldFile.Close();
	}

	// Loads a chunk information from RDF file using Pallete-based Decompression
	public void LoadChunk(Chunk c){
		byte biome=0;
		int blockdata=0;
		int hpdata=0;
		int statedata=0;

		FlushPendingSave(c.pos);
		GetCorrectRegion(c.pos);

		ReadHeader(c.pos);
		InterpretHeader(ref biome, ref blockdata, ref hpdata, ref statedata);

		c.biome = biome;
		c.lastVisitedTime = globalTime.DateBytes(timeArray);

		// Blocks, HP and states are stored one after the other
		this.pool[ConvertToRegion(c.pos)].file.Read(chunkBuffer, 0, blockdata+hpdata+statedata);

		Compression.DecompressChunk(c, chunkBuffer, 0, blockdata, blockdata+hpdata, true);
	}

	// Queues a chunk to be saved. The chunk is compressed when it's written, so it always saves its latest data
	public void SaveChunk(Chunk c){
		// Every change worth saving invalidates compressed network copies of the chunk, even the ones made directly in its arrays
		c.MarkChanged();

		if(!this.pendingSaves.ContainsKey(c.pos))
			this.pendingSaveOrder.Enqueue(c.pos);

		this.pendingSaves[c.pos] = c;
	}

	// Writes queued chunks to disk until the time budget is spent (at least one per call)
	public void ProcessSaves(float budgetMs){
		if(this.pendingSaves.Count == 0)
			return;

		long budget = (long)(budgetMs * System.Diagnostics.Stopwatch.Frequency / 1000f);
		int attempts = this.pendingSaveOrder.Count;
		ChunkPos pos;
		Chunk c;

		this.saveStopwatch.Restart();

		while(this.pendingSaveOrder.Count > 0 && attempts > 0){
			attempts--;
			pos = this.pendingSaveOrder.Dequeue();

			// Already written when it was read
			if(!this.pendingSaves.TryGetValue(pos, out c))
				continue;

			// Being read, so it's written later
			if(this.readLocks.Contains(pos)){
				this.pendingSaveOrder.Enqueue(pos);
				continue;
			}

			this.pendingSaves.Remove(pos);
			WriteChunk(c);

			if(this.saveStopwatch.ElapsedTicks >= budget)
				break;
		}

		FlushRegionMetadata();
	}

	// Writes every queued chunk to disk
	public void FlushAllSaves(){
		ChunkPos pos;
		Chunk c;

		while(this.pendingSaveOrder.Count > 0){
			pos = this.pendingSaveOrder.Dequeue();

			if(!this.pendingSaves.TryGetValue(pos, out c))
				continue;

			this.pendingSaves.Remove(pos);
			WriteChunk(c);
		}

		this.pendingSaves.Clear();
		FlushRegionMetadata();
	}

	// Finds where a chunk is stored, so it can be read by another stream. Queued saves of the chunk are written first
	// The chunk must be unlocked with UnlockRead() once the read finishes
	public bool TryLockForRead(ChunkPos pos, out string path, out long offset){
		GetCorrectRegion(pos);

		if(!IsIndexed(pos)){
			path = null;
			offset = 0;
			return false;
		}

		RegionFile region = this.pool[ConvertToRegion(pos)];

		path = region.GetFilePath();
		offset = region.index[GetLinearRegionCoords(pos)];
		this.readLocks.Add(pos);

		return true;
	}

	public void UnlockRead(ChunkPos pos){
		this.readLocks.Remove(pos);
	}

	// Sets the header information of a chunk read by another stream and returns the sizes of its compressed data
	public void ApplyHeader(Chunk c, byte[] header, out int blockSize, out int hpSize, out int stateSize){
		byte biome=0;
		int blockdata=0;
		int hpdata=0;
		int statedata=0;

		Array.Copy(header, 0, headerBuffer, 0, chunkHeaderSize);
		InterpretHeader(ref biome, ref blockdata, ref hpdata, ref statedata);

		c.biome = biome;
		c.lastVisitedTime = globalTime.DateBytes(timeArray);

		blockSize = blockdata;
		hpSize = hpdata;
		stateSize = statedata;
	}

	// Writes a queued chunk before its data on disk is accessed
	private void FlushPendingSave(ChunkPos pos){
		Chunk c;

		if(this.pendingSaves.Count == 0)
			return;
		if(!this.pendingSaves.TryGetValue(pos, out c))
			return;

		this.pendingSaves.Remove(pos);
		WriteChunk(c);
		FlushRegionMetadata();
	}

	// Rewrites the hole and index files of regions changed by written chunks
	private void FlushRegionMetadata(){
		RegionFile region;

		// Regions that left the pool already saved them when closed
		foreach(ChunkPos regionPos in this.dirtyHoles){
			if(this.pool.TryGetValue(regionPos, out region))
				region.SaveHoles();
		}
		foreach(ChunkPos regionPos in this.dirtyIndex){
			if(this.pool.TryGetValue(regionPos, out region))
				region.UnloadIndex();
		}

		this.dirtyHoles.Clear();
		this.dirtyIndex.Clear();
	}

	// Saves a chunk to RDF file using Pallete-based Compression
	private void WriteChunk(Chunk c){
		int totalSize = 0;
		long seekPosition = 0;
		int blockSize;
		int hpSize;
		int stateSize;
		long chunkCode = GetLinearRegionCoords(c.pos);
		int lastKnownSize=0;
		bool isIndexed;

		GetCorrectRegion(c.pos);

		ChunkPos regionPos = ConvertToRegion(c.pos);
		isIndexed = this.pool[regionPos].index.ContainsKey(chunkCode);

		// Reads pre-save size if is already indexed
		if(isIndexed){
			byte biome=0;
			int blockdata=0;
			int hpdata=0;
			int statedata=0;

			ReadHeader(c.pos);
			InterpretHeader(ref biome, ref blockdata, ref hpdata, ref statedata);
			lastKnownSize = chunkHeaderSize + blockdata + hpdata + statedata;
		}

		// Saves data to buffer and gets total size
		Compression.CompressChunk(c, chunkBuffer, 0, out blockSize, out hpSize, out stateSize);

		InitializeHeader(c, blockSize, hpSize, stateSize);

		totalSize = chunkHeaderSize + blockSize + hpSize + stateSize;

		// If Chunk was already saved
		if(isIndexed){
			this.pool[regionPos].AddHole(this.pool[regionPos].index[chunkCode], lastKnownSize);
			seekPosition = this.pool[regionPos].FindPosition(totalSize);
			this.dirtyHoles.Add(regionPos);

			// If position in RegionFile has changed
			if(seekPosition != this.pool[regionPos].index[chunkCode]){
				this.pool[regionPos].index[chunkCode] = seekPosition;
				this.dirtyIndex.Add(regionPos);
			}
		}
		// If it's a new Chunk
		else{
			seekPosition = this.pool[regionPos].FindPosition(totalSize);
			this.dirtyHoles.Add(regionPos);

			// Adds new chunk to Index
			this.pool[regionPos].index.Add(chunkCode, seekPosition);
			AddEntryIndex(chunkCode, seekPosition);
			this.pool[regionPos].indexFile.Write(indexArray, 0, 16);
			this.pool[regionPos].indexFile.Flush();
		}

		// Saves Chunk
		this.pool[regionPos].Write(seekPosition, headerBuffer, chunkHeaderSize);
		this.pool[regionPos].Write(seekPosition+chunkHeaderSize, chunkBuffer, blockSize+hpSize+stateSize);
	}

	// Reads header from a chunk
	// leaves rdf file at Seek Position ready to read blockdata
	private void ReadHeader(ChunkPos pos){
		long code = GetLinearRegionCoords(pos);

		this.pool[ConvertToRegion(pos)].file.Seek(this.pool[ConvertToRegion(pos)].index[code], SeekOrigin.Begin);
		this.pool[ConvertToRegion(pos)].file.Read(headerBuffer, 0, chunkHeaderSize);
	}

	// Interprets header data into ref variables
	private void InterpretHeader(ref byte biome, ref int blockdata, ref int hpdata, ref int statedata){
		biome = headerBuffer[0];

		for(int i=0; i < 7; i++)
			timeArray[i] = headerBuffer[i+1];

		ReadChunkDataSizes(headerBuffer, out blockdata, out hpdata, out statedata);
	}

	// Reads the sizes of the compressed blocks, HP and states of a chunk from its header
	public static void ReadChunkDataSizes(byte[] header, out int blockSize, out int hpSize, out int stateSize){
		blockSize = ReadHeaderInt(header, HEADER_SIZES_OFFSET);
		hpSize = ReadHeaderInt(header, HEADER_SIZES_OFFSET+4);
		stateSize = ReadHeaderInt(header, HEADER_SIZES_OFFSET+8);
	}

	private static int ReadHeaderInt(byte[] header, int pos){
		return (header[pos] << 24) | (header[pos+1] << 16) | (header[pos+2] << 8) | header[pos+3];
	}

	private static void WriteHeaderInt(byte[] header, int pos, int value){
		header[pos] = (byte)(value >> 24);
		header[pos+1] = (byte)(value >> 16);
		header[pos+2] = (byte)(value >> 8);
		header[pos+3] = (byte)value;
	}

	// Writes Chunk Header to headerBuffer
	// The time of a chunk header is the simulation time, so the age of an unloaded chunk ignores clock jumps (see TimeOfDay.SimulationHeader)
	private void InitializeHeader(Chunk c, int blockSize, int hpSize, int stateSize){
		globalTime.SimulationHeader(timeArray);

		headerBuffer[0] = c.biome;

		for(int i=0; i<7; i++){
			headerBuffer[i+1] = timeArray[i];
		}

		WriteHeaderInt(headerBuffer, HEADER_SIZES_OFFSET, blockSize);
		WriteHeaderInt(headerBuffer, HEADER_SIZES_OFFSET+4, hpSize);
		WriteHeaderInt(headerBuffer, HEADER_SIZES_OFFSET+8, stateSize);
	}

	// Quick Saves a new entry to index file
	private void AddEntryIndex(long key, long val){
		indexArray[0] = (byte)(key >> 56);
		indexArray[1] = (byte)(key >> 48);
		indexArray[2] = (byte)(key >> 40);
		indexArray[3] = (byte)(key >> 32);
		indexArray[4] = (byte)(key >> 24);
		indexArray[5] = (byte)(key >> 16);
		indexArray[6] = (byte)(key >> 8);
		indexArray[7] = (byte)(key);
		indexArray[8] = (byte)(val >> 56);
		indexArray[9] = (byte)(val >> 48);
		indexArray[10] = (byte)(val >> 40);
		indexArray[11] = (byte)(val >> 32);
		indexArray[12] = (byte)(val >> 24);
		indexArray[13] = (byte)(val >> 16);
		indexArray[14] = (byte)(val >> 8);
		indexArray[15] = (byte)(val);
	}

	// Checks if current chunk is in index already
	// Assumes that correct region has been loaded into pool
	public bool IsIndexed(ChunkPos pos){
		FlushPendingSave(pos);

		if(this.pool[ConvertToRegion(pos)].index.ContainsKey(GetLinearRegionCoords(pos)))
			return true;
		return false;
	}

	// Translates current ChunkPos to RegionPos
	public ChunkPos ConvertToRegion(ChunkPos pos){
		int rfx;
		int rfz;

		rfx = Mathf.FloorToInt(pos.x / Constants.CHUNKS_IN_REGION_FILE);
		rfz = Mathf.FloorToInt(pos.z / Constants.CHUNKS_IN_REGION_FILE);

		return new ChunkPos(rfx, rfz, pos.y);		
	}

	// Checks if current chunk should be housed in current RegionFile
	public bool CheckUsage(ChunkPos pos){
		int rfx;
		int rfz;

		rfx = Mathf.FloorToInt(pos.x / Constants.CHUNKS_IN_REGION_FILE);
		rfz = Mathf.FloorToInt(pos.z / Constants.CHUNKS_IN_REGION_FILE);

		ChunkPos check = new ChunkPos(rfx, rfz, pos.y);

		if(this.pool.ContainsKey(check))
			return true;
		return false;
	}


	// Convert to linear Region Chunk Coordinates
	private long GetLinearRegionCoords(ChunkPos pos){
		return (long)(pos.z*Constants.CHUNKS_IN_REGION_FILE + pos.x);
	}
}