using System.Text;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Burst;
using UnityEngine.Audio;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

public class ChunkLoader : MonoBehaviour, IChunkProvider
{
	// Basic ChunkLoader Data
    private Dictionary<ChunkPos, Chunk> chunks = new Dictionary<ChunkPos, Chunk>(); 
	public int renderDistance = 0;
	public Transform player;
    public Transform cam;
	[System.NonSerialized]
	public ChunkPos currentChunk;
    [System.NonSerialized]
    public ChunkPriorityQueue updatePriorityQueue = new ChunkPriorityQueue(DistanceMetric.EDGE_LIMITING, edgeLimit:World.renderDistance);
    [System.NonSerialized]
    public ChunkPriorityQueue drawPriorityQueue = new ChunkPriorityQueue(DistanceMetric.EDGE_LIMITING, edgeLimit:World.renderDistance);
    [System.NonSerialized]
    public ChunkPriorityQueue updateNoLightPriorityQueue = new ChunkPriorityQueue(DistanceMetric.EDGE_LIMITING, edgeLimit:World.renderDistance);

    // Chunk Streaming
    private StreamWindow streamWindow;
    private bool hasStreamWindow = false;
    private Dictionary<ChunkPos, PendingChunkData> toLoad = new Dictionary<ChunkPos, PendingChunkData>();
    private Queue<ChunkPos> toLoadOrder = new Queue<ChunkPos>();
    private HashSet<ChunkPos> toUnload = new HashSet<ChunkPos>();
    private Queue<ChunkPos> toUnloadOrder = new Queue<ChunkPos>();
    private int pendingChunkAcks = 0;
    // Chunks of dedicated Servers arrive deflated
    private ChunkDeflater chunkInflater = new ChunkDeflater();
    private byte[] inflatedChunk = new byte[16*1024];
    private float lastStreamReceiveTime = 0f;
    private float nextResyncTime = 0f;
    private int resyncCursor = 0;
    private int resyncScanned = 0;

    // Chunks that need to be built but are missing neighbors, and which kind of build they need
    private Dictionary<ChunkPos, byte> awaitingNeighbors = new Dictionary<ChunkPos, byte>();
    private static readonly byte BUILD_DRAW = 1;
    private static readonly byte BUILD_UPDATE = 2;
    private static readonly byte BUILD_UPDATE_NOLIGHT = 4;

    // Global of every voxel shader (see VoxelLightShade in VoxelLightIntensity.hlsl)
    private static readonly int FULLBRIGHT_ID = Shader.PropertyToID("_VoxelFullbright");

    // Received from Server
    public float playerX;
    public float playerZ;
    public float playerY;
    public float playerDirX, playerDirY, playerDirZ;
    
    // Unity Reference
    public VFXLoader vfx;
    public TimeOfDay time;
    public GameObject gameUI;
    [System.NonSerialized]
    public Client client;
    public PlayerMovement playerMovement;
    public PlayerSheetController playerSheetController;
    public PlayerRaycast playerRaycast;
    public PlayerInventoryManager playerInventoryManager;
    public VolumeProfile volume;
    public GameObject mainControllerManager;
    public AudioManager audioManager;
    public SFXLoader sfx;
    public PlayerPositionHandler playerPositionHandler;
    public VoxelLightHandler voxelLightHandler;
    public RealtimeLightHandler realtimeLightHandler;
    public PlayerActionController playerActionController;
    public AmbientHandler ambientHandler;
    public VignetteController vignetteController;
    public GameObject audioListenerObject;
    [System.NonSerialized]
    public PlacementPredictor placementPredictor;

    // Initialization
    public GameObject playerCharacter;
    public PlayerHotbarHandler hotbarHandler;
    public PlayerModelHandler playerModelHandler;

	// Chunk Rendering
	public ChunkRenderer rend;

    // Animated Objects of every chunk (see ChunkAnimatedObjects)
    [System.NonSerialized]
    public AnimatedObjectHandler animatedObjects;

    // Contact shadows of dropped items
    private ItemShadowRenderer itemShadows;

    // Health and poise bars above monsters (see EnemyHealthBars)
    private EnemyHealthBars enemyBars;

    // Projectiles the Server launched nearby, flown here from PROJSPAWN (see ProjectileVisuals)
    [System.NonSerialized]
    public ProjectileVisuals projectileVisuals;
    // Where a throw lands, shown while the Use key is held (see ThrowAimLine)
    private ThrowAimLine throwAimLine;
    // The player aiming and throwing the item of the selected action (see PlayerThrow)
    [System.NonSerialized]
    public PlayerThrow playerThrow;
    // Ribbons left by swinging blades, started by animation events and MOB actions (see SlashTrailRenderer)
    [System.NonSerialized]
    public SlashTrailRenderer slashTrails;
    // Lines of wind that sweep past the player outside. Null with the Particles option off (see Game Details/Wind_Streaks.md)
    [System.NonSerialized]
    public WindStreakRenderer windStreaks;
    // Sounds of voxels being walked on, hit, broken and placed, and the steps of entities (see Game Details/Voxel_Sounds.md)
    [System.NonSerialized]
    public VoxelSoundPlayer voxelSounds;
    [System.NonSerialized]
    public CombatSoundPlayer combatSounds;
    // Sounds MOBs make on their own
    [System.NonSerialized]
    public MobSoundPlayer mobSounds;
    // Sounds of dropped items being picked up (see Game Details/Item_Sounds.md)
    [System.NonSerialized]
    public ItemSoundPlayer itemSounds;
    private FootstepHandler footsteps;
    // Ambient loops around the player, like wind, rain and water (see Game Details/Ambient_Sounds.md)
    private AmbientSoundHandler ambientSounds;
    // Draws the first-person arms and attachments where Screen Space Reflections can't see them (see FirstPersonOverlay)
    [System.NonSerialized]
    public FirstPersonOverlay firstPersonOverlay;

    // Health and poise of the player on the HUD, built next to the hotbar (see PlayerBarsHUD)
    [System.NonSerialized]
    public PlayerBarsHUD playerBarsHUD;
    // One line above the inactive hotbar, like the level a block needs to drop something (see HUDMessage)
    [System.NonSerialized]
    public HUDMessage hudMessage;
    // The EXP the player earns, in the top right corner (see SkillExpHUD)
    [System.NonSerialized]
    public SkillExpHUD skillExpHUD;
    // The clock of the HUD, which sets itself here
    [System.NonSerialized]
    public TimerUpdate clock;
    // Death screen, death camera and the respawn teleport of the player (see PlayerDeathHandler)
    [System.NonSerialized]
    public PlayerDeathHandler playerDeathHandler;
    // What Esc opens: Settings and Quit (see Game Details/Game_Menu.md)
    [System.NonSerialized]
    public GameMenu gameMenu;

    // Foliage blocks of every chunk, like grass blades (see FoliageRenderer)
    [System.NonSerialized]
    public FoliageRenderer foliage;

    // Anchor voxels of every chunk and their levels around the camera (see AnchorHandler)
    // Used by the ambient sounds and the Particle Emitters, so it exists even while the Particles option is off
    [System.NonSerialized]
    public AnchorHandler anchors;

    // Particles spawned from the Anchors near the camera (see ParticleEmissionHandler). Null while the Particles option is off
    private ParticleEmissionHandler particleEmission;

    // Chunk Building
    private ChunkBuildSlot[] drawSlots;
    private ChunkBuildSlot[] updateSlots;
    private ChunkVisibility visibility; // Hides the chunks that can't be seen from the camera
    private ChunkPool chunkPool; // Bodies of unloaded chunks, used by the next ones

    // Chunk Colliders. Only chunks around the player have them (see NeedsColliders)
    private ColliderBakeSlot[] colliderSlots;
    private ChunkPos colliderCenter;
    private HashSet<ChunkPos> colliderChunks = new HashSet<ChunkPos>(); // Chunks that have colliders
    private Queue<ChunkPos> colliderQueue = new Queue<ChunkPos>(); // Built chunks that entered the area, nearest first

    // Amount of jobs of each kind running at the same time (see CalculateJobSlots)
    private int drawSlotCount;
    private int updateSlotCount;
    private int lightSlotCount;

    // Chunks that were requested to build while already building, and which kind of build they need
    private Dictionary<ChunkPos, byte> deferredBuilds = new Dictionary<ChunkPos, byte>();

    // Keeps the player near the Unity origin (see WorldOrigin)
    private FloatingOrigin floatingOrigin;

    // Voxel Lighting
    private LightingSystem lightingSystem;
    private Dictionary<ChunkPos, byte> awaitingLight = new Dictionary<ChunkPos, byte>(); // Chunks waiting for the light of their neighborhood before building
    private HashSet<ChunkPos> verifyOnUpdate = new HashSet<ChunkPos>(); // Chunks whose next light update also sends light both ways through their borders
    private List<ChunkLightPropagInfo> toCallLightCascade = new List<ChunkLightPropagInfo>();

