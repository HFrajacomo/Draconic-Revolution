using System;
using System.IO;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.U2D;
using TMPro;

public class PlayerRaycast : MonoBehaviour
{
	public Camera playerCamera;
	private static readonly string WORLD_SCREENSHOT_NAME = "world_screenshot.png";

	public ChunkLoader loader;
	[System.NonSerialized]
	public CastCoord current;
	private CastCoord lastCoord;
	private const int objectLayerMask = 1 << 11;

	// Raycast Settings
	public Transform cam;
	// Unity space (see WorldOrigin). Block coordinates come from WorldOrigin.ToCastCoord
	private Vector3 position;
	private Vector3 direction;
	private Vector3 hitPoint;
	public float reach = 4.0f;

	// Nudge used to find the voxel behind an Object hit point when its owner is unknown
	private static readonly float OWNER_NUDGE = 0.001f;

	// Decal Specifics Test
	private ushort blockDamage = 65534;

	// Prefab System
	private bool prefabSetFlag = false;
	private CastCoord prefabPos = new CastCoord(false);

	// Current player block position
	private CastCoord playerHead;
	private CastCoord playerBody;
	public MainControllerManager control;

	public PlayerHotbarHandler hotbarHandler;

	// Cached
	private BUDSignal cachedBUD;
	private RaycastHit cachedHit;

	/*
	0 = X+ => side
	1 = Z- => side
	2 = X- => side
	3 = Z+ => side
	4 = Y- => ceiling
	5 = Y+ => ground
	*/
	public int facing;


	/*
	Finds what the player aims at, up to reach. Two searches run and the closest hit wins:
		- Voxels: a cell by cell walk along the ray (voxel DDA) that visits each voxel once. Full blocks are hit where the ray enters them,
		  blocks with a hitbox (see VoxelShape) only where the ray meets one of their boxes, so the ray goes through their empty part. Liquids are skipped.
		- Objects: one physics raycast against the Raycast Collider of the chunks (the hitbox meshes of the Objects' models)
	current is the voxel hit, lastCoord the voxel across the face that was hit (where a block is placed) and facing the side, as before
	*/
	public bool Raycast(){
		CastCoord voxelCell, objectCell;
		int3 voxelNormal, objectNormal, normal;
		float voxelDistance, objectDistance, distance;
		bool voxelHit, objectHit;

		if(!loader.WORLD_GENERATED)
			return false;

		// Updates player block position
		this.playerHead = WorldOrigin.ToCastCoord(cam.position);
		this.playerBody = WorldOrigin.ToCastCoord(cam.position);
		this.playerBody.blockY -= 1;

		position = cam.position;
		direction = Vector3.Normalize(cam.forward);

		voxelHit = CastVoxels(out voxelCell, out voxelNormal, out voxelDistance);
		objectHit = CastObjects(voxelHit ? voxelDistance : reach, out objectCell, out objectNormal, out objectDistance);

		if(objectHit){
			current = objectCell;
			normal = objectNormal;
			distance = objectDistance;
		}
		else if(voxelHit){
			current = voxelCell;
			normal = voxelNormal;
			distance = voxelDistance;
		}
		else{
			current = new CastCoord(false);
			lastCoord = new CastCoord(false);
			return false;
		}

		hitPoint = position + direction * distance;
		lastCoord = current.Add(normal.x, normal.y, normal.z);
		facing = current - lastCoord;

		return true;
	}

