using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using Unity.Jobs;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Burst;

public class ChunkLoader_Server : MonoBehaviour
{
	// Basic ChunkLoader Data
	public int unloadAssetsCount = 25;
	private Dictionary<ChunkPos, Chunk> chunks = new Dictionary<ChunkPos, Chunk>();
	[System.NonSerialized]
	public ChunkPos currentChunk;
	[System.NonSerialized]
	public ChunkPos newChunk;
    public BUDScheduler budscheduler;
    public VFXLoader vfx;
    public TimeOfDay time;
    [System.NonSerialized]
    public WorldGenerator worldGen;
    [System.NonSerialized]
    public SpawnFinder spawnFinder;
    [System.NonSerialized]
    public Server server;

    // Generation Queue, fed by the ChunkStreamer
    private Queue<ChunkPos> loadQueue = new Queue<ChunkPos>();
    private HashSet<ChunkPos> loadQueueSet = new HashSet<ChunkPos>();

    // Chunks being read from disk by the ChunkReader thread
    private ChunkReader chunkReader;
    private HashSet<ChunkPos> readsInFlight = new HashSet<ChunkPos>();

    private System.Diagnostics.Stopwatch loadStopwatch = new System.Diagnostics.Stopwatch();
    [System.NonSerialized]
    public Dictionary<ChunkPos, HashSet<ulong>> loadedChunks = new Dictionary<ChunkPos, HashSet<ulong>>();

	// World Generation
	public int worldSeed = -1; // 6 number integer

	// Weather forced by the SetWeather command. Saved in the World Data File and sent to every player (WEATHEROVERRIDE)
	[System.NonSerialized]
	public WeatherOverride weatherOverride;

	// Persistence
    [System.NonSerialized]
    public RegionFileHandler regionHandler;
    [System.NonSerialized]
    public WorldRules worldRules;
    [System.NonSerialized]
    public EntityFileHandler entityFileHandler;
    [System.NonSerialized]
    public ContainerHandler_Server containerHandler;
    [System.NonSerialized]
    public PlayerServerInventory playerServerInventory;
    [System.NonSerialized]
    public CharacterFileHandler characterFileHandler;

	// Flags
    public int reloadMemoryCounter = 30;
    public bool RECEIVEDWORLDDATA = false;
    public bool INITIALIZEDWORLD = false;

    // Cache Data
    // Last chunk found. Consecutive lookups are usually for the same chunk, so they skip the dictionary. Null when there is none
    private ChunkPos cachePos = new ChunkPos(0,0,0);
    private Chunk cacheChunk;


    void OnApplicationQuit(){
        // Players dead when the Server closes are saved alive at the spawn (before their positions and sheets are written)
        if(this.server != null)
            this.server.entityHandler.RespawnDeadPlayers();

        if(this.chunkReader != null){
            this.chunkReader.Stop();
            this.chunkReader = null;
        }

        // Saves scheduled to the next ticks are written with the others
        if(this.budscheduler != null)
            this.budscheduler.FlushAllSaves();

        if(regionHandler != null)
            regionHandler.CloseAll();

        ForceUnloadAll();

        if(this.entityFileHandler != null)
            this.entityFileHandler.CloseAll();

        if(this.containerHandler != null)
            this.containerHandler.CloseFiles();
        
        if(this.worldGen != null)
            this.worldGen.DestroyNativeMemory();

        // Path jobs first: they read the pathing tables
        if(this.server != null)
            this.server.entityHandler.Dispose();

        EntityLoader.DisposeNative();

        if(this.playerServerInventory != null)
            this.playerServerInventory.Destroy();

        // Sheets changed in memory are written before the file is closed
        if(this.server != null && this.characterFileHandler != null)
            this.server.entityHandler.FlushSheets();

        if(this.characterFileHandler != null)
            this.characterFileHandler.Close();
    }

    // The Server's frame rate. It has no screen to sync with, so VSync is off and its loop runs at most this many times a second
    private static readonly int SERVER_FRAME_RATE = 60;