	// Flags
	public bool WORLD_GENERATED = false; 
    public bool PLAYERSPAWNED = false;
    public bool REQUESTEDCHUNKS = false;
    public bool CONNECTEDTOSERVER = false;
    public bool SENTINFOTOSERVER = false;

    // Timer
    private float unloadAssetsTimer = 0f;
    private float forceUnloadTimer = 0f;

    // Cache Data
    private ChunkPos cachePos = new ChunkPos(0,0,0);
    private Chunk cacheChunk;
    private NetMessage message;
    private List<ChunkPos> cacheAddedChunks = new List<ChunkPos>();
    private List<ChunkPos> cacheRemovedChunks = new List<ChunkPos>();
    private System.Diagnostics.Stopwatch budgetStopwatch = new System.Diagnostics.Stopwatch();

    // Player information
    public ulong playerAccountID = 1;


    void Awake(){
        WorldOrigin.Reset();
        this.floatingOrigin = new FloatingOrigin(this);
        ChunkBuildResources.Prepare();
        CalculateJobSlots();
        CreateBuildSlots();
        this.chunkPool = new ChunkPool(this.rend, ChunkStreaming.GetRadius(World.renderDistance));
        this.visibility = new ChunkVisibility(GetPlayerCamera, GetShadowLight);
        this.animatedObjects = new AnimatedObjectHandler(this);
        this.itemShadows = new ItemShadowRenderer();
        this.enemyBars = new EnemyHealthBars();
        this.projectileVisuals = new ProjectileVisuals(this);
        this.throwAimLine = new ThrowAimLine(this);
        this.playerThrow = new PlayerThrow(this);
        this.slashTrails = new SlashTrailRenderer(this);
        this.firstPersonOverlay = new FirstPersonOverlay(this);
        if(this.hotbarHandler != null){
            this.playerBarsHUD = PlayerBarsHUD.Create(this.hotbarHandler);
            this.hudMessage = HUDMessage.Create(this.hotbarHandler);
            this.skillExpHUD = SkillExpHUD.Create(this.hotbarHandler);
        }
        this.playerDeathHandler = PlayerDeathHandler.Create(this);
        this.gameMenu = GameMenu.Create(this);
        this.foliage = new FoliageRenderer(this, GetPlayerCamera, GetShadowLight);
        // Ambient sounds listen to the Anchors too, so they don't depend on the Particles option
        this.anchors = new AnchorHandler(this);
        RefreshParticles();
        this.lightingSystem = new LightingSystem(this, this.lightSlotCount);
        this.placementPredictor = new PlacementPredictor(this);
        PlayerHotbarHandler.ResetSessionState();

        this.playerCharacter.SetActive(false);
        this.playerCharacter.transform.position = new Vector3(0,-999,0);
        this.mainControllerManager.SetActive(false);
        this.gameUI.SetActive(false);
        this.client = new Client(this);
        HandleClientCommunication();
        this.player.position = new Vector3(0,-999,0);
        this.playerAccountID = Configurations.accountID;
        this.time.SetClient(this.client);
        this.realtimeLightHandler = this.gameObject.AddComponent<RealtimeLightHandler>();
        this.realtimeLightHandler.SetChunkLoader(this);
        this.vfx.SetRealtimeLightHandler(this.realtimeLightHandler);
        SetAudioManager();
        this.sfx.SetAudioManager(this.audioManager);
        this.voxelSounds = new VoxelSoundPlayer(this);
        this.combatSounds = new CombatSoundPlayer(this);
        this.mobSounds = new MobSoundPlayer(this);
        this.itemSounds = new ItemSoundPlayer(this);
        this.footsteps = new FootstepHandler(this);
        this.ambientSounds = new AmbientSoundHandler(this);
        this.playerPositionHandler.SetAudioManager(this.audioManager);
        World.SetGameSceneFlag(true);
        VoxelData.SetChunkProvider(this);
        this.playerModelHandler.BuildModel(PlayerAppearanceData.GetAppearance(), PlayerAppearanceData.GetGender(), true);
        this.playerModelHandler.parent.AddComponent<EntityVoxelLight>().SetChunkLoader(this);
        this.ambientHandler.SetChunkLoader(this);
        // Graphics tab options (shadows, AO, reflections, fog, anti-aliasing, post-processing), saved in config.cfg
        GraphicsSettingsApplier.ApplyQuality(this);
    }

    public Chunk Get(ChunkPos pos){return this.chunks[pos];}
    public bool Contains(ChunkPos pos){return this.chunks.ContainsKey(pos);}

    // Columns where direct sunlight enters the top of a chunk (see LightingSystem)
    public SunExitMask GetSkyFromAbove(ChunkPos pos){
        if(this.lightingSystem == null)
            return pos.y >= Chunk.chunkMaxY ? SunExitMask.ALL : SunExitMask.NONE;

        return this.lightingSystem.GetSkyFromAbove(pos);
    }

    // Both are asked by the FoliageRenderer and the ChunkVisibility every frame
    private Camera GetPlayerCamera(){
        if(this.playerRaycast != null && this.playerRaycast.playerCamera != null)
            return this.playerRaycast.playerCamera;

        return Camera.main;
    }

    private Light GetShadowLight(){
        if(this.ambientHandler == null)
            return null;

        return FoliageRenderer.PickShadowLight(this.ambientHandler.skyDirectionalLight, this.ambientHandler.moonDirectionalLight);
    }

    // The Main Menu shows the biome the player left and their character (see LastSession). Nothing is saved if they never got into the world
    private void SaveLastSession(){
        if(!this.WORLD_GENERATED || this.playerPositionHandler == null)
            return;

        LastSession.Save(this.playerPositionHandler.GetCurrentBiomeCode(), PlayerAppearanceData.GetAppearance(), PlayerAppearanceData.GetGender());
    }

    // The game was closed from inside a world. Leaving it through the menu goes through Cleanup
    void OnApplicationQuit(){
        SaveLastSession();
    }

    public void Cleanup(bool comesFromClient=false){
        SaveLastSession();

        // The container UI is closed before the connection, so it doesn't try to tell the Server. The Server forgets its viewers on disconnect
        if(this.playerInventoryManager != null && this.playerInventoryManager.containerManager != null)
            this.playerInventoryManager.containerManager.Close(notifyServer:false);

        // Leaving with a UI open would otherwise keep the next session in UI mode (camera and clicks locked)
        MainControllerManager.ResetSessionState();

        // The Server is told before the connection is closed
        if(!comesFromClient)
            this.client.Shutdown(notifyServer:true);

        // Server commands of the Admin Console have no world to go to anymore
        ConsoleCommands.SetClient(null);

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        Redirector.SetServerClosure();
        this.mainControllerManager = null;
        this.volume = null;
        this.rend = null;
        this.hotbarHandler = null;
        this.playerBarsHUD = null;
        this.hudMessage = null;
        this.playerDeathHandler = null;
        this.playerModelHandler = null;
        this.time = null;
        this.client = null;
        this.audioManager.Stop(AudioUsecase.MUSIC_CLIP);
        this.audioManager.Destroy();
        this.placementPredictor.Clear();
        DisposeVisibility();
        ClearAllChunks();
        DisposeBuildSlots();
        DisposeChunkPool();
        DisposeAnimatedObjects();
        DisposeLighting();
        DisposeItemShadows();
        DisposeEnemyBars();
        DisposeProjectileVisuals();
        DisposeSlashTrails();
        DisposeVoxelSounds();
        DisposeFirstPersonOverlay();
        DisposeFoliage();
        DisposeParticles();
        WorldOrigin.Reset();

        Destroy(this);
    }

    void OnDestroy(){
        // Also when the session ends without Cleanup (Panic)
        ConsoleCommands.SetClient(null);

        DisposeVisibility();
        DisposeBuildSlots();
        DisposeChunkPool();
        DisposeAnimatedObjects();
        DisposeLighting();
        DisposeItemShadows();
        DisposeEnemyBars();
        DisposeProjectileVisuals();
        DisposeSlashTrails();
        DisposeVoxelSounds();
        DisposeFirstPersonOverlay();
        DisposeFoliage();
        DisposeParticles();

        // Globals outlive the scene, so the menus (character previews) are never fullbright
        Shader.SetGlobalFloat(FULLBRIGHT_ID, 0f);
    }

    // Light calculations are also finished and started at the end of the frame, so more of them run per frame
    // Every message sent during the frame is written to the socket at once
    // Slash trails sample the blades after the animators moved them this frame
    void LateUpdate(){
        if(this.lightingSystem != null && this.REQUESTEDCHUNKS)
            this.lightingSystem.Update();

        if(this.slashTrails != null)
            this.slashTrails.LateUpdate(Time.deltaTime);

        // After the builds of this frame were applied, and the camera and the lights of the sky moved
        if(this.visibility != null && this.hasStreamWindow)
            this.visibility.Update();

        if(this.windStreaks != null && this.WORLD_GENERATED)
            this.windStreaks.LateUpdate(Time.deltaTime);

        if(this.throwAimLine != null && this.WORLD_GENERATED)
            this.throwAimLine.LateUpdate();

        // After the animators moved the hands this frame
        if(this.playerThrow != null && this.client != null && this.WORLD_GENERATED){
            this.playerThrow.LateUpdate();
            this.client.entityHandler.UpdateHeldThrowItems();
        }

        if(this.client != null)
            this.client.Flush();
    }