	/*
	Voxel DDA (Amanatides & Woo). Voxel v spans [v - 0.5, v + 0.5], so the walk runs on position + 0.5, where voxels span [v, v + 1].
	Runs in Unity space, near the origin, and turns cells into block coordinates with the WorldOrigin offset
	*/
	private bool CastVoxels(out CastCoord cell, out int3 normal, out float distance){
		float3 origin = (float3)position + 0.5f;
		float3 dir = (float3)direction;
		int3 voxel = (int3)math.floor(origin);
		int3 step = new int3(dir.x > 0f ? 1 : (dir.x < 0f ? -1 : 0), dir.y > 0f ? 1 : (dir.y < 0f ? -1 : 0), dir.z > 0f ? 1 : (dir.z < 0f ? -1 : 0));
		float3 tDelta = new float3(GetDelta(dir.x), GetDelta(dir.y), GetDelta(dir.z));
		float3 tMax = new float3(GetFirstBoundary(origin.x, voxel.x, dir.x), GetFirstBoundary(origin.y, voxel.y, dir.y), GetFirstBoundary(origin.z, voxel.z, dir.z));
		int3 entryNormal = int3.zero;
		int offsetX = WorldOrigin.GetOffsetX();
		int offsetZ = WorldOrigin.GetOffsetZ();
		int worldHeight = Chunk.chunkDepth * (Chunk.chunkMaxY + 1);
		float t = 0f;
		float boxDistance;
		int3 boxNormal;
		CastCoord coord;
		ChunkPos chunk;
		ushort block;

		cell = new CastCoord(false);
		normal = int3.zero;
		distance = 0f;

		while(t <= reach){
			if(voxel.y < 0 || voxel.y >= worldHeight)
				return false;

			coord = new CastCoord(new Vector3(voxel.x + offsetX, voxel.y, voxel.z + offsetZ));
			chunk = coord.GetChunkPos();

			if(loader.Contains(chunk)){
				block = loader.Get(chunk).data.GetCell(coord.blockX, coord.blockY, coord.blockZ);

				// Objects are found by CastObjects
				if(block != 0 && block <= ushort.MaxValue/2 && !VoxelLoader.CheckLiquid(block)){
					// Full block: hit where the ray enters it. A camera inside one hits it right away, facing the camera
					if(VoxelShape.IsFullBlock(block)){
						cell = coord;
						normal = math.all(entryNormal == int3.zero) ? -VoxelShape.DominantAxis(dir) : entryNormal;
						distance = t;
						return true;
					}

					// Shaped block: the ray must meet one of its boxes, in the voxel space of this cell
					if(VoxelShape.Raycast(block, origin - (float3)voxel, dir, reach, out boxDistance, out boxNormal)){
						cell = coord;
						normal = boxNormal;
						distance = boxDistance;
						return true;
					}
				}
			}

			// Steps into the next voxel through the closest boundary
			if(tMax.x < tMax.y && tMax.x < tMax.z){
				t = tMax.x;
				voxel.x += step.x;
				tMax.x += tDelta.x;
				entryNormal = new int3(-step.x, 0, 0);
			}
			else if(tMax.y < tMax.z){
				t = tMax.y;
				voxel.y += step.y;
				tMax.y += tDelta.y;
				entryNormal = new int3(0, -step.y, 0);
			}
			else{
				t = tMax.z;
				voxel.z += step.z;
				tMax.z += tDelta.z;
				entryNormal = new int3(0, 0, -step.z);
			}
		}

		return false;
	}

	// Distance along the ray between two boundaries of an axis
	private float GetDelta(float dir){
		return dir == 0f ? float.PositiveInfinity : math.abs(1f / dir);
	}

	// Distance along the ray to the first boundary of an axis
	private float GetFirstBoundary(float origin, int voxel, float dir){
		if(dir > 0f)
			return (voxel + 1 - origin) / dir;
		if(dir < 0f)
			return (voxel - origin) / dir;
		return float.PositiveInfinity;
	}

	/*
	Physics raycast against the Object hitboxes, up to maxDistance.
	The Object is the owner of the triangle that was hit (see Chunk.GetRaycastOwner), so parts of a hitbox that stick out of their voxel still find it.
	A hit on a collider that wasn't rebuilt yet after its Object was removed is ignored
	*/
	private bool CastObjects(float maxDistance, out CastCoord cell, out int3 normal, out float distance){
		Chunk chunk;
		int x, y, z;

		cell = new CastCoord(false);
		normal = int3.zero;
		distance = 0f;

		if(!Physics.Raycast(position, direction, out cachedHit, maxDistance:maxDistance, layerMask:objectLayerMask))
			return false;

		chunk = GetRaycastChunk(cachedHit.collider);

		if(chunk != null && chunk.GetRaycastOwner(cachedHit.triangleIndex, out x, out y, out z))
			cell = new CastCoord(chunk.pos, x, y, z);
		else
			cell = WorldOrigin.ToCastCoord(cachedHit.point - cachedHit.normal * OWNER_NUDGE);

		if(loader.GetBlock(cell) <= ushort.MaxValue/2)
			return false;

		normal = VoxelShape.DominantAxis((float3)cachedHit.normal);
		distance = cachedHit.distance;
		return true;
	}

