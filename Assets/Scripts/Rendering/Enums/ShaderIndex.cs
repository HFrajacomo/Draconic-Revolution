using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public enum ShaderIndex : byte
{
    OPAQUE,
    WATER,
    ASSETS,
    ASSETS_SOLID,
    LEAVES,
    ICE,
    LAVA,
    ANIMATED_OBJECTS, // Not a submesh of the chunk mesh. Its material is the last of the ChunkRenderer's, used by the Animated Objects mesh of each chunk (see ChunkAnimatedObjects)
    FOLIAGE, // Not a submesh of the chunk mesh and not a ChunkRenderer material. Blocks of it are drawn by the FoliageRenderer (grass blades)
    GROUND_COVER // Like FOLIAGE, but blocks of it are a texture lying on the ground, a little thick (sticks). Also drawn by the FoliageRenderer
}