    private void DisposeVisibility(){
        if(this.visibility == null)
            return;

        this.visibility.Dispose();
        this.visibility = null;
    }

    private void DisposeLighting(){
        if(this.lightingSystem == null)
            return;

        this.lightingSystem.Dispose();
        this.lightingSystem = null;
    }

    // Chunks must be destroyed first, so their Animated Objects release their GPU buffers
    private void DisposeAnimatedObjects(){
        if(this.animatedObjects == null)
            return;

        this.animatedObjects.Dispose();
        this.animatedObjects = null;
    }

    private void DisposeItemShadows(){
        if(this.itemShadows == null)
            return;

        this.itemShadows.Dispose();
        this.itemShadows = null;
    }

    private void DisposeEnemyBars(){
        if(this.enemyBars == null)
            return;

        this.enemyBars.Dispose();
        this.enemyBars = null;
    }

    private void DisposeProjectileVisuals(){
        if(this.throwAimLine != null){
            this.throwAimLine.Dispose();
            this.throwAimLine = null;
        }

        if(this.playerThrow != null){
            this.playerThrow.Dispose();
            this.playerThrow = null;
        }

        if(this.projectileVisuals == null)
            return;

        this.projectileVisuals.Dispose();
        this.projectileVisuals = null;
    }

    private void DisposeVoxelSounds(){
        this.footsteps = null;

        if(this.ambientSounds != null){
            this.ambientSounds.Dispose();
            this.ambientSounds = null;
        }

        if(this.combatSounds != null){
            this.combatSounds.Dispose();
            this.combatSounds = null;
        }

        if(this.mobSounds != null){
            this.mobSounds.Dispose();
            this.mobSounds = null;
        }

        if(this.itemSounds != null){
            this.itemSounds.Dispose();
            this.itemSounds = null;
        }

        if(this.voxelSounds == null)
            return;

        this.voxelSounds.Dispose();
        this.voxelSounds = null;
    }

    private void DisposeSlashTrails(){
        if(this.slashTrails == null)
            return;

        this.slashTrails.Dispose();
        this.slashTrails = null;
    }

    private void DisposeFirstPersonOverlay(){
        if(this.firstPersonOverlay == null)
            return;

        this.firstPersonOverlay.Dispose();
        this.firstPersonOverlay = null;
    }

    // Chunks remove their Foliage when destroyed, so they must be destroyed first
    private void DisposeFoliage(){
        if(this.foliage == null)
            return;

        this.foliage.Dispose();
        this.foliage = null;
    }

    // Creates or removes what the Particles option turns on
    public void RefreshParticles(){
        DisposeEmitters();

        if(Configurations.particlesOn){
            this.particleEmission = new ParticleEmissionHandler(this, this.anchors);
            this.windStreaks = new WindStreakRenderer(this);
        }
    }

    private void DisposeEmitters(){
        if(this.particleEmission != null){
            this.particleEmission.Dispose();
            this.particleEmission = null;
        }

        if(this.windStreaks != null){
            this.windStreaks.Dispose();
            this.windStreaks = null;
        }
    }

    // Chunks tell the AnchorHandler when they're destroyed, so they must be destroyed first
    private void DisposeParticles(){
        DisposeEmitters();

        if(this.anchors != null){
            this.anchors.Dispose();
            this.anchors = null;
        }
    }

    void Update(){
        // If hasn't connected to the server yet
        if(this.CONNECTEDTOSERVER && !this.SENTINFOTOSERVER){
            this.message = new NetMessage(NetCode.SENDCLIENTINFO);
            if(World.isClient)
                this.message.SendClientInfo(this.playerAccountID, World.renderDistance, World.worldSeed, World.worldName);
            else
                this.message.SendClientInfo(this.playerAccountID, World.renderDistance, 0, "a");

            this.client.SetPlayerModelHandler(this.playerModelHandler);
            this.playerInventoryManager.Init();
            this.renderDistance = ChunkStreaming.GetRadius(World.renderDistance);
            this.client.Send(this.message);
            this.SENTINFOTOSERVER = true;

            if(Configurations.DEBUG_MODE)
                RequestServerLogs();
        }
        else if(!this.CONNECTEDTOSERVER){
            HandleClientCommunication();
            return;
        }

        // If client hasn't received player data from server yet 
        if(!this.PLAYERSPAWNED){
            HandleClientCommunication();
        }
        // If has received chunks and needs to load them
        else if(this.PLAYERSPAWNED && !this.REQUESTEDCHUNKS){
            InitConfigurationFunctions();

            // The origin was set around the spawn position when it was received (see Client.SendServerInfo)
            this.player.position = WorldOrigin.ToUnity(playerX, playerY+0.8f, playerZ);
            this.playerCharacter.transform.position = WorldOrigin.ToUnity(playerX, playerY+0.8f, playerZ);

            this.player.eulerAngles = new Vector3(0, playerDirY, 0);
            MouseLook.SetLookDirection(playerDirX);
            
            this.currentChunk = new CastCoord(playerX, playerY, playerZ).GetChunkPos();
            this.playerPositionHandler.Activate();

            this.audioManager.SetPlayerPositionInVoice3DTrack(this.player);

            GetChunks(true);  
            this.REQUESTEDCHUNKS = true;
            HandleClientCommunication();
        }
        else{
            // Once the current chunk is drawn and the player can stand on it
        	if(!WORLD_GENERATED){
                if(HasColliders(this.currentChunk)){
                    HandleClientCommunication();
            		WORLD_GENERATED = true;

                    this.gameUI.SetActive(true);
                    this.playerCharacter.SetActive(true);
                    LoadAudio();
                    this.mainControllerManager.SetActive(true);
                    this.time.SetPlayer(this.playerCharacter);
                    this.client.SetRaycast(this.playerCharacter.GetComponent<PlayerRaycast>());
                    ConsoleCommands.SetClient(this.client);
                    this.client.SetPlayerHotbarHandler(this.hotbarHandler);
                    this.playerPositionHandler.SetChunkLoaderChunkPos();
                    this.playerMovement.Init();
                }
        	}

            // Before anything else reads positions this frame
            this.floatingOrigin.Update();

            MoveEntities();
            HandleClientCommunication();

            // Disconnected while handling messages
            if(this.client == null)
                return;

            // Disconnected by timeout
            if(!RunTimerFunctions())
                return;

            GetChunks(false);

        	UnloadChunk();
            LoadChunk();
            this.lightingSystem.Update();
            FinishBuilds();
            CookColliders();
            this.placementPredictor.Update();
            DrawChunk();
            UpdateChunk();
            this.animatedObjects.Update();
            // After MoveEntities and the floating origin, so shadows use this frame's item positions
            this.itemShadows.Render(this.client.entityHandler.GetDroppedItems());
            // After MoveEntities and the floating origin, so bars sit above this frame's MOB positions
            if(this.enemyBars != null)
                this.enemyBars.Render(this.client.entityHandler, this.playerRaycast.playerCamera);
            if(this.playerThrow != null && this.WORLD_GENERATED)
                this.playerThrow.Update();
            // After the floating origin, so projectiles are placed at this frame's positions
            if(this.projectileVisuals != null)
                this.projectileVisuals.Update(Time.deltaTime);
            // After MoveEntities, so steps are heard at this frame's positions
            if(this.footsteps != null)
                this.footsteps.Update(Time.deltaTime);
            // Before the ambient sounds and the particles, which read them
            if(this.anchors != null)
                this.anchors.Update();
            // After the floating origin, so its sources are placed around this frame's listener
            if(this.ambientSounds != null && this.WORLD_GENERATED)
                this.ambientSounds.Update(Time.deltaTime);
            // After the floating origin and the builds applied this frame
            this.foliage.Render();
            // After the floating origin, so particles spawn at this frame's positions
            if(this.particleEmission != null)
                this.particleEmission.Update();
            JobHandle.ScheduleBatchedJobs();
            ResyncStream();
            SendChunkAck();
        }
    }