	// Chunk whose Raycast Collider is the given one. Every vertical layer of a column shares the same position, so each one is checked
	private Chunk GetRaycastChunk(Collider collider){
		CastCoord column = WorldOrigin.ToCastCoord(collider.transform.position);
		ChunkPos pos;
		Chunk chunk;

		for(int y=0; y <= Chunk.chunkMaxY; y++){
			pos = new ChunkPos(column.chunkX, column.chunkZ, y);

			if(!loader.Contains(pos))
				continue;

			chunk = loader.Get(pos);

			if(chunk.meshColliderRaycast == collider)
				return chunk;
		}

		return null;
	}

	public CastCoord GetPlayerHeadCoords(){return this.playerHead;}
	public CastCoord GetPlayerBodyCoords(){return this.playerBody;}
	public CastCoord GetCurrentHitCoords(){return this.current;}
	public CastCoord GetLastHitCoords(){return this.lastCoord;}
	// Unity position where the last Raycast hit
	public Vector3 GetHitPoint(){return this.hitPoint;}

	// Detects hit of solid block
	public bool HitSolid(CastCoord coords){
		ChunkPos ck = new ChunkPos(coords.chunkX, coords.chunkZ, coords.chunkY);

		if(!loader.Contains(ck))
			return false;

		ushort blockID = loader.Get(ck).data.GetCell(coords.blockX, coords.blockY, coords.blockZ);

		// If hits a full block
		if(loader.Contains(ck)){
			if(VoxelLoader.CheckSolid(blockID)){
				return true;
			}
		}
		
		return false;
	}

	// Block Breaking mechanic
	public void BreakBlock(){
		if(!Raycast()){
			return;
		}

		ChunkPos toUpdate = new ChunkPos(current.chunkX, current.chunkZ, current.chunkY);
		ushort blockCode = loader.Get(toUpdate).data.GetCell(current.blockX, current.blockY, current.blockZ);
		ushort state = loader.Get(toUpdate).metadata.GetState(current.blockX, current.blockY, current.blockZ);
		ushort hp = loader.Get(toUpdate).metadata.GetHP(current.blockX, current.blockY, current.blockZ);

		// Break All (admin option) sends the damage the Server reads as "break at once"
		ushort damage = Configurations.BREAK_ALL ? Constants.BREAK_ALL_DAMAGE : this.blockDamage;

		NetMessage message = new NetMessage(NetCode.BLOCKDAMAGE);
		message.BlockDamage(current.GetChunkPos(), current.blockX, current.blockY, current.blockZ, damage);
		this.loader.client.Send(message);
	}

	// Uses item in hand
	public void UseItem(){
		// If ain't aiming at anything
		if(!Raycast())
			return;

		ClickableSlot slot = hotbarHandler.GetSlotStack();

		// If is holding no items
		if(slot == null){
			return;
		}

		if(slot.IsItemStack()){
			Item it = ((ItemStack)slot).GetItem();
			it.OnUseClient(this.loader, (ItemStack)slot, this.position, lastCoord, playerBody, playerHead, current);
		}
		else{
			((EntityAction)slot).OnSecondaryPlayer(this.loader, ((EntityAction)slot).GetItemStack(loader.playerInventoryManager), Configurations.accountID);
		}
	}