    void Start(){
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = SERVER_FRAME_RATE;

        this.server = new Server(this);

        if(this.server.IsLocal())
            World.SetToClient();
        else
            World.SetToServer();

        EnvironmentVariablesCentral.StartServer();

        if(!this.server.applicationClose){
            this.time.SetServer(this.server);
            this.characterFileHandler = new CharacterFileHandler(World.worldName);
            this.playerServerInventory = new PlayerServerInventory();
        }
    }

    void Update(){
        if(this.RECEIVEDWORLDDATA && this.INITIALIZEDWORLD){
            // Decides what to do for current tick
            HandleServerCommunication();

            if(this.loadQueue.Count > 0 || this.readsInFlight.Count > 0 || this.worldGen.IsBusy())
                LoadChunk();

            this.regionHandler.ProcessSaves(Constants.SERVER_CHUNK_SAVE_BUDGET_MS);
            this.server.chunkStreamer.Tick();
        }
        else if(!this.INITIALIZEDWORLD && this.RECEIVEDWORLDDATA){
            InitWorld();
        }
        else{
            HandleServerCommunication();
        }
    }

    private void InitWorld(){
        int inventoryLength;
        bool isEmptyInventory;

        this.regionHandler = new RegionFileHandler(this);
        this.worldRules = new WorldRules(this.regionHandler.GetWorldDir());
        this.entityFileHandler = new EntityFileHandler(this);
        this.containerHandler = new ContainerHandler_Server(this);
        this.chunkReader = new ChunkReader();

        worldSeed = regionHandler.GetRealSeed();
        this.worldGen = new WorldGenerator(worldSeed);
        this.spawnFinder = new SpawnFinder(this);


        print("Initializing World");
    
        // Sends the first player it's information
        PlayerData pdat = this.regionHandler.LoadPlayer(this.server.firstConnectedID);
        this.server.ResolveSpawn(this.server.firstConnectedID, pdat);
        Vector3 playerPos = pdat.GetPosition();
        Vector3 playerDir = pdat.GetDirection();
        pdat.SetOnline(true);

        this.regionHandler.InitDataFiles(new ChunkPos((int)(playerPos.x/Chunk.chunkWidth), (int)(playerPos.z/Chunk.chunkWidth), (int)(playerPos.y/Chunk.chunkDepth)));
        this.entityFileHandler.InitDataFiles(new ChunkPos((int)(playerPos.x/Chunk.chunkWidth), (int)(playerPos.z/Chunk.chunkWidth), (int)(playerPos.y/Chunk.chunkDepth)));

        HandleServerCommunication();

        // Send first player info
        NetMessage message = new NetMessage(NetCode.SENDSERVERINFO);
        message.SendServerInfo(playerPos.x, playerPos.y, playerPos.z, playerDir.x, playerDir.y, playerDir.z, this.time.days, this.time.hours, this.time.minutes, this.server.GetPlayerNetID(this.server.firstConnectedID));
        this.server.Send(message.GetMessage(), message.size, this.server.firstConnectedID); 

        // Send first player inventory info
        NetMessage inventoryMessage = new NetMessage(NetCode.SENDINVENTORY);
        this.playerServerInventory.ForgetWearLog(this.server.firstConnectedID);
        inventoryLength = this.playerServerInventory.LoadInventoryIntoBuffer(this.server.firstConnectedID, out isEmptyInventory);
        inventoryMessage.SendInventory(this.playerServerInventory.GetBuffer(), inventoryLength);

        this.server.Send(inventoryMessage.GetMessage(), inventoryMessage.size, this.server.firstConnectedID);

        // Send first player the weather information
        NetMessage weatherMessage = new NetMessage(NetCode.SENDNOISE);
        weatherMessage.SendNoise(GenerationSeed.weatherNoise, World.worldSeed);
        this.server.Send(weatherMessage.GetMessage(), weatherMessage.size, this.server.firstConnectedID);
        this.server.SendWeatherOverride(this.server.firstConnectedID);

        this.INITIALIZEDWORLD = true;
        this.time.SetLock(false);
    }

