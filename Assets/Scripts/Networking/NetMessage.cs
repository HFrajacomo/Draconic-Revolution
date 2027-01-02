using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;

/*
A network message
	Outgoing messages are built in a single static buffer and must be sent right after being built, since sending copies them (main thread only)
	Received messages hold a pooled array (NetBufferPool) that can be bigger than the message, so size must be used instead of data.Length
	A received message without data is the close event of its connection

Message layouts are documented in Game Details/Networking.md
Local voxel coordinates are packed in 2 bytes (NetDecoder.WriteLocalPos), so they must be inside the chunk
*/
public struct NetMessage
{
	public NetCode code;
	public int size;
	private static byte[] buffer = new byte[Chunk.chunkWidth * Chunk.chunkDepth * Chunk.chunkWidth * 7]; // 448KB. Must fit the worst case of a chunk: CHUNK_HEADER_SIZE + 3 * Compression.MAX_COMPRESSED_SIZE
	private byte[] data;
	private NetConnection connection;

	private static bool broadcastReceived = false;
	private static bool broadcastSent = false;
	private static bool broadcastProcessed = false;

	// Constructor of outgoing messages
	public NetMessage(NetCode code){
		this.code = code;
		this.data = null;
		this.connection = null;
		NetMessage.buffer[0] = (byte)code;
		this.size = 1;
	}

	// Constructor of received messages
	public NetMessage(byte[] data, int size, NetConnection connection){
		this.code = (NetCode)data[0];
		this.data = data;
		this.size = size;
		this.connection = connection;
	}

	// Message that informs the owner of a connection that it was closed
	public static NetMessage CloseEvent(NetConnection connection){
		NetMessage message = new NetMessage();
		message.code = NetCode.NONE;
		message.data = null;
		message.size = 0;
		message.connection = connection;
		return message;
	}

	// Local clock in milliseconds used to timestamp entity snapshots. Wraps around safely, receivers only use deltas
	public static uint GetTimestamp(){
		return (uint)((ulong)(Time.unscaledTimeAsDouble * 1000.0) & 0xFFFFFFFF);
	}

	// Gets the buffer of outgoing messages
	public byte[] GetMessage(){
		return NetMessage.buffer;
	}

	// Assigns the current NetCode to the first element of the buffer
	public void Reset(){
		NetMessage.buffer[0] = (byte)this.code;
	}

	public int GetSize(){return this.size;}
	public byte[] GetData(){return this.data;}
	public NetConnection GetConnection(){return this.connection;}
	public bool IsCloseEvent(){return this.data == null;}

	// Broadcasts message to stdout
	public static void Broadcast(NetBroadcast bc, byte netcode, ulong id, int length){
		if(bc == NetBroadcast.RECEIVED){
			if(NetMessage.broadcastReceived)
				Debug.Log("Received: " + (NetCode)netcode + " | " + id + " > " + length);
		}
		else if(bc == NetBroadcast.SENT){
			if(NetMessage.broadcastSent)
				Debug.Log("Sent: " + (NetCode)netcode + " | " + id + " > " + length);
		}
		else if(bc == NetBroadcast.PROCESSED){
			if(NetMessage.broadcastProcessed)
				Debug.Log("Processed: " + (NetCode)netcode + " | " + id + " > " + length);
		}
		else if(bc == NetBroadcast.TEST){
			Debug.Log("TESTING: " + (NetCode)netcode + " | " + id + " > " + length);
		}
	}

	/*
	Connection and World
	*/

	// Client sending initial information to server after connection was accepted
	// {CODE}[AccountID 8][Render 4][Seed 4][worldName (string16)]
	public void SendClientInfo(ulong accountID, int playerRenderDistance, int seed, string worldName){
		if(!World.isClient)
			worldName = "";

		Reset();
		NetDecoder.WriteLong(accountID, NetMessage.buffer, 1);
		NetDecoder.WriteInt(playerRenderDistance, NetMessage.buffer, 9);
		NetDecoder.WriteInt(seed, NetMessage.buffer, 13);
		this.size = 17 + NetDecoder.WriteString16(worldName, NetMessage.buffer, 17);
	}

	// Server sending player character position, the game time and the NetID of the player
	// {CODE}[Pos 12][Dir 12][Day 4][Hour][Minute][NetID 4]
	public void SendServerInfo(float xPos, float yPos, float zPos, float xDir, float yDir, float zDir, uint day, byte hour, byte minute, uint netID){
		Reset();
		NetDecoder.WriteFloat3(xPos, yPos, zPos, NetMessage.buffer, 1);
		NetDecoder.WriteFloat3(xDir, yDir, zDir, NetMessage.buffer, 13);
		NetDecoder.WriteUint(day, NetMessage.buffer, 25);
		NetDecoder.WriteByte(hour, NetMessage.buffer, 29);
		NetDecoder.WriteByte(minute, NetMessage.buffer, 30);
		NetDecoder.WriteUint(netID, NetMessage.buffer, 31);
		this.size = 35;
	}

	// Client asking for a chunk of its StreamWindow that never arrived
	public void RequestChunkLoad(ChunkPos pos){
		Reset();
		NetDecoder.WriteChunkPos(pos, NetMessage.buffer, 1);
		this.size = 10;
	}

	// Client informing the Server of its StreamWindow: where it is, and its Render Distance, which can change while playing
	// {CODE}[ChunkPos][VerticalLayer (sbyte)][RenderDistance 1]
	public void StreamCenter(ChunkPos center, int verticalLayer, int renderDistance){
		Reset();
		NetDecoder.WriteChunkPos(center, NetMessage.buffer, 1);
		NetMessage.buffer[10] = (byte)(sbyte)verticalLayer;
		NetMessage.buffer[11] = (byte)renderDistance;
		this.size = 12;
	}

	// Client acknowledging the streamed chunks it consumed and informing how many are still waiting to be loaded
	// {CODE}[Consumed 2][Backlog 2]
	public void ChunkAck(int consumed, int backlog){
		Reset();
		NetDecoder.WriteUshort((ushort)Math.Min(consumed, ushort.MaxValue), NetMessage.buffer, 1);
		NetDecoder.WriteUshort((ushort)Math.Min(backlog, ushort.MaxValue), NetMessage.buffer, 3);
		this.size = 5;
	}

	// Server sending a chunk to Client
	// {CODE}[ChunkPos][Biome][BlockSize 4][HPSize 4][StateSize 4][DeflatedSize 4] | Compressed blocks, HP and states
	// If DeflatedSize isn't 0, the compressed data was also deflated to that size (see ChunkDeflater). The other sizes are always the inflated ones
	public void SendChunk(Chunk c){
		int blockDataSize, hpDataSize, stateDataSize;

		Reset();
		Compression.CompressChunk(c, NetMessage.buffer, CHUNK_HEADER_SIZE, out blockDataSize, out hpDataSize, out stateDataSize);
		WriteChunkHeader(c.pos, c.biome, blockDataSize, hpDataSize, stateDataSize, 0, NetMessage.buffer);

		this.size = CHUNK_HEADER_SIZE + blockDataSize + hpDataSize + stateDataSize;
	}

	// Builds a SENDCHUNK message from compressed data (blocks, HP and states one after the other)
	// If deflatedSize isn't 0, data is the deflated version of it
	public static byte[] BuildChunkPayload(ChunkPos pos, byte biome, byte[] data, int blockSize, int hpSize, int stateSize, int deflatedSize){
		int dataSize = deflatedSize > 0 ? deflatedSize : blockSize + hpSize + stateSize;
		byte[] output = new byte[CHUNK_HEADER_SIZE + dataSize];

		output[0] = (byte)NetCode.SENDCHUNK;
		WriteChunkHeader(pos, biome, blockSize, hpSize, stateSize, deflatedSize, output);
		Array.Copy(data, 0, output, CHUNK_HEADER_SIZE, dataSize);

		return output;
	}

	public static readonly int CHUNK_HEADER_SIZE = 27;

