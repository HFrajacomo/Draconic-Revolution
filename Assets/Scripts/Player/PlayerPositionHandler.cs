using Random = System.Random;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;

public class PlayerPositionHandler : MonoBehaviour
{
    // Unity Reference
    public Transform playerTransform;
    public Transform playerMiddle;
    public Transform cameraTransform;
    public ChunkLoader cl;
    public AudioReverbZone reverb;
    public VoxelLightHandler voxelLightHandler;
    public PlayerSheetController playerSheetController;
    public PlayerMovement playerMovement;

    // Position Stuff
    private CastCoord coord = new CastCoord(false);
    private CastCoord lastCoord = new CastCoord(false);
    private bool hasSentChunk = false;
    private PlayerVoxelLocation playerVoxelLocation = PlayerVoxelLocation.zero;
    private Vector3 BODY_OFFSET = new Vector3(0f, 0.2f, 0f);
    private string currentBiome = "";
    private byte currentBiomeCode = BiomeLoader.DEFAULT_BIOME;
    private string lastBiome = "";

    // Position Sending
    private bool hasSentPosition = false;
    private float sendTimer = 0f;
    private Vector3 lastSentPos = Vector3.zero;
    private float lastSentYaw = 0f;
    private float lastSentPitch = 0f;
    private static readonly float SEND_INTERVAL = TimeOfDay.timeRate;
    private static readonly float SEND_POSITION_EPSILON = 0.001f;
    private static readonly float SEND_ANGLE_EPSILON = 0.1f;

    // Chunk loading variables
    private int verticalChunkLoaded = 0;

    // Audio Stuff
    public AudioManager audioManager;
    private string currentMusic;
    private const int minInterval = 0;
    private const int maxInterval = 2400;
    public int counter = -1;

    // Random Number Generator
    private Random rng = new Random();

    // Geometric reverb of the space around the listener
    private DynamicReverb dynamicReverb;

    public void Awake(){
        this.dynamicReverb = new DynamicReverb(this.reverb, this.cl, this.cameraTransform);
    }

    // Update is called once per frame
    void Update(){
        RenewPositionalInformation();

        if(CheckBiomeChange()){
            StopMusic();
            
            if(GetBiomeMusic()){
                SetCounter();
            }
            else{
                counter = -1;
            }
        }

        if(counter > 0){
            counter--;
        }
        else if(counter == 0){
            PlayMusic();
            counter--;
        }

        this.dynamicReverb.Update();
        SetChunkLoaderChunkPos();
        UpdateVoxelLightPosition();
    }

    // Runs after PlayerMovement has moved the player in the frame
    void LateUpdate(){
        SendPositionIfNeeded();
    }

    // The player got its position in the world, so its chunk is always sent
    public void Activate(){
        this.hasSentChunk = false;
        RenewPositionalInformation();
    }

    public void SetAudioManager(AudioManager manager){this.audioManager = manager;}


    public Transform GetPlayerMiddlePoint(){
        return this.playerMiddle;
    }

    // Keeps ChunkLoader updated with the current ChunkPos
    public void SetChunkLoaderChunkPos(){
        this.cl.currentChunk = coord.GetChunkPos();
    }

    public int GetPlayerVerticalChunk(){
        return this.verticalChunkLoaded;
    }

    public ChunkPos GetCurrentChunk(){
        return coord.GetChunkPos();
    }

    public string GetCurrentBiome(){
        return this.currentBiome;
    }

    public byte GetCurrentBiomeCode(){
        return this.currentBiomeCode;
    }

    // Voxel the camera is in
    public ushort GetHeadVoxel(){
        return this.playerVoxelLocation.head;
    }

    // Probe of the space around the listener. Also tells the ambient sounds how enclosed it is
    public DynamicReverb GetDynamicReverb(){
        return this.dynamicReverb;
    }

    // Where the player aims, in degrees: the yaw of its body and the pitch of its camera (the same angles sent in CLIENTPLAYERPOSITION)
    public float GetAimYaw(){
        return this.playerTransform.eulerAngles.y;
    }

    public float GetAimPitch(){
        return this.cameraTransform.eulerAngles.x;
    }

    // Unity position (see WorldOrigin). Use WorldOrigin.ToCastCoord to get its block
    public Vector3 GetPlayerWorldPosition(){
        return this.playerTransform.position;
    }

    private void UpdateVoxelLightPosition(){
        EntityID id = new EntityID(EntityType.PLAYER, Configurations.accountID);
        if(this.voxelLightHandler.Contains(id)){
            this.voxelLightHandler.UpdatePosition(id, GetPlayerWorldPosition());
        }
    }