	// Triggers Blocktype.OnInteract()
	public void Interact(){		
		if(!Raycast())
			return;

		/*
		Debug.Log("Name: " + VoxelLoader.CheckName(loader.Get(lastCoord.GetChunkPos()).data.GetCell(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ)) + " | State: " + loader.Get(lastCoord.GetChunkPos()).metadata.GetState(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ) +  "\nShadowMap: " + loader.Get(lastCoord.GetChunkPos()).data.GetShadow(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ) + "    " + loader.Get(lastCoord.GetChunkPos()).data.GetShadow(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, isNatural:false) + " -> (" + lastCoord.blockX + ", " + lastCoord.blockY + ", " + lastCoord.blockZ + ")\n" +
		"LightMap: " + loader.Get(lastCoord.GetChunkPos()).data.GetLight(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ) + "   " + loader.Get(lastCoord.GetChunkPos()).data.GetLight(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ, isNatural:false) + " -> (" + lastCoord.blockX + ", " + lastCoord.blockY + ", " + lastCoord.blockZ + ")\n" + 
		"\t\tState: " + loader.Get(lastCoord.GetChunkPos()).metadata.GetState(lastCoord.blockX, lastCoord.blockY, lastCoord.blockZ)  + "\n" +
		"HeightMap: " + loader.Get(lastCoord.GetChunkPos()).data.GetHeight((byte)lastCoord.blockX, (byte)lastCoord.blockZ) + "\n" +
		"RenderMap: " + loader.Get(lastCoord.GetChunkPos()).data.GetRender((byte)lastCoord.blockX, (byte)lastCoord.blockZ));
		*/
		
		ChunkPos toUpdate = new ChunkPos(current.chunkX, current.chunkZ, current.chunkY);
		int blockCode = loader.Get(toUpdate).data.GetCell(current.blockX, current.blockY, current.blockZ);
		
		NetMessage message = new NetMessage(NetCode.INTERACT);
		message.Interact(toUpdate, current.blockX, current.blockY, current.blockZ, facing);
		this.loader.client.Send(message);
	}

	// Sets the Camera FOV
	public void SetFOV(){
		this.playerCamera.fieldOfView = Configurations.fieldOfView;
	}
	
	// The world screenshot is taken in the next frame drawn (see MainControllerManager.LeaveWorld), which must not show the UI
	public void HideGameUI(){
		loader.gameUI.SetActive(false);
	}

	/*
	Saves the world screenshot shown in the World Selection menu: the middle band (half the height) of a captured frame,
	from ScreenCapture.CaptureScreenshotAsTexture at the end of a frame drawn without the UI
	*/
	public void SaveWorldScreenshot(Texture2D frame){
		int width = frame.width;
		int height = frame.height / 2;
		Texture2D screenshot = new Texture2D(width, height, TextureFormat.RGB24, false);

		screenshot.SetPixels(frame.GetPixels(0, (frame.height - height) / 2, width, height));
		screenshot.Apply();

		File.WriteAllBytes(EnvironmentVariablesCentral.saveDir + World.worldName + "/" + WORLD_SCREENSHOT_NAME, screenshot.EncodeToPNG());
		Destroy(screenshot);
	}