    /*
    Registered Events (in real time, so they don't depend on the framerate):

    Connection checks:  every frame (time-based heartbeat and timeout)
    UnloadUnityObjects: CLIENT_UNLOAD_ASSETS_INTERVAL_SECONDS
    ForceUnload:        CLIENT_FORCE_UNLOAD_INTERVAL_SECONDS

    Returns false if the Client was disconnected
    */
    private bool RunTimerFunctions(){
        if(!this.client.CheckConnection())
            return false;

        this.unloadAssetsTimer += Time.unscaledDeltaTime;
        this.forceUnloadTimer += Time.unscaledDeltaTime;

        // Timers are reset instead of decreased, so a long frame never runs an event twice in a row

        // Garbage Collect Unity Assets
        if(this.unloadAssetsTimer >= Constants.CLIENT_UNLOAD_ASSETS_INTERVAL_SECONDS){
            this.unloadAssetsTimer = 0f;
            Resources.UnloadUnusedAssets();
        }

        // Remove Loaded Chunks outside render distance
        if(this.forceUnloadTimer >= Constants.CLIENT_FORCE_UNLOAD_INTERVAL_SECONDS){
            this.forceUnloadTimer = 0f;
            ForceUnload();
        }

        return true;
    }

    public void InitConfigurationFunctions(){
        // A global reaches every voxel, entity and particle shader at once, and never changes the material assets
        Shader.SetGlobalFloat(FULLBRIGHT_ID, Configurations.GetFullbright());
    }

    // The local Server sends its logs to the Admin Console. Multiplayer servers never do
    public void RequestServerLogs(){
        if(World.isClient && this.client != null)
            this.client.Send(new NetMessage(NetCode.REQUESTSERVERLOGS));
    }

    // Render Distance changed while playing. GetChunks then loads or unloads only the chunks around the edge, and tells the Server
    public void RefreshRenderDistance(){
        this.renderDistance = ChunkStreaming.GetRadius(World.renderDistance);
        this.chunkPool.SetRadius(this.renderDistance);
        this.lightingSystem.SetEdgeLimit(World.renderDistance);
        this.drawPriorityQueue.SetEdgeLimit(World.renderDistance);
        this.updatePriorityQueue.SetEdgeLimit(World.renderDistance);
        this.updateNoLightPriorityQueue.SetEdgeLimit(World.renderDistance);
    }

    // Moves all entities with SmoothMovement
    private void MoveEntities(){
        this.client.MoveEntities();
    }

    
    // Handles communication received from Server
    private void HandleClientCommunication(){
        if(this.client == null)
            return;

        if(this.client.HasConnectionFailed()){
            this.client.Panic();
            return;
        }

        // Messages that arrive while handling these are left for the next frame
        int queueCount = this.client.queue.Count;
        NetMessage received;

        for(int i=0; i < queueCount; i++){
            // A DISCONNECT message cleans up the client
            if(this.client == null)
                return;
            if(!this.client.queue.TryDequeue(out received))
                return;

            this.client.HandleReceivedMessage(received);
        }
    }

    // Erases loaded chunks dictionary
    private void ClearAllChunks(){
        // Running lighting reads chunk data, so it must stop first
        if(this.lightingSystem != null)
            this.lightingSystem.Clear();

        this.awaitingLight.Clear();
        this.verifyOnUpdate.Clear();

    	foreach(ChunkPos item in chunks.Keys){
    		chunks[item].Destroy();
            vfx.RemoveChunk(item);
            sfx.RemoveChunkSFX(item);
    	}

        chunks.Clear();
        this.deferredBuilds.Clear();
        this.colliderChunks.Clear();
        this.colliderQueue.Clear();
    }

    // Check if the chunkpos in a given (x,z) position is loaded and drawn
    private bool CheckChunkDrawn(float x, float z, float y){
        this.cachePos = new ChunkPos(Mathf.FloorToInt((x+0.5f)/Chunk.chunkWidth), Mathf.FloorToInt((z+0.5f)/Chunk.chunkWidth), Mathf.FloorToInt(y/Chunk.chunkDepth));
    
        if(this.chunks.ContainsKey(this.cachePos)){
            return this.chunks[this.cachePos].drawMain;
        }
        return false;
    }

    // Checks if all 8 chunks around this one exists
    public bool CanBeDrawn(ChunkPos pos){
        ChunkPos aux;

        aux = new ChunkPos(pos.x-1, pos.z, pos.y);
        if(!this.chunks.ContainsKey(aux)){
            return false;
        }
        aux = new ChunkPos(pos.x+1, pos.z, pos.y);
        if(!this.chunks.ContainsKey(aux)){
            return false;
        }
        aux = new ChunkPos(pos.x, pos.z-1, pos.y);
        if(!this.chunks.ContainsKey(aux)){
            return false;
        }
        aux = new ChunkPos(pos.x, pos.z+1, pos.y);
        if(!this.chunks.ContainsKey(aux)){
            return false;
        }
        aux = new ChunkPos(pos.x-1, pos.z-1, pos.y);
        if(!this.chunks.ContainsKey(aux)){
            return false;
        }
        aux = new ChunkPos(pos.x-1, pos.z+1, pos.y);
        if(!this.chunks.ContainsKey(aux)){
            return false;
        }
        aux = new ChunkPos(pos.x+1, pos.z-1, pos.y);
        if(!this.chunks.ContainsKey(aux)){
            return false;
        }
        aux = new ChunkPos(pos.x+1, pos.z+1, pos.y);
        if(!this.chunks.ContainsKey(aux)){
            return false;
        }

        return true;
    }

    // Adds chunk to Update queue
    // verify makes its light update also send light both ways through its borders. It's used for changes made after the neighbors were drawn,
    // and not by the light propagation itself, which would make chunks update each other endlessly
    public void AddToUpdate(ChunkPos pos, bool noLight=false, bool verify=true){
        if(!noLight){
            updatePriorityQueue.Add(pos);

            if(verify)
                this.verifyOnUpdate.Add(pos);
        }
        else
            updateNoLightPriorityQueue.Add(pos);
    }

    // Receives chunk data from the Server. Data of a chunk that wasn't loaded yet is replaced by the newest
    // The data is a pooled network buffer, given back once it's loaded or discarded
    public void EnqueueChunkData(ChunkPos pos, byte[] data, bool streamed){
        PendingChunkData pending;

        if(streamed)
            this.lastStreamReceiveTime = Time.unscaledTime;

        if(this.toLoad.TryGetValue(pos, out pending)){
            NetBufferPool.Return(pending.data);
            pending.data = data;

            if(streamed)
                pending.streamCount++;

            this.toLoad[pos] = pending;
            return;
        }

        this.toLoad.Add(pos, new PendingChunkData(data, streamed ? 1 : 0));
        this.toLoadOrder.Enqueue(pos);
    }

    // Loads received chunks into the ChunkLoader until the frame budget is spent (at least one per frame)
    private void LoadChunk(){
        if(!this.hasStreamWindow)
            return;

        long budget = GetBudgetTicks(Constants.CLIENT_CHUNK_LOAD_BUDGET_MS);
        bool loadedAny = false;
        ChunkPos pos;
        PendingChunkData pending;

        this.budgetStopwatch.Restart();

        while(this.toLoadOrder.Count > 0){
            if(loadedAny && this.budgetStopwatch.ElapsedTicks >= budget)
                break;

            pos = this.toLoadOrder.Dequeue();

            // Already discarded
            if(!this.toLoad.TryGetValue(pos, out pending))
                continue;

            this.toLoad.Remove(pos);
            this.pendingChunkAcks += pending.streamCount;

            // Left the StreamWindow while waiting to be loaded
            if(!this.streamWindow.Contains(pos)){
                NetBufferPool.Return(pending.data);
                continue;
            }

            LoadChunkData(pos, pending.data);
            NetBufferPool.Return(pending.data);
            loadedAny = true;
        }
    }

    // Decompresses a chunk received from the Server and schedules its drawing
    private void LoadChunkData(ChunkPos cp, byte[] data){
        bool chunkOverwrite = true;
        int dataPos = NetMessage.CHUNK_HEADER_SIZE;
        int blockDataSize, hpDataSize, stateDataSize, deflatedSize;
        byte[] chunkData = data;
        Chunk chunk;

        NetMessage.ReadChunkSizes(data, out blockDataSize, out hpDataSize, out stateDataSize, out deflatedSize);

        if(deflatedSize > 0){
            this.chunkInflater.Inflate(data, dataPos, deflatedSize, ref this.inflatedChunk, blockDataSize + hpDataSize + stateDataSize);
            chunkData = this.inflatedChunk;
            dataPos = 0;
        }

        if(!this.chunks.TryGetValue(cp, out chunk)){
            chunk = new Chunk(cp, this.rend, this, this.chunkPool);
            chunk.biome = data[10];
            this.chunks.Add(cp, chunk);
            chunkOverwrite = false;
        }

        Compression.DecompressChunk(chunk, chunkData, dataPos, dataPos+blockDataSize, dataPos+blockDataSize+hpDataSize, false);

        // Animated Objects are referenced by their in-chunk position, so they're registered as soon as the voxels exist
        this.animatedObjects.OnChunkLoaded(chunk);
        if(this.anchors != null)
            this.anchors.OnChunkLoaded(chunk);

        if(this.vfx.data.ContainsKey(cp))
            this.vfx.RemoveChunk(cp);
            
        this.vfx.NewChunk(cp);

        // VFX, SFX and realtime lights of this chunk are only (re)created by its load events
        chunk.RequestLoadEvents();

        // If is an overwrite of an existing chunk, calculate Heightmap and rendermap again
        if(chunkOverwrite){
            chunk.data.CalculateHeightMap();
        }

        // Light is calculated in worker threads. The chunk below is calculated again if the sunlight leaving this one changed
        this.lightingSystem.Enqueue(cp);

        CancelUnload(cp);

        RequestDraw(cp);

        // Neighbors that were missing this chunk may be drawn now
        if(!chunkOverwrite)
            WakeNeighbors(cp);
    }

