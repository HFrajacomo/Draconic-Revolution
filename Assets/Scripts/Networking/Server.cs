using System;
using System.Text;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Concurrent;
using static System.Environment;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using Unity.Mathematics;
using Unity.Jobs.LowLevel.Unsafe;

using Random = UnityEngine.Random;

/*
Authoritative side of the game
	Every connection is a NetConnection. Their data is only touched by the main thread: sockets accepted and frames received by
	IO threads are queued and handled in ProcessIncoming(), while sent messages are written once per frame in LateTick()
*/
public class Server {
	public int port = 33000;
	private bool isLocal = false;
	private bool workersLimited = false;
	public bool applicationClose = false;
	public Socket masterSocket;
	private IPEndPoint serverIP;

	// Connections. Temporary ones haven't identified their AccountID yet
	public Dictionary<ulong, NetConnection> connections;
	private Dictionary<ulong, NetConnection> temporaryConnections;
	private ConcurrentQueue<Socket> acceptedSockets = new ConcurrentQueue<Socket>();

	// Filled by socket threads and consumed by the main thread
	public ConcurrentQueue<NetMessage> queue = new ConcurrentQueue<NetMessage>();

	private Dictionary<ulong, ChunkPos> playerToChunk;
	private Dictionary<ulong, Dictionary<int, AnimationData>> playerAnimationStates;
	private Dictionary<ulong, Dictionary<string, EntitySFXData>> playerActiveLoopSFX;
	private List<string> cachedSFXNames = new List<string>();
	private Dictionary<ulong, Dictionary<string, EntityVFXData>> playerActiveVFX;
	private Dictionary<ulong, float> playerVoxelLights;
	private Dictionary<ulong, Dictionary<BoneAnchorType, AttachmentAnchorState>> playerAttachmentAnchors;
	private Dictionary<ulong, int> playerCarryStyles;
	private Dictionary<ulong, uint> playerPositionTimestamps;

	// Players are identified in the network by a NetID that lasts for the session. Dropped items and MOBs use their entity code
	private Dictionary<ulong, uint> playerNetIDs;
	private uint nextNetID = 1;

	// Chunk synchronization
	private HashSet<ChunkPos> chunksToSend = new HashSet<ChunkPos>();
	private HashSet<ChunkPos> queuedChunkChanges = new HashSet<ChunkPos>();
	public ChunkPayloadCache chunkPayloadCache;
	// Deflates the chunks that weren't already deflated in the Region Files. Null in a local Server, whose chunks are never deflated
	private ChunkDeflater chunkDeflater;
	private byte[] deflatedChunk = new byte[16*1024];

	// Entity movement sent at the end of the frame
	private EntityUpdateBatcher entityUpdates = new EntityUpdateBatcher();
	private HashSet<ulong> movedPlayers = new HashSet<ulong>();
	// Dropped items and MOBs that moved this frame, with the time they moved (TimeOfDay.GetEntityTimestamp)
	private Dictionary<AbstractAI, uint> movedEntities = new Dictionary<AbstractAI, uint>();

	public EntityHandler_Server entityHandler = new EntityHandler_Server();
	public ChunkStreamer chunkStreamer;

	// Sends the logs of a local Server to the Admin Console of its player. Null in dedicated Servers
	private ServerLogForwarder logForwarder;

	// AccountIDs allowed to run Server commands in a dedicated Server (see IsAdmin)
	private HashSet<ulong> admins = new HashSet<ulong>();

	// Players that know about each player (connectionGraph[player] = clients that have it spawned)
	public Dictionary<ulong, HashSet<ulong>> connectionGraph;
	private Dictionary<ChunkPos, HashSet<ulong>> playersInChunk;

	public Dictionary<ulong, int> playerRenderDistances = new Dictionary<ulong, int>();

	public ulong firstConnectedID = ulong.MaxValue;

	// Timers
	private float nextConnectionCheck = 0f;
	private float nextSheetFlush = 0f;
	private static readonly float CONNECTION_CHECK_INTERVAL = 1f;
	// Share of an attack's cooldown a player must wait between two swings. Below 1, so network jitter doesn't drop real swings
	private static readonly float PLAYER_ATTACK_COOLDOWN_TOLERANCE = 0.75f;

	// Bytes of a CRAFTREQUEST's recipe. Longer ones are refused without being read
	private static readonly int MAX_RECIPE_SIGNATURE = 1024;
	private static readonly int MAX_LOGGED_SIGNATURE = 300; // Characters

	// Unity Reference
	public ChunkLoader_Server cl;

	// Cache
	private List<ulong> cachedIDs = new List<ulong>();
	private List<ChunkPos> cachedChunks = new List<ChunkPos>();
	private List<uint> cachedPlayerDeletes = new List<uint>();
	private List<uint> cachedDropDeletes = new List<uint>();
	private List<uint> cachedMobDeletes = new List<uint>();
	private List<AbstractAI> cachedEntities = new List<AbstractAI>();
	private byte[] deleteBatchBuffer = new byte[256];