	// Runs Prefab read and returns the arrays needed to create the prefab
	public void PrefabRead(bool blockBased){
		if(!Raycast())
			return;

		// If first position is not set
		if(!this.prefabSetFlag){
			Debug.Log("Maked First Position");

			if(blockBased){
				this.prefabPos = current.Copy();
			}
			else{
				this.prefabPos = lastCoord.Copy();
			}
		}

		// If this is last position to be set
		else{
			StringBuilder sbBlock = new StringBuilder();
			StringBuilder sbHp = new StringBuilder();
			StringBuilder sbState = new StringBuilder();

			CastCoord finalPos;
			ChunkPos newPos;
			sbBlock.Append("{");
			sbHp.Append("{");
			sbState.Append("{");

			int xCount = 0;
			int zCount = 0;
			int yCount = 0;

			if(blockBased){
				finalPos = current.Copy();
				finalPos = finalPos.Add(1,1,1);
			}
			else{
				finalPos = lastCoord.Copy();
				finalPos = finalPos.Add(1,1,1);
			}

			xCount = finalPos.chunkX - prefabPos.chunkX;
			zCount = finalPos.chunkZ - prefabPos.chunkZ;
			yCount = finalPos.chunkY - prefabPos.chunkY;


			int x,y,z;
			int xEnd, zEnd, yEnd;

			for(int yChunk=0; yChunk <= yCount; yChunk++){
				// Y Spec
				if(yChunk == 0 && yChunk == yCount){
					y = prefabPos.blockY;
					yEnd = finalPos.blockY;
				}
				else if(yChunk == 0 && yChunk != yCount){
					y = prefabPos.blockY;
					yEnd = Chunk.chunkDepth;
				}
				else if(yChunk != yCount){
					y = 0;
					yEnd = finalPos.blockY;
				}
				else{
					y = 0;
					yEnd = finalPos.blockY;
				}

				for(; y < yEnd; y++){
					for(int xChunk=0; xChunk <= xCount; xChunk++){

						// X Spec
						if(xChunk == 0 && xChunk == xCount){
							x = prefabPos.blockX;
							xEnd = finalPos.blockX;
						}
						else if(xChunk == 0 && xChunk != xCount){
							x = prefabPos.blockX;
							xEnd = Chunk.chunkWidth;
						}
						else if(xChunk != xCount){
							x = 0;
							xEnd = Chunk.chunkWidth;
						}
						else{
							x = 0;
							xEnd = finalPos.blockX;
						}

						for(; x < xEnd; x++){
							for(int zChunk=0; zChunk <= zCount; zChunk++){
								newPos = new ChunkPos(prefabPos.chunkX + xChunk, prefabPos.chunkZ + zChunk, 3);

								// Z Spec
								if(zChunk == 0 && zChunk == zCount){
									z = prefabPos.blockZ;
									zEnd = finalPos.blockZ;
								}
								else if(zChunk == 0 && zChunk != zCount){
									z = prefabPos.blockZ;
									zEnd = Chunk.chunkWidth;
								}
								else if(zChunk != zCount){
									z = 0;
									zEnd = Chunk.chunkWidth;
								}
								else{
									z = 0;
									zEnd = finalPos.blockZ;
								}

								for(; z < zEnd; z++){
									sbBlock.Append(loader.Get(newPos).data.GetCell(x,y,z).ToString());
									sbBlock.Append(",");

									if(loader.Get(newPos).metadata.IsUnassigned(x,y,z)){
										sbHp.Append("0,");
										sbState.Append("0,");
									}
									else{
										if(loader.Get(newPos).metadata.IsHPNull(x,y,z)){
											sbHp.Append("0,");
										}
										else{
											sbHp.Append(loader.Get(newPos).metadata.GetHP(x,y,z));
											sbHp.Append(",");
										}

										if(loader.Get(newPos).metadata.IsStateNull(x,y,z)){
											sbState.Append("0,");
										}
										else{
											sbState.Append(loader.Get(newPos).metadata.GetState(x,y,z));
											sbState.Append(",");
										}
									}
								}
							}
						}
					}
				}
			}

			sbBlock.Append("}");
			sbHp.Append("}");
			sbState.Append("}");

			int sizeX, sizeZ, sizeY;

			// Calculates Struct Size
			if(xCount >= 1)
				sizeX = (Chunk.chunkWidth - prefabPos.blockX) + (xCount-1)*Chunk.chunkWidth + finalPos.blockX;
			else
				sizeX = finalPos.blockX - prefabPos.blockX;

			if(zCount >= 1)
				sizeZ = (Chunk.chunkWidth - prefabPos.blockZ) + (zCount-1)*Chunk.chunkWidth + finalPos.blockZ;
			else
				sizeZ = finalPos.blockZ - prefabPos.blockZ;

			sizeY = finalPos.blockY - prefabPos.blockY;



			StreamWriter file = new StreamWriter("SavedStruct.txt", append:true);

			file.WriteLine("Blocks:\n");
			file.WriteLine(Compression.FormatPrereadInformation(sbBlock.ToString(), false));
			file.WriteLine("\n\nHP:\n");
			file.WriteLine(Compression.FormatPrereadInformation(sbHp.ToString(), true));
			file.WriteLine("\n\nState:\n");
			file.WriteLine(Compression.FormatPrereadInformation(sbState.ToString(), true));
			file.WriteLine("\nSizes: " + sizeX + " | " + sizeY + " | " + sizeZ + "		[" + sizeX*sizeY*sizeZ + "]\n\n\n\n");
			file.Close();
		}

		this.prefabSetFlag = !this.prefabSetFlag;
	}
}