    // Unloads chunks that left the StreamWindow until the frame budget is spent (at least one per frame)
    // The Server unloads them on its side when it receives the new StreamWindow
    private void UnloadChunk(){
        long budget = GetBudgetTicks(Constants.CLIENT_CHUNK_UNLOAD_BUDGET_MS);
        bool unloadedAny = false;
        ChunkPos pos;

        this.budgetStopwatch.Restart();

        while(this.toUnloadOrder.Count > 0){
            if(unloadedAny && this.budgetStopwatch.ElapsedTicks >= budget)
                break;

            pos = this.toUnloadOrder.Dequeue();

            // Cancelled
            if(!this.toUnload.Remove(pos))
                continue;
            if(!this.chunks.ContainsKey(pos))
                continue;
            if(this.hasStreamWindow && this.streamWindow.Contains(pos))
                continue;

            this.visibility.OnChunkRemoved(this.chunks[pos]);
            this.chunks[pos].Destroy();
            this.vfx.RemoveChunk(pos);
            this.sfx.RemoveChunkSFX(pos);

            this.chunks.Remove(pos);
            this.awaitingNeighbors.Remove(pos);
            this.deferredBuilds.Remove(pos);
            this.colliderChunks.Remove(pos);
            this.awaitingLight.Remove(pos);
            this.verifyOnUpdate.Remove(pos);
            this.lightingSystem.Cancel(pos);
            this.drawPriorityQueue.Remove(pos);
            this.updatePriorityQueue.Remove(pos);
            this.updateNoLightPriorityQueue.Remove(pos);

            unloadedAny = true;
        }
    }

    private void ScheduleUnload(ChunkPos pos){
        if(this.toUnload.Add(pos))
            this.toUnloadOrder.Enqueue(pos);
    }

    private void CancelUnload(ChunkPos pos){
        this.toUnload.Remove(pos);
    }

    // Queues a chunk to be drawn if all its neighbors are loaded, otherwise waits for them
    private void RequestDraw(ChunkPos pos){
        if(!this.chunks.ContainsKey(pos))
            return;

        if(CanBeDrawn(pos))
            this.drawPriorityQueue.Add(pos);
        else
            MarkAwaiting(pos, BUILD_DRAW);
    }

    private void MarkAwaiting(ChunkPos pos, byte flag){
        byte flags;

        this.awaitingNeighbors.TryGetValue(pos, out flags);
        this.awaitingNeighbors[pos] = (byte)(flags | flag);
    }

    // Re-queues the builds of the neighbors of a freshly loaded chunk that were waiting for it
    private void WakeNeighbors(ChunkPos pos){
        for(int x=-1; x <= 1; x++){
            for(int z=-1; z <= 1; z++){
                if(x == 0 && z == 0)
                    continue;

                WakeAwaiting(new ChunkPos(pos.x+x, pos.z+z, pos.y));
            }
        }
    }

    private void WakeAwaiting(ChunkPos pos){
        byte flags;

        if(!this.awaitingNeighbors.TryGetValue(pos, out flags))
            return;

        if(!this.chunks.ContainsKey(pos)){
            this.awaitingNeighbors.Remove(pos);
            return;
        }

        if(!CanBeDrawn(pos))
            return;

        this.awaitingNeighbors.Remove(pos);

        if((flags & BUILD_DRAW) != 0)
            this.drawPriorityQueue.Add(pos);
        if((flags & BUILD_UPDATE) != 0)
            this.updatePriorityQueue.Add(pos);
        if((flags & BUILD_UPDATE_NOLIGHT) != 0)
            this.updateNoLightPriorityQueue.Add(pos);
    }

    // Pops chunks until one that can be built is found. Chunks missing neighbors wait for them instead of going back to the queue
    private bool PopBuildable(ChunkPriorityQueue queue, byte flag, out ChunkPos pos){
        while(queue.GetSize() > 0){
            pos = queue.Pop();

            if(!this.chunks.ContainsKey(pos))
                continue;

            if(!CanBeDrawn(pos)){
                MarkAwaiting(pos, flag);
                continue;
            }

            if(this.chunks[pos].IsBuilding()){
                MarkDeferred(pos, flag);
                continue;
            }

            return true;
        }

        pos = default(ChunkPos);
        return false;
    }

    private void MarkDeferred(ChunkPos pos, byte flag){
        byte flags;

        this.deferredBuilds.TryGetValue(pos, out flags);
        this.deferredBuilds[pos] = (byte)(flags | flag);
    }

    // Re-queues the builds requested for a chunk while it was building
    private void WakeDeferred(ChunkPos pos){
        byte flags;

        if(!this.deferredBuilds.TryGetValue(pos, out flags))
            return;

        this.deferredBuilds.Remove(pos);

        if(!this.chunks.ContainsKey(pos))
            return;

        if((flags & BUILD_DRAW) != 0)
            this.drawPriorityQueue.Add(pos);
        if((flags & BUILD_UPDATE) != 0)
            this.updatePriorityQueue.Add(pos);
        if((flags & BUILD_UPDATE_NOLIGHT) != 0)
            this.updateNoLightPriorityQueue.Add(pos);
    }

    /*
    Limits the jobs running at the same time to the job workers Unity created for this process, which follow the cores it can use.
    More jobs than workers only compete for them, making the main thread wait longer whenever it needs a job finished.
    Every kind keeps at least one slot, and the Constants are the maximum of each kind
    */
    private void CalculateJobSlots(){
        int workers = Mathf.Max(1, JobsUtility.JobWorkerCount);

        this.updateSlotCount = Mathf.Clamp(workers/4, 1, Constants.CLIENT_UPDATE_BUILD_SLOTS);
        this.drawSlotCount = Mathf.Clamp(workers/4, 1, Constants.CLIENT_DRAW_BUILD_SLOTS);
        this.lightSlotCount = Mathf.Clamp(workers - this.updateSlotCount - this.drawSlotCount, 1, Constants.CLIENT_LIGHT_SLOTS);
    }

    private void CreateBuildSlots(){
        this.drawSlots = new ChunkBuildSlot[this.drawSlotCount];
        this.updateSlots = new ChunkBuildSlot[this.updateSlotCount];

        for(int i=0; i < this.drawSlots.Length; i++)
            this.drawSlots[i] = new ChunkBuildSlot();
        for(int i=0; i < this.updateSlots.Length; i++)
            this.updateSlots[i] = new ChunkBuildSlot();

        this.colliderSlots = new ColliderBakeSlot[Constants.CLIENT_COLLIDER_BAKE_SLOTS];

        for(int i=0; i < this.colliderSlots.Length; i++)
            this.colliderSlots[i] = new ColliderBakeSlot();
    }

    // Waits for running builds and frees the native memory of the build slots
    private void DisposeBuildSlots(){
        DisposeBuildSlots(this.drawSlots);
        DisposeBuildSlots(this.updateSlots);

        this.drawSlots = null;
        this.updateSlots = null;

        if(this.colliderSlots == null)
            return;

        for(int i=0; i < this.colliderSlots.Length; i++)
            this.colliderSlots[i].Dispose();

        this.colliderSlots = null;
    }

    // Chunks return their bodies when destroyed, so they must be destroyed first
    private void DisposeChunkPool(){
        if(this.chunkPool == null)
            return;

        this.chunkPool.Dispose();
        this.chunkPool = null;
    }

    private void DisposeBuildSlots(ChunkBuildSlot[] slots){
        if(slots == null)
            return;

        for(int i=0; i < slots.Length; i++)
            slots[i].Dispose();
    }

    /*
    Schedules the mesh building of new chunks
        Chunks wait until the light of their neighborhood is calculated (in worker threads)
        Then their light propagation with their neighbors is verified and applied before building
    */
    private void DrawChunk(){
        long budget = GetBudgetTicks(Constants.CLIENT_DRAW_START_BUDGET_MS);
        bool startedAny = false;
        ChunkPos pos;

        this.budgetStopwatch.Restart();

        for(int i=0; i < this.drawSlots.Length; i++){
            if(this.drawPriorityQueue.GetSize() == 0)
                break;
            // The light checks of each chunk run in the main thread
            if(startedAny && this.budgetStopwatch.ElapsedTicks >= budget)
                break;
            if(!this.drawSlots[i].IsFree())
                continue;

            while(PopBuildable(this.drawPriorityQueue, BUILD_DRAW, out pos)){
                if(!IsNeighborhoodLit(pos)){
                    MarkAwaitingLight(pos, BUILD_DRAW);
                    continue;
                }

                this.chunks[pos].data.VerifyPropagation(this);
                CheckLightPropagation(pos);

                ScheduleBuild(this.drawSlots[i], this.chunks[pos], isDraw:true);
                startedAny = true;
                break;
            }
        }
    }

