using System;
using System.Text;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Jobs;
using Unity.Mathematics;
using Random = System.Random;

/*
Region Data File Format (.rdf)

| RDF File                                      |
| Chunk Header (20 bytes)  || Chunk Data          |
-> See ChunkHeader            -> | BlockData || HPData || StateData |, compressed by Compression and then deflated together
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

	/*
	Write-behind Saves
		Saved chunks wait in pendingSaves, are compressed in worker threads by a ChunkSaveSlot, and are written to disk by the main thread, the only
		one that writes to the files. Reading a chunk that wasn't written yet writes it first.
		A chunk only has one save being compressed at a time. If it's saved again meanwhile, the new save waits for that one to be written, so
		an old save never replaces a newer one
	*/
	private Dictionary<ChunkPos, Chunk> pendingSaves = new Dictionary<ChunkPos, Chunk>();
	private Queue<ChunkPos> pendingSaveOrder = new Queue<ChunkPos>();
	private ChunkSaveSlot[] saveSlots;
	private HashSet<ChunkPos> savesInSlots = new HashSet<ChunkPos>(); // Chunks being compressed, or compressed and waiting to be written
	private HashSet<Chunk> retiredChunks = new HashSet<Chunk>(); // Unloaded chunks that still wait to be compressed (see RetireChunk)
	private HashSet<ChunkPos> dirtyHoles = new HashSet<ChunkPos>(); // Regions whose hole file must be rewritten
	private HashSet<ChunkPos> dirtyIndex = new HashSet<ChunkPos>(); // Regions whose index file must be rewritten
	private System.Diagnostics.Stopwatch saveStopwatch = new System.Diagnostics.Stopwatch();

	// Chunks being read by the ChunkReader. They can't be rewritten until the read finishes, since saving may move them
	private HashSet<ChunkPos> readLocks = new HashSet<ChunkPos>();

	// Handlers that weren't closed yet, so their queued saves can be written before static native data is freed on quit
	private static List<RegionFileHandler> openHandlers = new List<RegionFileHandler>();

	// Sizes
	public static int chunkHeaderSize = ChunkHeader.SIZE; // Size (in bytes) of header
	public static int chunkSize = Chunk.chunkWidth * Chunk.chunkWidth * Chunk.chunkDepth * 8; // Size in bytes of Chunk payload
	public static int pdatEntrySize = 32;
	private static readonly int WEATHER_BLOCK_SIZE = 18; // HASWEATHER, WEATHERSTATE, WEATHERSTART and WEATHEREND of the World Data File
	private static readonly int WORLD_FILE_SIZE = 46; // Size in bytes of the World Data File (see SaveWorld)

	// Cache
	private byte[] byteArray = new byte[1];
	private byte[] intArray = new byte[4];
	private byte[] timeArray = new byte[7];
	private byte[] spawnArray = new byte[9];
	private byte[] weatherArray = new byte[WEATHER_BLOCK_SIZE];
	private byte[] longArray = new byte[8];
	private byte[] worldBuffer = new byte[WORLD_FILE_SIZE];
	private byte[] indexArray = new byte[16];
	private byte[] headerBuffer = new byte[RegionFileHandler.chunkHeaderSize];
	private byte[] nameBuffer = new byte[256];
	private byte[] chunkBuffer = new byte[64*1024]; // Compressed blocks, HP and states of a chunk being read. Grows if needed
	private byte[] deflatedBuffer = new byte[16*1024]; // The same data as it's stored in the file. Grows if needed
	private ChunkDeflater deflater = new ChunkDeflater();
	private byte[] playerBuffer = new byte[RegionFileHandler.pdatEntrySize];

	public RegionFileHandler(ChunkLoader_Server cl){
		this.saveSlots = new ChunkSaveSlot[Constants.SERVER_SAVE_SLOTS];

		for(int i=0; i < this.saveSlots.Length; i++)
			this.saveSlots[i] = new ChunkSaveSlot();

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
	Saved every SERVER_WORLD_SAVE_INTERVAL_SECONDS by the BUDScheduler. Always the same size and written over the last save, never emptying the file first, so a crash can't lose the world's data
	*/
	public void SaveWorld(){
		// A forced weather that already eased out is forgotten
		if(this.cl.weatherOverride.IsExpired(globalTime.GetWorldMinute()))
			this.cl.weatherOverride = default(WeatherOverride);

		WriteInt(this.worldBuffer, 0, this.seed);

		globalTime.TimeHeader(timeArray);
		Array.Copy(timeArray, 0, this.worldBuffer, 4, 7);

		this.worldBuffer[11] = (byte)(this.hasWorldSpawn ? 1 : 0);
		WriteInt(this.worldBuffer, 12, this.worldSpawn.x);
		WriteInt(this.worldBuffer, 16, this.worldSpawn.y);

		this.worldBuffer[20] = (byte)(this.cl.weatherOverride.active ? 1 : 0);
		this.worldBuffer[21] = (byte)this.cl.weatherOverride.state;
		NetDecoder.WriteLong(this.cl.weatherOverride.startMinute, this.worldBuffer, 22);
		NetDecoder.WriteLong(this.cl.weatherOverride.endMinute, this.worldBuffer, 30);

		NetDecoder.WriteLong(globalTime.GetClockShift(), this.worldBuffer, 38);

		this.worldFile.Seek(0, SeekOrigin.Begin);
		this.worldFile.Write(this.worldBuffer, 0, WORLD_FILE_SIZE);
		this.worldFile.Flush();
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

		for(int i=0; i < this.saveSlots.Length; i++)
			this.saveSlots[i].Dispose();

		foreach(ChunkPos pos in this.pool.Keys){
			this.pool[pos].Close();
		}

		SaveWorld();
		SavePlayers();
		this.playerFile.Close();
		this.worldFile.Close();
	}

	// Loads a chunk information from RDF file. Returns false if its data is damaged
	public bool LoadChunk(Chunk c){
		ChunkHeader header;
		Stream file;

		FlushPendingSave(c.pos);
		GetCorrectRegion(c.pos);

		header = ReadHeader(c.pos);

		if(!header.IsValid()){
			Debug.LogError($"The save of chunk {c.pos} is damaged: it has no valid header");
			return false;
		}

		SetHeaderData(c, header);
		file = this.pool[ConvertToRegion(c.pos)].file;

		if(header.format == ChunkFormat.DEFLATED_RUNS){
			if(this.deflatedBuffer.Length < header.storedSize)
				this.deflatedBuffer = new byte[header.storedSize];

			file.Read(this.deflatedBuffer, 0, header.storedSize);

			// It's read from memory, so any of these means that the data is damaged
			try{
				this.deflater.Inflate(this.deflatedBuffer, 0, header.storedSize, ref this.chunkBuffer, header.GetDataSize());
			}
			catch(Exception e) when(e is IOException || e is InvalidDataException){
				Debug.LogError($"The save of chunk {c.pos} is damaged: {e.Message}");
				return false;
			}
		}
		else{
			if(this.chunkBuffer.Length < header.storedSize)
				this.chunkBuffer = new byte[header.storedSize];

			file.Read(this.chunkBuffer, 0, header.storedSize);
		}

		DecompressChunk(c, header, this.chunkBuffer);
		return true;
	}

	// Queues a chunk to be saved. Its data is only copied when its turn comes, so it always saves its latest data
	public void SaveChunk(Chunk c){
		// Every change worth saving invalidates compressed network copies of the chunk, even the ones made directly in its arrays
		c.MarkChanged();

		if(!this.pendingSaves.ContainsKey(c.pos))
			this.pendingSaveOrder.Enqueue(c.pos);

		this.pendingSaves[c.pos] = c;
	}

	/*
	Takes a chunk that left the loaded chunks. If it still waits to be compressed, its metadata arrays go back to the MetadataPool once its data is copied.
		Returns false if it doesn't wait, so nothing here needs its data
	*/
	public bool RetireChunk(Chunk c){
		Chunk pending;

		if(!this.pendingSaves.TryGetValue(c.pos, out pending) || pending != c)
			return false;

		this.retiredChunks.Add(c);
		return true;
	}

	// Writes compressed saves to disk and starts compressing queued ones, until the time budget is spent (at least one of each per call)
	public void ProcessSaves(float budgetMs){
		if(this.pendingSaves.Count == 0 && this.savesInSlots.Count == 0)
			return;

		long budget = (long)(budgetMs * System.Diagnostics.Stopwatch.Frequency / 1000f);
		bool wroteAny = false;

		this.saveStopwatch.Restart();

		for(int i=0; i < this.saveSlots.Length; i++){
			if(!this.saveSlots[i].IsDone())
				continue;
			if(wroteAny && this.saveStopwatch.ElapsedTicks >= budget)
				break;

			WriteSave(this.saveSlots[i]);
			wroteAny = true;
		}

		StartSaves(budget);
		JobHandle.ScheduleBatchedJobs();
		FlushRegionMetadata();
	}

	// Starts compressing queued chunks in the free slots, until the time budget is spent (at least one per call)
	private void StartSaves(long budget){
		int attempts = this.pendingSaveOrder.Count;
		int slot = 0;
		bool startedAny = false;
		ChunkPos pos;
		Chunk c;

		while(attempts > 0){
			while(slot < this.saveSlots.Length && this.saveSlots[slot].IsBusy())
				slot++;

			if(slot == this.saveSlots.Length)
				break;
			if(startedAny && this.saveStopwatch.ElapsedTicks >= budget)
				break;

			attempts--;
			pos = this.pendingSaveOrder.Dequeue();

			// Already written when it was read
			if(!this.pendingSaves.TryGetValue(pos, out c))
				continue;

			// Being read, or an older save of it wasn't written yet, so it's saved later
			if(this.readLocks.Contains(pos) || this.savesInSlots.Contains(pos)){
				this.pendingSaveOrder.Enqueue(pos);
				continue;
			}

			this.pendingSaves.Remove(pos);
			StartSave(this.saveSlots[slot], c);
			startedAny = true;
		}
	}

	// Copies a chunk into a free slot, which compresses it. The chunk isn't needed after that
	private void StartSave(ChunkSaveSlot slot, Chunk c){
		// The time of a chunk header is the simulation time, so the age of an unloaded chunk ignores clock jumps (see TimeOfDay.SimulationHeader)
		globalTime.SimulationHeader(timeArray);
		slot.Start(c, timeArray);
		this.savesInSlots.Add(c.pos);

		if(this.retiredChunks.Remove(c))
			c.metadata.Destroy();
	}

	// Writes every queued chunk to disk
	public void FlushAllSaves(){
		// Saves being compressed first, since the queued ones may be newer saves of the same chunks
		WriteAllSlots();

		while(this.pendingSaves.Count > 0 && this.pendingSaveOrder.Count > 0){
			this.saveStopwatch.Restart();
			StartSaves(long.MaxValue);

			// Only chunks being read are left. Reads are over when a world closes, and nothing else can move the chunk
			if(this.savesInSlots.Count == 0)
				this.readLocks.Clear();

			JobHandle.ScheduleBatchedJobs();
			WriteAllSlots();
		}

		this.pendingSaves.Clear();
		this.pendingSaveOrder.Clear();
		FlushRegionMetadata();
	}

	private void WriteAllSlots(){
		for(int i=0; i < this.saveSlots.Length; i++){
			if(this.saveSlots[i].IsBusy())
				WriteSave(this.saveSlots[i]);
		}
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

	// Fills a chunk read by another stream. data has its inflated blocks, HP and states
	public void ApplyChunkData(Chunk c, byte[] headerBytes, ChunkHeader header, byte[] data){
		Array.Copy(headerBytes, 0, headerBuffer, 0, chunkHeaderSize);
		SetHeaderData(c, header);
		DecompressChunk(c, header, data);
	}

	private void DecompressChunk(Chunk c, ChunkHeader header, byte[] data){
		Compression.DecompressChunk(c, data, 0, header.blockSize, header.blockSize + header.hpSize, true, fixedPalettes:header.format == ChunkFormat.FIXED_PALETTES);
	}

	// Writes a queued chunk before its data on disk is accessed, waiting for it to be compressed
	private void FlushPendingSave(ChunkPos pos){
		Chunk c;
		bool wroteAny = false;

		if(this.pendingSaves.Count == 0 && this.savesInSlots.Count == 0)
			return;

		if(this.savesInSlots.Contains(pos)){
			WriteSave(GetSlotOf(pos));
			wroteAny = true;
		}

		if(this.pendingSaves.TryGetValue(pos, out c)){
			this.pendingSaves.Remove(pos);
			ChunkSaveSlot slot = GetFreeSlot();

			StartSave(slot, c);
			WriteSave(slot);
			wroteAny = true;
		}

		if(wroteAny)
			FlushRegionMetadata();
	}

	private ChunkSaveSlot GetSlotOf(ChunkPos pos){
		for(int i=0; i < this.saveSlots.Length; i++){
			if(this.saveSlots[i].IsBusy() && this.saveSlots[i].GetPos() == pos)
				return this.saveSlots[i];
		}

		throw new KeyNotFoundException($"No save slot has chunk {pos}");
	}

	// A slot that isn't busy, writing the save of the first one if all of them are
	private ChunkSaveSlot GetFreeSlot(){
		for(int i=0; i < this.saveSlots.Length; i++){
			if(!this.saveSlots[i].IsBusy())
				return this.saveSlots[i];
		}

		WriteSave(this.saveSlots[0]);
		return this.saveSlots[0];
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

	// Writes the compressed save of a slot to the RDF file, always in the current format, and frees the slot. Waits for it if it's still being compressed
	private void WriteSave(ChunkSaveSlot slot){
		ChunkPos pos = slot.GetPos();
		int totalSize = 0;
		long seekPosition = 0;
		long chunkCode = GetLinearRegionCoords(pos);
		int lastKnownSize=0;
		bool isIndexed;
		ChunkHeader header;
		byte[] storedData;

		header = slot.Complete(out storedData);
		GetCorrectRegion(pos);

		ChunkPos regionPos = ConvertToRegion(pos);
		isIndexed = this.pool[regionPos].index.ContainsKey(chunkCode);

		// Reads pre-save size if is already indexed
		if(isIndexed)
			lastKnownSize = chunkHeaderSize + ReadHeader(pos).storedSize;

		// After ReadHeader, which uses the same buffer
		header.Write(headerBuffer, slot.GetTime());

		totalSize = chunkHeaderSize + header.storedSize;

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
		this.pool[regionPos].Write(seekPosition+chunkHeaderSize, storedData, header.storedSize);

		slot.Release();
		this.savesInSlots.Remove(pos);
	}

	// Reads the header of a chunk, which also stays in headerBuffer
	// leaves rdf file at Seek Position ready to read blockdata
	private ChunkHeader ReadHeader(ChunkPos pos){
		long code = GetLinearRegionCoords(pos);

		this.pool[ConvertToRegion(pos)].file.Seek(this.pool[ConvertToRegion(pos)].index[code], SeekOrigin.Begin);

		// The file ends before the header (like after a crash), so what is left of another header can't be taken for it
		if(this.pool[ConvertToRegion(pos)].file.Read(headerBuffer, 0, chunkHeaderSize) < chunkHeaderSize)
			Array.Clear(headerBuffer, 0, chunkHeaderSize);

		return ChunkHeader.Read(headerBuffer);
	}

	// Sets what a chunk keeps from its header. The time comes from headerBuffer
	private void SetHeaderData(Chunk c, ChunkHeader header){
		ChunkHeader.ReadTime(headerBuffer, timeArray);

		c.biome = header.biome;
		c.lastVisitedTime = globalTime.DateBytes(timeArray);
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