    // Deals with the handling of Server received information
    private void HandleServerCommunication(){
        this.server.ProcessIncoming();
    }

    // Sends everything gathered during the frame and writes the messages to the sockets
    void LateUpdate(){
        if(this.server != null && !this.server.applicationClose)
            this.server.LateTick();
    }


    // Asks for a chunk to be loaded or generated. Duplicates are ignored
    public void RequestLoad(ChunkPos pos){
        if(this.loadQueueSet.Add(pos))
            this.loadQueue.Enqueue(pos);
    }

    /*
    Loads or generates queued chunks until the frame budget is spent (at least one per frame)
        Chunks stored on disk are read by the ChunkReader thread and loaded when the read finishes
        Chunks that need generation are requested to the WorldGenerator and come out over the next ticks, in the order they were requested
    */
    private void LoadChunk(){
        long budget = (long)(Constants.SERVER_CHUNK_LOAD_BUDGET_MS * System.Diagnostics.Stopwatch.Frequency / 1000f);
        bool processedAny = false;
        ChunkPos pos;

        this.loadStopwatch.Restart();

        ProcessReadCompletions(budget);
        UpdateGeneration(budget);

        while(this.loadQueue.Count > 0){
            if(processedAny && this.loadStopwatch.ElapsedTicks >= budget)
                break;

            pos = this.loadQueue.Peek();

            // Already being read. Clients waiting for it are informed when the read finishes
            if(this.readsInFlight.Contains(pos)){
                DequeueLoad();
                continue;
            }

            // Already being generated. Clients waiting for it are informed when it's done
            if(this.worldGen.IsRequested(pos)){
                DequeueLoad();
                continue;
            }

            if(this.chunks.ContainsKey(pos)){
                DequeueLoad();
                this.server.chunkStreamer.OnChunkLoaded(pos, true);
                continue;
            }

            // Every client that asked for it has moved away
            if(!this.server.chunkStreamer.IsAwaited(pos)){
                DequeueLoad();
                this.server.chunkStreamer.OnChunkLoaded(pos, false);
                continue;
            }

            processedAny = true;

            regionHandler.GetCorrectRegion(pos);

            if(regionHandler.IsIndexed(pos)){
                // Waits for running reads to finish
                if(this.readsInFlight.Count >= Constants.SERVER_MAX_PENDING_READS)
                    break;

                DequeueLoad();
                RequestRead(pos);
                continue;
            }

            // Waits for the chunks being generated, so it isn't too late to skip chunks nobody needs anymore
            if(this.worldGen.GetRequestCount() >= Constants.SERVER_GENERATION_REQUESTS)
                break;

            DequeueLoad();
            this.worldGen.Request(new Chunk(pos, server:true));
        }

        // Terrain of the chunks requested in this tick starts now
        this.worldGen.UpdateTerrain(this.loadStopwatch, budget);

        // Reads requested this tick usually finish within it, so their chunks are loaded right away
        WaitForReads(budget);
    }

    // Moves the generation of chunks forward and loads the ones that are done, until the time budget is spent. Never waits for terrain
    private void UpdateGeneration(long budget){
        ChunkPos pos;
        Chunk chunk;

        this.worldGen.UpdateTerrain(this.loadStopwatch, budget);

        while(this.worldGen.TryGetNextRequest(out pos)){
            // Every client that asked for it moved away while it was being generated
            if(!this.server.chunkStreamer.IsAwaited(pos)){
                this.worldGen.CancelNextRequest();
                this.server.chunkStreamer.OnChunkLoaded(pos, false);
                continue;
            }

            if(!this.worldGen.TryFinishNext(out chunk))
                break;

            InstallGeneratedChunk(chunk);

            if(this.loadStopwatch.ElapsedTicks >= budget)
                break;
        }
    }