    // True if the light of a chunk, its horizontal neighbors and its loaded vertical neighbors is calculated
    private bool IsNeighborhoodLit(ChunkPos pos){
        ChunkPos vertical;

        for(int x=-1; x <= 1; x++){
            for(int z=-1; z <= 1; z++){
                if(!this.lightingSystem.IsLit(new ChunkPos(pos.x+x, pos.z+z, pos.y)))
                    return false;
            }
        }

        vertical = new ChunkPos(pos.x, pos.z, pos.y+1);
        if(this.chunks.ContainsKey(vertical) && !this.lightingSystem.IsLit(vertical))
            return false;

        vertical = new ChunkPos(pos.x, pos.z, pos.y-1);
        if(this.chunks.ContainsKey(vertical) && !this.lightingSystem.IsLit(vertical))
            return false;

        return true;
    }

    private void MarkAwaitingLight(ChunkPos pos, byte flag){
        byte flags;

        this.awaitingLight.TryGetValue(pos, out flags);
        this.awaitingLight[pos] = (byte)(flags | flag);
    }

    // Called by the LightingSystem when the light of a chunk is calculated. Chunks waiting for it to build may build now
    public void OnLightReady(ChunkPos pos){
        RebuildChangedBorders(pos);

        if(this.awaitingLight.Count == 0)
            return;

        for(int x=-1; x <= 1; x++){
            for(int z=-1; z <= 1; z++){
                WakeAwaitingLight(new ChunkPos(pos.x+x, pos.z+z, pos.y));
            }
        }

        WakeAwaitingLight(new ChunkPos(pos.x, pos.z, pos.y+1));
        WakeAwaitingLight(new ChunkPos(pos.x, pos.z, pos.y-1));
    }

    /*
    Faces take their light from the voxel in front of them, which can be in the next chunk. So once a chunk's light is calculated,
    the neighbors that copied a part of its border light that changed are rebuilt (without light). LightPropagation already updates
    a neighbor that light reaches, but not one whose faces lost the light in front of them, like a ceiling over a tunnel that went dark
    */
    private void RebuildChangedBorders(ChunkPos pos){
        Chunk chunk, neighbor;
        ChunkPos neighborPos;
        int3 offset;
        int changed;

        if(!this.chunks.TryGetValue(pos, out chunk))
            return;

        changed = chunk.UpdateBorderLight();

        if(changed == 0)
            return;

        for(int i=0; i < ChunkBorderLight.NEIGHBORS.Length; i++){
            if((changed & (1 << i)) == 0)
                continue;

            offset = ChunkBorderLight.NEIGHBORS[i];
            neighborPos = new ChunkPos(pos.x+offset.x, pos.z+offset.z, pos.y+offset.y);

            if(!this.chunks.TryGetValue(neighborPos, out neighbor))
                continue;
            // Chunks never built copy the new light in their first build
            if(!neighbor.drawMain && !neighbor.IsBuilding())
                continue;
            if(this.updatePriorityQueue.Contains(neighborPos) || this.updateNoLightPriorityQueue.Contains(neighborPos))
                continue;

            AddToUpdate(neighborPos, noLight:true);
        }
    }

    private void WakeAwaitingLight(ChunkPos pos){
        byte flags;

        if(!this.awaitingLight.TryGetValue(pos, out flags))
            return;

        if(!this.chunks.ContainsKey(pos)){
            this.awaitingLight.Remove(pos);
            return;
        }

        if(!IsNeighborhoodLit(pos))
            return;

        this.awaitingLight.Remove(pos);

        if((flags & BUILD_DRAW) != 0)
            this.drawPriorityQueue.Add(pos);
        if((flags & BUILD_UPDATE) != 0)
            this.updatePriorityQueue.Add(pos);
        if((flags & BUILD_UPDATE_NOLIGHT) != 0)
            this.updateNoLightPriorityQueue.Add(pos);
    }

    // Schedules the mesh rebuilding of changed chunks
    private void UpdateChunk(){
        bool lightUpdate = false;
        bool withLight;
        ChunkPos pos;

        for(int i=0; i < this.updateSlots.Length; i++){
            if(this.updatePriorityQueue.GetSize() + this.updateNoLightPriorityQueue.GetSize() == 0)
                break;
            if(!this.updateSlots[i].IsFree())
                continue;

            // Only one update with light is preferred per frame, the others go to updates without light
            if(!PopUpdate(!lightUpdate, out pos, out withLight))
                break;

            // Updates come from changes the player sees, so their light is calculated right away
            if(withLight){
                this.lightingSystem.RecalcNow(pos);

                if(this.verifyOnUpdate.Remove(pos))
                    VerifyLightBothWays(pos);

                CheckLightPropagation(pos);
                lightUpdate = true;
            }

            ScheduleBuild(this.updateSlots[i], this.chunks[pos], isDraw:false);
        }
    }

    private bool PopUpdate(bool preferLight, out ChunkPos pos, out bool withLight){
        if(preferLight){
            withLight = true;

            if(PopBuildable(this.updatePriorityQueue, BUILD_UPDATE, out pos))
                return true;

            withLight = false;
            return PopBuildable(this.updateNoLightPriorityQueue, BUILD_UPDATE_NOLIGHT, out pos);
        }

        withLight = false;

        if(PopBuildable(this.updateNoLightPriorityQueue, BUILD_UPDATE_NOLIGHT, out pos))
            return true;

        withLight = true;
        return PopBuildable(this.updatePriorityQueue, BUILD_UPDATE, out pos);
    }

    // Draw builds always send load events. Update builds also send them while a load request is pending
    private void ScheduleBuild(ChunkBuildSlot slot, Chunk chunk, bool isDraw){
        int requestedLoad = chunk.GetRequestedLoadVersion();
        bool load = isDraw || requestedLoad != chunk.GetSentLoadVersion();
        ChunkPos pos = chunk.pos;

        // The build snapshot reads the light of the chunk and its neighbors
        for(int y=-1; y <= 1; y++){
            for(int x=-1; x <= 1; x++){
                for(int z=-1; z <= 1; z++){
                    this.lightingSystem.EnsureLit(new ChunkPos(pos.x+x, pos.z+z, pos.y+y));
                }
            }
        }

        slot.Schedule(chunk, this, load, requestedLoad);
    }

    // Applies finished builds until the frame budget is spent (at least one per frame) and swaps cooked colliders
    private void FinishBuilds(){
        long budget = GetBudgetTicks(Constants.CLIENT_DRAW_FINISH_BUDGET_MS);
        bool appliedAny = false;

        this.budgetStopwatch.Restart();

        // Updates first, since they come from changes the player can see
        FinishBuilds(this.updateSlots, budget, ref appliedAny);
        FinishBuilds(this.drawSlots, budget, ref appliedAny);
    }

    private void FinishBuilds(ChunkBuildSlot[] slots, long budget, ref bool appliedAny){
        ChunkBuildSlot slot;
        Chunk chunk;

        for(int i=0; i < slots.Length; i++){
            slot = slots[i];

            if(slot.IsBakeDone()){
                chunk = slot.GetChunk();
                slot.FinishBake();
                this.colliderChunks.Add(chunk.pos);
                chunk.drawMain = true;
                WakeDeferred(chunk.pos);
                continue;
            }

            if(!slot.IsBuildDone())
                continue;
            if(appliedAny && this.budgetStopwatch.ElapsedTicks >= budget)
                continue;

            chunk = slot.GetChunk();
            slot.ApplyMeshes(NeedsColliders(chunk));
            this.visibility.OnChunkBuilt(chunk);
            RebuildStaleVerticalNeighbors(chunk.pos);

            if(slot.IsLoadBuild())
                chunk.SendLoadEvents(slot.GetLoadCoords(), slot.GetLoadVersion());

            if(this.WORLD_GENERATED)
                this.vfx.UpdateLights(chunk.pos);

            appliedAny = true;

            // Far from the player, so there are no colliders to wait for
            if(slot.IsFree()){
                this.colliderChunks.Remove(chunk.pos);
                chunk.drawMain = true;
                WakeDeferred(chunk.pos);
            }
        }
    }

    /*
    Only the chunks around the player's chunk have colliders. Nothing in the client collides with the others: the player, what they point at, the death
    camera and the rain around them are all well inside CLIENT_COLLIDER_RADIUS. Entities are moved by the Server, which has no colliders
    */
    private bool NeedsColliders(Chunk chunk){
        return IsInColliderRadius(chunk.pos, chunk.HasColliders() ? Constants.CLIENT_COLLIDER_KEEP_RADIUS : Constants.CLIENT_COLLIDER_RADIUS);
    }