	// Reads the sizes of the data of a chunk message
	public static void ReadChunkSizes(byte[] data, out int blockSize, out int hpSize, out int stateSize, out int deflatedSize){
		blockSize = NetDecoder.ReadInt(data, 11);
		hpSize = NetDecoder.ReadInt(data, 15);
		stateSize = NetDecoder.ReadInt(data, 19);
		deflatedSize = NetDecoder.ReadInt(data, 23);
	}

	private static void WriteChunkHeader(ChunkPos pos, byte biome, int blockSize, int hpSize, int stateSize, int deflatedSize, byte[] output){
		NetDecoder.WriteChunkPos(pos, output, 1);
		output[10] = biome;
		NetDecoder.WriteInt(blockSize, output, 11);
		NetDecoder.WriteInt(hpSize, output, 15);
		NetDecoder.WriteInt(stateSize, output, 19);
		NetDecoder.WriteInt(deflatedSize, output, 23);
	}

	// Sends time data to Client
	public void SendGameTime(uint day, byte hour, byte minute){
		Reset();
		NetDecoder.WriteUint(day, NetMessage.buffer, 1);
		NetDecoder.WriteByte(hour, NetMessage.buffer, 5);
		NetDecoder.WriteByte(minute, NetMessage.buffer, 6);
		this.size = 7;
	}

	// Server sends clients the bytes that composes a Noise (used for global weather noise)
	// {CODE}[Seed 4][Noise]
	public void SendNoise(byte[] noise, int seed){
		Reset();
		NetDecoder.WriteInt(seed, NetMessage.buffer, 1);
		NetDecoder.WriteByteArray(noise, NetMessage.buffer, 5);
		this.size = 5 + noise.Length;
	}

	/*
	Voxels
	*/

	// Server sends the new data of a single voxel to Clients
	// {CODE}[ChunkPos][Local 2][BUDCode][Block 2][State 2][HP 2]
	public void BlockUpdate(BUDCode type, ChunkPos pos, int x, int y, int z, ushort blockCode, ushort state, ushort hp){
		Reset();
		NetDecoder.WriteChunkPos(pos, NetMessage.buffer, 1);
		NetDecoder.WriteLocalPos(x, y, z, NetMessage.buffer, 10);
		NetDecoder.WriteByte((byte)type, NetMessage.buffer, 12);
		NetDecoder.WriteUshort(blockCode, NetMessage.buffer, 13);
		NetDecoder.WriteUshort(state, NetMessage.buffer, 15);
		NetDecoder.WriteUshort(hp, NetMessage.buffer, 17);
		this.size = 19;
	}

	// Server sends the new data of many voxels of a chunk to Clients. Voxels are added with AddBlockBatch()
	// {CODE}[ChunkPos][Count 2] | Count x [Local 2][Block 2][State 2][HP 2]
	public void BlockBatch(ChunkPos pos){
		Reset();
		NetDecoder.WriteChunkPos(pos, NetMessage.buffer, 1);
		NetDecoder.WriteUshort(0, NetMessage.buffer, 10);
		this.size = 12;
	}

	public void AddBlockBatch(int x, int y, int z, ushort blockCode, ushort state, ushort hp){
		NetDecoder.WriteLocalPos(x, y, z, NetMessage.buffer, this.size);
		NetDecoder.WriteUshort(blockCode, NetMessage.buffer, this.size+2);
		NetDecoder.WriteUshort(state, NetMessage.buffer, this.size+4);
		NetDecoder.WriteUshort(hp, NetMessage.buffer, this.size+6);
		this.size += 8;

		NetDecoder.WriteUshort((ushort)((this.size - 12)/8), NetMessage.buffer, 10);
	}

	// Client places a block or object. Origin of the placed item is sent so the server can echo it back in a PlacementDenied
	// ActionSlot is byte.MaxValue when the placement did not come from an EntityAction. InJump lets a jumping player place inside the voxel at their feet
	// {CODE}[ChunkPos][Local 2][Facing (sbyte)][Block 2][Slot][NewQuantity][InventoryCode][ItemID 2][ActionSlot][ActionID 2][InJump]
	public void PlaceBlock(ChunkPos pos, int x, int y, int z, int facing, ushort blockCode, byte slot, byte newQuantity, byte inventoryCode, ushort itemID, bool inJump, byte actionSlot=byte.MaxValue, ushort actionID=0){
		Reset();
		NetDecoder.WriteChunkPos(pos, NetMessage.buffer, 1);
		NetDecoder.WriteLocalPos(x, y, z, NetMessage.buffer, 10);
		NetMessage.buffer[12] = (byte)(sbyte)facing;
		NetDecoder.WriteUshort(blockCode, NetMessage.buffer, 13);
		NetDecoder.WriteByte(slot, NetMessage.buffer, 15);
		NetDecoder.WriteByte(newQuantity, NetMessage.buffer, 16);
		NetDecoder.WriteByte(inventoryCode, NetMessage.buffer, 17);
		NetDecoder.WriteUshort(itemID, NetMessage.buffer, 18);
		NetDecoder.WriteByte(actionSlot, NetMessage.buffer, 20);
		NetDecoder.WriteUshort(actionID, NetMessage.buffer, 21);
		NetDecoder.WriteBool(inJump, NetMessage.buffer, 23);
		this.size = 24;
	}

	// Server tells a client that its placement was denied, echoing where the placed item came from and the voxel it was placed in
	// {CODE}[itemID (2)][inventoryCode][slot][actionSlot][actionID (2)][ChunkPos][Local 2]
	public void PlacementDenied(ushort itemID, byte inventoryCode, byte slot, byte actionSlot, ushort actionID, ChunkPos pos, int x, int y, int z){
		Reset();
		NetDecoder.WriteUshort(itemID, NetMessage.buffer, 1);
		NetDecoder.WriteByte(inventoryCode, NetMessage.buffer, 3);
		NetDecoder.WriteByte(slot, NetMessage.buffer, 4);
		NetDecoder.WriteByte(actionSlot, NetMessage.buffer, 5);
		NetDecoder.WriteUshort(actionID, NetMessage.buffer, 6);
		NetDecoder.WriteChunkPos(pos, NetMessage.buffer, 8);
		NetDecoder.WriteLocalPos(x, y, z, NetMessage.buffer, 17);
		this.size = 19;
	}

	// Clients sends the voxels of a chunk that require a LOAD BUD operation. Voxels are added with AddBatchLoad()
	// {CODE}[ChunkPos][Count 2] | Count x [Local 2]
	public void BatchLoadBUD(ChunkPos pos){
		Reset();
		NetDecoder.WriteChunkPos(pos, NetMessage.buffer, 1);
		NetDecoder.WriteUshort(0, NetMessage.buffer, 10);
		this.size = 12;
	}

	public void AddBatchLoad(int x, int y, int z){
		NetDecoder.WriteLocalPos(x, y, z, NetMessage.buffer, this.size);
		this.size += 2;

		NetDecoder.WriteUshort((ushort)((this.size - 12)/2), NetMessage.buffer, 10);
	}

	// Client sends a voxel coordinate to trigger OnInteraction in server
	// {CODE}[ChunkPos][Local 2][Facing (sbyte)]
	public void Interact(ChunkPos pos, int x, int y, int z, int facing){
		Reset();
		NetDecoder.WriteChunkPos(pos, NetMessage.buffer, 1);
		NetDecoder.WriteLocalPos(x, y, z, NetMessage.buffer, 10);
		NetMessage.buffer[12] = (byte)(sbyte)facing;
		this.size = 13;
	}

	// Server sends the new HP of a damaged voxel to Clients (BLOCKDAMAGE). Voxels are only damaged by attacks (VoxelDamageApplier)
	// {CODE}[ChunkPos][Local 2][HP 2][ShouldRedraw]
	public void BlockHP(ChunkPos pos, int x, int y, int z, ushort newHP, bool shouldRedrawChunk){
		Reset();
		NetDecoder.WriteChunkPos(pos, NetMessage.buffer, 1);
		NetDecoder.WriteLocalPos(x, y, z, NetMessage.buffer, 10);
		NetDecoder.WriteUshort(newHP, NetMessage.buffer, 12);
		NetDecoder.WriteBool(shouldRedrawChunk, NetMessage.buffer, 14);
		this.size = 15;
	}