    // Loads chunks whose read finishes until the time budget is spent or no reads are left
    private void WaitForReads(long budget){
        long remaining;

        ProcessReadCompletions(budget);

        while(this.readsInFlight.Count > 0){
            remaining = budget - this.loadStopwatch.ElapsedTicks;

            if(remaining <= 0)
                break;

            if(!this.chunkReader.WaitForCompleted(Math.Max(1, (int)(remaining * 1000 / System.Diagnostics.Stopwatch.Frequency))))
                break;

            ProcessReadCompletions(budget);
        }
    }

    private void DequeueLoad(){
        this.loadQueueSet.Remove(this.loadQueue.Dequeue());
    }

    // Loads a chunk right away, waiting for its read or its generation if they're running, along with its entities
    private void LoadSingleChunk(ChunkPos pos){
        Chunk chunk;

        // Waits for a running read of this chunk
        while(this.readsInFlight.Contains(pos)){
            ProcessReadCompletions(long.MaxValue);
            System.Threading.Thread.Sleep(0);
        }

        if(this.chunks.ContainsKey(pos))
            return;

        // A chunk being generated was never saved
        if(!this.worldGen.IsRequested(pos)){
            regionHandler.GetCorrectRegion(pos);

            if(regionHandler.IsIndexed(pos)){
                chunk = new Chunk(pos, server:true);

                if(regionHandler.LoadChunk(chunk)){
                    InstallChunk(chunk, null);
                    return;
                }
            }

            // A chunk whose save is damaged is generated again
            this.worldGen.Request(new Chunk(pos, server:true));
        }

        InstallGeneratedChunk(this.worldGen.CompleteRequest(pos));
    }

    // Starts reading a chunk and its entities in the ChunkReader thread
    private void RequestRead(ChunkPos pos){
        ChunkReader.Request request = this.chunkReader.GetRequest();

        if(!this.regionHandler.TryLockForRead(pos, out request.chunkPath, out request.chunkOffset)){
            this.worldGen.Request(new Chunk(pos, server:true));
            return;
        }

        request.pos = pos;
        request.hasEntities = this.entityFileHandler.TryGetEntityLocation(pos, out request.entityPath, out request.entityOffset);

        this.readsInFlight.Add(pos);
        this.chunkReader.Enqueue(request);
    }

    // Loads chunks whose read finished, until the time budget is spent
    private void ProcessReadCompletions(long budget){
        ChunkReader.Result result;

        while(this.chunkReader.TryGetCompleted(out result)){
            this.readsInFlight.Remove(result.pos);
            this.regionHandler.UnlockRead(result.pos);

            OnReadCompleted(result);
            this.chunkReader.Recycle(result);

            if(this.loadStopwatch.ElapsedTicks >= budget)
                break;
        }
    }

    private void OnReadCompleted(ChunkReader.Result result){
        ChunkPos pos = result.pos;
        Chunk chunk;
        ChunkHeader header = result.header;

        if(this.chunks.ContainsKey(pos)){
            this.server.chunkStreamer.OnChunkLoaded(pos, true);
            return;
        }

        if(!this.server.chunkStreamer.IsAwaited(pos)){
            this.server.chunkStreamer.OnChunkLoaded(pos, false);
            return;
        }

        chunk = new Chunk(pos, server:true);

        // Falls back to reading it in the main thread, and to generating it again if its save is damaged
        if(result.failed){
            if(regionHandler.LoadChunk(chunk))
                InstallChunk(chunk, null);
            else
                this.worldGen.Request(new Chunk(pos, server:true));
            return;
        }

        this.regionHandler.ApplyChunkData(chunk, result.headerBytes, header, result.chunkData);
        InstallChunk(chunk, result);

        // Clients don't know the format of old saves, so those chunks are compressed again when they're sent
        if(header.format == ChunkFormat.FIXED_PALETTES)
            return;

        // The data read from disk is already compressed the way clients receive it. A local Server sends it inflated, so the client doesn't have to inflate it
        if(header.format == ChunkFormat.DEFLATED_RUNS && !this.server.IsLocal())
            this.server.SeedChunkPayload(chunk, result.deflatedData, header.blockSize, header.hpSize, header.stateSize, header.storedSize);
        else
            this.server.SeedChunkPayload(chunk, result.chunkData, header.blockSize, header.hpSize, header.stateSize, 0);
    }

