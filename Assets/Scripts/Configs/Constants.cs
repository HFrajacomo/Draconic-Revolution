using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public static class Constants
{
    // Physics
    public static readonly float GRAVITY = 0.98f;
    public static readonly Vector3 GRAVITY_VECTOR = new Vector3(0, -Constants.GRAVITY, 0);
    public static readonly float PHYSICS_MAXIMUM_GRAVITY_SPEED = -.6f;
    public static readonly float PHYSICS_ITEM_DRAG_MULTIPLIER = 0.2f;
    public static readonly float BUOYANCY = 0.3f;
    public static readonly Vector3 BUOYANCY_VECTOR = new Vector3(0, Constants.BUOYANCY, 0);
    public static readonly float PHYSICS_MAXIMUM_BUOYANCY_SPEED = .1f;
    public static readonly float PHYSICS_WATER_RESISTANCE_MULTIPLIER = .97f;

    // Hitboxes
    public static readonly float BLOCK_SKIN = 0.5f;

    // World
    public static readonly float WORLD_COORDINATES_BLOCK_FLOATOFFSET = 0.5f;
    public static readonly float WORLD_BLOCK_GRID_DISPLACEMENT = 0.5f;

    // Decals
    public static readonly float[] DECAL_STAGE_PERCENTAGE = new float[]{0.2f, 0.4f, 0.6f, 0.8f};
    public static readonly int DECAL_STAGE_SIZE = 4;
    public static readonly float DECAL_OFFSET = 0.001f;

    // Chunk Loading
    public static readonly int CHUNK_LOADING_VERTICAL_CHUNK_DISTANCE = 50;

    // Chunk Streaming (none of these depend on Render Distance)
    public static readonly int CHUNK_STREAM_WINDOW_MIN = 16; // Minimum amount of chunks sent but not yet consumed by a client
    public static readonly int CHUNK_STREAM_WINDOW_MAX = 512;
    public static readonly int CHUNK_STREAM_WINDOW_STEP = 8; // Window growth whenever a client keeps up with the server
    public static readonly int CHUNK_STREAM_GENERATION_LOOKAHEAD = 32; // Maximum amount of chunks a client can have waiting for generation
    public static readonly float SERVER_CHUNK_LOAD_BUDGET_MS = 10f;
    public static readonly int SERVER_GENERATION_REQUESTS = 8; // Chunks being generated at the same time. They're finished in the order they were requested
    public static readonly int SERVER_TERRAIN_SLOTS = 16; // Most terrain generations running at the same time in the Server, for requested chunks and the neighbors whose structures reach them
    public static readonly int SERVER_TERRAINS_PER_WORKER = 2; // Terrain generations running for each job worker. More than one, so workers have what to do until the next tick
    public static readonly int SERVER_PROTO_CACHE_CHUNKS = 128; // Terrain of chunks that weren't requested yet, kept since they're usually requested next (128 KB each)
    public static readonly int SERVER_PLACEMENT_CACHE_CHUNKS = 4096; // Structure placements of chunks, kept so neighbors don't need to regenerate their terrain
    public static readonly int SERVER_PERLIN_WORM_CACHE_CELLS = 512; // Cells of PerlinWormCave grids whose worm paths are kept, so the chunks around them don't draw them again (tens of KB each)
    public static readonly int SERVER_RIVER_CACHE_CELLS = 256; // Cells of river grids whose finished rivers are kept, so the chunks around them don't walk them again (tens of KB each)
    public static readonly int SERVER_RIVER_WALK_CACHE_CELLS = 384; // Cells of river grids whose walked rivers are kept, which every river that may flow into them reads to find where it joins them (tens of KB each)
    public static readonly int SERVER_RIVER_SHAPE_CACHE_RIVERS = 1024; // Shaped rivers kept, which the rivers flowing into them read for their surface (about 30 KB each)
    public static readonly float SERVER_CHUNK_SAVE_BUDGET_MS = 4f; // Time spent copying queued chunks and writing their compressed saves to disk per tick
    public static readonly int SERVER_SAVE_SLOTS = 4; // Chunk saves compressed at the same time in worker threads (ChunkSaveSlot, about 1.2 MB each)
    public static readonly float SERVER_WORLD_SAVE_INTERVAL_SECONDS = 1f; // Time between saves of the World Data File (world.wdat)
    public static readonly float SERVER_BLOCK_UPDATE_BUDGET_MS = 8f; // Time spent running block updates per frame. What is left runs in the next frames, in the same order
    public static readonly float SERVER_LOCAL_WORKER_SHARE = 0.5f; // Share of its job workers a local Server keeps once its player is in the world, since the client runs on the same CPU
    public static readonly int SERVER_MAX_PENDING_READS = 64; // Chunks being read from disk by the ChunkReader thread at the same time
    public static readonly float SERVER_CHUNK_STREAM_BUDGET_MS = 4f;
    public static readonly int SPAWN_SEARCH_RADIUS = 1000; // Blocks from the world origin, or from the starting biome's chunk, in which the world spawn is searched for solid ground (SpawnFinder)
    public static readonly int STARTING_BIOME_SEARCH_RADIUS = 1024; // Chunks from the world origin in which the starting biome of a world is searched (WorldGenerator.TryFindBiome)
    public static readonly int STARTING_BIOME_SEARCH_STEP = 4; // Chunks between the ones tested by that search
    public static readonly int STARTING_BIOME_MARGIN = 2; // Chunks around the one found that must have the biome too, so players don't start on a sliver of it
    public static readonly float CLIENT_CHUNK_LOAD_BUDGET_MS = 4f;
    public static readonly float CLIENT_CHUNK_UNLOAD_BUDGET_MS = 2f;
    public static readonly float CLIENT_DRAW_FINISH_BUDGET_MS = 4f;
    public static readonly float CLIENT_DRAW_START_BUDGET_MS = 2f; // Time spent checking the light of new chunks and starting their builds per frame
    public static readonly float CLIENT_LIGHT_BUDGET_MS = 1f; // Time spent starting and finishing light calculations per LightingSystem.Update(), which runs twice a frame
    // Maximum amount of jobs of each kind running at the same time. The actual amounts are limited by the job workers of the process (ChunkLoader.CalculateJobSlots)
    public static readonly int CLIENT_DRAW_BUILD_SLOTS = 3; // Chunk mesh builds of new chunks
    public static readonly int CLIENT_UPDATE_BUILD_SLOTS = 2; // Chunk mesh builds of changed chunks
    public static readonly int CLIENT_LIGHT_SLOTS = 12; // Chunk light calculations
    public static readonly int CLIENT_COLLIDER_BAKE_SLOTS = 2; // Collider cooking of chunks the player just got close to
    public static readonly int CLIENT_ANIMATED_BUILD_SLOTS = 2; // Animated Objects mesh builds (AnimatedObjectHandler)
    public static readonly float CLIENT_ANIMATED_FINISH_BUDGET_MS = 2f;
    public static readonly int CLIENT_COLLIDER_RADIUS = 2; // Chunks around the player's chunk that have colliders. 2 always leaves at least 32 blocks of them in every direction
    public static readonly int CLIENT_COLLIDER_KEEP_RADIUS = 3; // Colliders are only taken away beyond this, so walking around a chunk border doesn't cook them again
    public static readonly int CLIENT_CHUNK_POOL_MIN = 16; // Bodies of unloaded chunks kept for the next ones (ChunkPool). The amount follows the Render Distance, and each has 256 KB of arrays
    public static readonly int CLIENT_CHUNK_POOL_MAX = 128;
    public static readonly float CLIENT_UNLOAD_ASSETS_INTERVAL_SECONDS = 60f; // Resources.UnloadUnusedAssets
    public static readonly float CLIENT_FORCE_UNLOAD_INTERVAL_SECONDS = 30f; // Unloads chunks left outside the render distance
    public static readonly float CHUNK_RESYNC_IDLE_SECONDS = 2f; // Time without receiving streamed chunks before looking for missing ones
    public static readonly float CHUNK_RESYNC_INTERVAL_SECONDS = 5f; // Pause after a full clean scan of the window
    public static readonly int CHUNK_RESYNC_CHECKS_PER_FRAME = 256;
    public static readonly int CHUNK_RESYNC_MAX_REQUESTS = 32;

    // Networking
    public static readonly int NET_MAX_FRAME_SIZE = 1024*1024; // Frames bigger than this close the connection
    public static readonly int NET_MAX_PENDING_BYTES = 64*1024*1024; // Connections that can't keep up with this much unsent data are closed
    public static readonly int NET_SOCKET_BUFFER_SIZE = 512*1024;
    public static readonly int NET_STREAM_MAX_PENDING_BYTES = 2*1024*1024; // Chunks aren't streamed to a client while it has this much unsent data
    public static readonly int NET_STREAM_TARGET_DELAY_MS = 50; // Dedicated Servers: most time that streamed chunks may wait in the connection, delaying the messages behind them
    public static readonly float NET_HEARTBEAT_INTERVAL_SECONDS = 1f; // A heartbeat is sent if nothing else was sent for this long
    public static readonly float NET_CLIENT_TIMEOUT_SECONDS = 15f;
    public static readonly float NET_SERVER_TIMEOUT_SECONDS = 15f;
    public static readonly float NET_TEMPORARY_TIMEOUT_SECONDS = 60f; // Connections that never identified themselves
    public static readonly int NET_CLOSE_FLUSH_TIMEOUT_MS = 500; // Time waiting for pending data to be sent before closing a connection
    public static readonly int BLOCKBATCH_MAX_CHANGES = 512; // Changed voxels of a chunk that are sent individually before a full chunk is sent instead
    public static readonly int SERVER_CHUNK_PAYLOAD_CACHE_MB = 64; // Compressed chunks kept ready to be sent
    public static readonly float SERVER_SHEET_FLUSH_SECONDS = 10f; // Interval for saving changed CharacterSheets to disk

    // Persistance
    public static readonly int MAXIMUM_REGION_FILE_POOL = 10;
    public static readonly float CHUNKS_IN_REGION_FILE = 32f;

    // Containers
    public static readonly float CONTAINER_MAX_DISTANCE = 6f; // Distance from a container (in blocks) after which its UI closes
    public static readonly float CONTAINER_SERVER_DISTANCE_TOLERANCE = 2f; // Extra distance accepted by the Server, since player positions arrive late
    public static readonly byte CONTAINER_INVENTORY_CODE = 254; // InventoryButton code of container slots

    // Item Entity
    public static readonly float ITEM_ENTITY_SPAWN_HEIGHT_BONUS = .5f;

    // Models
    public static readonly float PLAYER_MODEL_SCALING_FACTOR = .45f;
    public static readonly Vector3 CHARACTER_MODEL_EYE_Y_OFFSET = new Vector3(0, 1, 0);
}