	// Server sends VFX data to Client
	// {CODE}[ChunkPos][Local 2][Facing (sbyte)][Block 2][State 2]
	public void VFXData(ChunkPos pos, int x, int y, int z, int facing, ushort blockCode, ushort state){
		Reset();
		WriteVFX(pos, x, y, z, facing, blockCode, state);
	}

	// Server sends VFX change of state to Client
	// {CODE}[ChunkPos][Local 2][Facing (sbyte)][Block 2][State 2]
	public void VFXChange(ChunkPos pos, int x, int y, int z, int facing, ushort blockCode, ushort state){
		Reset();
		WriteVFX(pos, x, y, z, facing, blockCode, state);
	}

	private void WriteVFX(ChunkPos pos, int x, int y, int z, int facing, ushort blockCode, ushort state){
		NetDecoder.WriteChunkPos(pos, NetMessage.buffer, 1);
		NetDecoder.WriteLocalPos(x, y, z, NetMessage.buffer, 10);
		NetMessage.buffer[12] = (byte)(sbyte)facing;
		NetDecoder.WriteUshort(blockCode, NetMessage.buffer, 13);
		NetDecoder.WriteUshort(state, NetMessage.buffer, 15);
		this.size = 17;
	}

	// Server sends VFX deletion information to Client
	// {CODE}[ChunkPos][Local 2][Block 2][State 2]
	public void VFXBreak(ChunkPos pos, int x, int y, int z, ushort blockCode, ushort state){
		Reset();
		WriteVoxelEvent(pos, x, y, z, blockCode, state);
	}

	// Server sends a client an order to register an SFX into SFXLoader
	// {CODE}[ChunkPos][Local 2][Block 2][State 2]
	public void SFXPlay(ChunkPos pos, int x, int y, int z, ushort blockCode, ushort state){
		Reset();
		WriteVoxelEvent(pos, x, y, z, blockCode, state);
	}

	private void WriteVoxelEvent(ChunkPos pos, int x, int y, int z, ushort blockCode, ushort state){
		NetDecoder.WriteChunkPos(pos, NetMessage.buffer, 1);
		NetDecoder.WriteLocalPos(x, y, z, NetMessage.buffer, 10);
		NetDecoder.WriteUshort(blockCode, NetMessage.buffer, 12);
		NetDecoder.WriteUshort(state, NetMessage.buffer, 14);
		this.size = 16;
	}

	// Server tells Clients that an Animated Object changed to state and plays an animation (index in its model identity)
	// {CODE}[ChunkPos][Local 2][Block 2][State 2][Animation 1][ContinueNormalized 1]
	public void VoxelAnimation(ChunkPos pos, int x, int y, int z, ushort blockCode, ushort state, byte animation, bool continueNormalized){
		Reset();
		WriteVoxelEvent(pos, x, y, z, blockCode, state);
		NetMessage.buffer[16] = animation;
		NetDecoder.WriteBool(continueNormalized, NetMessage.buffer, 17);
		this.size = 18;
	}

	/*
	Entities
	*/

	// Clients sends their position to Server. Timestamp is the sender's local clock in ms, used for Snapshot Interpolation
	// {CODE}[Pos 12][Pitch 2][Yaw 2][Timestamp 4]
	public void ClientPlayerPosition(float x, float y, float z, float pitch, float yaw, uint timestamp){
		Reset();
		NetDecoder.WriteFloat3(x, y, z, NetMessage.buffer, 1);
		NetDecoder.WriteAngle(pitch, NetMessage.buffer, 13);
		NetDecoder.WriteAngle(yaw, NetMessage.buffer, 15);
		NetDecoder.WriteUint(timestamp, NetMessage.buffer, 17);
		this.size = 21;
	}

	// Client sends the chunk the player is currently in
	public void ClientChunk(ChunkPos pos){
		Reset();
		NetDecoder.WriteChunkPos(pos, NetMessage.buffer, 1);
		this.size = 10;
	}

	// Server tells a Client that a player became visible to it, with everything needed to build the player
	// {CODE}[NetID 4][AccountID 8][Pos 12][Pitch 2][Yaw 2][Timestamp 4] | Network CharacterSheet with compact appearance
	public void PlayerSpawn(uint netID, ulong accountID, float3 pos, float pitch, float yaw, uint timestamp, CharacterSheet sheet){
		Reset();
		NetDecoder.WriteUint(netID, NetMessage.buffer, 1);
		NetDecoder.WriteLong(accountID, NetMessage.buffer, 5);
		NetDecoder.WriteFloat3(pos, NetMessage.buffer, 13);
		NetDecoder.WriteAngle(pitch, NetMessage.buffer, 25);
		NetDecoder.WriteAngle(yaw, NetMessage.buffer, 27);
		NetDecoder.WriteUint(timestamp, NetMessage.buffer, 29);
		this.size = 33 + NetDecoder.WriteCharacterSheetNet(sheet, NetMessage.buffer, 33, compactAppearance:true);
	}

	// Server tells a Client that a dropped item became visible to it
	// {CODE}[ID 4][Pos 12][Standing][RotY 2][RotZ 2][ItemID 2][Amount][Timestamp 4]
	public void DropSpawn(uint id, float x, float y, float z, bool standing, float rotY, float rotZ, ushort itemID, byte amount, uint timestamp){
		Reset();
		NetDecoder.WriteUint(id, NetMessage.buffer, 1);
		NetDecoder.WriteFloat3(x, y, z, NetMessage.buffer, 5);
		NetDecoder.WriteBool(standing, NetMessage.buffer, 17);
		NetDecoder.WriteAngle(rotY, NetMessage.buffer, 18);
		NetDecoder.WriteAngle(rotZ, NetMessage.buffer, 20);
		NetDecoder.WriteUshort(itemID, NetMessage.buffer, 22);
		NetDecoder.WriteByte(amount, NetMessage.buffer, 24);
		NetDecoder.WriteUint(timestamp, NetMessage.buffer, 25);
		this.size = 29;
	}

	// Server tells a Client that a MOB became visible to it. Flags are MobAI.FLAG_* (grounded, moving, jumping). State is its brain state
	// Target is the AccountID of the player it targets, 0 when none (health bars)
	// {CODE}[ID 4][DefinitionID 2][Pos 12][Yaw 2][Flags][State][Health 2][MaxHealth 2][Poise 2][MaxPoise 2][Target 8][Timestamp 4]
	public void MobSpawn(uint id, ushort definitionID, Vector3 pos, float yaw, byte flags, byte state, ushort health, ushort maxHealth, ushort poise, ushort maxPoise, ulong target, uint timestamp){
		Reset();
		NetDecoder.WriteUint(id, NetMessage.buffer, 1);
		NetDecoder.WriteUshort(definitionID, NetMessage.buffer, 5);
		NetDecoder.WriteFloat3(pos, NetMessage.buffer, 7);
		NetDecoder.WriteAngle(yaw, NetMessage.buffer, 19);
		NetDecoder.WriteByte(flags, NetMessage.buffer, 21);
		NetDecoder.WriteByte(state, NetMessage.buffer, 22);
		NetDecoder.WriteUshort(health, NetMessage.buffer, 23);
		NetDecoder.WriteUshort(maxHealth, NetMessage.buffer, 25);
		NetDecoder.WriteUshort(poise, NetMessage.buffer, 27);
		NetDecoder.WriteUshort(maxPoise, NetMessage.buffer, 29);
		NetDecoder.WriteLong(target, NetMessage.buffer, 31);
		NetDecoder.WriteUint(timestamp, NetMessage.buffer, 39);
		this.size = 43;
	}

