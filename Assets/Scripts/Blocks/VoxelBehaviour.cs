using System;
using UnityEngine;
using Unity.Mathematics;

[Serializable]
public abstract class VoxelBehaviour {
	// Overloads
	public override string ToString(){return GetType().Name;}

	// Common
    public void EmitBUDTo(BUDCode type, int x, int y, int z, int tickOffset, ChunkLoader_Server cl){cl.budscheduler.ScheduleBUD(new BUDSignal(type, x, y, z, 0, 0, 0, 0), tickOffset);}
	public void EraseMetadata(ChunkPos pos, int x, int y, int z, ChunkLoader_Server cl){cl.GetChunk(pos).metadata.Reset(x,y,z);}

    // Emit BUD Around
    public void EmitBlockUpdate(BUDCode type, int x, int y, int z, int tickOffset, ChunkLoader_Server cl){
    	CastCoord thisPos = new CastCoord(new Vector3(x, y, z));

    	CastCoord[] neighbors = {
	    	thisPos.Add(1,0,0),
	    	thisPos.Add(-1,0,0),
	    	thisPos.Add(0,0,1),
	    	thisPos.Add(0,0,-1),
	    	thisPos.Add(0,1,0),
	    	thisPos.Add(0,-1,0)
    	};

		int[] facings = {2,0,1,3,4,5};

		int faceCounter=0;

    	foreach(CastCoord c in neighbors){
			// Ignores void updates: CastCoord snaps neighbors outside the world onto this voxel
			if(CastCoord.Eq(c, thisPos)){
				faceCounter++;
				continue;
			}
			
	        cl.budscheduler.ScheduleBUD(new BUDSignal(type, c.GetWorldX(), c.GetWorldY(), c.GetWorldZ(), thisPos.GetWorldX(), thisPos.GetWorldY(), thisPos.GetWorldZ(), facings[faceCounter]), tickOffset);
	      
	        faceCounter++;
    	}
    }	

    // Constructor and Deserialization
	public virtual void PostDeserializationSetup(bool isClient){return;}
	// Objects only. Runs after every behaviour of the Object ran PostDeserializationSetup, so it can read the rest of the Object (like its model identity)
	public virtual void PostObjectSetup(BlocklikeObject owner){return;}

	// Block Events
	public virtual void OnBlockUpdate(BUDCode type, int x, int y, int z, int budX, int budY, int budZ, int facing, ChunkLoader_Server cl){return;}
	public virtual int OnInteract(ChunkPos pos, int x, int y, int z, ChunkLoader_Server cl){return 0;}
	// Runs after OnInteract with the player that interacted. The player's data is in cl.regionHandler.allPlayerData[playerID]
	public virtual int OnPlayerInteract(ChunkPos pos, int x, int y, int z, ulong playerID, ChunkLoader_Server cl){return 0;}
	public virtual int OnPlace(ChunkPos pos, int x, int y, int z, int facing, ChunkLoader_Server cl){return 0;}
	// Runs after OnPlace when a player placed the voxel. The player's data is in cl.regionHandler.allPlayerData[playerID]
	public virtual int OnPlayerPlace(ChunkPos pos, int x, int y, int z, int facing, ulong playerID, ChunkLoader_Server cl){return 0;}
	public virtual int OnBreak(ChunkPos pos, int x, int y, int z, ChunkLoader_Server cl){return 0;}
	public virtual int OnLoad(CastCoord coord, ChunkLoader_Server cl){return 0;}
	public virtual void OnGenerate(ChunkPos pos, int x, int y, int z, ushort[] blocks, ushort[] states, ushort[] hps, int worldSeed){return;}
	public virtual int OnVFXBuild(ChunkPos pos, int x, int y, int z, int facing, ushort state, ChunkLoader cl){return 0;}
	public virtual int OnVFXChange(ChunkPos pos, int x, int y, int z, int facing, ushort state, ChunkLoader cl){return 0;}
	public virtual int OnVFXBreak(ChunkPos pos, int x, int y, int z, ushort state, ChunkLoader cl){return 0;}
	// Menu stages only. Adds what the voxel has besides its model, like a flame and its light (see MenuStage.AddFlame)
	public virtual void OnStageBuild(ChunkPos pos, int x, int y, int z, ushort state, MenuStage stage){return;}
	public virtual int OnSFXPlay(ChunkPos pos, int x, int y, int z, ushort state, ChunkLoader cl){return 0;}
	public virtual bool PlacementRule(ChunkPos pos, int x, int y, int z, int direction, ChunkLoader_Server cl){return true;}
	public virtual Vector3 GetOffsetVector(ushort state){return Vector3.zero;}
	public virtual int2 GetRotationValue(ushort state){return new int2(0,0);}
	public virtual int GetAnimationPose(ushort state){return -1;}

	// Player Interaction Events 
	public virtual void OnPlayerStepEnter(PlayerVoxelLocation location, CharacterSheet sheet, ChunkLoader cl){return;}
	public virtual void OnPlayerStepExit(PlayerVoxelLocation location, CharacterSheet sheet, ChunkLoader cl){return;}
	public virtual void OnPlayerBodyEnter(PlayerVoxelLocation location, CharacterSheet sheet, ChunkLoader cl){return;}
	public virtual void OnPlayerBodyExit(PlayerVoxelLocation location, CharacterSheet sheet, ChunkLoader cl){return;}
	public virtual void OnPlayerHeadEnter(PlayerVoxelLocation location, CharacterSheet sheet, ChunkLoader cl){return;}
	public virtual void OnPlayerHeadExit(PlayerVoxelLocation location, CharacterSheet sheet, ChunkLoader cl){return;}
}