    // Adds a chunk read from disk to the loaded chunks, recreating its entities from a read result or from disk
    private void InstallChunk(Chunk chunk, ChunkReader.Result result){
        ChunkPos pos = chunk.pos;

        AddChunk(pos, chunk);
        vfx.NewChunk(pos, isServer:true);

        if(result == null)
            this.entityFileHandler.LoadChunkEntities(pos);
        else if(result.hasEntities)
            this.entityFileHandler.LoadChunkEntities(pos, result.entityData, result.entitySize);

        this.server.chunkStreamer.OnChunkLoaded(pos, true);
    }

    // Adds a chunk that was just generated to the loaded chunks, and saves it
    private void InstallGeneratedChunk(Chunk chunk){
        ChunkPos pos = chunk.pos;

        AddChunk(pos, chunk);
        vfx.NewChunk(pos, isServer:true);
        regionHandler.SaveChunk(chunk);

        this.entityFileHandler.LoadChunkEntities(pos);
        this.server.chunkStreamer.OnChunkLoaded(pos, true);
    }

    // Post-processing of all deleted chunks from cl.chunks
    // Return true if chunk has been deleted and false if it's still in cl.chunks
    /*
    A client stops having a chunk. Returns whether no client has it anymore (its entities were saved and must be unloaded)
        playerLeft: the client is leaving the world, not walking away. Its chunks are saved as when the world closes, so DESPAWN entities
        around it are kept and are still there when it comes back. They're only deleted when a player walks away from them
    */
    public bool UnloadChunk(ChunkPos pos, ulong id, bool playerLeft = false){
        // If chunk is already gone
        if(!this.loadedChunks.ContainsKey(pos)){
            if(this.Contains(pos)){
                RemoveChunk(pos);
            }
            if(this.vfx.Contains(pos, isServer:true)){
                this.vfx.RemoveChunk(pos, isServer:true);
            }
            return true;
        }
        else{
            this.loadedChunks[pos].Remove(id);

            // If connected clients to this chunk are none
            if(this.loadedChunks[pos].Count == 0){
                this.loadedChunks.Remove(pos);
                RemoveChunk(pos);
                this.vfx.RemoveChunk(pos, isServer:true);
                // Leaves every player's render distance: DESPAWN entities are deleted instead of saved, unless the player left the world
                this.entityFileHandler.SaveChunkEntities(pos, this.server.entityHandler.GetEntitiesInChunk(pos), releasing:!playerLeft);
                return true;
            }

            this.entityFileHandler.SaveChunkEntities(pos, this.server.entityHandler.GetEntitiesInChunk(pos), releasing:false);

            return false;
        }
    }

    // Getter for Chunks
    public Chunk GetChunk(ChunkPos pos){
        Chunk chunk;

        if(TryGetChunk(pos, out chunk))
            return chunk;

        throw new KeyNotFoundException($"Chunk {pos} isn't loaded");
    }

    public bool TryGetChunk(ChunkPos pos, out Chunk chunk){
        if(this.cacheChunk != null && this.cachePos == pos){
            chunk = this.cacheChunk;
            return true;
        }

        if(!this.chunks.TryGetValue(pos, out chunk))
            return false;

        this.cachePos = pos;
        this.cacheChunk = chunk;
        return true;
    }

    public bool Contains(ChunkPos pos){
        Chunk chunk;

        return TryGetChunk(pos, out chunk);
    }

    // Loads or generates a chunk right away if it isn't loaded
    public void EnsureLoaded(ChunkPos pos){
        if(!this.chunks.ContainsKey(pos))
            LoadSingleChunk(pos);
    }