	// Server tells the Clients that see a MOB that its brain state changed. Clients show the state's stance and expression (ModelDescriptor)
	// {CODE}[ID 4][State]
	public void MobState(uint id, byte state){
		Reset();
		NetDecoder.WriteUint(id, NetMessage.buffer, 1);
		NetDecoder.WriteByte(state, NetMessage.buffer, 5);
		this.size = 6;
	}

	// Server tells the Clients that see a MOB that its health or poise changed (kept by clients for health bars)
	// {CODE}[ID 4][Health 2][MaxHealth 2][Poise 2][MaxPoise 2]
	public void MobHealth(uint id, ushort health, ushort maxHealth, ushort poise, ushort maxPoise){
		Reset();
		NetDecoder.WriteUint(id, NetMessage.buffer, 1);
		NetDecoder.WriteUshort(health, NetMessage.buffer, 5);
		NetDecoder.WriteUshort(maxHealth, NetMessage.buffer, 7);
		NetDecoder.WriteUshort(poise, NetMessage.buffer, 9);
		NetDecoder.WriteUshort(maxPoise, NetMessage.buffer, 11);
		this.size = 13;
	}

	// Server tells the Clients that see a MOB which player it targets now: the AccountID, 0 when none or not a player (health bars)
	// {CODE}[ID 4][Target 8]
	public void MobTarget(uint id, ulong target){
		Reset();
		NetDecoder.WriteUint(id, NetMessage.buffer, 1);
		NetDecoder.WriteLong(target, NetMessage.buffer, 5);
		this.size = 13;
	}

	// Server tells a Client its player died. Seconds is how long until it respawns by itself
	// {CODE}[Seconds 4]
	public void PlayerDeath(float seconds){
		Reset();
		NetDecoder.WriteFloat(seconds, NetMessage.buffer, 1);
		this.size = 5;
	}

	// Client asks the Server to respawn its dead player now (Quick Respawn)
	// {CODE}
	public void RespawnRequest(){
		Reset();
		this.size = 1;
	}

	// Server tells a Client its player respawned. Position is absolute, yaw in degrees
	// {CODE}[Position 12][Yaw 4]
	public void PlayerRespawn(Vector3 position, float yaw){
		Reset();
		NetDecoder.WriteFloat3(position, NetMessage.buffer, 1);
		NetDecoder.WriteFloat(yaw, NetMessage.buffer, 13);
		this.size = 17;
	}

	// Server tells a Client the current and maximum health and poise of its own player (HUD)
	// {CODE}[Health 2][MaxHealth 2][Poise 2][MaxPoise 2]
	public void PlayerBars(ushort health, ushort maxHealth, ushort poise, ushort maxPoise){
		Reset();
		NetDecoder.WriteUshort(health, NetMessage.buffer, 1);
		NetDecoder.WriteUshort(maxHealth, NetMessage.buffer, 3);
		NetDecoder.WriteUshort(poise, NetMessage.buffer, 5);
		NetDecoder.WriteUshort(maxPoise, NetMessage.buffer, 7);
		this.size = 9;
	}

	// Server tells clients a projectile was launched. Attack is its code in ATTACK_LIST (its AD_Projectile says how it flies and looks)
	// ThrownItem: the item it's drawn as, for attacks with thrownItem. 0 for the others
	// Position is absolute, velocity in blocks/s
	// {CODE}[ID 4][Attack 2][Position 12][Velocity 12][Timestamp 4]
	public void ProjSpawn(uint id, ushort attack, Vector3 position, Vector3 velocity, uint timestamp, ushort thrownItem){
		Reset();
		NetDecoder.WriteUint(id, NetMessage.buffer, 1);
		NetDecoder.WriteUshort(attack, NetMessage.buffer, 5);
		NetDecoder.WriteFloat3(position, NetMessage.buffer, 7);
		NetDecoder.WriteFloat3(velocity, NetMessage.buffer, 19);
		NetDecoder.WriteUint(timestamp, NetMessage.buffer, 31);
		NetDecoder.WriteUshort(thrownItem, NetMessage.buffer, 35);
		this.size = 37;
	}

	// Server tells clients a projectile stopped at an absolute position. Hit: it hit an entity or a voxel there
	// {CODE}[ID 4][Position 12][Hit]
	public void ProjEnd(uint id, Vector3 position, bool hit){
		Reset();
		NetDecoder.WriteUint(id, NetMessage.buffer, 1);
		NetDecoder.WriteFloat3(position, NetMessage.buffer, 5);
		NetDecoder.WriteBool(hit, NetMessage.buffer, 17);
		this.size = 18;
	}

	// Flags of PLAYERATTACK
	public const int ATTACK_HAS_VOXEL = 1;
	public const int ATTACK_SERIAL_MINING = 2;

	// Client tells the Server that a swing of its battle style landed (AN_AttackHitBehaviour). The Server checks and resolves the hit
	// Voxel: the voxel of the player's crosshair, damaged when the swing hits no entity (the Server checks its reach)
	// serialMining: the Serial Mining key is held. The Server checks that the player has that Prodigy
	// {CODE}[Attack 2][ComboHit][Pitch 2][Yaw 2][Timestamp 4][Flags: 1 HasVoxel, 2 SerialMining][ChunkPos][Local 2]
	public void PlayerAttack(ushort attack, byte comboHit, float pitch, float yaw, uint timestamp, bool hasVoxel, CastCoord voxel, bool serialMining){
		Reset();
		NetDecoder.WriteUshort(attack, NetMessage.buffer, 1);
		NetDecoder.WriteByte(comboHit, NetMessage.buffer, 3);
		NetDecoder.WriteAngle(pitch, NetMessage.buffer, 4);
		NetDecoder.WriteAngle(yaw, NetMessage.buffer, 6);
		NetDecoder.WriteUint(timestamp, NetMessage.buffer, 8);
		NetDecoder.WriteByte((byte)((hasVoxel ? ATTACK_HAS_VOXEL : 0) | (serialMining ? ATTACK_SERIAL_MINING : 0)), NetMessage.buffer, 12);

		if(hasVoxel){
			NetDecoder.WriteChunkPos(voxel.GetChunkPos(), NetMessage.buffer, 13);
			NetDecoder.WriteLocalPos(voxel.blockX, voxel.blockY, voxel.blockZ, NetMessage.buffer, 22);
		}
		else{
			NetDecoder.WriteChunkPos(new ChunkPos(0, 0, 0), NetMessage.buffer, 13);
			NetDecoder.WriteLocalPos(0, 0, 0, NetMessage.buffer, 22);
		}

		this.size = 24;
	}

	// Client throws an item of its inventory (EA_ThrowItemBehaviour). The Server checks it, takes the item and launches it
	// The origin of the item and the action that threw it are sent so the Server can echo them back in a ThrowDenied
	// {CODE}[Pitch 2][Yaw 2][ItemID 2][InventoryCode][Slot][ActionSlot][ActionID 2]
	public void ThrowItem(float pitch, float yaw, ushort itemID, byte inventoryCode, byte slot, byte actionSlot, ushort actionID){
		Reset();
		NetDecoder.WriteAngle(pitch, NetMessage.buffer, 1);
		NetDecoder.WriteAngle(yaw, NetMessage.buffer, 3);
		NetDecoder.WriteUshort(itemID, NetMessage.buffer, 5);
		NetDecoder.WriteByte(inventoryCode, NetMessage.buffer, 7);
		NetDecoder.WriteByte(slot, NetMessage.buffer, 8);
		NetDecoder.WriteByte(actionSlot, NetMessage.buffer, 9);
		NetDecoder.WriteUshort(actionID, NetMessage.buffer, 10);
		this.size = 12;
	}

	// Server tells a client that its throw was denied, echoing where the item came from so it's given back
	// {CODE}[ItemID 2][InventoryCode][Slot][ActionSlot][ActionID 2]
	public void ThrowDenied(ushort itemID, byte inventoryCode, byte slot, byte actionSlot, ushort actionID){
		Reset();
		NetDecoder.WriteUshort(itemID, NetMessage.buffer, 1);
		NetDecoder.WriteByte(inventoryCode, NetMessage.buffer, 3);
		NetDecoder.WriteByte(slot, NetMessage.buffer, 4);
		NetDecoder.WriteByte(actionSlot, NetMessage.buffer, 5);
		NetDecoder.WriteUshort(actionID, NetMessage.buffer, 6);
		this.size = 8;
	}