    private PlayerVoxelLocation CalculateVoxelLocation(){
        CastCoord head = WorldOrigin.ToCastCoord(cameraTransform.position);
        CastCoord body = WorldOrigin.ToCastCoord(playerTransform.position + BODY_OFFSET);
        CastCoord feet;
        PlayerVoxelLocation newLocation;

        if(this.playerMovement.IsGrounded()){
            feet = WorldOrigin.ToCastCoord(playerTransform.position);
            newLocation = new PlayerVoxelLocation{
                feet = this.cl.GetBlock(feet, errorZero:true),
                body = this.cl.GetBlock(body, errorZero:true),
                head = this.cl.GetBlock(head, errorZero:true)
            };
        }
        // While airborne, the surface last stood on stays as the feet block, so its movement effects (like the inertia of ice) last until landing.
        // Entering a liquid leaves that surface behind
        else{
            newLocation = new PlayerVoxelLocation{
                feet = this.playerVoxelLocation.feet,
                body = this.cl.GetBlock(body, errorZero:true),
                head = this.cl.GetBlock(head, errorZero:true)
            };

            if(VoxelLoader.CheckLiquid(newLocation.body))
                newLocation.feet = 0;
        }

        return newLocation;
    }

    private void ApplyBlockInteraction(PlayerVoxelLocation newLocation){
        if(this.playerVoxelLocation.feet != newLocation.feet){
            if(VoxelLoader.IsBlock(this.playerVoxelLocation.feet))
                VoxelLoader.GetBlock(this.playerVoxelLocation.feet).OnPlayerStepExit(newLocation, this.playerSheetController.GetSheet(), this.cl);
            else
                VoxelLoader.GetObject(this.playerVoxelLocation.feet).OnPlayerStepExit(newLocation, this.playerSheetController.GetSheet(), this.cl);

            if(VoxelLoader.IsBlock(newLocation.feet))
                VoxelLoader.GetBlock(newLocation.feet).OnPlayerStepEnter(newLocation, this.playerSheetController.GetSheet(), this.cl);
            else
                VoxelLoader.GetObject(newLocation.feet).OnPlayerStepEnter(newLocation, this.playerSheetController.GetSheet(), this.cl);
        }

        if(this.playerVoxelLocation.head != newLocation.head){
            if(VoxelLoader.IsBlock(this.playerVoxelLocation.head))
                VoxelLoader.GetBlock(this.playerVoxelLocation.head).OnPlayerHeadExit(newLocation, this.playerSheetController.GetSheet(), this.cl);
            else
                VoxelLoader.GetObject(this.playerVoxelLocation.head).OnPlayerHeadExit(newLocation, this.playerSheetController.GetSheet(), this.cl);
        
            if(VoxelLoader.IsBlock(newLocation.head))
                VoxelLoader.GetBlock(newLocation.head).OnPlayerHeadEnter(newLocation, this.playerSheetController.GetSheet(), this.cl);
            else
                VoxelLoader.GetObject(newLocation.head).OnPlayerHeadEnter(newLocation, this.playerSheetController.GetSheet(), this.cl);
        }

        if(this.playerVoxelLocation.body != newLocation.body){
            if(VoxelLoader.IsBlock(this.playerVoxelLocation.body))
                VoxelLoader.GetBlock(this.playerVoxelLocation.body).OnPlayerBodyExit(newLocation, this.playerSheetController.GetSheet(), this.cl);
            else
                VoxelLoader.GetObject(this.playerVoxelLocation.body).OnPlayerBodyExit(newLocation, this.playerSheetController.GetSheet(), this.cl);
        
            if(VoxelLoader.IsBlock(newLocation.body)){
                VoxelLoader.GetBlock(newLocation.body).OnPlayerBodyEnter(newLocation, this.playerSheetController.GetSheet(), this.cl);
            }
            else
                VoxelLoader.GetObject(newLocation.body).OnPlayerBodyEnter(newLocation, this.playerSheetController.GetSheet(), this.cl);
        }

        this.playerVoxelLocation = newLocation;
    }