	public Server(ChunkLoader_Server cl){
    	ParseArguments();

    	// Parses config file if is a Dedicated Server
    	if(!this.isLocal){
    		ParseConfigFile();
    	}

		// Initiates Server data
    	connections = new Dictionary<ulong, NetConnection>();
    	temporaryConnections = new Dictionary<ulong, NetConnection>();
    	connectionGraph = new Dictionary<ulong, HashSet<ulong>>();
    	playersInChunk = new Dictionary<ChunkPos, HashSet<ulong>>();
    	playerToChunk = new Dictionary<ulong, ChunkPos>();
		playerAnimationStates = new Dictionary<ulong, Dictionary<int, AnimationData>>();
		playerActiveLoopSFX = new Dictionary<ulong, Dictionary<string, EntitySFXData>>();
		playerActiveVFX = new Dictionary<ulong, Dictionary<string, EntityVFXData>>();
		playerVoxelLights = new Dictionary<ulong, float>();
		playerAttachmentAnchors = new Dictionary<ulong, Dictionary<BoneAnchorType, AttachmentAnchorState>>();
		playerCarryStyles = new Dictionary<ulong, int>();
		playerPositionTimestamps = new Dictionary<ulong, uint>();
		playerNetIDs = new Dictionary<ulong, uint>();

    	this.cl = cl;
    	this.entityHandler.SetChunkLoader(cl);
    	this.chunkStreamer = new ChunkStreamer(this, cl);
    	this.chunkPayloadCache = new ChunkPayloadCache(Constants.SERVER_CHUNK_PAYLOAD_CACHE_MB);

    	if(this.isLocal)
    		this.logForwarder = new ServerLogForwarder(this);
    	else
    		this.chunkDeflater = new ChunkDeflater();

    	if(!this.isLocal){
        	this.masterSocket = new Socket(IPAddress.Any.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
    		this.serverIP = new IPEndPoint(0, this.port);
    	}
        else{
        	this.masterSocket = new Socket(IPAddress.Loopback.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        	this.serverIP = new IPEndPoint(0x0100007F, this.port);
        }

        Debug.Log($"Starting Server at {this.serverIP}");

        this.masterSocket.Bind(this.serverIP);
        this.masterSocket.Listen(byte.MaxValue);

        this.masterSocket.BeginAccept(new AsyncCallback(AcceptCallback), null);
	}

	// Receives command line args and parses them
	private void ParseArguments(){
		bool nextIsWorld = false;
		string[] args = GetCommandLineArgs();

		foreach(string arg in args){
			switch(arg){
				case "-Local":
					this.isLocal = true;
					World.SetToClient();
					Debug.Log("local");
					break;
				case "-World":
					nextIsWorld = true;
					break;
				default:
					if(nextIsWorld){
						Debug.Log("Setting world name to: " + arg);
						World.SetWorldName(arg);
						nextIsWorld = false;
					}
					break;
			}
		}
	}

	// Deals with the reading/writing of config file on Dedicated Servers
	private void ParseConfigFile(){
		Stream file;
		byte[] allBytes;

		// If there is a config file
		if(File.Exists("server.cfg")){
			string text;
			string[] temp;
			Dictionary<string, string> argsDictionary = new Dictionary<string, string>();

			// Parses all arguments
			file = File.Open("server.cfg", FileMode.Open);
			allBytes = new byte[file.Length];
			file.Read(allBytes, 0, (int)file.Length);
			text = System.Text.Encoding.Default.GetString(allBytes);

			// Lines may end in \r, so keys and values are trimmed
			foreach(string argument in text.Split('\n')){
				if(argument.Trim() == "")
					continue;

				temp = argument.Split('=');
				argsDictionary[temp[0].Trim()] = temp.Length > 1 ? temp[1].Trim() : "";
			}

			if(argsDictionary.ContainsKey("admins"))
				ParseAdmins(argsDictionary["admins"]);

			if(argsDictionary.ContainsKey("world_name")){
				// If it's not filled, generate a new name
				if(argsDictionary["world_name"] == ""){
					argsDictionary["world_name"] = GenerateRandomName();
					file.Seek(0, SeekOrigin.End);
					allBytes = System.Text.Encoding.ASCII.GetBytes(argsDictionary["world_name"]);
					file.Write(allBytes, 0, allBytes.Length);
				}

				World.SetWorldName(argsDictionary["world_name"]);
			}

			file.Close();
		}
		// If a config file needs to be created
		else{
			// world_name stays the last line: a generated name is appended to the end of the file
			file = File.Open("server.cfg", FileMode.Create);
			allBytes = System.Text.Encoding.ASCII.GetBytes("admins=\nworld_name=");
			file.Write(allBytes, 0, allBytes.Length);
			file.Close();
			Debug.Log("Generated .cfg file. Please restart!");

			#if UNITY_EDITOR
				UnityEditor.EditorApplication.isPlaying = false;
			#else
				this.applicationClose = true;
				Application.Quit();
			#endif
		}
	}

	public bool IsLocal(){return this.isLocal;}

	// AccountIDs from the "admins=" line of server.cfg, separated by commas
	private void ParseAdmins(string value){
		ulong accountID;

		foreach(string entry in value.Split(',')){
			if(ulong.TryParse(entry.Trim(), out accountID))
				this.admins.Add(accountID);
			else if(entry.Trim() != "")
				Debug.LogWarning("server.cfg: \"" + entry.Trim() + "\" in admins is not an AccountID");
		}
	}

	// Who can run Server commands of the Admin Console: the player of a singleplayer world, or the admins of a dedicated Server
	public bool IsAdmin(ulong accountID){
		return this.isLocal || this.admins.Contains(accountID);
	}

	// Generates a random 8 letter code
	private string GenerateRandomName(){
		StringBuilder sb = new StringBuilder();
		char aux;

		for(int i=0; i<8; i++){
			bool uppercase = Random.Range(0,2) == 0;

			if(uppercase){
				aux = (char)Random.Range(65, 91);
			}
			else{
				aux = (char)Random.Range(97, 123);
			}

			sb.Append(aux);
		}

		return sb.ToString();
	}

	/*
	Connections
	*/

    // IO thread: hands accepted sockets to the main thread
    private void AcceptCallback(IAsyncResult result){
    	Socket client = null;

    	try{
    		client = this.masterSocket.EndAccept(result);
    	}
    	catch(ObjectDisposedException){
    		return;
    	}
    	catch(Exception e){
    		Debug.Log("Failed to accept a connection: " + e.Message);
    	}

    	if(client != null)
    		this.acceptedSockets.Enqueue(client);

    	try{
    		this.masterSocket.BeginAccept(new AsyncCallback(AcceptCallback), null);
    	}
    	catch(ObjectDisposedException){}
    }

    // Starts the connections accepted since the last frame
    private void ProcessAcceptedSockets(){
    	Socket socket;
    	NetConnection connection;
    	ulong temporaryCode;

    	while(this.acceptedSockets.TryDequeue(out socket)){
    		temporaryCode = GetTemporaryCode();
    		connection = new NetConnection(socket, temporaryCode, true, this.queue);
    		this.temporaryConnections.Add(temporaryCode, connection);

    		Debug.Log(connection.GetRemoteAddress() + " has connected with temporary ID " + temporaryCode);

    		connection.Start();

    		NetMessage message = new NetMessage(NetCode.ACCEPTEDCONNECT);
    		this.Send(message.GetMessage(), message.size, temporaryCode, temporary:true);
    	}
    }

	// Gets the first free temporary ID
	private ulong GetTemporaryCode(){
		ulong code = ulong.MaxValue-1;

		while(this.temporaryConnections.ContainsKey(code) || this.connections.ContainsKey(code))
			code--;

		return code;
	}

	// Queues a message to a client given its ID. Messages are written to the sockets at the end of the frame
	public void Send(byte[] data, int length, ulong id, bool temporary=false){
		NetConnection connection;

		if(temporary){
			if(!this.temporaryConnections.TryGetValue(id, out connection))
				return;
		}
		else if(!this.connections.TryGetValue(id, out connection)){
			return;
		}

		connection.Send(data, length);
		NetMessage.Broadcast(NetBroadcast.SENT, data[0], id, length);
	}

	// Sends a message to all IDs connected
	public void SendAll(byte[] data, int length){
		foreach(NetConnection connection in this.connections.Values)
			connection.Send(data, length);
	}

	// Amount of bytes waiting to be written to a client
	public int GetPendingBytes(ulong id){
		NetConnection connection;

		if(this.connections.TryGetValue(id, out connection))
			return connection.PendingBytes();
		return 0;
	}

	// Handles new connections and every message received since the last frame
	public void ProcessIncoming(){
		ProcessAcceptedSockets();

		// Messages that arrive while handling these are left for the next frame
		int queueCount = this.queue.Count;
		NetMessage message;

		for(int i=0; i < queueCount; i++){
			if(!this.queue.TryDequeue(out message))
				break;

			if(message.IsCloseEvent()){
				HandleConnectionClosed(message.GetConnection());
				continue;
			}

			// Messages of connections that were already dropped, like an overwritten login
			if(!message.GetConnection().removed)
				HandleReceivedMessage(message);

			NetBufferPool.Return(message.GetData());
		}
	}

	// Runs at the end of every frame: sends what was gathered during it and writes every queued message to the sockets
	public void LateTick(){
		ProcessQueuedChunkChanges();
		SendEntityUpdates();
		RunTimers();

		if(this.logForwarder != null)
			this.logForwarder.Tick();

		FlushAll();
	}

	private void FlushAll(){
		foreach(NetConnection connection in this.connections.Values)
			connection.Flush();
		foreach(NetConnection connection in this.temporaryConnections.Values)
			connection.Flush();
	}

	private void RunTimers(){
		float now = Time.realtimeSinceStartup;

		if(now >= this.nextConnectionCheck){
			this.nextConnectionCheck = now + CONNECTION_CHECK_INTERVAL;
			CheckTimeout();
			SendHeartbeats();
		}

		if(now >= this.nextSheetFlush){
			this.nextSheetFlush = now + Constants.SERVER_SHEET_FLUSH_SECONDS;
			this.entityHandler.FlushSheets();

			if(this.cl.playerServerInventory != null)
				this.cl.playerServerInventory.FlushWear();
		}
	}

	// Keeps idle clients from timing out
	private void SendHeartbeats(){
		NetMessage message = new NetMessage(NetCode.HEARTBEAT);

		foreach(NetConnection connection in this.connections.Values){
			if(connection.SecondsSinceSend() >= Constants.NET_HEARTBEAT_INTERVAL_SECONDS)
				connection.Send(message.GetMessage(), message.size);
		}
	}

	// Disconnects clients that stopped sending data, including heartbeats
	private void CheckTimeout(){
		this.cachedIDs.Clear();

		foreach(KeyValuePair<ulong, NetConnection> item in this.connections){
			if(item.Value.SecondsSinceReceive() > Constants.NET_SERVER_TIMEOUT_SECONDS)
				this.cachedIDs.Add(item.Key);
		}

		for(int i=0; i < this.cachedIDs.Count; i++)
			Disconnect(this.cachedIDs[i], DisconnectType.TIMEDOUT);

		this.cachedIDs.Clear();

		foreach(KeyValuePair<ulong, NetConnection> item in this.temporaryConnections){
			if(item.Value.SecondsSinceReceive() > Constants.NET_TEMPORARY_TIMEOUT_SECONDS)
				this.cachedIDs.Add(item.Key);
		}

		for(int i=0; i < this.cachedIDs.Count; i++){
			Debug.Log("Temporary ID: " + this.cachedIDs[i] + " has timed out");
			CloseTemporary(this.cachedIDs[i]);
		}
	}

	// A connection was closed by the peer or by an error
	private void HandleConnectionClosed(NetConnection connection){
		NetConnection current;

		if(connection.removed)
			return;

		if(connection.isTemporary){
			CloseTemporary(connection.id);
			return;
		}

		if(this.connections.TryGetValue(connection.id, out current) && current == connection){
			Debug.Log("Connection of ID: " + connection.id + " was closed: " + connection.GetCloseReason());
			Disconnect(connection.id, DisconnectType.LOSTCONNECTION);
		}
	}

	private void CloseTemporary(ulong id){
		NetConnection connection;

		if(!this.temporaryConnections.TryGetValue(id, out connection))
			return;

		connection.removed = true;
		connection.Close(flush:true);
		this.temporaryConnections.Remove(id);
	}

	// Gets the NetID of a player, assigning one if it doesn't have it yet
	public uint GetPlayerNetID(ulong accountID){
		uint netID;

		if(!this.playerNetIDs.TryGetValue(accountID, out netID)){
			netID = this.nextNetID;
			this.nextNetID++;
			this.playerNetIDs.Add(accountID, netID);
		}

		return netID;
	}

	// Gets the ID that identifies an entity in the network
	public uint GetEntityNetID(EntityType type, ulong code){
		if(type == EntityType.PLAYER)
			return GetPlayerNetID(code);
		return (uint)code;
	}

	/* ===========================
	Handling of NetMessages
	*/

	// Discovers what to do with a Message received from a client
	private void HandleReceivedMessage(NetMessage message){
		byte[] data = message.GetData();
		int length = message.GetSize();
		NetConnection connection = message.GetConnection();
		ulong id = connection.id;

		NetMessage.Broadcast(NetBroadcast.PROCESSED, data[0], id, length);

		// Connections that didn't identify themselves can only do it or use the InfoClient protocol
		if(connection.isTemporary){
			switch((NetCode)data[0]){
				case NetCode.SENDCLIENTINFO:
					SendClientInfo(data, connection);
					break;
				case NetCode.REQUESTCHARACTEREXISTENCE:
					RequestCharacterExistence(data, id);
					break;
				case NetCode.SENDCHARSHEET:
					SendCharSheet(data, id, isTemporary:true);
					break;
				case NetCode.DISCONNECTINFO:
					CloseTemporary(id);
					break;
				case NetCode.HEARTBEAT:
					break;
				default:
					Debug.Log("NETMESSAGE " + (NetCode)data[0] + " RECEIVED FROM UNIDENTIFIED CONNECTION " + id);
					break;
			}

			return;
		}

		// A dead player can't act on the world or its inventory until it respawns
		if(IsBlockedWhileDead((NetCode)data[0]) && this.entityHandler.IsPlayerDead(id))
			return;

		switch((NetCode)data[0]){
			case NetCode.HEARTBEAT:
				break;
			case NetCode.REQUESTCHUNKLOAD:
				RequestChunkLoad(data, id);
				break;
			case NetCode.STREAMCENTER:
				StreamCenter(data, id);
				break;
			case NetCode.CHUNKACK:
				ChunkAck(data, id);
				break;
			case NetCode.PLACEBLOCK:
				PlaceBlock(data, id);
				break;
			case NetCode.CLIENTPLAYERPOSITION:
				ClientPlayerPosition(data, id);
				break;
			case NetCode.PLAYERATTACK:
				PlayerAttack(data, id);
				break;
			case NetCode.DISCONNECT:
				Disconnect(id, DisconnectType.QUIT);
				break;
			case NetCode.INTERACT:
				Interact(data, id);
				break;
			case NetCode.CLIENTCHUNK:
				ClientChunk(data, id);
				break;
			case NetCode.DROPITEM:
				DropItem(data, length, id);
				break;
			case NetCode.BATCHLOADBUD:
				BatchLoadBUD(data, id);
				break;
			case NetCode.SENDINVENTORY:
				SendInventory(data, length, id);
				break;
			case NetCode.REQUESTCHARACTERSHEET:
				RequestCharacterSheet(data, id);
				break;
			case NetCode.SENDCHARSHEET:
				SendCharSheet(data, id, isTemporary:false);
				break;
			case NetCode.SENDHOTBARPOSITION:
				SendHotbarPosition(data, id);
				break;
			case NetCode.SENDANIMATIONLAYER:
				SendAnimationLayer(data, id);
				break;
			case NetCode.SENDANIMATORPARAMETER:
				SendAnimatorParameter(data, id);
				break;
			case NetCode.EQUIPITEM:
				EquipItem(data, id);
				break;
			case NetCode.ENTITYSFX:
				EntitySFX(data, id);
				break;
			case NetCode.SENDATTACHMENTANCHOR:
				SendAttachmentAnchor(data, id);
				break;
			case NetCode.ENTITYVFX:
				EntityVFX(data, id);
				break;
			case NetCode.ENTITYVOXELLIGHT:
				EntityVoxelLight(data, id);
				break;
			case NetCode.CONTAINEROP:
				ContainerOp(data, length, id);
				break;
			case NetCode.CONTAINERCLOSE:
				ContainerClose(data, id);
				break;
			case NetCode.REQUESTSERVERLOGS:
				RequestServerLogs(id);
				break;
			case NetCode.CONSOLECOMMAND:
				ReceiveConsoleCommand(data, id);
				break;
			case NetCode.RESPAWNREQUEST:
				RespawnRequest(id);
				break;
			case NetCode.CRAFTREQUEST:
				CraftRequest(data, length, id);
				break;
			case NetCode.TAKEPRODIGY:
				TakeProdigy(data, id);
				break;
			case NetCode.THROWITEM:
				ThrowItem(data, id);
				break;
			default:
				Debug.Log("UNKNOWN NETMESSAGE RECEIVED: " + (NetCode)data[0]);
				break;
		}
	}	

	// Messages a dead player's client may still send (it sent them before it learned it died), and that are ignored
	private static bool IsBlockedWhileDead(NetCode code){
		switch(code){
			case NetCode.PLACEBLOCK:
			case NetCode.PLAYERATTACK:
			case NetCode.INTERACT:
			case NetCode.DROPITEM:
			case NetCode.SENDINVENTORY:
			case NetCode.SENDHOTBARPOSITION:
			case NetCode.EQUIPITEM:
			case NetCode.CONTAINEROP:
			case NetCode.CRAFTREQUEST:
			case NetCode.TAKEPRODIGY:
			case NetCode.THROWITEM:
				return true;
			default:
				return false;
		}
	}

	// Quick Respawn: the dead player respawns now instead of waiting
	private void RespawnRequest(ulong id){
		PlayerAI player = this.entityHandler.FindPlayer(id);

		if(player != null && player.IsDead())
			player.Respawn(true);
	}

	// Captures client info and assigns its AccountID to the connection
	private void SendClientInfo(byte[] data, NetConnection connection){
		ulong id = connection.id;
		int stringSize;
		ulong accountID = NetDecoder.ReadUlong(data, 1);
		int renderDistance = NetDecoder.ReadInt(data, 9); 
		int seed = NetDecoder.ReadInt(data, 13);
		string worldName = NetDecoder.ReadString16(data, 17, out stringSize);
		CharacterSheet sheet;
		uint netID;

		// If AccountID is already online, erase all memory from that connection before starting the new one
		if(this.connections.ContainsKey(accountID)){
			Disconnect(accountID, DisconnectType.LOGINOVERWRITE);
		}

		this.playerRenderDistances[accountID] = renderDistance;
		netID = GetPlayerNetID(accountID);
		
		if(this.isLocal){
			World.worldName = worldName;
			World.worldSeed = seed;
		}

		// Assigns a fixed ID. The connection keeps receiving, so its next messages already use the AccountID
		this.temporaryConnections.Remove(id);
		connection.id = accountID;
		connection.isTemporary = false;
		this.connections.Add(accountID, connection);
		this.connectionGraph.Add(accountID, new HashSet<ulong>());

		// Sends Player Info
		if(this.cl.RECEIVEDWORLDDATA){
			// Sends player data
			PlayerData pdat = this.cl.regionHandler.LoadPlayer(accountID);
			ResolveSpawn(accountID, pdat);
			Vector3 playerPos = pdat.GetPosition();
			Vector3 playerDir = pdat.GetDirection();
			ChunkPos playerChunkPos = new CastCoord(playerPos).GetChunkPos();
			HashSet<ulong> players;
			int inventoryLength;
			bool isEmptyInventory;

			pdat.SetOnline(true);

			// Add to Chunk graph
			if(!this.playersInChunk.TryGetValue(playerChunkPos, out players)){
				players = new HashSet<ulong>();
				this.playersInChunk.Add(playerChunkPos, players);
			}

			players.Add(accountID);
			this.playerToChunk[accountID] = playerChunkPos;

			this.entityHandler.GetSheet(accountID);

			NetMessage message = new NetMessage(NetCode.SENDSERVERINFO);
			message.SendServerInfo(playerPos.x, playerPos.y, playerPos.z, playerDir.x, playerDir.y, playerDir.z, this.cl.time.days, this.cl.time.hours, this.cl.time.minutes, netID);
			this.Send(message.GetMessage(), message.size, accountID);

			// Sends player inventory data
			NetMessage inventoryMessage = new NetMessage(NetCode.SENDINVENTORY);
			this.cl.playerServerInventory.ForgetWearLog(accountID);
			inventoryLength = this.cl.playerServerInventory.LoadInventoryIntoBuffer(accountID, out isEmptyInventory);
			inventoryMessage.SendInventory(this.cl.playerServerInventory.GetBuffer(), inventoryLength);
			this.Send(inventoryMessage.GetMessage(), inventoryMessage.size, accountID);

			// Sends global weather noise data
			NetMessage weatherMessage = new NetMessage(NetCode.SENDNOISE);
			weatherMessage.SendNoise(GenerationSeed.weatherNoise, World.worldSeed);
			this.Send(weatherMessage.GetMessage(), weatherMessage.size, accountID);

			SendWeatherOverride(accountID);
		}

		this.cl.RECEIVEDWORLDDATA = true;

		if(this.firstConnectedID == ulong.MaxValue)
			this.firstConnectedID = accountID;

		Debug.Log("Temporary ID: " + id + " was assigned to ID: " + accountID);

		// Players always join with the Normal Hotbar selected and their weapon sheathed
		sheet = this.entityHandler.GetSheet(accountID);

		if(!sheet.IsInNormalHotbar()){
			sheet.SetIsInNormalHotbar(true);
			this.entityHandler.MarkSheetDirty(accountID);
		}

    	bool isEmpty;
		byte hotbarSlot = sheet.GetHotbarSlot();
		this.cl.playerServerInventory.LoadInventoryIntoBuffer(accountID, out isEmpty);

		ItemStack its = this.cl.playerServerInventory.GetSlot(accountID, hotbarSlot).GetItemStack();
		its.GetItem().OnHoldServer(this.cl, its, accountID);
	}

	// Client reports a chunk of its StreamWindow that it's missing
	private void RequestChunkLoad(byte[] data, ulong id){
		this.chunkStreamer.Resync(id, NetDecoder.ReadChunkPos(data, 1));
	}

	// Sends a loaded chunk to a client and the entities in it. Returns the size of the chunk message
	// Streamed chunks count towards the client's streaming window
	public int SendChunkToClient(ChunkPos pos, ulong id, bool stream){
		HashSet<ulong> clients;
		HashSet<ulong> players;
		byte[] payload;
		int length;

		if(!this.cl.loadedChunks.TryGetValue(pos, out clients)){
			clients = new HashSet<ulong>();
			this.cl.loadedChunks.Add(pos, clients);
		}

		clients.Add(id);

		GetChunkPayload(this.cl.GetChunk(pos), out payload, out length);
		payload[0] = (byte)(stream ? NetCode.STREAMCHUNK : NetCode.SENDCHUNK);
		this.Send(payload, length, id);

		// Players in the chunk
		if(this.playersInChunk.TryGetValue(pos, out players)){
			foreach(ulong code in players){
				if(code == id)
					continue;
				if(!this.connections.ContainsKey(code))
					continue;

				ShowPlayerTo(code, id);
			}
		}

		// Dropped items and MOBs in the chunk
		this.entityHandler.GetNetworkedEntitiesInChunk(pos, this.cachedEntities);

		for(int i=0; i < this.cachedEntities.Count; i++)
			SendEntitySpawn(this.cachedEntities[i], id);

		return length;
	}

	// Spawns a player for a client, with everything needed to show its current state
	private void ShowPlayerTo(ulong player, ulong recipient){
		HashSet<ulong> graph;
		PlayerData pdat = this.cl.regionHandler.allPlayerData[player];
		CharacterSheet sheet = this.entityHandler.GetSheet(player);

		if(sheet == null)
			return;

		if(this.connectionGraph.TryGetValue(player, out graph))
			graph.Add(recipient);

		NetMessage message = new NetMessage(NetCode.PLAYERSPAWN);
		message.PlayerSpawn(GetPlayerNetID(player), player, new float3(pdat.posX, pdat.posY, pdat.posZ), pdat.dirX, pdat.dirY, GetPlayerPositionTimestamp(player), sheet);
		this.Send(message.GetMessage(), message.size, recipient);

		SendItemInHandSnapshot(player, recipient);
		SendBattleStyleSnapshot(player, recipient);
		SendAttachmentAnchorSnapshot(player, recipient);
		SendAnimationSnapshot(player, recipient);
		SendAnimatorParameterSnapshot(player, recipient);
		SendEntitySFXSnapshot(player, recipient);
		SendEntityVFXSnapshot(player, recipient);
		SendVoxelLightSnapshot(player, recipient);
	}

	// Spawns a dropped item or MOB for a client (see AbstractAI.TryBuildSpawnMessage)
	private void SendEntitySpawn(AbstractAI ai, ulong recipient){
		NetMessage message;

		if(ai.TryBuildSpawnMessage(out message))
			this.Send(message.GetMessage(), message.size, recipient);
	}

	// Spawns a newly created dropped item or MOB for every client that has its chunk
	public void BroadcastEntitySpawn(AbstractAI ai){
		NetMessage message;

		if(ai.TryBuildSpawnMessage(out message))
			SendToClients(ai.GetChunkPos(), message);
	}

	// Sends the movement of a dropped item or MOB at the end of the frame
	// It's stamped with the time of the tick it moved in and not of the frame, so clients see it move at an even speed
	public void MarkEntityMoved(AbstractAI ai){
		this.movedEntities[ai] = this.cl.time.GetEntityTimestamp();
	}

	// Spawns or deletes a dropped item or MOB for the clients that started or stopped seeing it after it changed chunks
	public void MoveEntityBetweenChunks(AbstractAI ai, ChunkPos previousChunk){
		HashSet<ulong> previousClients;
		HashSet<ulong> newClients;
		ChunkPos newChunk = ai.GetChunkPos();
		bool hasPrevious = this.cl.loadedChunks.TryGetValue(previousChunk, out previousClients);
		bool hasNew = this.cl.loadedChunks.TryGetValue(newChunk, out newClients);

		if(hasPrevious){
			NetMessage killMessage = new NetMessage(NetCode.ENTITYDELETE);
			killMessage.EntityDelete(ai.type, (uint)ai.entityCode);

			foreach(ulong client in previousClients){
				if(hasNew && newClients.Contains(client))
					continue;

				this.Send(killMessage.GetMessage(), killMessage.size, client);
			}
		}

		if(hasNew){
			NetMessage spawnMessage;

			if(!ai.TryBuildSpawnMessage(out spawnMessage))
				return;

			foreach(ulong client in newClients){
				if(hasPrevious && previousClients.Contains(client))
					continue;

				this.Send(spawnMessage.GetMessage(), spawnMessage.size, client);
			}
		}
	}

	// Deletes an entity for every client that has its chunk
	public void SendEntityDelete(EntityType type, ulong code, ChunkPos pos){
		NetMessage message = new NetMessage(NetCode.ENTITYDELETE);
		message.EntityDelete(type, GetEntityNetID(type, code));
		SendToClients(pos, message);
	}

	// Deletes the connection between a client and a chunk and the entities in it
	public void UnloadChunkForClient(ChunkPos pos, ulong id){
		HashSet<ulong> players;
		HashSet<ulong> graph;

		this.cachedPlayerDeletes.Clear();
		this.cachedDropDeletes.Clear();
		this.cachedMobDeletes.Clear();

        if(this.playersInChunk.TryGetValue(pos, out players)){
	        foreach(ulong code in players){
	        	if(code == id)
	        		continue;

	        	if(this.connectionGraph.TryGetValue(code, out graph))
	        		graph.Remove(id);

	        	this.cachedPlayerDeletes.Add(GetPlayerNetID(code));
	        }

	        players.Remove(id);
	    }

	    // Entities that were already deleted or that moved to another chunk aren't included
	    this.entityHandler.GetNetworkedEntitiesInChunk(pos, this.cachedEntities);

	    for(int i=0; i < this.cachedEntities.Count; i++){
	    	if(this.cachedEntities[i].type == EntityType.MOB)
	    		this.cachedMobDeletes.Add((uint)this.cachedEntities[i].entityCode);
	    	else
	    		this.cachedDropDeletes.Add((uint)this.cachedEntities[i].entityCode);
	    }

	    SendEntityDeleteBatch(id, this.cachedPlayerDeletes, this.cachedDropDeletes, this.cachedMobDeletes);

        if(this.cl.UnloadChunk(pos, id))
	    	this.entityHandler.UnloadChunk(pos);
	}

	/*
	Deletes many entities of a client in a single message
		{CODE}[PlayerCount 2][NetIDs 4 each][DropCount 2][IDs 4 each][MobCount 2][IDs 4 each]
	*/
	private void SendEntityDeleteBatch(ulong id, List<uint> players, List<uint> drops, List<uint> mobs){
		if(players.Count == 0 && drops.Count == 0 && mobs.Count == 0)
			return;

		int size = 7 + (players.Count + drops.Count + mobs.Count) * 4;
		int offset = 1;

		if(this.deleteBatchBuffer.Length < size)
			this.deleteBatchBuffer = new byte[Math.Max(size, this.deleteBatchBuffer.Length*2)];

		this.deleteBatchBuffer[0] = (byte)NetCode.ENTITYDELETEBATCH;
		NetDecoder.WriteUshort((ushort)players.Count, this.deleteBatchBuffer, offset);
		offset += 2;

		for(int i=0; i < players.Count; i++){
			NetDecoder.WriteUint(players[i], this.deleteBatchBuffer, offset);
			offset += 4;
		}

		NetDecoder.WriteUshort((ushort)drops.Count, this.deleteBatchBuffer, offset);
		offset += 2;

		for(int i=0; i < drops.Count; i++){
			NetDecoder.WriteUint(drops[i], this.deleteBatchBuffer, offset);
			offset += 4;
		}

		NetDecoder.WriteUshort((ushort)mobs.Count, this.deleteBatchBuffer, offset);
		offset += 2;

		for(int i=0; i < mobs.Count; i++){
			NetDecoder.WriteUint(mobs[i], this.deleteBatchBuffer, offset);
			offset += 4;
		}

		this.Send(this.deleteBatchBuffer, offset, id);
	}

	// Receives the center of a client's StreamWindow
	private void StreamCenter(byte[] data, ulong id){
		ChunkPos center = NetDecoder.ReadChunkPos(data, 1);
		int verticalLayer = (sbyte)data[10];

		// Only a player whose client info arrived has one
		if(this.playerRenderDistances.ContainsKey(id))
			this.playerRenderDistances[id] = Mathf.Clamp(data[11], 1, World.MAX_RENDER_DISTANCE);

		this.chunkStreamer.SetStreamCenter(id, center, verticalLayer);
	}

	// Receives the amount of streamed chunks a client consumed
	private void ChunkAck(byte[] data, ulong id){
		int consumed = NetDecoder.ReadUshort(data, 1);
		int backlog = NetDecoder.ReadUshort(data, 3);

		this.chunkStreamer.ChunkAck(id, consumed, backlog);
	}

	/*
	Voxels
	*/

	// Receives a block placement from a client
	private void PlaceBlock(byte[] data, ulong id){
		ChunkPos pos = NetDecoder.ReadChunkPos(data, 1);
		int x, y, z;
		int facing = (sbyte)data[12];
		ushort blockCode = NetDecoder.ReadUshort(data, 13);
		byte slot = data[15];
		byte newQuantity = data[16];
		byte inventoryCode = data[17];
		ushort itemID = NetDecoder.ReadUshort(data, 18);
		byte actionSlot = data[20];
		ushort actionID = NetDecoder.ReadUshort(data, 21);
		bool inJump = NetDecoder.ReadBool(data, 23);

		NetDecoder.ReadLocalPos(data, 10, out x, out y, out z);

		ApplyPlace(id, pos, x, y, z, facing, blockCode, slot, newQuantity, inventoryCode, itemID, actionSlot, actionID, inJump);
	}

	// Places a block or object for a player, giving the item back if the placement is not allowed
	private void ApplyPlace(ulong id, ChunkPos pos, int x, int y, int z, int facing, ushort blockCode, byte slot, byte newQuantity, byte inventoryCode, ushort itemID, byte actionSlot, ushort actionID, bool inJump){
		CastCoord lastCoord = new CastCoord(pos, x, y, z);
		ChunkPos chunkPos = lastCoord.GetChunkPos();
		ItemStack heldStack;
		Chunk chunk;
		bool allowed;

		// Chunk is not loaded in the server, so the item must be given back
		if(!this.cl.Contains(chunkPos)){
			SendPlacementDenied(id, itemID, inventoryCode, slot, actionSlot, actionID, lastCoord);
			return;
		}

		chunk = this.cl.GetChunk(chunkPos);

		// Repeated placements of the same voxel can arrive before the client learns it was placed
		if(chunk.data.GetCell(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ) != 0){
			SendPlacementDenied(id, itemID, inventoryCode, slot, actionSlot, actionID, lastCoord);
			return;
		}

		if(blockCode <= ushort.MaxValue/2)
			allowed = VoxelLoader.GetBlock(blockCode).PlacementRule(chunkPos, lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, facing, cl);
		else
			allowed = VoxelLoader.GetObject(blockCode).PlacementRule(chunkPos, lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, facing, cl);

		if(!allowed){
			SendPlacementDenied(id, itemID, inventoryCode, slot, actionSlot, actionID, lastCoord);
			return;
		}

		// Voxels that add to the terrain collider can't be placed inside players or MOBs
		if(VoxelLoader.CheckAddsToCollider(blockCode) && (IsInsidePlayer(id, inJump, chunkPos, lastCoord.GetWorldX(), lastCoord.GetWorldY(), lastCoord.GetWorldZ()) || IsInsideMob(chunkPos, lastCoord.GetWorldX(), lastCoord.GetWorldY(), lastCoord.GetWorldZ()))){
			SendPlacementDenied(id, itemID, inventoryCode, slot, actionSlot, actionID, lastCoord);
			return;
		}

		// Actually places block/asset into terrain
		chunk.data.SetCell(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, blockCode);

		// If doesn't have special place handling
		if(!VoxelLoader.CheckCustomPlace(blockCode)){
			EmitBlockUpdate(BUDCode.CHANGE, lastCoord.GetWorldX(), lastCoord.GetWorldY(), lastCoord.GetWorldZ(), 0, cl);

			if(blockCode <= ushort.MaxValue/2){
				VoxelLoader.GetBlock(blockCode).OnPlace(chunkPos, lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, facing, cl);
				VoxelLoader.GetBlock(blockCode).OnPlayerPlace(chunkPos, lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, facing, id, cl);
			}
			else{
				VoxelLoader.GetObject(blockCode).OnPlace(chunkPos, lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, facing, cl);
				VoxelLoader.GetObject(blockCode).OnPlayerPlace(chunkPos, lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, facing, id, cl);
			}

			// Blocks of a skill tree only give EXP when they're natural (see TryExtract)
			if(SkillTreeLoader.GetNode(blockCode) != null)
				chunk.metadata.SetState(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, PlacedFlag.Set(chunk.metadata.GetState(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ)));

			// Sends the updated voxel to loaded clients
			SendBlockUpdate(BUDCode.PLACE, chunkPos, lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, blockCode, chunk.metadata.GetState(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ), chunk.metadata.GetHP(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ));
			this.cl.regionHandler.SaveChunk(chunk);
		}
		// If has special handling
		else{
			if(blockCode <= ushort.MaxValue/2){
				VoxelLoader.GetBlock(blockCode).OnPlace(chunkPos, lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, facing, cl);
				VoxelLoader.GetBlock(blockCode).OnPlayerPlace(chunkPos, lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, facing, id, cl);
			}
			else{
				VoxelLoader.GetObject(blockCode).OnPlace(chunkPos, lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, facing, cl);
				VoxelLoader.GetObject(blockCode).OnPlayerPlace(chunkPos, lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, facing, id, cl);
			}
		}

		// The stack is captured before its quantity changes, so its Unhold event can run if it's used up
		heldStack = this.cl.playerServerInventory.GetSlot(id, inventoryCode, slot).GetItemStack();
		this.cl.playerServerInventory.ChangeQuantity(id, inventoryCode, slot, newQuantity);

		// If quantity becomes zero or less, runs OnUnhold
		if(newQuantity <= 0){
			if(heldStack != null)
				heldStack.GetItem().OnUnholdServer(this.cl, heldStack, id);

			NetMessage unholdMessage = new NetMessage(NetCode.SENDITEMINHAND);
			unholdMessage.SendItemInHand(GetPlayerNetID(id), true, 0, 0);
			this.SendToClientsExcept(id, unholdMessage);
		}

		// Make entities in this chunk update their TerrainVision
		this.entityHandler.SetRefreshVision(chunkPos);
	}

	/*
	Whether a voxel is inside any player, the placer included. A player's hitbox can cross into neighbor chunks, so the players of the
	8 horizontal neighbors are checked too. A jumping placer can place inside the voxel at their feet, which the flag only allows for themselves
	*/
	private bool IsInsidePlayer(ulong placerID, bool placerInJump, ChunkPos pos, int x, int y, int z){
		HashSet<ulong> players;
		PlayerData pdat;
		CharacterSheet sheet;
		Race race;

		for(int dx=-1; dx <= 1; dx++){
			for(int dz=-1; dz <= 1; dz++){
				if(!this.playersInChunk.TryGetValue(new ChunkPos(pos.x+dx, pos.z+dz, pos.y), out players))
					continue;

				foreach(ulong code in players){
					if(!this.cl.regionHandler.allPlayerData.TryGetValue(code, out pdat))
						continue;

					sheet = this.entityHandler.FindSheet(code);
					race = sheet != null ? sheet.GetRace() : Race.HUMAN;

					if(!pdat.CheckValidPlacement(x, y, z, PlayerHitbox.GetScale(race), code == placerID && placerInJump))
						return true;
				}
			}
		}

		return false;
	}

	/*
	Whether a voxel is inside any MOB, dormant ones included. A MOB's hitbox can cross into neighbor chunks, so the MOBs of the
	8 horizontal neighbors and of the layers right above and below are checked too
	*/
	private bool IsInsideMob(ChunkPos pos, int x, int y, int z){
		List<int> slots;
		AbstractAI ai;

		for(int dy=-1; dy <= 1; dy++){
			for(int dx=-1; dx <= 1; dx++){
				for(int dz=-1; dz <= 1; dz++){
					slots = this.entityHandler.registry.GetChunkSlots(new ChunkPos(pos.x+dx, pos.z+dz, pos.y+dy), EntityType.MOB);

					if(slots == null)
						continue;

					for(int i=0; i < slots.Count; i++){
						ai = this.entityHandler.registry.Get(slots[i]);

						if(ai == null || ai.markedForDelete)
							continue;

						if(EntityHitbox.OverlapsVoxel(ai.position, ai.definition.hitbox, x, y, z))
							return true;
					}
				}
			}
		}

		return false;
	}

	/*
	Moves a player whose hitbox would spawn inside collidable voxels up its voxel column, to the lowest spot with 2 free voxels,
	centered on the column. Must run before the position is sent in SENDSERVERINFO
	*/
	public void ResolveSpawn(ulong id, PlayerData pdat){
		CharacterSheet sheet = this.entityHandler.FindSheet(id);
		Vector3 scale = PlayerHitbox.GetScale(sheet != null ? sheet.GetRace() : Race.HUMAN);
		Vector3 pos = pdat.GetPosition();
		float3 root = new float3(pos.x, pos.y, pos.z);
		float bottom = pos.y + PlayerHitbox.GetBottomOffset(scale);
		int worldTop = Chunk.chunkDepth * ((int)ChunkDepthID.SURFACE + 1);
		int minX = Mathf.FloorToInt(pos.x - 1f), maxX = Mathf.CeilToInt(pos.x + 1f);
		int minZ = Mathf.FloorToInt(pos.z - 1f), maxZ = Mathf.CeilToInt(pos.z + 1f);
		int minY = Mathf.FloorToInt(bottom), maxY = Mathf.CeilToInt(bottom + 3f);
		bool blocked = false;
		int cx, cz, v;

		for(int x=minX; x <= maxX && !blocked; x++){
			for(int z=minZ; z <= maxZ && !blocked; z++){
				for(int y=minY; y <= maxY && !blocked; y++){
					if(PlayerHitbox.OverlapsVoxel(root, pdat.dirY, scale, x, y, z) && this.cl.IsCollidableAt(x, y, z))
						blocked = true;
				}
			}
		}

		if(!blocked)
			return;

		cx = new CastCoord(pos.x, pos.y, pos.z).GetWorldX();
		cz = new CastCoord(pos.x, pos.y, pos.z).GetWorldZ();
		v = Mathf.Clamp(Mathf.RoundToInt(bottom), 0, worldTop-2);

		while(v < worldTop-2 && (this.cl.IsCollidableAt(cx, v, cz) || this.cl.IsCollidableAt(cx, v+1, cz)))
			v++;

		pdat.SetPosition(cx, v - 0.5f - PlayerHitbox.GetBottomOffset(scale), cz);

		Debug.Log("Player " + id + " would spawn inside terrain at " + pos + " and was moved to " + pdat.GetPosition());
	}

	/*
	Breaks the voxel in a position, running its break events
		breaker: who broke it, or null. A voxel in a skill tree only drops for a player with its node (TryExtract), but it always breaks
	*/
	public void ApplyBreak(ChunkPos pos, int x, int y, int z, AbstractAI breaker=null){
		Chunk chunk;
		ushort blockCode;
		CastCoord lastCoord;
		bool placed;

		if(!this.cl.Contains(pos))
			return;

		chunk = this.cl.GetChunk(pos);
		blockCode = chunk.data.GetCell(x, y, z);
		placed = PlacedFlag.IsPlaced(chunk.metadata.GetState(x, y, z)); // Before the metadata is reset
		lastCoord = new CastCoord(pos, x, y, z);

		// If doesn't has special break handling
		if(!VoxelLoader.CheckCustomBreak(blockCode)){
			// Actually breaks new block and updates chunk
			chunk.data.SetCell(x, y, z, 0);
			chunk.metadata.Reset(x, y, z);

			// Triggers OnBreak
			if(TryExtract(blockCode, placed, breaker)){
				if(blockCode <= ushort.MaxValue/2)
					VoxelLoader.GetBlock(blockCode).OnBreak(pos, x, y, z, this.cl);
				else
					VoxelLoader.GetObject(blockCode).OnBreak(pos, x, y, z, this.cl);
			}

			EmitBlockUpdate(BUDCode.BREAK, lastCoord.GetWorldX(), lastCoord.GetWorldY(), lastCoord.GetWorldZ(), 0, this.cl);
		}
		// If has special break handlings
		else{
			if(blockCode <= ushort.MaxValue/2)
				VoxelLoader.GetBlock(blockCode).OnBreak(pos, x, y, z, this.cl);
			else
				VoxelLoader.GetObject(blockCode).OnBreak(pos, x, y, z, this.cl);
		}

		// Sends the updated voxel to loaded clients
		this.entityHandler.SetRefreshVision(pos);
		SendBlockUpdate(BUDCode.BREAK, pos, x, y, z, 0, ushort.MaxValue, ushort.MaxValue);
		this.cl.regionHandler.SaveChunk(chunk);
	}

	/*
	Whether a broken voxel gives its items to who broke it, going by the node it has in a skill tree (SkillTreeLoader). Players with the node get its EXP
		Anything that isn't a player counts as level 1. Players without the node were already told which one they need (WarnExtract)
		placed: a player placed the voxel (PlacedFlag). It needs the node too, but gives no EXP
	*/
	private bool TryExtract(ushort blockCode, bool placed, AbstractAI breaker){
		SkillNode node = SkillTreeLoader.GetNode(blockCode);
		SkillExp skill;

		if(node == null)
			return true;

		skill = GetPlayerSkill(node.skill, breaker);

		if(skill == null)
			return node.IsReached(1);
		if(!node.IsReached(skill.GetLevel()))
			return false;

		if(!placed && node.exp > 0 && !skill.IsMaxLevel()){
			if(skill.Add(node.exp))
				RefreshGrowth(breaker);

			SendSkillExp(breaker, node.skill, skill);
		}

		return true;
	}

	// Puts a skill of a player at the start of a level, with the attributes that it gives (SetLevelCommand)
	public void SetSkillLevel(AbstractAI player, SkillType skill, byte level){
		SkillExp exp = new SkillExp(level, 0);

		this.entityHandler.GetSheet(player.entityCode).SetSkill(skill, exp);
		RefreshGrowth(player);
		SendSkillExp(player, skill, exp);
	}

	// The EXP or the level of a skill of a player changed: it's saved, and its client is told
	private void SendSkillExp(AbstractAI player, SkillType skill, SkillExp exp){
		NetMessage message = new NetMessage(NetCode.SKILLEXP);

		this.entityHandler.MarkSheetDirty(player.entityCode);
		message.SendSkillExp(skill, exp);
		this.Send(message.GetMessage(), message.size, player.entityCode);
	}

	// What gives attributes to a player changed. Its client calculates the same, and gets the health and poise
	private void RefreshGrowth(AbstractAI player){
		this.entityHandler.GetSheet(player.entityCode).RefreshGrowth();
		this.entityHandler.combat.MarkBarsChanged(player);
	}

	/*
	A player wants to take a Prodigy. It uses one of its slots and is never given back
		The answer has every Prodigy of the player, so its client is right even if it was refused
	*/
	private void TakeProdigy(byte[] data, ulong id){
		Prodigy prodigy = SkillTreeLoader.GetProdigy((SkillType)data[1], data[2]);
		AbstractAI player;
		CharacterSheet sheet;
		NetMessage message;

		if(prodigy == null || !this.entityHandler.ContainsSheet(id))
			return;
		if(!this.entityHandler.registry.TryGet(new EntityKey(EntityType.PLAYER, id), out player) || player.markedForDelete)
			return;

		sheet = this.entityHandler.GetSheet(id);

		if(sheet.CanTakeProdigy(prodigy)){
			sheet.AddProdigy(prodigy);
			RefreshGrowth(player);
			this.entityHandler.MarkSheetDirty(id);
		}

		message = new NetMessage(NetCode.PRODIGIES);
		message.SendProdigies(sheet);
		this.Send(message.GetMessage(), message.size, id);
	}

	// Whether an attacker is a player without the node of a voxel, so they damage it less (DamageResolver.ResolveVoxel) and it drops nothing for them
	public bool IsMissingNode(ushort blockCode, AbstractAI attacker){
		SkillNode node = SkillTreeLoader.GetNode(blockCode);
		SkillExp skill;

		if(node == null)
			return false;

		skill = GetPlayerSkill(node.skill, attacker);
		return skill != null && !node.IsReached(skill.GetLevel());
	}

	// Tells a player who damaged a voxel without having its node (IsMissingNode) that it will drop nothing. Sent on every hit (VoxelDamageApplier), so they can stop before it breaks
	public void WarnExtract(ushort blockCode, AbstractAI attacker){
		NetMessage message = new NetMessage(NetCode.EXTRACTDENIED);

		message.ExtractDenied(blockCode);
		this.Send(message.GetMessage(), message.size, attacker.entityCode);
	}

	// Takes durability from the weapon in a player's main hand, and tells its client. If that broke it, everyone close hears it. Called by the CombatSystem for what the player's hits dealt
	public void WearWeapon(ulong id, uint amount){
		BaseWeaponPlayerInventorySlot slot = BattleStyleDeterminator.GetMainWeaponSlot(this.cl, id);
		WeaponWearChange change;
		NetMessage message;

		if(slot == null || !this.cl.playerServerInventory.AddWear(id, slot, amount, out change))
			return;

		message = new NetMessage(NetCode.WEAPONWEAR);
		message.WeaponWear(change);
		this.Send(message.GetMessage(), message.size, id);

		// A broken weapon doesn't wear out any more (AddWear), so this happens once
		if(slot.IsBroken()){
			message = new NetMessage(NetCode.WEAPONBREAK);
			message.WeaponBreak(id);
			this.SendToClients(id, message);
		}
	}

	// A skill of a player. Null for anything else, like a monster
	private SkillExp GetPlayerSkill(SkillType skill, AbstractAI entity){
		if(entity == null || entity.type != EntityType.PLAYER || !this.entityHandler.ContainsSheet(entity.entityCode))
			return null;

		return this.entityHandler.GetSheet(entity.entityCode).GetSkill(skill);
	}

	// Tells a client its placement was denied, echoing the origin of the placed item so it can be given back to the same slot,
	// and the voxel it was placed in, so its predicted collision can be removed
	private void SendPlacementDenied(ulong id, ushort itemID, byte inventoryCode, byte slot, byte actionSlot, ushort actionID, CastCoord coord){
		NetMessage denied = new NetMessage(NetCode.PLACEMENTDENIED);
		denied.PlacementDenied(itemID, inventoryCode, slot, actionSlot, actionID, coord.GetChunkPos(), coord.blockX, coord.blockY, coord.blockZ);
		this.Send(denied.GetMessage(), denied.size, id);
	}

	// Receives an Interaction command from client
	private void Interact(byte[] data, ulong id){
		ChunkPos pos = NetDecoder.ReadChunkPos(data, 1);
		int x, y, z;
		int facing = (sbyte)data[12];
		int callback;

		NetDecoder.ReadLocalPos(data, 10, out x, out y, out z);

		CastCoord current = new CastCoord(pos, x, y, z);

		ushort blockCode = this.cl.GetBlock(current);

		if(blockCode <= ushort.MaxValue/2){
			callback = VoxelLoader.GetBlock(blockCode).OnInteract(pos, current.blockX, current.blockY, current.blockZ, this.cl);
			callback |= VoxelLoader.GetBlock(blockCode).OnPlayerInteract(pos, current.blockX, current.blockY, current.blockZ, id, this.cl);
		}
		else{
			callback = VoxelLoader.GetObject(blockCode).OnInteract(pos, current.blockX, current.blockY, current.blockZ, this.cl);
			callback |= VoxelLoader.GetObject(blockCode).OnPlayerInteract(pos, current.blockX, current.blockY, current.blockZ, id, this.cl);
		}

		// Actual handling of message
		CallbackHandler(callback, pos, current, facing);		
	}

	// Receives a BatchLoadBUD request from client, with the voxels of a chunk that have load events
	private void BatchLoadBUD(byte[] data, ulong id){
		ChunkPos pos = NetDecoder.ReadChunkPos(data, 1);
		int count = NetDecoder.ReadUshort(data, 10);
		int x, y, z;
		ushort blockCode;
		CastCoord lastCoord;

		if(!this.cl.Contains(pos))
			return;

		for(int i=0; i < count; i++){
			NetDecoder.ReadLocalPos(data, 12 + i*2, out x, out y, out z);
			lastCoord = new CastCoord(pos, x, y, z);
			blockCode = this.cl.GetBlock(lastCoord);

			if(blockCode <= ushort.MaxValue/2)
				VoxelLoader.GetBlock(blockCode).OnLoad(lastCoord, this.cl);
			else
				VoxelLoader.GetObject(blockCode).OnLoad(lastCoord, this.cl);
		}

		this.SendAccumulatedChunks();
	}

	/*
	Chunk synchronization
	*/

	// Sends the complete data of a single voxel to every client that has its chunk
	public void SendBlockUpdate(BUDCode type, ChunkPos pos, int x, int y, int z, ushort blockCode, ushort state, ushort hp){
		NetMessage message = new NetMessage(NetCode.BLOCKUPDATE);
		message.BlockUpdate(type, pos, x, y, z, blockCode, state, hp);
		SendToClients(pos, message);

		// Clients already have the current data of this voxel
		if(this.cl.Contains(pos)){
			ChunkChangeSet changes = this.cl.GetChunk(pos).changeSet;

			if(changes != null)
				changes.Forget(ChunkChangeSet.GetIndex(x, y, z));
		}
	}

	// Sends the voxels of a chunk changed since it was last synchronized to every client that has it
	// Falls back to the whole chunk if the changes are unknown or too many
	public void SendChunkChanges(ChunkPos pos){
		Chunk chunk;
		HashSet<ulong> clients;
		ChunkChangeSet changes;
		int x, y, z;

		if(!this.cl.Contains(pos))
			return;

		chunk = this.cl.GetChunk(pos);
		changes = chunk.changeSet;

		if(!this.cl.loadedChunks.TryGetValue(pos, out clients) || clients.Count == 0){
			if(changes != null)
				changes.Clear();
			return;
		}

		if(changes == null || changes.IsOverflowed() || changes.Count() == 0){
			SendWholeChunk(chunk, clients);
		}
		else{
			NetMessage message = new NetMessage(NetCode.BLOCKBATCH);
			message.BlockBatch(pos);

			foreach(int index in changes.GetChanges()){
				ChunkChangeSet.GetCoords(index, out x, out y, out z);
				message.AddBlockBatch(x, y, z, chunk.data.GetCell(x, y, z), chunk.metadata.GetState(x, y, z), chunk.metadata.GetHP(x, y, z));
			}

			foreach(ulong client in clients)
				this.Send(message.GetMessage(), message.size, client);
		}

		if(changes != null)
			changes.Clear();
	}

	// Sends the changes of a chunk at the end of the frame, merging every change made to it until then
	public void QueueChunkChanges(ChunkPos pos){
		this.queuedChunkChanges.Add(pos);
	}

	private void ProcessQueuedChunkChanges(){
		if(this.queuedChunkChanges.Count == 0)
			return;

		foreach(ChunkPos pos in this.queuedChunkChanges)
			SendChunkChanges(pos);

		this.queuedChunkChanges.Clear();
	}

	// Sends the whole chunk to every client that has it. Used when the chunk was changed in ways that can't be tracked
	public void SendWholeChunk(ChunkPos pos){
		HashSet<ulong> clients;

		if(!this.cl.Contains(pos))
			return;

		Chunk chunk = this.cl.GetChunk(pos);

		if(chunk.changeSet != null)
			chunk.changeSet.MarkAll();

		if(this.cl.loadedChunks.TryGetValue(pos, out clients) && clients.Count > 0)
			SendWholeChunk(chunk, clients);

		if(chunk.changeSet != null)
			chunk.changeSet.Clear();
	}

	private void SendWholeChunk(Chunk chunk, HashSet<ulong> clients){
		byte[] payload;
		int length;

		GetChunkPayload(chunk, out payload, out length);
		payload[0] = (byte)NetCode.SENDCHUNK;

		foreach(ulong client in clients)
			this.Send(payload, length, client);
	}

	// Gets the SENDCHUNK message of a chunk, compressing it only if it changed since it was last compressed
	private void GetChunkPayload(Chunk chunk, out byte[] payload, out int length){
		if(this.chunkPayloadCache.TryGet(chunk, out payload, out length))
			return;

		NetMessage message = new NetMessage(NetCode.SENDCHUNK);
		message.SendChunk(chunk);

		payload = DeflateChunkMessage(chunk, message);

		// Not deflated
		if(payload == null){
			payload = new byte[message.size];
			Array.Copy(message.GetMessage(), 0, payload, 0, message.size);
		}

		length = payload.Length;

		this.chunkPayloadCache.Put(chunk, payload, length);
	}

	// Builds the deflated version of a SENDCHUNK message. Returns null if this Server doesn't deflate chunks or if it wouldn't be smaller
	private byte[] DeflateChunkMessage(Chunk chunk, NetMessage message){
		int blockSize, hpSize, stateSize, deflatedSize;

		if(this.chunkDeflater == null)
			return null;

		NetMessage.ReadChunkSizes(message.GetMessage(), out blockSize, out hpSize, out stateSize, out deflatedSize);
		deflatedSize = this.chunkDeflater.Deflate(message.GetMessage(), NetMessage.CHUNK_HEADER_SIZE, blockSize + hpSize + stateSize, ref this.deflatedChunk);

		if(deflatedSize == 0)
			return null;

		return NetMessage.BuildChunkPayload(chunk.pos, chunk.biome, this.deflatedChunk, blockSize, hpSize, stateSize, deflatedSize);
	}

	// Keeps the compressed data read from disk as the chunk's SENDCHUNK message, so it's sent without being compressed again
	// If deflatedSize isn't 0, data is the deflated version of it
	public void SeedChunkPayload(Chunk chunk, byte[] data, int blockSize, int hpSize, int stateSize, int deflatedSize){
		byte[] payload = NetMessage.BuildChunkPayload(chunk.pos, chunk.biome, data, blockSize, hpSize, stateSize, deflatedSize);
		this.chunkPayloadCache.Put(chunk, payload, payload.Length);
	}

	// Register the current chunk to a set of chunks that should be sent at the end of the current operation
	// This way, only one chunk update message is sent per multiple block/tile-entity operations
	public void RegisterChunkToSend(ChunkPos pos){
		this.chunksToSend.Add(pos);
	}

	// Sends the changes of all chunks in the ChunksToSend set to clients
	private void SendAccumulatedChunks(){
		foreach(ChunkPos pos in this.chunksToSend)
			SendChunkChanges(pos);

		this.chunksToSend.Clear();	
	}

	/*
	Main Callback function for block interactions
	(REFER TO THESE CODES WHENEVER ADDING NEW BLOCK INTERACTIONS)
	(MAY BE NEEDED IN ORDER TO IMPLEMENT NEW POST HANDLERS FOR NEW BLOCKS)
	*/
	public void CallbackHandler(int code, ChunkPos targetChunk, CastCoord thisPos, int facing){
		// 0: No further actions necessary
		if(code == 0)
			return;
		// 1: Saves chunk and sends the voxel to all connected clients
		else if(code == 1){
			ushort blockCode = this.cl.GetBlock(thisPos);
			ushort state = this.cl.GetState(thisPos);
			ushort hp = this.cl.GetHP(thisPos);

			this.cl.regionHandler.SaveChunk(this.cl.GetChunk(targetChunk));
			SendBlockUpdate(BUDCode.CHANGE, targetChunk, thisPos.blockX, thisPos.blockY, thisPos.blockZ, blockCode, state, hp);
		}
		// 2: Saves Chunk only
		else if(code == 2){
			this.cl.budscheduler.ScheduleSave(targetChunk);
		}
	}

	// Handles the emittion of BUD to neighboring blocks
	public void EmitBlockUpdate(BUDCode type, int x, int y, int z, int tickOffset, ChunkLoader_Server cl){
		CastCoord thisPos = GetCoordinates(x, y, z);
		BUDSignal cachedBUD;

		CastCoord[] neighbors = {
		thisPos.Add(1,0,0),
		thisPos.Add(-1,0,0),
		thisPos.Add(0,1,0),
		thisPos.Add(0,-1,0),
		thisPos.Add(0,0,1),
		thisPos.Add(0,0,-1)
		};

		int[] facings = {2,0,4,5,1,3};

		int faceCounter=0;

		foreach(CastCoord c in neighbors){
			// Ignores void updates: CastCoord snaps neighbors outside the world onto this voxel
			if(CastCoord.Eq(c, thisPos)){
				faceCounter++;
				continue;
			}

			cachedBUD = new BUDSignal(type, c.GetWorldX(), c.GetWorldY(), c.GetWorldZ(), thisPos.GetWorldX(), thisPos.GetWorldY(), thisPos.GetWorldZ(), facings[faceCounter]);
			cl.budscheduler.ScheduleBUD(cachedBUD, tickOffset); 
		
			faceCounter++;
		}
	}

	private CastCoord GetCoordinates(int x, int y, int z){
		return new CastCoord(new Vector3(x ,y ,z));
	}

	// Returns the decal code for a given block and HP
	public int GetDecalCode(ushort block, int hp){
		ushort maxHP;
		float lifePercentage;

		if(block <= ushort.MaxValue/2)
			maxHP = BlockEncyclopediaECS.blockHP[block];
		else
			maxHP = BlockEncyclopediaECS.objectHP[ushort.MaxValue - block];

		lifePercentage = (float)hp / (float)maxHP;

	    for(int i=0; i < Constants.DECAL_STAGE_SIZE; i++){
			if(lifePercentage <= Constants.DECAL_STAGE_PERCENTAGE[i])
				return (Constants.DECAL_STAGE_SIZE - 1) - i;
		}

		return -1;
	}

	/*
	Entities
	*/

	// Receives player position. It's sent to the players that see it at the end of the frame
	private void ClientPlayerPosition(byte[] data, ulong id){
		float3 pos = NetDecoder.ReadFloat3(data, 1);
		float3 dir = new float3(NetDecoder.ReadAngle(data, 13), NetDecoder.ReadAngle(data, 15), 0f);
		uint timestamp = NetDecoder.ReadUint(data, 17);
		PlayerData pdat;
		PlayerAI player;

		if(!this.cl.regionHandler.allPlayerData.TryGetValue(id, out pdat))
			return;

		// Right after a respawn, positions the client sent from where it died are ignored
		player = this.entityHandler.FindPlayer(id);

		if(player != null && !player.AcceptsClientPosition(pos))
			return;

		this.playerPositionTimestamps[id] = timestamp;

		// Sets PlayerData
		pdat.SetPosition(pos.x, pos.y, pos.z);
		pdat.SetDirection(dir.x, dir.y, dir.z);

		// Sets EntityHandler. The player entity is created with its first position and changes chunk by itself
		this.entityHandler.SetPlayerPosition(id, pos, dir);

		this.movedPlayers.Add(id);

		if(this.isLocal && !this.workersLimited)
			LimitWorkers();
	}

	/*
	A local Server runs on the same CPU as the client, and each of them has job workers for all of it. Once the player is in the world, the Server keeps
		only a share of its workers, so generating land doesn't take the cores that build the client's chunks. The first world load uses all of them
	*/
	private void LimitWorkers(){
		this.workersLimited = true;

		// The Editor shares its workers with the running game
		if(Application.isEditor)
			return;

		JobsUtility.JobWorkerCount = Mathf.Max(1, Mathf.RoundToInt(JobsUtility.JobWorkerCount * Constants.SERVER_LOCAL_WORKER_SHARE));
	}

	/*
	A swing of a player's battle style landed on its client (AN_AttackHitBehaviour)
		The attack must be one of the swings of the player's current battle style, and its cooldown must be over (with some tolerance)
		It's resolved here, from the Server's position of the player, along the aim the client sent (see Game Details/Combat.md)
	*/
	private void PlayerAttack(byte[] data, ulong id){
		ushort code = NetDecoder.ReadUshort(data, 1);
		float pitch = NetDecoder.ReadAngle(data, 4);
		float yaw = NetDecoder.ReadAngle(data, 6);
		int flags = NetDecoder.ReadByte(data, 12);
		bool hasVoxel = (flags & NetMessage.ATTACK_HAS_VOXEL) != 0;
		bool serialMining = (flags & NetMessage.ATTACK_SERIAL_MINING) != 0;
		ChunkPos voxelChunk = NetDecoder.ReadChunkPos(data, 13);
		int voxelX, voxelY, voxelZ;
		AttackAim aim;
		AbstractAI player;
		CharacterSheet sheet;
		AttackDefinition attack;

		if(!AttackLoader.IsValidCode(code))
			return;
		if(!this.entityHandler.registry.TryGet(new EntityKey(EntityType.PLAYER, id), out player) || player.markedForDelete)
			return;

		sheet = this.entityHandler.FindSheet(id);

		if(sheet == null || !AnimationLoader.GetBattleStyle(sheet.GetBattleStyleCode()).HasAttack(code))
			return;

		attack = AttackLoader.Get(code);

		if(!player.IsAttackReady(attack))
			return;

		player.StartAttackCooldown(attack, Mathf.CeilToInt(attack.cooldownTicks * PLAYER_ATTACK_COOLDOWN_TOLERANCE));

		NetDecoder.ReadLocalPos(data, 22, out voxelX, out voxelY, out voxelZ);

		// The crosshair voxel is only a claim: the delivery checks its reach and sight (AD_Melee)
		if(hasVoxel)
			aim = new AttackAim(yaw, pitch, new CastCoord(voxelChunk, voxelX, voxelY, voxelZ), serialMining);
		else
			aim = new AttackAim(yaw, pitch, null);

		// Between ticks: chunks may have changed since the terrain cache was filled
		this.entityHandler.terrain.Invalidate();
		attack.Execute(player, in aim);
	}

	/*
	A player throws an item of its inventory (EA_ThrowItemBehaviour)
		The item must be throwable (Item.throwAttack) and be in that slot, and the cooldown of its attack must be over (with some tolerance)
		One is taken from the slot here. The client already took it from its own inventory, so it gets it back when the throw is refused
	*/
	private void ThrowItem(byte[] data, ulong id){
		float pitch = NetDecoder.ReadAngle(data, 1);
		float yaw = NetDecoder.ReadAngle(data, 3);
		ushort itemID = NetDecoder.ReadUshort(data, 5);
		byte inventoryCode = data[7];
		byte slot = data[8];
		AttackDefinition attack;
		AbstractAI player;
		PlayerServerInventorySlot stored;
		AttackAim aim;
		NetMessage denied;

		if(itemID == 0 || itemID >= ItemLoader.GetItemCount())
			return;
		if(!this.entityHandler.registry.TryGet(new EntityKey(EntityType.PLAYER, id), out player) || player.markedForDelete)
			return;

		attack = ItemLoader.GetItem(itemID).GetThrowAttack();
		stored = this.cl.playerServerInventory.FindSlot(id, inventoryCode, slot);

		if(attack == null || !(stored is ItemPlayerInventorySlot) || stored.GetItemID() != itemID || stored.GetQuantity() <= 0 || !player.IsAttackReady(attack)){
			denied = new NetMessage(NetCode.THROWDENIED);
			denied.ThrowDenied(itemID, inventoryCode, slot, data[9], NetDecoder.ReadUshort(data, 10));
			this.Send(denied.GetMessage(), denied.size, id);
			return;
		}

		player.StartAttackCooldown(attack, Mathf.CeilToInt(attack.cooldownTicks * PLAYER_ATTACK_COOLDOWN_TOLERANCE));
		this.cl.playerServerInventory.ChangeQuantity(id, inventoryCode, slot, (byte)(stored.GetQuantity() - 1));
		aim = new AttackAim(yaw, pitch, itemID);

		// Between ticks: chunks may have changed since the terrain cache was filled
		this.entityHandler.terrain.Invalidate();
		attack.Execute(player, in aim);
	}

	// Gets the sender timestamp of the last position received from a player. Used for Snapshot Interpolation in Clients
	private uint GetPlayerPositionTimestamp(ulong id){
		uint timestamp;

		if(this.playerPositionTimestamps.TryGetValue(id, out timestamp))
			return timestamp;
		return 0;
	}

	// Sends the movement of every player, dropped item and MOB that moved this frame, in a single message per client
	private void SendEntityUpdates(){
		HashSet<ulong> recipients;
		PlayerData pdat;
		AbstractAI ai;
		MobAI mob;
		uint netID;
		uint timestamp;

		if(this.movedPlayers.Count > 0){
			foreach(ulong code in this.movedPlayers){
				if(!this.connectionGraph.TryGetValue(code, out recipients) || recipients.Count == 0)
					continue;
				if(!this.cl.regionHandler.allPlayerData.TryGetValue(code, out pdat))
					continue;

				netID = GetPlayerNetID(code);
				timestamp = GetPlayerPositionTimestamp(code);

				foreach(ulong recipient in recipients)
					this.entityUpdates.AddPlayer(this, recipient, netID, pdat.posX, pdat.posY, pdat.posZ, pdat.dirX, pdat.dirY, timestamp);
			}

			this.movedPlayers.Clear();
		}

		if(this.movedEntities.Count > 0){
			foreach(KeyValuePair<AbstractAI, uint> item in this.movedEntities){
				ai = item.Key;

				// Its ENTITYDELETE was already broadcasted
				if(ai.markedForDelete)
					continue;
				if(!this.cl.loadedChunks.TryGetValue(ai.GetChunkPos(), out recipients))
					continue;

				if(ai.type == EntityType.DROP){
					foreach(ulong recipient in recipients)
						this.entityUpdates.AddDrop(this, recipient, (uint)ai.entityCode, ai.position, ai.bodyState.resting, item.Value);
				}
				else if(ai.type == EntityType.MOB){
					mob = (MobAI)ai;

					foreach(ulong recipient in recipients)
						this.entityUpdates.AddMob(this, recipient, (uint)mob.entityCode, mob.position, mob.rotation.y, mob.GetNetworkFlags(), item.Value);
				}
			}

			this.movedEntities.Clear();
		}

		this.entityUpdates.Flush(this);
	}

	// Receives a disconnect call from client or drops it
	private void Disconnect(ulong id, DisconnectType type){
		NetConnection connection;
		HashSet<ulong> viewers;
		HashSet<ulong> players;
		PlayerData pdat;
		PlayerAI deadPlayer;
		ChunkPos lastChunk;

		if(!this.connections.TryGetValue(id, out connection))
			return;

		// Closes its container while the chunk of the container is still loaded
		if(this.cl.containerHandler != null)
			this.cl.containerHandler.RemovePlayer(id);

		// Captures and removes all chunks
		this.cachedChunks.Clear();

		foreach(KeyValuePair<ChunkPos, HashSet<ulong>> item in this.cl.loadedChunks){
			if(item.Value.Contains(id))
				this.cachedChunks.Add(item.Key);
		}

		// Leaving the world counts as closing it for this player: DESPAWN entities around it are saved, not deleted
		for(int i=0; i < this.cachedChunks.Count; i++){
			if(this.cl.UnloadChunk(this.cachedChunks[i], id, playerLeft:true))
				this.entityHandler.UnloadChunk(this.cachedChunks[i]);
		}

		connection.removed = true;
		connection.Close(flush:true);
		this.connections.Remove(id);

		if(this.logForwarder != null)
			this.logForwarder.Unsubscribe(id);

		// Deletes this player for everyone that sees it and forgets the players it sees
		NetMessage killMessage = new NetMessage(NetCode.ENTITYDELETE);
		killMessage.EntityDelete(EntityType.PLAYER, GetPlayerNetID(id));

		if(this.connectionGraph.TryGetValue(id, out viewers)){
			foreach(ulong viewer in viewers)
				this.Send(killMessage.GetMessage(), killMessage.size, viewer);
		}

		this.connectionGraph.Remove(id);

		foreach(HashSet<ulong> graph in this.connectionGraph.Values)
			graph.Remove(id);

		this.playerRenderDistances.Remove(id);
		this.playerAnimationStates.Remove(id);
		this.playerActiveLoopSFX.Remove(id);
		this.playerActiveVFX.Remove(id);
		this.playerVoxelLights.Remove(id);
		this.playerAttachmentAnchors.Remove(id);
		this.playerCarryStyles.Remove(id);
		this.playerPositionTimestamps.Remove(id);
		this.playerNetIDs.Remove(id);
		this.movedPlayers.Remove(id);
		this.entityUpdates.RemoveRecipient(id);

		pdat = this.cl.regionHandler.allPlayerData[id];
		lastChunk = pdat.GetChunkPos();

		// A player that leaves while dead is saved alive at the spawn, with full bars
		deadPlayer = this.entityHandler.FindPlayer(id);

		if(deadPlayer != null && deadPlayer.IsDead())
			deadPlayer.Respawn(false);

		this.entityHandler.RemovePlayer(id);
		this.entityHandler.RemoveSheet(id);

		this.cl.regionHandler.SavePlayers();
		pdat.SetOnline(false);

		if(this.playersInChunk.TryGetValue(lastChunk, out players)){
			if(players.Count > 1)
				players.Remove(id);
			else
				this.playersInChunk.Remove(lastChunk);
		}

		// Stops streaming chunks to this client
		this.chunkStreamer.RemoveClient(id);

		// Remove player last known chunk
		this.playerToChunk.Remove(id);

		if(type == DisconnectType.QUIT)
			Debug.Log("ID: " + id + " has disconnected");
		else if(type == DisconnectType.LOSTCONNECTION)
			Debug.Log("ID: " + id + " has lost connection");
		else if(type == DisconnectType.TIMEDOUT)
			Debug.Log("ID: " + id + " has timed out");
		else if(type == DisconnectType.LOGINOVERWRITE)
			Debug.Log("ID: " + id + " has overwritten its login");
		else
			Debug.Log("ID: " + id + " has quit due to unknown issue");

		if(this.isLocal)
			Application.Quit();
	}

	// Receives the client's current chunk and finds the connections it has with other players
	private void ClientChunk(byte[] data, ulong id){
		ChunkPos lastPos;
		ChunkPos newPos = NetDecoder.ReadChunkPos(data, 1);
		HashSet<ulong> players;
		HashSet<ulong> viewers;
		HashSet<ulong> graph;
		bool sees;

		// Leaves the chunk it was in
		if(this.playerToChunk.TryGetValue(id, out lastPos) && lastPos != newPos){
			if(this.playersInChunk.TryGetValue(lastPos, out players)){
				players.Remove(id);

				if(players.Count == 0)
					this.playersInChunk.Remove(lastPos);
			}
		}

		// Add new ChunkPos
		if(!this.playersInChunk.TryGetValue(newPos, out players)){
			players = new HashSet<ulong>();
			this.playersInChunk.Add(newPos, players);
		}

		players.Add(id);
		this.playerToChunk[id] = newPos;

		if(!this.connectionGraph.TryGetValue(id, out graph))
			return;

		// Clients that have the new chunk see this player
		this.cl.loadedChunks.TryGetValue(newPos, out viewers);

		NetMessage killMessage = new NetMessage(NetCode.ENTITYDELETE);
		killMessage.EntityDelete(EntityType.PLAYER, GetPlayerNetID(id));

		foreach(ulong code in this.connections.Keys){
			if(code == id)
				continue;

			sees = viewers != null && viewers.Contains(code);

			// Check if code should still be connected
			if(graph.Contains(code)){
				if(!sees){
					graph.Remove(code);
					this.Send(killMessage.GetMessage(), killMessage.size, code);
				}
			}
			// Check if code should be connected
			else if(sees){
				ShowPlayerTo(id, code);
			}
		}
	}

	// Receives a Drop Item notification and creates the DropItemAI Entity
	private void DropItem(byte[] data, int length, ulong id){
		float3 pos = NetDecoder.ReadFloat3(data, 1);
		float3 move = NetDecoder.ReadFloat3(data, 13);
		byte slot = data[25];
		ItemStack dropped;
		NetMessage unholdMessage;

		if(!InventorySlotCodec.IsValid(data, 26, length)){
			Debug.LogWarning("DROPITEM refused from player " + id + ": it doesn't have a valid item");
			return;
		}

		// With its state, like the wear of a weapon
		dropped = InventorySlotCodec.Read(data, 26, out int bytesRead);

		if(dropped == null)
			return;

		// The new entity is spawned for the clients by the EntityHandler
		this.entityHandler.AddItem(pos, new float3(0,0,0), move, dropped, id, this.cl);

		if(slot != byte.MaxValue){
			// If quantity becomes zero or less, runs OnUnhold
			if(this.cl.playerServerInventory.GetQuantity(id, slot) - dropped.GetAmount() <= 0){
				dropped.GetItem().OnUnholdServer(this.cl, dropped, id);

				unholdMessage = new NetMessage(NetCode.SENDITEMINHAND);
				unholdMessage.SendItemInHand(GetPlayerNetID(id), true, 0, 0);
				this.SendToClientsExcept(id, unholdMessage);
			}
		}
	}

	/*
	Characters and Inventory
	*/

	// Receives the inventory of client and saves it
	private void SendInventory(byte[] data, int length, ulong id){
		byte selectedHotbarSlot, selectedAttackSlot;
		Item prevItem, currItem;
		ClickableSlot previousSlot, currentSlot;
		CharacterSheet sheet;
		NetMessage message;
		bool isNormalHotbar;

		if(!this.entityHandler.ContainsSheet(id))
			return;

		sheet = this.entityHandler.GetSheet(id);
		isNormalHotbar = sheet.IsInNormalHotbar();
		selectedHotbarSlot = sheet.GetHotbarSlot();
		selectedAttackSlot = sheet.GetAttackHotbarSlot();

		if(isNormalHotbar)
			previousSlot = this.cl.playerServerInventory.GetSlot(id, selectedHotbarSlot).GetItemStack();
		else
			previousSlot = this.cl.playerServerInventory.GetSlot(id, selectedAttackSlot).GetAction();

		this.cl.playerServerInventory.AddInventory(id, data, length);

		if(isNormalHotbar)
			currentSlot = this.cl.playerServerInventory.GetSlot(id, selectedHotbarSlot).GetItemStack();
		else
			currentSlot = this.cl.playerServerInventory.GetSlot(id, selectedAttackSlot).GetAction();

		if(previousSlot.GetID() == currentSlot.GetID())
			return;

		message = new NetMessage(NetCode.SENDITEMINHAND);

		if(isNormalHotbar){
			prevItem = ((ItemStack)previousSlot).GetItem();
			currItem = ((ItemStack)currentSlot).GetItem();
			prevItem.OnUnholdServer(this.cl, (ItemStack)previousSlot, id);
			currItem.OnHoldServer(this.cl, (ItemStack)currentSlot, id);
			message.SendItemInHand(GetPlayerNetID(id), true, currentSlot.GetID(), ((ItemStack)currentSlot).GetAmount());
		}
		else{
			((EntityAction)previousSlot).OnUnholdServer(this.cl, ((EntityAction)previousSlot).GetItemStack(null), id);
			((EntityAction)currentSlot).OnHoldServer(this.cl, ((EntityAction)currentSlot).GetItemStack(null), id);
			EntityAction ea = (EntityAction)currentSlot;
			message.SendItemInHand(GetPlayerNetID(id), false, currentSlot.GetID(), (ushort)this.cl.playerServerInventory.GetSlot(id, ea.GetConnectedStackInventory(), ea.GetConnectedStackSlot()).GetItemID(), 0);
		}

		this.SendToClientsExcept(id, message);
	}

	// Receives a request to check character existence, if exists, sends CharacterAppearance
	private void RequestCharacterExistence(byte[] data, ulong id){
		ulong charID = NetDecoder.ReadUlong(data, 1);
		NetMessage message = new NetMessage(NetCode.SENDCHARACTERPRELOAD);
		CharacterSheet sheet = this.entityHandler.FindSheet(charID);

		if(sheet == null)
			message.SendCharacterPreload(null, false);
		else
			message.SendCharacterPreload(sheet.GetCharacterAppearance(), sheet.GetGender());

		this.Send(message.GetMessage(), message.size, id, temporary:true);
	}

	// Receives the request for sending a CharacterSheet to user
	private void RequestCharacterSheet(byte[] data, ulong id){
		ulong code = NetDecoder.ReadUlong(data, 1);
		CharacterSheet sheet;

		if(code == id)
			sheet = this.entityHandler.GetSheet(code);
		else
			sheet = this.entityHandler.FindSheet(code);

		if(sheet == null)
			return;

		NetMessage message = new NetMessage(NetCode.SENDCHARSHEET);
		message.SendCharSheet(code, sheet);
		this.Send(message.GetMessage(), message.size, id);

		// The owner's sheet only carries the style, so the equipped items that skin its attachments are sent after it
		if(code == id)
			SendBattleStyleSnapshot(code, id);
	}

	// Receives the character sheet from a new character (InfoClient) or from its owner
	/*
	Receives a new character from character creation, over the temporary connection
		A connected player can't send its sheet: the Server owns its health, attributes and everything else (a modified client
		could heal itself). Nothing in game sends it
	*/
	private void SendCharSheet(byte[] data, ulong id, bool isTemporary){
		if(!isTemporary){
			Debug.LogWarning("SENDCHARSHEET refused from connected player " + id + ": only character creation can send a sheet");
			return;
		}

		ulong charID = NetDecoder.ReadUlong(data, 1);
		CharacterSheet sheet = NetDecoder.ReadCharacterSheetNet(data, 9, compactAppearance:false);

		// They're only taken inside the world
		sheet.ClearProdigies();

		if(this.entityHandler.ContainsSheet(charID))
			this.entityHandler.ReplaceSheet(charID, sheet);
		else
			this.cl.characterFileHandler.SaveCharacterSheet(charID, sheet);
	}

	// Receives the current hotbar slot in player's hand
	private void SendHotbarPosition(byte[] data, ulong id){
		byte slot = NetDecoder.ReadByte(data, 1);
		byte attackSlot = NetDecoder.ReadByte(data, 2);
		bool isNormalHotbar = NetDecoder.ReadBool(data, 3);
		byte previousSlot;

		CharacterSheet sheet;
		PlayerServerInventorySlot psiSlot, psiPrevious;
		ItemStack hotbarStack = null;
		ItemStack previousStack = null;
		EntityAction hotbarAction = null;
		EntityAction previousAction = null;
		NetMessage message;

		byte inventory, invSlot;

		if(!this.entityHandler.ContainsSheet(id))
			return;

		sheet = this.entityHandler.GetSheet(id);
		
		// Check if the previous selected slot was in Normal Hotbar
		if(sheet.IsInNormalHotbar()){
			previousSlot = sheet.GetHotbarSlot();

			if(previousSlot != slot || !isNormalHotbar){
				psiPrevious = this.cl.playerServerInventory.GetSlot(id, previousSlot);
				previousStack = psiPrevious.GetItemStack();
				previousStack.GetItem().OnUnholdServer(this.cl, previousStack, id);
			}
		}
		// Check if the previous selected slot was in Action Hotbar
		else{
			previousSlot = sheet.GetAttackHotbarSlot();

			if(previousSlot != attackSlot || isNormalHotbar){
				psiPrevious = this.cl.playerServerInventory.GetSlot(id, previousSlot);

				if(psiPrevious is ActionInventorySlot){
					previousAction = ((ActionInventorySlot)psiPrevious).GetAction();

					// If this action can't exist without an ItemStack
					if(((ActionInventorySlot)psiPrevious).IsConnectedToItem()){
						inventory = ((ActionInventorySlot)psiPrevious).GetStackInventory();
						invSlot = ((ActionInventorySlot)psiPrevious).GetStackSlot();
						previousStack = this.cl.playerServerInventory.GetSlot(id, inventory, invSlot).GetItemStack();
					}

					previousAction.OnUnholdServer(this.cl, previousStack, id);
				}
			}
		}

		sheet.SetIsInNormalHotbar(isNormalHotbar);
		this.entityHandler.MarkSheetDirty(id);

		// Check if the current selected slot is in Normal Hotbar
		if(isNormalHotbar){
			sheet.SetHotbarSlot(slot);

			psiSlot = this.cl.playerServerInventory.GetSlot(id, slot);
			hotbarStack = psiSlot.GetItemStack();

			hotbarStack.GetItem().OnHoldServer(this.cl, hotbarStack, id);

			message = new NetMessage(NetCode.SENDITEMINHAND);
			message.SendItemInHand(GetPlayerNetID(id), true, hotbarStack.GetID(), hotbarStack.GetAmount());
			this.SendToClientsExcept(id, message);
		}
		// Check if the current selected slot is in Action Hotbar
		else{
			sheet.SetAttackHotbarSlot(attackSlot);
			psiSlot = this.cl.playerServerInventory.GetSlot(id, attackSlot);

			if(psiSlot is ActionInventorySlot){
				hotbarAction = ((ActionInventorySlot)psiSlot).GetAction();

				// If this action can't exist without an ItemStack
				if(((ActionInventorySlot)psiSlot).IsConnectedToItem()){
					inventory = ((ActionInventorySlot)psiSlot).GetStackInventory();
					invSlot = ((ActionInventorySlot)psiSlot).GetStackSlot();
					hotbarStack = this.cl.playerServerInventory.GetSlot(id, inventory, invSlot).GetItemStack();
				}
				
				hotbarAction.OnHoldServer(this.cl, hotbarStack, id);

				message = new NetMessage(NetCode.SENDITEMINHAND);
				message.SendItemInHand(GetPlayerNetID(id), false, hotbarAction.GetID(), (ushort)this.cl.playerServerInventory.GetSlot(id, hotbarAction.GetConnectedStackInventory(), hotbarAction.GetConnectedStackSlot()).GetItemID(), 0);
				this.SendToClientsExcept(id, message);
			}
		}
	}

	/*
	Animation, Equipment and Entity SFX of players
		Clients only send them about their own player. The Server keeps the latest state to show it to clients that start seeing the player
	*/

	// Receives an AnimationLayer from a player
	private void SendAnimationLayer(byte[] data, ulong id){
		AnimationData animationData = new AnimationData(NetDecoder.ReadInt(data, 2), data[1]);
		Dictionary<int, AnimationData> states;

		if(!this.playerAnimationStates.TryGetValue(id, out states)){
			states = new Dictionary<int, AnimationData>();
			this.playerAnimationStates.Add(id, states);
		}

		states[animationData.layer] = animationData;

		NetMessage message = new NetMessage(NetCode.SENDANIMATIONLAYER);
		message.SendAnimationLayer(GetPlayerNetID(id), animationData);
		this.SendToClientsExcept(id, message);
	}

	// Changes the BattleStyle of a player and informs every client that sees it, including itself
	public void SendBattleStyle(ulong playerCode, int style){
		CharacterSheet sheet;

		ClearAttachmentStateOnStyleChange(playerCode, style);
		this.entityHandler.ChangeBattleStyle(playerCode, style);
		sheet = this.entityHandler.GetSheet(playerCode);
		sheet.SetBattleStyleCode(style);
		this.entityHandler.MarkSheetDirty(playerCode);

		NetMessage message = new NetMessage(NetCode.SENDBATTLESTYLE);
		message.SendBattleStyle(GetPlayerNetID(playerCode), style, BattleStyleDeterminator.ResolveAttachmentItems(this.cl, playerCode));
		this.SendToClients(playerCode, message);
	}

	// Receives an animator value from client
	private void SendAnimatorParameter(byte[] data, ulong id){
		int parameterHash = NetDecoder.ReadInt(data, 1);
		float val = NetDecoder.ReadFloat(data, 5);

		this.entityHandler.AddParameterValue(id, parameterHash, val);

		NetMessage message = new NetMessage(NetCode.SENDANIMATORPARAMETER);
		message.SendAnimatorParameter(GetPlayerNetID(id), parameterHash, val);
		this.SendToClientsExcept(id, message);
	}

	// Receives an user changing equipments notification from client
	private void EquipItem(byte[] data, ulong id){
		int oldSize, newSize;
		Item oldItem = NetDecoder.ReadItemDeep(data, 1, out oldSize);
		Item newItem = NetDecoder.ReadItemDeep(data, 1+oldSize, out newSize);
		CharacterSheet cs = this.entityHandler.GetSheet(id);

		// Handle onEquip and onUnequip events on Items
		oldItem.OnUnequipServer(this.cl, oldItem, id);
		newItem.OnEquipServer(this.cl, newItem, id);

		// Handles Style change
		SendBattleStyle(id, BattleStyleDeterminator.Resolve(this.cl, id));

		// Handles OnEquipChange events on Actions
		if(!cs.IsInNormalHotbar()){
			PlayerServerInventorySlot psiSlot = this.cl.playerServerInventory.GetSlot(id, 0, cs.GetAttackHotbarSlot());

			if(psiSlot is ActionInventorySlot){
				EntityAction ea = ((ActionInventorySlot)psiSlot).GetAction();

				if(ea != null)
					ea.OnEquipChangeServer(this.cl, id);
			}
		}

		// Handle the sending of onEquips and onUnequips to clients
		NetMessage equipMessage = new NetMessage(NetCode.EQUIPITEM);
		equipMessage.EquipItem(GetPlayerNetID(id), oldItem, newItem);
		SendToClientsExcept(id, equipMessage);
	}

	// Receives an Entity SFX creation/destruction from the client that owns the entity and relays it to nearby clients
	private void EntitySFX(byte[] data, ulong id){
		EntityEffectOperation operation = (EntityEffectOperation)data[1];
		EntitySFXData sfx = NetDecoder.ReadEntitySFXData(data, 2);
		Dictionary<string, EntitySFXData> loops;

		if(operation == EntityEffectOperation.CREATE){
			if(sfx.isLoop){
				if(!this.playerActiveLoopSFX.TryGetValue(id, out loops)){
					loops = new Dictionary<string, EntitySFXData>();
					this.playerActiveLoopSFX.Add(id, loops);
				}

				loops[sfx.name] = sfx;
			}
		}
		else if(operation == EntityEffectOperation.DESTROY){
			if(this.playerActiveLoopSFX.TryGetValue(id, out loops)){
				loops.Remove(sfx.name);

				if(loops.Count == 0)
					this.playerActiveLoopSFX.Remove(id);
			}
		}
		else{
			return;
		}

		NetMessage message = new NetMessage(NetCode.ENTITYSFX);
		message.EntitySFX(GetPlayerNetID(id), operation, sfx);
		this.SendToClientsExcept(id, message);
	}

	// Receives an Entity VFX creation/destruction from the client that owns the entity and relays it to nearby clients
	private void EntityVFX(byte[] data, ulong id){
		EntityEffectOperation operation = (EntityEffectOperation)data[1];
		EntityVFXData vfx = NetDecoder.ReadEntityVFXData(data, 2);
		Dictionary<string, EntityVFXData> active;

		if(operation == EntityEffectOperation.CREATE){
			if(!this.playerActiveVFX.TryGetValue(id, out active)){
				active = new Dictionary<string, EntityVFXData>();
				this.playerActiveVFX.Add(id, active);
			}

			active[vfx.name] = vfx;
		}
		else if(operation == EntityEffectOperation.DESTROY){
			if(this.playerActiveVFX.TryGetValue(id, out active)){
				active.Remove(vfx.name);

				if(active.Count == 0)
					this.playerActiveVFX.Remove(id);
			}
		}
		else{
			return;
		}

		NetMessage message = new NetMessage(NetCode.ENTITYVFX);
		message.EntityVFX(GetPlayerNetID(id), operation, vfx);
		this.SendToClientsExcept(id, message);
	}

	// Receives the creation/destruction of the moving voxel light of the client's player and relays it to nearby clients
	private void EntityVoxelLight(byte[] data, ulong id){
		EntityEffectOperation operation = (EntityEffectOperation)data[1];
		float radius = NetDecoder.ReadFloat(data, 2);

		if(operation == EntityEffectOperation.CREATE)
			this.playerVoxelLights[id] = radius;
		else if(operation == EntityEffectOperation.DESTROY)
			this.playerVoxelLights.Remove(id);
		else
			return;

		NetMessage message = new NetMessage(NetCode.ENTITYVOXELLIGHT);
		message.EntityVoxelLight(GetPlayerNetID(id), operation, radius);
		this.SendToClientsExcept(id, message);
	}

	// Receives a BattleStyle attachment anchor switch from the client that owns the entity and relays it to nearby clients
	private void SendAttachmentAnchor(byte[] data, ulong id){
		BoneAnchorType origin = (BoneAnchorType)data[1];
		BoneAnchorType target = (BoneAnchorType)data[2];
		bool flip = NetDecoder.ReadBool(data, 3);
		float heightOffset = NetDecoder.ReadFloat(data, 4);
		Dictionary<BoneAnchorType, AttachmentAnchorState> anchors;

		if(!this.playerAttachmentAnchors.TryGetValue(id, out anchors)){
			anchors = new Dictionary<BoneAnchorType, AttachmentAnchorState>();
			this.playerAttachmentAnchors.Add(id, anchors);
		}

		bool applied = AttachmentAnchorState.Apply(anchors, origin, target, flip, heightOffset);

		if(anchors.Count == 0)
			this.playerAttachmentAnchors.Remove(id);

		if(!applied)
			return;

		NetMessage message = new NetMessage(NetCode.SENDATTACHMENTANCHOR);
		message.SendAttachmentAnchor(GetPlayerNetID(id), origin, target, flip, heightOffset);
		this.SendToClientsExcept(id, message);
	}

	// Receives the container slots a client changed, with their contents before and after the change
	// Entries that were cut short end the list
	private void ContainerOp(byte[] data, int length, ulong id){
		ContainerKey key;
		ushort opID, count, slot;
		List<ContainerOpEntry> entries;
		int pos = 16;
		int beforePos, afterPos;
		byte[] before, after;

		if(length < 16)
			return;

		key = ContainerKey.Read(data, 1);
		opID = NetDecoder.ReadUshort(data, 12);
		count = NetDecoder.ReadUshort(data, 14);
		entries = new List<ContainerOpEntry>(count);

		for(int i=0; i < count; i++){
			if(pos + 3 > length)
				break;

			slot = NetDecoder.ReadUshort(data, pos);
			beforePos = pos + 2;
			afterPos = beforePos + InventorySlotCodec.GetSize(data, beforePos);

			if(afterPos >= length || afterPos + InventorySlotCodec.GetSize(data, afterPos) > length)
				break;

			before = InventorySlotCodec.Copy(data, beforePos);
			after = InventorySlotCodec.Copy(data, afterPos);
			pos = afterPos + after.Length;

			entries.Add(new ContainerOpEntry(slot, before, after));
		}

		this.cl.containerHandler.ApplyOps(id, key, opID, entries);
	}

	// Receives the notice that a client closed a container
	private void ContainerClose(byte[] data, ulong id){
		this.cl.containerHandler.Close(id, ContainerKey.Read(data, 1));
	}

	// Singleplayer player in Debug Mode asking for the Server logs (Admin Console). Dedicated Servers have no forwarder and ignore it
	private void RequestServerLogs(ulong id){
		if(this.logForwarder != null)
			this.logForwarder.Subscribe(id);
	}

	/*
	A player wants to craft: only allowed if this Server has exactly the same recipe. It's refused when the recipe was injected into the Client,
	or when the Client is another version. The Client does the craft (see Game Details/Crafting.md)
	*/
	private void CraftRequest(byte[] data, int length, ulong id){
		NetMessage message;
		string signature = "";
		ushort requestID;
		int size, bytesRead;
		bool allowed;

		if(length < 5)
			return;

		requestID = NetDecoder.ReadUshort(data, 1);
		size = NetDecoder.ReadUshort(data, 3);

		if(5 + size > length)
			return;

		if(size <= MAX_RECIPE_SIGNATURE)
			signature = NetDecoder.ReadString16(data, 3, out bytesRead);

		allowed = RecipeLoader.IsRecipe(signature);

		if(!allowed){
			signature = signature.Length == 0 ? $"({size} bytes)" : signature.Substring(0, Math.Min(signature.Length, MAX_LOGGED_SIGNATURE)).Replace('\n', ' ');
			Debug.LogWarning($"Player {id} tried to craft a recipe that this Server doesn't have. The recipe was injected into the Client, or the Client is another version: {signature}");
		}

		message = new NetMessage(NetCode.CRAFTANSWER);
		message.CraftAnswer(requestID, allowed);
		this.Send(message.GetMessage(), message.size, id);
	}

	// Server command typed in the Admin Console of a player. It's parsed, validated and permission-checked again here (see ConsoleCommands.ExecuteOnServer)
	private void ReceiveConsoleCommand(byte[] data, ulong id){
		int bytesRead;
		string line = NetDecoder.ReadString16(data, 1, out bytesRead);
		ConsoleCommandResult result = ConsoleCommands.ExecuteOnServer(line, new ServerCommandContext(this, this.cl, id));

		NetMessage message = new NetMessage(NetCode.CONSOLERESULT);
		message.SendConsoleResult(result.success, result.message);
		this.Send(message.GetMessage(), message.size, id);
	}

	/*
	Admin Console commands
	*/

	// Sends the forced weather (or that there is none) to a player
	public void SendWeatherOverride(ulong id){
		NetMessage message = new NetMessage(NetCode.WEATHEROVERRIDE);
		message.SendWeatherOverride(this.cl.weatherOverride);
		this.Send(message.GetMessage(), message.size, id);
	}

	// Forces a weather (or removes it) and tells every player
	public void SetWeatherOverride(WeatherOverride weatherOverride){
		this.cl.weatherOverride = weatherOverride;

		NetMessage message = new NetMessage(NetCode.WEATHEROVERRIDE);
		message.SendWeatherOverride(weatherOverride);
		this.SendAll(message.GetMessage(), message.size);
	}

	/*
	Moves the clock to a time of the current day (SetTime command). The simulation time doesn't move (see TimeOfDay.clockShiftTicks), and a forced weather
	keeps its remaining duration. Every player gets the new time at once, and the World Data File is saved
	*/
	public void JumpToTime(byte hours, byte minutes){
		long movedMinutes = this.cl.time.JumpToTime(hours, minutes);

		if(this.cl.weatherOverride.active && movedMinutes != 0)
			SetWeatherOverride(this.cl.weatherOverride.Shifted(movedMinutes));

		NetMessage message = new NetMessage(NetCode.SENDGAMETIME);
		message.SendGameTime(this.cl.time.days, this.cl.time.hours, this.cl.time.minutes);
		this.SendAll(message.GetMessage(), message.size);

		if(this.cl.regionHandler != null)
			this.cl.regionHandler.SaveWorld();
	}

	/*
	Auxiliary Functions
	*/

	// Sends what a player is holding to a recipient that just started seeing it
	private void SendItemInHandSnapshot(ulong playerCode, ulong recipientCode){
		CharacterSheet cs = this.entityHandler.GetSheet(playerCode);
		ItemStack selectionIts;
		EntityAction selectionEa;
		PlayerServerInventorySlot psiSlot;
		ActionInventorySlot actionSlot;
		ushort connectedItem;
		bool trash;

		if(cs == null)
			return;

		if(!this.cl.playerServerInventory.HasInventory(playerCode))
			this.cl.playerServerInventory.LoadInventoryIntoBuffer(playerCode, out trash);

		NetMessage itemMessage = new NetMessage(NetCode.SENDITEMINHAND);

		// Sheet hotbar slots are flat indexes into the player's inventory list
		if(cs.IsInNormalHotbar()){
			selectionIts = this.cl.playerServerInventory.GetSlot(playerCode, cs.GetHotbarSlot()).GetItemStack();
			itemMessage.SendItemInHand(GetPlayerNetID(playerCode), true, selectionIts.GetID(), selectionIts.GetAmount());
		}
		else{
			psiSlot = this.cl.playerServerInventory.GetSlot(playerCode, cs.GetAttackHotbarSlot());

			if(!(psiSlot is ActionInventorySlot))
				return;

			actionSlot = (ActionInventorySlot)psiSlot;
			selectionEa = actionSlot.GetAction();
			connectedItem = 0;

			if(actionSlot.IsConnectedToItem())
				connectedItem = (ushort)this.cl.playerServerInventory.GetSlot(playerCode, actionSlot.GetStackInventory(), actionSlot.GetStackSlot()).GetItemID();

			itemMessage.SendItemInHand(GetPlayerNetID(playerCode), false, selectionEa.GetID(), connectedItem, 0);
		}

		this.Send(itemMessage.GetMessage(), itemMessage.size, recipientCode);
	}

	private void SendAnimationSnapshot(ulong playerCode, ulong recipientCode){
		Dictionary<int, AnimationData> states;

		if(!this.playerAnimationStates.TryGetValue(playerCode, out states))
			return;

		NetMessage message = new NetMessage(NetCode.SENDANIMATIONLAYER);

		foreach(AnimationData animationData in states.Values){
			message.SendAnimationLayer(GetPlayerNetID(playerCode), animationData);
			this.Send(message.GetMessage(), message.size, recipientCode);
		}
	}

	// Sends the last value of every animator parameter of a player to a recipient that just started seeing them
	private void SendAnimatorParameterSnapshot(ulong playerCode, ulong recipientCode){
		Dictionary<int, float> parameters = this.entityHandler.GetParameterValues(playerCode);

		if(parameters == null)
			return;

		NetMessage message = new NetMessage(NetCode.SENDANIMATORPARAMETER);

		foreach(KeyValuePair<int, float> parameter in parameters){
			message.SendAnimatorParameter(GetPlayerNetID(playerCode), parameter.Key, parameter.Value);
			this.Send(message.GetMessage(), message.size, recipientCode);
		}
	}

	// Sends all active looping SFX of a player to a recipient that just started seeing them
	private void SendEntitySFXSnapshot(ulong playerCode, ulong recipientCode){
		Dictionary<string, EntitySFXData> loops;

		if(!this.playerActiveLoopSFX.TryGetValue(playerCode, out loops))
			return;

		NetMessage message = new NetMessage(NetCode.ENTITYSFX);

		foreach(EntitySFXData sfx in loops.Values){
			message.EntitySFX(GetPlayerNetID(playerCode), EntityEffectOperation.CREATE, sfx);
			this.Send(message.GetMessage(), message.size, recipientCode);
		}
	}

	// Sends all active VFX of a player to a recipient that just started seeing them
	private void SendEntityVFXSnapshot(ulong playerCode, ulong recipientCode){
		Dictionary<string, EntityVFXData> active;

		if(!this.playerActiveVFX.TryGetValue(playerCode, out active))
			return;

		NetMessage message = new NetMessage(NetCode.ENTITYVFX);

		foreach(EntityVFXData vfx in active.Values){
			message.EntityVFX(GetPlayerNetID(playerCode), EntityEffectOperation.CREATE, vfx);
			this.Send(message.GetMessage(), message.size, recipientCode);
		}
	}

	// Sends the moving voxel light of a player to a recipient that just started seeing them
	private void SendVoxelLightSnapshot(ulong playerCode, ulong recipientCode){
		float radius;

		if(!this.playerVoxelLights.TryGetValue(playerCode, out radius))
			return;

		NetMessage message = new NetMessage(NetCode.ENTITYVOXELLIGHT);
		message.EntityVoxelLight(GetPlayerNetID(playerCode), EntityEffectOperation.CREATE, radius);
		this.Send(message.GetMessage(), message.size, recipientCode);
	}

	// Sends the current BattleStyle and attachment items of a player to a recipient that just started seeing them
	private void SendBattleStyleSnapshot(ulong playerCode, ulong recipientCode){
		if(!this.entityHandler.ContainsSheet(playerCode))
			return;

		NetMessage message = new NetMessage(NetCode.SENDBATTLESTYLE);
		message.SendBattleStyle(GetPlayerNetID(playerCode), this.entityHandler.GetSheet(playerCode).GetBattleStyleCode(), BattleStyleDeterminator.ResolveAttachmentItems(this.cl, playerCode));
		this.Send(message.GetMessage(), message.size, recipientCode);
	}

	// Sends all BattleStyle attachments of a player that are away from their default anchor to a recipient that just started seeing them
	private void SendAttachmentAnchorSnapshot(ulong playerCode, ulong recipientCode){
		Dictionary<BoneAnchorType, AttachmentAnchorState> anchors;

		if(!this.playerAttachmentAnchors.TryGetValue(playerCode, out anchors))
			return;

		NetMessage message = new NetMessage(NetCode.SENDATTACHMENTANCHOR);

		foreach(KeyValuePair<BoneAnchorType, AttachmentAnchorState> item in anchors){
			message.SendAttachmentAnchor(GetPlayerNetID(playerCode), item.Key, item.Value.anchor, item.Value.flip, item.Value.heightOffset);
			this.Send(message.GetMessage(), message.size, recipientCode);
		}
	}

	/*
	Attachments are rebuilt in their default anchors whenever a BattleStyle or the carried off-hand style changes
		VFX and anchored SFX are children of attachments, so they are destroyed together with them
		Style changes always sheathe the weapon, so the moving voxel light created by its Animation Events is dropped too
	*/
	private void ClearAttachmentStateOnStyleChange(ulong playerCode, int style){
		int carryStyle = BattleStyleDeterminator.GetCarryStyleCode(style, BattleStyleDeterminator.ResolveAttachmentItems(this.cl, playerCode));
		int previousCarryStyle;

		if(!this.playerCarryStyles.TryGetValue(playerCode, out previousCarryStyle))
			previousCarryStyle = BattleStyleDeterminator.NO_CARRY;

		if(this.entityHandler.GetSheet(playerCode).GetBattleStyleCode() != style || previousCarryStyle != carryStyle){
			this.playerAttachmentAnchors.Remove(playerCode);
			this.playerActiveVFX.Remove(playerCode);
			this.playerVoxelLights.Remove(playerCode);
			ClearAnchoredLoopSFX(playerCode);
		}

		this.playerCarryStyles[playerCode] = carryStyle;
	}

	private void ClearAnchoredLoopSFX(ulong playerCode){
		Dictionary<string, EntitySFXData> loops;

		if(!this.playerActiveLoopSFX.TryGetValue(playerCode, out loops))
			return;

		this.cachedSFXNames.Clear();

		foreach(EntitySFXData sfx in loops.Values){
			if(sfx.hasAnchor)
				this.cachedSFXNames.Add(sfx.name);
		}

		foreach(string name in this.cachedSFXNames)
			loops.Remove(name);

		if(loops.Count == 0)
			this.playerActiveLoopSFX.Remove(playerCode);
	}

	// Send input message to all Clients connected to a given Chunk
	public void SendToClients(ChunkPos pos, NetMessage message){
		HashSet<ulong> clients;

		if(!this.cl.loadedChunks.TryGetValue(pos, out clients))
			return;

		foreach(ulong i in clients)
			this.Send(message.GetMessage(), message.size, i);
	}

	// Send input message to all Clients connected to a given Chunk that are not connected to the excluded Chunk
	public void SendToClientsExcept(ChunkPos pos, ChunkPos excluded, NetMessage message){
		HashSet<ulong> clients;
		HashSet<ulong> excludedClients;

		if(!this.cl.loadedChunks.TryGetValue(pos, out clients))
			return;

		bool hasExcluded = this.cl.loadedChunks.TryGetValue(excluded, out excludedClients);

		foreach(ulong i in clients){
			if(hasExcluded && excludedClients.Contains(i))
				continue;

			this.Send(message.GetMessage(), message.size, i);
		}
	}

	// Send input message to all Clients connected to the chunk of a player
	public void SendToClients(ulong playerCode, NetMessage message){
		ChunkPos pos;

		if(!this.playerToChunk.TryGetValue(playerCode, out pos))
			return;

		SendToClients(pos, message);
	}

	// Send input message to all Clients connected to the chunk of a player, except the player itself
	public void SendToClientsExcept(ulong playerCode, NetMessage message){
		ChunkPos pos;
		HashSet<ulong> clients;

		if(!this.playerToChunk.TryGetValue(playerCode, out pos))
			return;
		if(!this.cl.loadedChunks.TryGetValue(pos, out clients))
			return;

		foreach(ulong i in clients){
			if(i == playerCode)
				continue;

			this.Send(message.GetMessage(), message.size, i);
		}
	}
}

public enum DisconnectType{
	QUIT, // Voluntarily quit
	LOSTCONNECTION, // Exceptions
	TIMEDOUT, // CheckTimeout() has detected a timeout
	LOGINOVERWRITE // Logged into an already logged in session
}