	// Server tells the Clients that see a MOB to play an animator state once (an attack), then go back to its stance
	// {CODE}[ID 4][StateHash 4][Timestamp 4]
	public void MobAnim(uint id, int stateHash, uint timestamp){
		Reset();
		NetDecoder.WriteUint(id, NetMessage.buffer, 1);
		NetDecoder.WriteInt(stateHash, NetMessage.buffer, 5);
		NetDecoder.WriteUint(timestamp, NetMessage.buffer, 9);
		this.size = 13;
	}

	// Server tells clients that an attack damaged a creature or a voxel, so they play its hit sound (CombatSoundPlayer). Position is absolute
	// {CODE}[Attack 2][IsVoxel 1][Position 12]
	public void AttackHit(ushort attack, bool isVoxel, Vector3 position){
		Reset();
		NetDecoder.WriteUshort(attack, NetMessage.buffer, 1);
		NetDecoder.WriteBool(isVoxel, NetMessage.buffer, 3);
		NetDecoder.WriteFloat3(position, NetMessage.buffer, 4);
		this.size = 16;
	}

	// Server tells clients that a player lost health, so they play its hurt sound, or its death sound if it died (CombatSoundPlayer)
	// {CODE}[AccountID 8][Died 1]
	public void PlayerHurt(ulong accountID, bool died){
		Reset();
		NetDecoder.WriteLong(accountID, NetMessage.buffer, 1);
		NetDecoder.WriteBool(died, NetMessage.buffer, 9);
		this.size = 10;
	}

	// Server tells clients that an entity took a dropped item, all of it or a part, so they play its sound (ItemSoundPlayer). Position is that of the item, absolute
	// {CODE}[TakerType 1][TakerCode 8][Position 12]
	public void ItemPickup(EntityType takerType, ulong takerCode, Vector3 position){
		Reset();
		NetMessage.buffer[1] = (byte)takerType;
		NetDecoder.WriteLong(takerCode, NetMessage.buffer, 2);
		NetDecoder.WriteFloat3(position, NetMessage.buffer, 10);
		this.size = 22;
	}

	// Server tells an admin Client with SeeHitArea on that an attack was executed, so it can draw the volume it tested
	// Origin and points are absolute. Points are the hitbox points that were hit, at most maxPoints
	// {CODE}[Attack 2][Origin 12][Yaw 2][Pitch 2][Count 1][Count x Point 12]
	public void HitArea(ushort attack, Vector3 origin, float yaw, float pitch, List<Vector3> points, int maxPoints){
		int count = Mathf.Min(points.Count, maxPoints, byte.MaxValue);

		Reset();
		NetDecoder.WriteUshort(attack, NetMessage.buffer, 1);
		NetDecoder.WriteFloat3(origin, NetMessage.buffer, 3);
		NetDecoder.WriteAngle(yaw, NetMessage.buffer, 15);
		NetDecoder.WriteAngle(pitch, NetMessage.buffer, 17);
		NetDecoder.WriteByte((byte)count, NetMessage.buffer, 19);

		for(int i=0; i < count; i++)
			NetDecoder.WriteFloat3(points[i], NetMessage.buffer, 20 + i*12);

		this.size = 20 + count*12;
	}

	// Server tells the admin Client that ran SeeHitboxes what to show (HitboxViewMode)
	// {CODE}[Mode 1]
	public void HitboxView(HitboxViewMode mode){
		Reset();
		NetDecoder.WriteByte((byte)mode, NetMessage.buffer, 1);
		this.size = 2;
	}

	// Server sends an admin Client with SeeHitboxes both the hitboxes near it. Positions are absolute, at the middle of the feet,
	// and each definition gives its hitbox size. At most maxBoxes
	// {CODE}[Count 2][Count x (Definition 2, Position 12)]
	public void Hitboxes(List<ushort> definitions, List<Vector3> positions, int maxBoxes){
		int count = Mathf.Min(positions.Count, maxBoxes, ushort.MaxValue);

		Reset();
		NetDecoder.WriteUshort((ushort)count, NetMessage.buffer, 1);

		for(int i=0; i < count; i++){
			NetDecoder.WriteUshort(definitions[i], NetMessage.buffer, 3 + i*14);
			NetDecoder.WriteFloat3(positions[i], NetMessage.buffer, 5 + i*14);
		}

		this.size = 3 + count*14;
	}

	// Server tells a Client that hits pushed its player. Velocity in blocks/s (PlayerMovement.AddKnockback)
	// {CODE}[Velocity 12]
	public void PlayerKnockback(Vector3 velocity){
		Reset();
		NetDecoder.WriteFloat3(velocity, NetMessage.buffer, 1);
		this.size = 13;
	}

	// Server tells a Client to delete an entity
	// {CODE}[EntityType][ID 4]
	public void EntityDelete(EntityType type, uint id){
		Reset();
		NetDecoder.WriteByte((byte)type, NetMessage.buffer, 1);
		NetDecoder.WriteUint(id, NetMessage.buffer, 2);
		this.size = 6;
	}

	// Client sends item information for server to create a Dropped Item Entity, with the item's state (InventorySlotCodec)
	// {CODE}[Pos 12][Move 12][Slot 1][Item, 4 to 9]
	public void DropItem(float posX, float posY, float posZ, float moveX, float moveY, float moveZ, ItemStack its, byte slotId){
		Reset();
		NetDecoder.WriteFloat3(posX, posY, posZ, NetMessage.buffer, 1);
		NetDecoder.WriteFloat3(moveX, moveY, moveZ, NetMessage.buffer, 13);
		NetDecoder.WriteByte(slotId, NetMessage.buffer, 25);
		this.size = 26 + InventorySlotCodec.Write(its, NetMessage.buffer, 26);
	}

	/*
	Characters and Inventory
	*/

	// Server sends a player its inventory
	// {CODE}[Inventory]
	public void SendInventory(byte[] data, int length){
		Reset();
		Array.Copy(data, 0, NetMessage.buffer, 1, length);
		this.size = 1 + length;
	}

	// Client sends its inventory. wearCounter is the one of the last WEAPONWEAR it received, so the Server knows which ones the inventory is missing
	// {CODE}[WearCounter 4][Inventory]
	public void SendInventory(byte[] data, int length, uint wearCounter){
		Reset();
		NetDecoder.WriteUint(wearCounter, NetMessage.buffer, 1);
		Array.Copy(data, 0, NetMessage.buffer, 5, length);
		this.size = 5 + length;
	}

	// Server tells a player that one of its weapons wore out a bit more. The weapon is the one with that item and wear
	// {CODE}[Counter 4][ItemID 2][WearBefore 4][WearAfter 4]
	public void WeaponWear(WeaponWearChange change){
		Reset();
		NetDecoder.WriteUint(change.counter, NetMessage.buffer, 1);
		NetDecoder.WriteUshort(change.itemID, NetMessage.buffer, 5);
		NetDecoder.WriteUint(change.before, NetMessage.buffer, 7);
		NetDecoder.WriteUint(change.after, NetMessage.buffer, 11);
		this.size = 15;
	}

	// Server tells clients that the weapon of a player broke, so they play its sound (CombatSoundPlayer)
	// {CODE}[AccountID 8]
	public void WeaponBreak(ulong accountID){
		Reset();
		NetDecoder.WriteLong(accountID, NetMessage.buffer, 1);
		this.size = 9;
	}

	// Client asks for existance of Character ID. Used before World load
	public void RequestCharacterExistence(ulong id){
		Reset();
		NetDecoder.WriteLong(id, NetMessage.buffer, 1);
		this.size = 9;
	}