    private void RenewPositionalInformation(){
        if(this.cl == null)
            return;
        if(this.cl.client == null)
            return;

        coord = WorldOrigin.ToCastCoord(playerTransform.position);

        ApplyBlockInteraction(CalculateVoxelLocation());

        if(this.currentBiome != "")
            this.lastBiome = this.currentBiome;

        if(cl.Contains(coord.GetChunkPos())){
            this.currentBiomeCode = cl.Get(coord.GetChunkPos()).biome;
            this.currentBiome = BiomeLoader.GetName(this.currentBiomeCode);
        }

        if(coord.blockY <= Constants.CHUNK_LOADING_VERTICAL_CHUNK_DISTANCE)
            this.verticalChunkLoaded = -1;
        else if(coord.blockY >= Chunk.chunkDepth - Constants.CHUNK_LOADING_VERTICAL_CHUNK_DISTANCE)
            this.verticalChunkLoaded = 1;
        else
            this.verticalChunkLoaded = 0;

        // Fix for being near the upper/lower edge of map
        if(coord.chunkY == Chunk.chunkMaxY && this.verticalChunkLoaded == 1)
            this.verticalChunkLoaded = 0;
        if(coord.chunkY == 0 && this.verticalChunkLoaded == -1)
            this.verticalChunkLoaded = 0;

        // Fix for going above/below map limit
        if((playerTransform.position.y + Constants.WORLD_BLOCK_GRID_DISPLACEMENT) >= (Chunk.chunkMaxY+1)*Chunk.chunkDepth || (playerTransform.position.y-Constants.WORLD_BLOCK_GRID_DISPLACEMENT) < 0)
            this.verticalChunkLoaded = 0;


        // If moved from Chunk
        if(!this.hasSentChunk || this.lastCoord.GetChunkPos() != coord.GetChunkPos()){
            NetMessage message = new NetMessage(NetCode.CLIENTCHUNK);
            message.ClientChunk(coord.GetChunkPos());
            this.hasSentChunk = this.cl.client.Send(message);
        }

        if(coord.active)
            this.lastCoord = coord;
    }

    /*
    Sends the player position to the Server in a fixed rate, independent of framerate
        Only sends if the state changed since the last sent one, guaranteeing that the resting pose always reaches the other players
    */
    private void SendPositionIfNeeded(){
        if(this.cl == null || this.cl.client == null)
            return;

        this.sendTimer += Time.unscaledDeltaTime;

        if(this.sendTimer < SEND_INTERVAL)
            return;

        // Keeps cadence without bursting after hitches
        this.sendTimer = Mathf.Min(this.sendTimer - SEND_INTERVAL, SEND_INTERVAL);

        // The Server only knows absolute coordinates. Comparing them keeps an origin shift from triggering a send
        Vector3 pos = WorldOrigin.ToAbsolute(this.playerTransform.position);
        float yaw = this.playerTransform.eulerAngles.y;
        float pitch = this.cameraTransform.eulerAngles.x;

        if(this.hasSentPosition &&
           (pos - this.lastSentPos).sqrMagnitude <= SEND_POSITION_EPSILON*SEND_POSITION_EPSILON &&
           Mathf.Abs(Mathf.DeltaAngle(yaw, this.lastSentYaw)) <= SEND_ANGLE_EPSILON &&
           Mathf.Abs(Mathf.DeltaAngle(pitch, this.lastSentPitch)) <= SEND_ANGLE_EPSILON)
            return;

        NetMessage posMessage = new NetMessage(NetCode.CLIENTPLAYERPOSITION);
        posMessage.ClientPlayerPosition(pos.x, pos.y, pos.z, pitch, yaw, NetMessage.GetTimestamp());
        this.cl.client.Send(posMessage);

        this.hasSentPosition = true;
        this.lastSentPos = pos;
        this.lastSentYaw = yaw;
        this.lastSentPitch = pitch;
    }

    private bool CheckBiomeChange(){return this.currentBiome != this.lastBiome && !CheckEqualMusic(this.currentBiome, this.lastBiome);}

    private bool GetBiomeMusic(){
        this.currentMusic = AudioLoader.GetBiomeMusic(this.currentBiome);

        if(this.currentMusic == "")
            return false;
        return true;
    }

    private bool CheckEqualMusic(string biome1, string biome2){
        return AudioLoader.GetBiomeMusic(biome1) == AudioLoader.GetBiomeMusic(biome2);
    }

    private void PlayMusic(){
        if(this.currentMusic == "")
            return;

        audioManager.Play(this.currentMusic, null, dynamicLevel:MusicDynamicLevel.SOFT);
    }

    private void StopMusic(){audioManager.Stop(AudioUsecase.MUSIC_CLIP, fade:true);}

    private void SetCounter(){this.counter = rng.Next(minInterval, maxInterval);}

    // Checks if something in the given Unity position is within a chunk in render distance
    public bool IsInPlayerRenderDistance(Vector3 position){
        ChunkPos pos = WorldOrigin.ToCastCoord(position).GetChunkPos();
        ChunkPos playerPos = this.coord.GetChunkPos();
        int correctedRenderDistance = World.renderDistance;

        if(!this.cl.Contains(pos))
            return false;
        else if(!this.cl.Get(pos).drawMain)
            return false;

        if(this.cl.Get(pos).drawMain)
            return true;

        return false;
    }

    public bool IsInPlayerRenderDistance(float3 position){
        return IsInPlayerRenderDistance(new Vector3(position.x, position.y, position.z));
    }
}