    private bool IsInColliderRadius(ChunkPos pos, int radius){
        return Mathf.Abs(pos.x - this.colliderCenter.x) <= radius && Mathf.Abs(pos.z - this.colliderCenter.z) <= radius;
    }

    /*
    The player is in another chunk: chunks left behind lose their colliders, and built ones that are now close are queued to get theirs, nearest first.
    Chunks that are still building aren't queued, since builds check the area once they end (see FinishBuilds)
    */
    private void MoveColliderArea(ChunkPos center){
        ChunkPos pos;
        Chunk chunk;

        this.colliderCenter = center;
        this.colliderQueue.Clear();
        this.cacheRemovedChunks.Clear();

        foreach(ChunkPos owner in this.colliderChunks){
            if(IsInColliderRadius(owner, Constants.CLIENT_COLLIDER_KEEP_RADIUS))
                continue;

            // Chunks being cooked are checked again the next time the player changes chunk
            if(this.chunks.TryGetValue(owner, out chunk)){
                if(chunk.IsCooking())
                    continue;

                chunk.ReleaseColliders();
            }

            this.cacheRemovedChunks.Add(owner);
        }

        for(int i=0; i < this.cacheRemovedChunks.Count; i++)
            this.colliderChunks.Remove(this.cacheRemovedChunks[i]);

        this.cacheRemovedChunks.Clear();

        for(int ring=0; ring <= Constants.CLIENT_COLLIDER_RADIUS; ring++){
            for(int x=-ring; x <= ring; x++){
                for(int z=-ring; z <= ring; z++){
                    if(Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) != ring)
                        continue;

                    for(int y=0; y <= Chunk.chunkMaxY; y++){
                        pos = new ChunkPos(center.x+x, center.z+z, y);

                        if(this.chunks.TryGetValue(pos, out chunk) && chunk.HasDeferredColliders())
                            this.colliderQueue.Enqueue(pos);
                    }
                }
            }
        }
    }

    // Cooks the colliders of the queued chunks in worker threads. Cooked ones are swapped in first
    private void CookColliders(){
        ColliderBakeSlot slot;
        ChunkPos pos;
        Chunk chunk;

        for(int i=0; i < this.colliderSlots.Length; i++){
            slot = this.colliderSlots[i];

            if(slot.IsDone()){
                chunk = slot.GetChunk();
                slot.Finish();
                this.colliderChunks.Add(chunk.pos);
                WakeDeferred(chunk.pos);
            }

            while(slot.IsFree() && this.colliderQueue.Count > 0){
                pos = this.colliderQueue.Dequeue();

                // Unloaded, or a build took over and cooks them itself
                if(!this.chunks.TryGetValue(pos, out chunk) || !chunk.HasDeferredColliders() || chunk.IsBuilding())
                    continue;

                slot.Schedule(chunk);
            }
        }
    }

    /*
    Vertical neighbors built before this chunk could be part of their snapshot have no faces on their shared border.
    They are rebuilt once this chunk is built, since by then it's lit and drawable, so their new snapshot includes it
    */
    private void RebuildStaleVerticalNeighbors(ChunkPos pos){
        RebuildIfStale(new ChunkPos(pos.x, pos.z, pos.y+1), -1);
        RebuildIfStale(new ChunkPos(pos.x, pos.z, pos.y-1), 1);
    }

    // direction is the side of the neighbor that faces the chunk that was built
    private void RebuildIfStale(ChunkPos neighbor, int direction){
        Chunk chunk;

        if(!this.chunks.TryGetValue(neighbor, out chunk))
            return;

        // Chunks never built will include it in their first snapshot
        if(!chunk.drawMain && !chunk.IsBuilding())
            return;
        if(chunk.HasVerticalSnapshot(direction))
            return;

        // Queued updates take their snapshot later
        if(this.updatePriorityQueue.Contains(neighbor) || this.updateNoLightPriorityQueue.Contains(neighbor))
            return;

        AddToUpdate(neighbor, noLight:true);
    }

    private long GetBudgetTicks(float milliseconds){
        return (long)(milliseconds * System.Diagnostics.Stopwatch.Frequency / 1000f);
    }

    // Checks if neighbor chunks should have light propagated
    // MUST BE USED AFTER THE CalculateLightMap FUNCTION
    // Returns true if should update current chunk and false if not
    public bool CheckLightPropagation(ChunkPos pos, byte flag=255, int recursionDepth=0){
        byte propagationFlag;

        if(recursionDepth >= 5)
            return false;

        if(flag == 255)
            propagationFlag = this.chunks[pos].data.GetPropagationFlag();
        else{
            propagationFlag = flag;
        }

        // None
        if(propagationFlag == 0)
            return false;

        // Light of chunks still being calculated in worker threads is finished first
        this.lightingSystem.EnsureLit(pos);

        // xm
        if((propagationFlag & 1) != 0)
            PropagateBorder(pos, new ChunkPos(pos.x-1, pos.z, pos.y), 0, recursionDepth);
        // xp
        if((propagationFlag & 2) != 0)
            PropagateBorder(pos, new ChunkPos(pos.x+1, pos.z, pos.y), 1, recursionDepth);
        // zm
        if((propagationFlag & 4) != 0)
            PropagateBorder(pos, new ChunkPos(pos.x, pos.z-1, pos.y), 2, recursionDepth);
        // zp
        if((propagationFlag & 8) != 0)
            PropagateBorder(pos, new ChunkPos(pos.x, pos.z+1, pos.y), 3, recursionDepth);
        // ym
        if((propagationFlag & 16) != 0)
            PropagateBorder(pos, new ChunkPos(pos.x, pos.z, pos.y-1), 4, recursionDepth);
        // yp
        if((propagationFlag & 32) != 0)
            PropagateBorder(pos, new ChunkPos(pos.x, pos.z, pos.y+1), 5, recursionDepth);

        // Only the outermost call runs the cascade. Nested calls only add to it
        if(recursionDepth == 0){
            for(int i=0; i < this.toCallLightCascade.Count; i++){
                CheckLightPropagation(this.toCallLightCascade[i]);
            }

            this.toCallLightCascade.Clear();
        }

        return false;
    }

    /*
    Propagates light through the border between a chunk and its neighbor, and updates the chunks whose light changed.
    Vertical borders are always propagated from the upper chunk (border ym of the upper chunk), so the sunlight rules of
    the upper chunk apply no matter which of the two chunks asked for it
    */
    private void PropagateBorder(ChunkPos pos, ChunkPos neighbor, byte borderCode, int recursionDepth){
        ChunkPos first = pos;
        ChunkPos second = neighbor;
        ushort updateCode;

        if(!this.chunks.ContainsKey(neighbor))
            return;

        if(borderCode == 5){
            first = neighbor;
            second = pos;
            borderCode = 4;
        }

        this.lightingSystem.EnsureLit(neighbor);
        updateCode = VoxelData.PropagateLight(this.chunks[first].data, this.chunks[first].metadata, this.chunks[second].data, this.chunks[second].metadata, borderCode);

        if((updateCode & 4) == 4)
            AddToUpdate(second, noLight:false, verify:false);
        if(((updateCode & 7) == 2 || (updateCode & 7) == 3) && (updateCode & 4) != 4)
            AddToUpdate(second, noLight:true);
        if((updateCode & 7) == 1 || (updateCode & 7) == 3)
            AddToUpdate(first, noLight:true);
        if(updateCode >= 8)
            toCallLightCascade.Add(new ChunkLightPropagInfo(neighbor, (byte)(updateCode >> 3), recursionDepth+1));
    }

    // Sends light both ways through every border of a chunk that changed after its neighbors were drawn
    private void VerifyLightBothWays(ChunkPos pos){
        this.lightingSystem.EnsureLit(new ChunkPos(pos.x-1, pos.z, pos.y));
        this.lightingSystem.EnsureLit(new ChunkPos(pos.x+1, pos.z, pos.y));
        this.lightingSystem.EnsureLit(new ChunkPos(pos.x, pos.z-1, pos.y));
        this.lightingSystem.EnsureLit(new ChunkPos(pos.x, pos.z+1, pos.y));
        this.lightingSystem.EnsureLit(new ChunkPos(pos.x, pos.z, pos.y+1));
        this.lightingSystem.EnsureLit(new ChunkPos(pos.x, pos.z, pos.y-1));

        this.chunks[pos].data.VerifyPropagation(this, bidirectional:true);
    }
    private bool CheckLightPropagation(ChunkLightPropagInfo info){
        return CheckLightPropagation(info.pos, info.propagationFlag, info.recursionDepth);
    }


    // Keeps the StreamWindow around the player. Chunks that leave it are unloaded locally and the Server is informed of every change
    // reload=true discards every chunk and starts streaming from scratch
    // Moves the world now if the player is far from the Unity origin (a teleport), instead of at the start of the next frame
    public void RebaseOrigin(){
        this.floatingOrigin.Update();
    }

    // Whether a chunk is loaded, drawn and has its colliders, so the player can stand on it. Only chunks around the player ever do
    public bool HasColliders(ChunkPos pos){
        Chunk chunk;

        return this.chunks.TryGetValue(pos, out chunk) && chunk.HasColliders();
    }

    public void GetChunks(bool reload){
        StreamWindow newWindow = new StreamWindow(this.playerPositionHandler.GetCurrentChunk(), this.playerPositionHandler.GetPlayerVerticalChunk(), this.renderDistance);

    	if(reload){
    		ClearAllChunks();
            DiscardAllPendingChunks();
    		this.toUnload.Clear();
            this.toUnloadOrder.Clear();
            this.awaitingNeighbors.Clear();
            this.drawPriorityQueue.Clear();
            this.updatePriorityQueue.Clear();
            this.updateNoLightPriorityQueue.Clear();

            SetQueuesPosition(newWindow.center);
            SetStreamWindow(newWindow);
	        return;
	    }

        if(newWindow == this.streamWindow)
            return;

        ChunkStreaming.Diff(this.streamWindow, newWindow, this.cacheAddedChunks, this.cacheRemovedChunks);

        for(int i=0; i < this.cacheRemovedChunks.Count; i++){
            if(this.chunks.ContainsKey(this.cacheRemovedChunks[i]))
                ScheduleUnload(this.cacheRemovedChunks[i]);

            DiscardPendingChunk(this.cacheRemovedChunks[i]);
        }

        for(int i=0; i < this.cacheAddedChunks.Count; i++)
            CancelUnload(this.cacheAddedChunks[i]);

        if(newWindow.center != this.streamWindow.center)
            SetQueuesPosition(newWindow.center);

        SetStreamWindow(newWindow);
    }

    private void SetStreamWindow(StreamWindow window){
        this.streamWindow = window;
        this.hasStreamWindow = true;
        this.currentChunk = window.center;
        MoveColliderArea(window.center);
        this.visibility.SetWindow(window, this.chunks);

        // Window changed, so the Server is about to stream again
        this.lastStreamReceiveTime = Time.unscaledTime;
        this.nextResyncTime = 0f;
        this.resyncCursor = 0;
        this.resyncScanned = 0;

        NetMessage message = new NetMessage(NetCode.STREAMCENTER);
        message.StreamCenter(window.center, window.verticalLayer, World.renderDistance);
        this.client.Send(message);
    }

    private void SetQueuesPosition(ChunkPos pos){
        this.lightingSystem.SetPlayerPosition(pos);
        this.drawPriorityQueue.SetPlayerPosition(pos);
        this.updatePriorityQueue.SetPlayerPosition(pos);
        this.updateNoLightPriorityQueue.SetPlayerPosition(pos);
    }

    // Drops received data of a chunk that is no longer wanted. Streamed data still has to be acknowledged
    private void DiscardPendingChunk(ChunkPos pos){
        PendingChunkData pending;

        if(!this.toLoad.TryGetValue(pos, out pending))
            return;

        this.pendingChunkAcks += pending.streamCount;
        this.toLoad.Remove(pos);
        NetBufferPool.Return(pending.data);
    }

    private void DiscardAllPendingChunks(){
        foreach(PendingChunkData pending in this.toLoad.Values){
            this.pendingChunkAcks += pending.streamCount;
            NetBufferPool.Return(pending.data);
        }

        this.toLoad.Clear();
        this.toLoadOrder.Clear();
    }

    // Informs the Server how many streamed chunks were consumed this frame, so it can send more
    private void SendChunkAck(){
        if(this.pendingChunkAcks == 0)
            return;

        NetMessage message = new NetMessage(NetCode.CHUNKACK);
        message.ChunkAck(this.pendingChunkAcks, this.toLoad.Count);
        this.client.Send(message);

        this.pendingChunkAcks = 0;
    }

    // Returns block code of a castcoord
    public ushort GetBlock(CastCoord c, bool errorZero = false){
        if(this.chunks.ContainsKey(c.GetChunkPos())){
            return this.chunks[c.GetChunkPos()].data.GetCell(c.blockX, c.blockY, c.blockZ);
        }
        else{
            if(errorZero)
                return (ushort)0;
            else
                return (ushort)(ushort.MaxValue/2); // Error Code
        }
    }

    // Returns block code of a castcoord
    public ushort GetState(CastCoord c){
        if(this.chunks.ContainsKey(c.GetChunkPos())){
            return this.chunks[c.GetChunkPos()].metadata.GetState(c.blockX, c.blockY, c.blockZ);
        }
        else{
            return (ushort)(ushort.MaxValue/2); // Error Code
        }
    }

    // Returns the voxel light level of a castcoord, or -1 if its chunk is not loaded or its light is still being calculated.
    // Never forces a light calculation, so it is safe to call every frame
    public int GetLight(CastCoord c, bool isNatural=true){
        ChunkPos pos = c.GetChunkPos();

        if(this.lightingSystem == null || !this.chunks.ContainsKey(pos) || !this.lightingSystem.IsLit(pos))
            return -1;

        VoxelData data = this.chunks[pos].data;

        if(data.GetLightMap() == null)
            return -1;

        return data.GetLight(c.blockX, c.blockY, c.blockZ, isNatural);
    }

    // Attaches the AudioManager that has the "DontDestroyOnLoad" flag on
    private void SetAudioManager(){
        this.audioManager = GameObject.Find("AudioManager").GetComponent<AudioManager>();
    }

    /*
    Looks for chunks of the StreamWindow that never arrived (lost or dropped packets) and asks the Server for them
        Only runs once the Server stopped streaming for a while
        Scans a slice of the window per frame, so large Render Distances never cause a single-frame spike
    */
    private void ResyncStream(){
        if(!this.hasStreamWindow)
            return;

        float now = Time.unscaledTime;

        if(now < this.nextResyncTime)
            return;
        if(now - this.lastStreamReceiveTime < Constants.CHUNK_RESYNC_IDLE_SECONDS)
            return;
        if(this.toLoadOrder.Count > 0)
            return;

        int total = this.streamWindow.Count();
        int requests = 0;
        ChunkPos pos;
        NetMessage message;

        for(int i=0; i < Constants.CHUNK_RESYNC_CHECKS_PER_FRAME; i++){
            // Full scan of the window finished
            if(this.resyncScanned >= total){
                this.resyncScanned = 0;
                this.nextResyncTime = now + Constants.CHUNK_RESYNC_INTERVAL_SECONDS;
                break;
            }

            if(this.resyncCursor >= total)
                this.resyncCursor = 0;

            pos = this.streamWindow.GetByIndex(this.resyncCursor);
            this.resyncCursor++;
            this.resyncScanned++;

            if(this.chunks.ContainsKey(pos) || this.toLoad.ContainsKey(pos))
                continue;

            message = new NetMessage(NetCode.REQUESTCHUNKLOAD);
            message.RequestChunkLoad(pos);
            this.client.Send(message);

            requests++;

            if(requests >= Constants.CHUNK_RESYNC_MAX_REQUESTS)
                break;
        }

        // Gives the Server time to answer before asking again
        if(requests > 0)
            this.lastStreamReceiveTime = now;
    }

    // Safety net: schedules the unload of every loaded chunk outside the StreamWindow
    private void ForceUnload(){
        if(!this.hasStreamWindow)
            return;

        foreach(ChunkPos pos in this.chunks.Keys){
            if(!this.streamWindow.Contains(pos))
                ScheduleUnload(pos);
        }
    }

    // Passes the AudioListener from the scene to the Character's Camera
    private void LoadAudio(){
        this.audioListenerObject.transform.parent = this.cam.transform;
        this.audioListenerObject.transform.localPosition = Vector3.zero;
        this.audioListenerObject.transform.localRotation = Quaternion.identity;
        this.audioListenerObject.transform.localScale = Vector3.one;
    }
}


public struct Coord3D{
	public int x;
	public int y;
	public int z;

	public Coord3D(int a, int b, int c){
		this.x = a;
		this.y = b;
		this.z = c;
	}

	public Coord3D(Coord3D coord, int x=0, int y=0, int z=0){
		this.x = coord.x + x;
		this.y = coord.y + y;
		this.z = coord.z + z;
	}

	public float Sum(){
		return this.x + this.y + this.z;
	}

	public override string ToString(){
		return "(" + this.x + ", " + this.y + ", " + this.z + ")";
	}

}


public struct ChunkLightPropagInfo{
    public ChunkPos pos;
    public byte propagationFlag;
    public int recursionDepth;

    public ChunkLightPropagInfo(ChunkPos a, byte flag, int recursionDepth){
        this.pos = a;
        this.propagationFlag = flag;
        this.recursionDepth = recursionDepth;
    }
}


// Chunk data received from the Server that wasn't loaded yet
public struct PendingChunkData{
    public byte[] data;
    public int streamCount; // Amount of streamed copies received, that need to be acknowledged

    public PendingChunkData(byte[] data, int streamCount){
        this.data = data;
        this.streamCount = streamCount;
    }
}