	// Client asks for its own CharacterSheet
	public void RequestCharacterSheet(ulong id){
		Reset();
		NetDecoder.WriteLong(id, NetMessage.buffer, 1);
		this.size = 9;
	}

	// Server sends character appearance and a flag
	// {CODE}[Exists] | If it exists: [CharacterAppearance 247][IsMale]
	public void SendCharacterPreload(CharacterAppearance? app, bool isMale){
		Reset();

		if(app == null){
			NetDecoder.WriteBool(false, NetMessage.buffer, 1);
			this.size = 2;
			return;
		}

		NetDecoder.WriteBool(true, NetMessage.buffer, 1);
		NetDecoder.WriteCharacterAppearance((CharacterAppearance)app, NetMessage.buffer, 2);
		NetDecoder.WriteBool(isMale, NetMessage.buffer, 249);
		this.size = 250;
	}

	// Encodes a CharacterSheet of a player to its owner
	// {CODE}[AccountID 8] | Network CharacterSheet
	public void SendCharSheet(ulong charCode, CharacterSheet sheet){
		Reset();
		NetDecoder.WriteLong(charCode, NetMessage.buffer, 1);
		this.size = 9 + NetDecoder.WriteCharacterSheetNet(sheet, NetMessage.buffer, 9, compactAppearance:false);
	}

	// Client sends character hotbar position to Server
	public void SendHotbarPosition(bool isNormalHotbar, byte hotbarSlot, byte attackHotbarSlot){
		Reset();
		NetDecoder.WriteByte(hotbarSlot, NetMessage.buffer, 1);
		NetDecoder.WriteByte(attackHotbarSlot, NetMessage.buffer, 2);
		NetDecoder.WriteBool(isNormalHotbar, NetMessage.buffer, 3);
		this.size = 4;
	}

	// Server sends character item in hand to Clients
	// {CODE}[NetID 4][IsItem][ItemID 2][ConnectedItem 2][Amount]
	public void SendItemInHand(uint netID, bool isItem, ushort itemID, byte amount){
		SendItemInHand(netID, isItem, itemID, 0, amount);
	}
	public void SendItemInHand(uint netID, bool isItem, ushort itemID, ushort connectedItem, byte amount){
		Reset();
		NetDecoder.WriteUint(netID, NetMessage.buffer, 1);
		NetDecoder.WriteBool(isItem, NetMessage.buffer, 5);
		NetDecoder.WriteUshort(itemID, NetMessage.buffer, 6);
		NetDecoder.WriteUshort(connectedItem, NetMessage.buffer, 8);
		NetDecoder.WriteByte(amount, NetMessage.buffer, 10);
		this.size = 11;
	}

	/*
	Animation, Equipment and Entity SFX
		Client versions are about the sender's own player. Server versions relay them with the NetID of the player
	*/

	// {CODE}[Layer][StateHash 4]
	public void SendAnimationLayer(AnimationData data){
		Reset();
		NetDecoder.WriteByte((byte)data.layer, NetMessage.buffer, 1);
		NetDecoder.WriteInt(data.stateHash, NetMessage.buffer, 2);
		this.size = 6;
	}
	// {CODE}[NetID 4][Layer][StateHash 4]
	public void SendAnimationLayer(uint netID, AnimationData data){
		Reset();
		NetDecoder.WriteUint(netID, NetMessage.buffer, 1);
		NetDecoder.WriteByte((byte)data.layer, NetMessage.buffer, 5);
		NetDecoder.WriteInt(data.stateHash, NetMessage.buffer, 6);
		this.size = 10;
	}

	// Server sends the battle style of a particular player and the items that skin its attachments
	// {CODE}[NetID 4][Style 4][RightHand 2][LeftHand 2]
	public void SendBattleStyle(uint netID, int code, AttachmentItems items){
		Reset();
		NetDecoder.WriteUint(netID, NetMessage.buffer, 1);
		NetDecoder.WriteInt(code, NetMessage.buffer, 5);
		NetDecoder.WriteUshort(items.rightHand, NetMessage.buffer, 9);
		NetDecoder.WriteUshort(items.leftHand, NetMessage.buffer, 11);
		this.size = 13;
	}

	// Animator parameters are identified by Animator.StringToHash
	// {CODE}[ParameterHash 4][Value 4]
	public void SendAnimatorParameter(int parameterHash, float val){
		Reset();
		NetDecoder.WriteInt(parameterHash, NetMessage.buffer, 1);
		NetDecoder.WriteFloat(val, NetMessage.buffer, 5);
		this.size = 9;
	}
	// {CODE}[NetID 4][ParameterHash 4][Value 4]
	public void SendAnimatorParameter(uint netID, int parameterHash, float val){
		Reset();
		NetDecoder.WriteUint(netID, NetMessage.buffer, 1);
		NetDecoder.WriteInt(parameterHash, NetMessage.buffer, 5);
		NetDecoder.WriteFloat(val, NetMessage.buffer, 9);
		this.size = 13;
	}

	// Newly equipped item and old item removed
	// {CODE} | Previous Item (deep) | New Item (deep)
	public void EquipItem(Item previousItem, Item newItem){
		Reset();
		this.size = 1 + WriteEquipment(previousItem, newItem, 1);
	}
	// {CODE}[NetID 4] | Previous Item (deep) | New Item (deep)
	public void EquipItem(uint netID, Item previousItem, Item newItem){
		Reset();
		NetDecoder.WriteUint(netID, NetMessage.buffer, 1);
		this.size = 5 + WriteEquipment(previousItem, newItem, 5);
	}

	private int WriteEquipment(Item previousItem, Item newItem, int pos){
		int slotSize = NetDecoder.WriteItemDeep(previousItem, NetMessage.buffer, pos);
		slotSize += NetDecoder.WriteItemDeep(newItem, NetMessage.buffer, pos+slotSize);

		return slotSize;
	}

	// Creation or destruction of an SFX attached to a player
	// {CODE}[Operation] | EntitySFXData
	public void EntitySFX(EntityEffectOperation operation, EntitySFXData sfx){
		Reset();
		NetDecoder.WriteByte((byte)operation, NetMessage.buffer, 1);
		this.size = 2 + NetDecoder.WriteEntitySFXData(sfx, NetMessage.buffer, 2);
	}
	// {CODE}[NetID 4][Operation] | EntitySFXData
	public void EntitySFX(uint netID, EntityEffectOperation operation, EntitySFXData sfx){
		Reset();
		NetDecoder.WriteUint(netID, NetMessage.buffer, 1);
		NetDecoder.WriteByte((byte)operation, NetMessage.buffer, 5);
		this.size = 6 + NetDecoder.WriteEntitySFXData(sfx, NetMessage.buffer, 6);
	}

	// Creation or destruction of a VFX attached to a player
	// {CODE}[Operation] | EntityVFXData
	public void EntityVFX(EntityEffectOperation operation, EntityVFXData vfx){
		Reset();
		NetDecoder.WriteByte((byte)operation, NetMessage.buffer, 1);
		this.size = 2 + NetDecoder.WriteEntityVFXData(vfx, NetMessage.buffer, 2);
	}
	// {CODE}[NetID 4][Operation] | EntityVFXData
	public void EntityVFX(uint netID, EntityEffectOperation operation, EntityVFXData vfx){
		Reset();
		NetDecoder.WriteUint(netID, NetMessage.buffer, 1);
		NetDecoder.WriteByte((byte)operation, NetMessage.buffer, 5);
		this.size = 6 + NetDecoder.WriteEntityVFXData(vfx, NetMessage.buffer, 6);
	}

	// Creation or destruction of the moving voxel light of a player. Radius is ignored on destruction
	// {CODE}[Operation][Radius 4]
	public void EntityVoxelLight(EntityEffectOperation operation, float radius){
		Reset();
		NetDecoder.WriteByte((byte)operation, NetMessage.buffer, 1);
		NetDecoder.WriteFloat(radius, NetMessage.buffer, 2);
		this.size = 6;
	}
	// {CODE}[NetID 4][Operation][Radius 4]
	public void EntityVoxelLight(uint netID, EntityEffectOperation operation, float radius){
		Reset();
		NetDecoder.WriteUint(netID, NetMessage.buffer, 1);
		NetDecoder.WriteByte((byte)operation, NetMessage.buffer, 5);
		NetDecoder.WriteFloat(radius, NetMessage.buffer, 6);
		this.size = 10;
	}