    // Whether the voxel in absolute world coordinates adds to the terrain collider, loading its chunk if needed. Outside the world is free
    public bool IsCollidableAt(int x, int y, int z){
        if(y < 0 || y >= Chunk.chunkDepth * ((int)ChunkDepthID.SURFACE + 1))
            return false;

        ChunkPos pos = new ChunkPos(Mathf.FloorToInt(x/(float)Chunk.chunkWidth), Mathf.FloorToInt(z/(float)Chunk.chunkWidth), y/Chunk.chunkDepth);

        EnsureLoaded(pos);

        if(!this.chunks.ContainsKey(pos))
            return false;

        return VoxelLoader.CheckAddsToCollider(this.chunks[pos].data.GetCell(x - pos.x*Chunk.chunkWidth, y - pos.y*Chunk.chunkDepth, z - pos.z*Chunk.chunkWidth));
    }
    private void AddChunk(ChunkPos pos, Chunk c){
        // Changes are tracked so only changed voxels are sent to clients
        c.EnableChangeTracking();

        if(this.chunks.ContainsKey(pos))
            this.chunks[pos] = c;
        else
            this.chunks.Add(pos, c);

        this.cacheChunk = null;
    }

    /*
    Forgets a loaded chunk. Its HP and State arrays go back to the MetadataPool, but only after its last save is written:
        the RegionFileHandler returns them if the chunk still waits to be saved
    */
    private void RemoveChunk(ChunkPos pos){
        Chunk chunk;

        if(this.chunks.TryGetValue(pos, out chunk)){
            this.budscheduler.FlushSaves(pos);
            this.chunks.Remove(pos);
            this.cacheChunk = null;

            if(!this.regionHandler.RetireChunk(chunk))
                chunk.metadata.Destroy();
        }

        this.server.chunkPayloadCache.Remove(pos);
    }

    // Frees a loaded chunk that no client has, saving its entities
    public void ReleaseChunk(ChunkPos pos){
        if(!this.chunks.ContainsKey(pos) || this.loadedChunks.ContainsKey(pos))
            return;

        this.entityFileHandler.SaveChunkEntities(pos, this.server.entityHandler.GetEntitiesInChunk(pos), releasing:true);
        RemoveChunk(pos);

        if(this.vfx.Contains(pos, isServer:true))
            this.vfx.RemoveChunk(pos, isServer:true);

        this.server.entityHandler.UnloadChunk(pos);
    }


    // Saves all entities
    // Used whenever Server is shutdown. DESPAWN entities are saved too: they're only deleted when their chunk leaves every player's render distance
    private void ForceUnloadAll(){
        foreach(ChunkPos pos in this.chunks.Keys){
            this.entityFileHandler.SaveChunkEntities(pos, this.server.entityHandler.GetEntitiesInChunk(pos), releasing:false);
        }
    }

    // Returns block code of a castcoord
    public ushort GetBlock(CastCoord c){
        Chunk chunk;

        if(TryGetChunk(c.GetChunkPos(), out chunk)){
            return chunk.data.GetCell(c.blockX, c.blockY, c.blockZ);
        }
        else{
            return 0;
        }
    }

    // Returns block code of a castcoord
    public ushort GetState(CastCoord c){
        Chunk chunk;

        if(TryGetChunk(c.GetChunkPos(), out chunk)){
            return chunk.metadata.GetState(c.blockX, c.blockY, c.blockZ);
        }
        else{
            return (ushort)(ushort.MaxValue/2); // Error Code
        }
    }

    // Returns block code of a castcoord
    public ushort GetHP(CastCoord c){
        Chunk chunk;

        if(TryGetChunk(c.GetChunkPos(), out chunk)){
            return chunk.metadata.GetHP(c.blockX, c.blockY, c.blockZ);
        }
        else{
            return (ushort)(ushort.MaxValue/2); // Error Code
        }
    }
}