	// Switch of a BattleStyle attachment from one anchor to another
	// {CODE}[Origin][Target][Flip][HeightOffset 4]
	public void SendAttachmentAnchor(BoneAnchorType origin, BoneAnchorType target, bool flip, float heightOffset){
		Reset();
		WriteAttachmentAnchor(origin, target, flip, heightOffset, 1);
		this.size = 8;
	}
	// {CODE}[NetID 4][Origin][Target][Flip][HeightOffset 4]
	public void SendAttachmentAnchor(uint netID, BoneAnchorType origin, BoneAnchorType target, bool flip, float heightOffset){
		Reset();
		NetDecoder.WriteUint(netID, NetMessage.buffer, 1);
		WriteAttachmentAnchor(origin, target, flip, heightOffset, 5);
		this.size = 12;
	}

	private void WriteAttachmentAnchor(BoneAnchorType origin, BoneAnchorType target, bool flip, float heightOffset, int pos){
		NetDecoder.WriteByte((byte)origin, NetMessage.buffer, pos);
		NetDecoder.WriteByte((byte)target, NetMessage.buffer, pos+1);
		NetDecoder.WriteBool(flip, NetMessage.buffer, pos+2);
		NetDecoder.WriteFloat(heightOffset, NetMessage.buffer, pos+3);
	}

	/*
	Containers
	*/

	// Server sends the contents of a container the client opened
	// {CODE}[ContainerKey 11][Block 2][InvType 1][Count 2] | Count x Slot
	public void ContainerOpen(ContainerKey key, ushort blockCode, byte inventoryType, ItemStack[] slots){
		int pos = 17;

		Reset();
		key.Write(NetMessage.buffer, 1);
		NetDecoder.WriteUshort(blockCode, NetMessage.buffer, 12);
		NetDecoder.WriteByte(inventoryType, NetMessage.buffer, 14);
		NetDecoder.WriteUshort((ushort)slots.Length, NetMessage.buffer, 15);

		for(int i=0; i < slots.Length; i++)
			pos += InventorySlotCodec.Write(slots[i], NetMessage.buffer, pos);

		this.size = pos;
	}

	// Server sends container slots changed by another player
	// {CODE}[ContainerKey 11][Count 2] | Count x ([Slot 2] Slot)
	public void ContainerSlots(ContainerKey key, List<ushort> changed, ItemStack[] slots){
		int pos = 14;

		Reset();
		key.Write(NetMessage.buffer, 1);
		NetDecoder.WriteUshort((ushort)changed.Count, NetMessage.buffer, 12);

		for(int i=0; i < changed.Count; i++){
			NetDecoder.WriteUshort(changed[i], NetMessage.buffer, pos);
			pos += 2;
			pos += InventorySlotCodec.Write(slots[changed[i]], NetMessage.buffer, pos);
		}

		this.size = pos;
	}

	// Client sends the container slots it changed, with their contents before and after the change
	// {CODE}[ContainerKey 11][OpID 2][Count 2] | Count x ([Slot 2] Before After)
	public void ContainerOp(ContainerKey key, ushort opID, List<ContainerOpEntry> entries){
		int pos = 16;

		Reset();
		key.Write(NetMessage.buffer, 1);
		NetDecoder.WriteUshort(opID, NetMessage.buffer, 12);
		NetDecoder.WriteUshort((ushort)entries.Count, NetMessage.buffer, 14);

		for(int i=0; i < entries.Count; i++){
			NetDecoder.WriteUshort(entries[i].slot, NetMessage.buffer, pos);
			pos += 2;
			Array.Copy(entries[i].before, 0, NetMessage.buffer, pos, entries[i].before.Length);
			pos += entries[i].before.Length;
			Array.Copy(entries[i].after, 0, NetMessage.buffer, pos, entries[i].after.Length);
			pos += entries[i].after.Length;
		}

		this.size = pos;
	}

	// Server answers every ContainerOp, with the current contents of the slots whose change was rejected
	// {CODE}[ContainerKey 11][OpID 2][Count 2] | Count x ([Slot 2] Slot)
	public void ContainerResult(ContainerKey key, ushort opID, List<ushort> rejected, List<byte[]> truth){
		int pos = 16;

		Reset();
		key.Write(NetMessage.buffer, 1);
		NetDecoder.WriteUshort(opID, NetMessage.buffer, 12);
		NetDecoder.WriteUshort((ushort)rejected.Count, NetMessage.buffer, 14);

		for(int i=0; i < rejected.Count; i++){
			NetDecoder.WriteUshort(rejected[i], NetMessage.buffer, pos);
			pos += 2;
			Array.Copy(truth[i], 0, NetMessage.buffer, pos, truth[i].Length);
			pos += truth[i].Length;
		}

		this.size = pos;
	}

	// Client closed a container, or Server forces a client to close it
	// {CODE}[ContainerKey 11]
	public void ContainerClose(ContainerKey key){
		Reset();
		key.Write(NetMessage.buffer, 1);
		this.size = 12;
	}

	/*
	Admin Console
	*/

	// Local Server sending its logs to the Admin Console of its player. Writes entries from start while they fit in maxBytes (the first one always does)
	// Returns how many entries were written
	// {CODE}[Count 2] | Count x ([Type 1][Repeat 2][MsOfDay 4][Message String16][StackTrace String16])
	public int ServerLog(List<ConsoleLogEntry> entries, int start, int maxBytes){
		int pos = 3;
		int written = 0;
		ConsoleLogEntry entry;

		Reset();

		for(int i=start; i < entries.Count; i++){
			entry = entries[i];

			if(written > 0 && pos + GetMaxServerLogEntrySize(entry) > maxBytes)
				break;

			NetDecoder.WriteByte((byte)entry.type, NetMessage.buffer, pos);
			NetDecoder.WriteUshort((ushort)Math.Min(entry.repeat, ushort.MaxValue), NetMessage.buffer, pos+1);
			NetDecoder.WriteUint(entry.msOfDay, NetMessage.buffer, pos+3);
			pos += 7;
			pos += NetDecoder.WriteString16(entry.message, NetMessage.buffer, pos);
			pos += NetDecoder.WriteString16(entry.stackTrace, NetMessage.buffer, pos);
			written++;
		}

		NetDecoder.WriteUshort((ushort)written, NetMessage.buffer, 1);
		this.size = pos;

		return written;
	}

	// Client sending a Server command typed in the Admin Console
	// {CODE}[Line String16]
	public void SendConsoleCommand(string line){
		Reset();
		this.size = 1 + NetDecoder.WriteString16(line, NetMessage.buffer, 1);
	}

	// Server answering a ConsoleCommand
	// {CODE}[Success 1][Message String16]
	public void SendConsoleResult(bool success, string message){
		Reset();
		NetDecoder.WriteByte((byte)(success ? 1 : 0), NetMessage.buffer, 1);
		this.size = 2 + NetDecoder.WriteString16(message, NetMessage.buffer, 2);
	}

	// Server sending the weather forced by the SetWeather command (Active 0 when there is none)
	// {CODE}[Active 1][State 1][StartMinute 8][EndMinute 8]
	public void SendWeatherOverride(WeatherOverride weatherOverride){
		Reset();
		NetDecoder.WriteByte((byte)(weatherOverride.active ? 1 : 0), NetMessage.buffer, 1);
		NetDecoder.WriteByte((byte)weatherOverride.state, NetMessage.buffer, 2);
		NetDecoder.WriteLong(weatherOverride.startMinute, NetMessage.buffer, 3);
		NetDecoder.WriteLong(weatherOverride.endMinute, NetMessage.buffer, 11);
		this.size = 19;
	}

	// Client asks if the Server has a recipe before crafting it (CraftingRecipe.GetSignature)
	// {CODE}[RequestID 2][Signature String16]
	public void CraftRequest(ushort requestID, string signature){
		Reset();
		NetDecoder.WriteUshort(requestID, NetMessage.buffer, 1);
		this.size = 3 + NetDecoder.WriteString16(signature, NetMessage.buffer, 3);
	}

	// Server answers every CraftRequest
	// {CODE}[RequestID 2][Allowed 1]
	public void CraftAnswer(ushort requestID, bool allowed){
		Reset();
		NetDecoder.WriteUshort(requestID, NetMessage.buffer, 1);
		NetDecoder.WriteBool(allowed, NetMessage.buffer, 3);
		this.size = 4;
	}

	// Server tells a player the new level and EXP of one of its skills
	// {CODE}[Skill 1][Level 1][EXP 4]
	public void SendSkillExp(SkillType skill, SkillExp exp){
		Reset();
		NetDecoder.WriteByte((byte)skill, NetMessage.buffer, 1);
		NetDecoder.WriteByte(exp.GetLevel(), NetMessage.buffer, 2);
		NetDecoder.WriteInt(exp.GetCurrentExp(), NetMessage.buffer, 3);
		this.size = 7;
	}

	// Server tells a player that the voxel it hit won't drop anything, because its skill level is too low. Sent on every hit. The client has the same skill trees
	// {CODE}[Voxel 2]
	public void ExtractDenied(ushort voxel){
		Reset();
		NetDecoder.WriteUshort(voxel, NetMessage.buffer, 1);
		this.size = 3;
	}

	// Client asks to take a Prodigy of a skill tree. The Server answers with PRODIGIES, taken or not
	// {CODE}[Skill 1][Number 1]
	public void TakeProdigy(Prodigy prodigy){
		Reset();
		NetDecoder.WriteByte((byte)prodigy.skill, NetMessage.buffer, 1);
		NetDecoder.WriteByte((byte)prodigy.number, NetMessage.buffer, 2);
		this.size = 3;
	}

	// Server tells a player which Prodigies it has
	// {CODE}[Skill 1][Number 1] x 3
	public void SendProdigies(CharacterSheet sheet){
		Reset();
		NetDecoder.WriteProdigies(sheet, NetMessage.buffer, 1);
		this.size = 1 + CharacterSheet.PRODIGY_SLOTS * 2;
	}

	// A UTF-16 char never takes more than 3 bytes in UTF-8
	private static int GetMaxServerLogEntrySize(ConsoleLogEntry entry){
		int messageLength = entry.message == null ? 0 : entry.message.Length;
		int stackTraceLength = entry.stackTrace == null ? 0 : entry.stackTrace.Length;

		return 11 + 3*(messageLength + stackTraceLength);
	}
}

// Client and Server are always built together, so codes and layouts can change freely
public enum NetCode : byte{
	NONE, // Never sent. Close event of a connection
	ACCEPTEDCONNECT,
	HEARTBEAT,
	DISCONNECT,
	DISCONNECTINFO,
	SENDCLIENTINFO,
	SENDSERVERINFO,
	REQUESTCHUNKLOAD,
	SENDCHUNK,
	STREAMCHUNK, // Same layout as SENDCHUNK, but counts towards the client's streaming window
	STREAMCENTER,
	CHUNKACK,
	BLOCKUPDATE,
	BLOCKBATCH,
	PLACEBLOCK,
	PLACEMENTDENIED,
	BATCHLOADBUD,
	INTERACT,
	BLOCKDAMAGE,
	VFXDATA,
	VFXCHANGE,
	VFXBREAK,
	SFXPLAY,
	SENDGAMETIME,
	SENDNOISE,
	CLIENTPLAYERPOSITION,
	CLIENTCHUNK,
	PLAYERSPAWN,
	DROPSPAWN,
	ENTITYUPDATES,
	ENTITYDELETE,
	ENTITYDELETEBATCH,
	DROPITEM,
	SENDINVENTORY,
	REQUESTCHARACTEREXISTENCE,
	SENDCHARACTERPRELOAD,
	REQUESTCHARACTERSHEET,
	SENDCHARSHEET,
	SENDHOTBARPOSITION,
	SENDITEMINHAND,
	SENDANIMATIONLAYER,
	SENDBATTLESTYLE,
	SENDANIMATORPARAMETER,
	EQUIPITEM,
	ENTITYSFX,
	SENDATTACHMENTANCHOR,
	ENTITYVFX,
	ENTITYVOXELLIGHT,
	VOXELANIMATION,
	CONTAINEROPEN,
	CONTAINERSLOTS,
	CONTAINEROP,
	CONTAINERRESULT,
	CONTAINERCLOSE,
	REQUESTSERVERLOGS, // Singleplayer Client in Debug Mode asking for the Server logs (Admin Console)
	SERVERLOG,
	CONSOLECOMMAND, // Server command typed in the Admin Console
	CONSOLERESULT,
	WEATHEROVERRIDE, // Weather forced by the SetWeather command
	MOBSPAWN, // A MOB became visible to a client
	MOBSTATE, // The brain state of a MOB changed (its stance and expression)
	MOBHEALTH, // The health of a MOB changed
	PLAYERATTACK, // A swing of a player's battle style landed (client to Server)
	MOBANIM, // A MOB plays an animator state once (its attacks)
	PLAYERKNOCKBACK, // Hits pushed the player (Server to its client)
	HITAREA, // Debug: the volume of an attack that was executed (SeeHitArea, Server to admin clients)
	MOBTARGET, // The player a MOB targets changed (Server to the clients that see it, for health bars)
	PLAYERBARS, // The health or poise of a player changed (Server to its client, for the HUD)
	PROJSPAWN, // A projectile was launched (Server to the clients with its launch chunk): they fly it themselves
	PROJEND, // A projectile stopped (Server to the same clients)
	PLAYERDEATH, // The player died (Server to its client): the death screen shows until PLAYERRESPAWN
	RESPAWNREQUEST, // Quick Respawn was clicked (client to Server)
	PLAYERRESPAWN, // The dead player respawned at the world spawn (Server to its client): it teleports there
	HITBOXVIEW, // Debug: what SeeHitboxes shows (Server to the admin that ran it)
	HITBOXES, // Debug: the hitboxes near an admin with SeeHitboxes both, as the Server has them (Server to that admin)
	ATTACKHIT, // An attack damaged a creature or a voxel (Server to the clients that see it): they play its hit sound
	PLAYERHURT, // A player lost health to a hit, or died (Server to the clients that see it): they play its hurt or death sound
	ITEMPICKUP, // An entity took a dropped item (Server to the clients that see it): they play its sound
	CRAFTREQUEST, // The player wants to craft (client to Server): asks if the Server has the recipe
	CRAFTANSWER, // If the player can craft it (Server to its client)
	SKILLEXP, // The EXP or the level of a skill of the player changed (Server to its client)
	EXTRACTDENIED, // The player hit a voxel that needs a higher level of a skill, so it won't drop anything (Server to its client)
	WEAPONWEAR, // A weapon of the player lost durability (Server to its client)
	WEAPONBREAK, // The weapon of a player lost the last of its durability (Server to the clients that see the player): they play its sound
	TAKEPRODIGY, // The player wants to take a Prodigy of a skill tree (client to Server)
	PRODIGIES, // The Prodigies the player has (Server to its client), which answers TAKEPRODIGY
	THROWITEM, // The player throws an item (client to Server)
	THROWDENIED // The Server refused the throw (Server to its client): the item is given back
}

public enum NetBroadcast{
	TEST,
	RECEIVED,
	SENT,
	PROCESSED
}

public enum EntityType : byte{
	PLAYER,
	NPC,
	MOB,
	OBJECT,
	DROP,
	VOXEL // SPECIAL, ONLY USED TO GENERALIZE ENTITY RULES TO VOXELS
}
