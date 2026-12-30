using System;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using Unity.Collections;
using Unity.Mathematics;

using Object = UnityEngine.Object;

public class VoxelLoader : BaseLoader {
	private static readonly string BLOCK_LIST_RESPATH = "Voxels/Blocks/BLOCK_LIST";
	private static readonly string OBJECT_LIST_RESPATH = "Voxels/Objects/OBJECT_LIST";
	private static readonly string BLOCK_RESPATH = "Voxels/Blocks/";
	private static readonly string OBJECT_RESPATH = "Voxels/Objects/";
	private static readonly string BLOCK_NORMAL_INTENSITY = "Voxels/Blocks/NORMAL_INTENSITY";
	private static readonly string OBJECT_NORMAL_INTENSITY = "Voxels/Objects/NORMAL_INTENSITY";
	private static readonly string PBR_SUFFIX = "-PBR";

	private static readonly CultureInfo parsingCulture = CultureInfo.InvariantCulture;

	private static readonly int TEXTURE_SIZE = 32;

	/*
	Alpha clip of the shaders that cut out transparent texels. Their mips keep the alpha coverage of the full texture (see CoverageScale).
	Each must match the _AlphaClippingThreshold of its material: LeavesMaterial.mat (Materials/Game Materials), Foliage.mat and GroundCover.mat (Resources/Materials)
	*/
	private static readonly Dictionary<ShaderIndex, float> ALPHA_CUTOFF = new Dictionary<ShaderIndex, float>(){
		{ShaderIndex.LEAVES, 0.7f},
		{ShaderIndex.FOLIAGE, 0.5f},
		{ShaderIndex.GROUND_COVER, GroundCoverMesh.ALPHA_CUTOFF}
	};

	// Entries read from main list
	private static List<string> blockEntries = new List<string>();
	private static List<string> objectEntries = new List<string>();

	// Texture Information
	private static HashSet<string> foundBlockTextureEntries = new HashSet<string>();
	private static HashSet<string> foundObjectTextureEntries = new HashSet<string>();

	// Atlas Information
	private static Dictionary<ShaderIndex, List<string>> atlasTextureNames = new Dictionary<ShaderIndex, List<string>>();
	private static Dictionary<string, ushort> codenameToBlockID = new Dictionary<string, ushort>();
	private static Dictionary<string, int> codenameToTexID = new Dictionary<string, int>();
	private static Dictionary<string, float> texnameToNormalIntensity = new Dictionary<string, float>();

	// Final Array
	private static Dictionary<ShaderIndex, Texture2DArray> textureArray = new Dictionary<ShaderIndex, Texture2DArray>();
	private static Dictionary<ShaderIndex, Texture2DArray> normalArray = new Dictionary<ShaderIndex, Texture2DArray>();
	private static Dictionary<ShaderIndex, Texture2DArray> pbrArray = new Dictionary<ShaderIndex, Texture2DArray>();

	// Block Book
	private static Blocks[] blockBook;
	private static BlocklikeObject[] objectBook;

	// Defense and resistances against attacks, indexed like the books (see GetDefense)
	private static VoxelDefense[] blockDefenses;
	private static VoxelDefense[] objectDefenses;

	// Voxels that have an onGenerate event, indexed like the books
	private static bool[] blockGenerateEvent;
	private static bool[] objectGenerateEvent;

	// Sound profile of each voxel, indexed like the books. Null entries are silent (client only)
	private static VoxelSoundProfile[] blockSoundProfiles;
	private static VoxelSoundProfile[] objectSoundProfiles;

	private static bool isClient;

	// Counters
	private static ushort amountOfBlocks = 0;
	private static ushort amountOfObjects = 0;
	private static ushort currentBlockID = 0;
	private static ushort currentObjectID = 0;

	// Objects Reference
	private static GameObject prefabObjects;


	public VoxelLoader(bool client, GameObject prefabRoot){
		isClient = client;
		prefabObjects = prefabRoot;
	}


	public override bool Load(){
		SetPrefabPersistance();
		InitAtlases();
		ParseBlockList();
		ParseObjectList();
		LoadTextureNormalIntensity();
		LoadVoxels();

		if(isClient)
			CreateTextureAtlases();

		InitBlockEncyclopediaECS();

		return true;
	}

	public static Blocks GetBlock(ushort code){return blockBook[code];}
	public static BlocklikeObject GetObject(ushort code){return objectBook[ushort.MaxValue - code];}
	public static bool IsBlock(ushort code){return code <= (ushort.MaxValue/2);}

	// Sound profile of a voxel. Null if it's silent, unknown (chunk not loaded) or in the Server
	public static VoxelSoundProfile GetSoundProfile(ushort code){
		VoxelSoundProfile[] profiles = IsBlock(code) ? blockSoundProfiles : objectSoundProfiles;
		int index = IsBlock(code) ? code : ushort.MaxValue - code;

		if(profiles == null || index >= profiles.Length)
			return null;

		return profiles[index];
	}

	public static string GetName(ushort code){
		if(code <= ushort.MaxValue/2)
			return GetBlock(code).name;
		return GetObject(code).name;
	}
	public static ushort GetBlockID(string name){return codenameToBlockID[name];}
	public static bool HasVoxel(string name){return codenameToBlockID.ContainsKey(name);}
	public static int GetTextureID(string name){return codenameToTexID[name];}

	// Codes outside of the books (like the ushort.MaxValue/2 error code) have no events
	public static bool HasGenerateEvent(ushort code){
		int index;

		if(code <= ushort.MaxValue/2)
			return code < blockGenerateEvent.Length && blockGenerateEvent[code];

		index = ushort.MaxValue - code;
		return index < objectGenerateEvent.Length && objectGenerateEvent[index];
	}

	public static void SetAtlasTextures(ChunkRenderer rend){
		Material[] materials = rend.GetComponent<MeshRenderer>().sharedMaterials;

		materials[(int)ShaderIndex.OPAQUE].SetTexture("_TextureArray", textureArray[ShaderIndex.OPAQUE]);
		materials[(int)ShaderIndex.OPAQUE].SetTexture("_NormalArray", normalArray[ShaderIndex.OPAQUE]);
		materials[(int)ShaderIndex.OPAQUE].SetTexture("_PBRArray", pbrArray[ShaderIndex.OPAQUE]);
		materials[(int)ShaderIndex.LEAVES].SetTexture("_TextureArray", textureArray[ShaderIndex.LEAVES]);
		materials[(int)ShaderIndex.LEAVES].SetTexture("_PBRArray", pbrArray[ShaderIndex.LEAVES]);
		materials[(int)ShaderIndex.ASSETS].SetTexture("_TextureArray", textureArray[ShaderIndex.ASSETS]);
		materials[(int)ShaderIndex.ASSETS].SetTexture("_PBRArray", pbrArray[ShaderIndex.ASSETS]);
		materials[(int)ShaderIndex.ASSETS_SOLID].SetTexture("_TextureArray", textureArray[ShaderIndex.ASSETS_SOLID]);
		materials[(int)ShaderIndex.ASSETS_SOLID].SetTexture("_PBRArray", pbrArray[ShaderIndex.ASSETS_SOLID]);

		// Animated Objects are drawn by their own mesh (see ChunkAnimatedObjects), so chunks don't use this material
		if(materials.Length > (int)ShaderIndex.ANIMATED_OBJECTS && materials[(int)ShaderIndex.ANIMATED_OBJECTS] != null){
			materials[(int)ShaderIndex.ANIMATED_OBJECTS].SetTexture("_TextureArray", textureArray[ShaderIndex.ANIMATED_OBJECTS]);
			materials[(int)ShaderIndex.ANIMATED_OBJECTS].SetTexture("_PBRArray", pbrArray[ShaderIndex.ANIMATED_OBJECTS]);
		}

		rend.GetComponent<MeshRenderer>().sharedMaterials = materials;
	}

	// Texture arrays of a shader, indexed by the texture IDs of its voxels. Client only
	public static Texture2DArray GetTextureArray(ShaderIndex shader){return textureArray[shader];}
	public static Texture2DArray GetPBRArray(ShaderIndex shader){return pbrArray[shader];}

	public static ushort GetAmountOfBlocks(){return amountOfBlocks;}
	public static ushort GetAmountOfObjects(){return amountOfObjects;}
	// Voxels actually loaded (the size of the code space). Lower than GetAmountOfBlocks when the list has texture-only entries without a JSON
	public static int GetLoadedBlockCount(){return blockBook.Length;}
	public static int GetLoadedObjectCount(){return objectBook.Length;}

	public static void InitBlockEncyclopediaECS(){
    	// Loads all blocks
        for(int i=0; i < blockBook.Length; i++){
            BlockEncyclopediaECS.blockHP[i] = blockBook[i].maxHP;
            BlockEncyclopediaECS.blockSolid[i] = blockBook[i].solid;
            BlockEncyclopediaECS.blockTransparent[i] = blockBook[i].transparent;
            BlockEncyclopediaECS.blockSeamless[i] = blockBook[i].seamless;
            BlockEncyclopediaECS.blockLoad[i] = blockBook[i].hasLoadEvent;
            BlockEncyclopediaECS.blockInvisible[i] = blockBook[i].invisible;
            BlockEncyclopediaECS.blockMaterial[i] = blockBook[i].shaderIndex;
            BlockEncyclopediaECS.blockTiles[i] = new int3(blockBook[i].GetTextureTop(), blockBook[i].GetTextureBottom(), blockBook[i].GetTextureSide());
            BlockEncyclopediaECS.blockNeedRotation[i] = blockBook[i].needsRotation;
            BlockEncyclopediaECS.blockNaturallyRotated[i] = IsNaturallyRotated(blockBook[i]);
            BlockEncyclopediaECS.blockWashable[i] = blockBook[i].washable;
            BlockEncyclopediaECS.blockAffectLight[i] = blockBook[i].affectLight;
            BlockEncyclopediaECS.blockLuminosity[i] = blockBook[i].luminosity;
            BlockEncyclopediaECS.blockDrawLiquid[i] = blockBook[i].drawLiquid;
            BlockEncyclopediaECS.blockLiquid[i] = blockBook[i].liquid;
        }

        VoxelShape.Build(blockBook);
        BuildTextureVariations();

        // Loads all object meshes
        for(int i=0; i < objectBook.Length; i++){
            BlockEncyclopediaECS.objectHP[i] = objectBook[i].maxHP;
            BlockEncyclopediaECS.objectSolid[i] = objectBook[i].solid;
            BlockEncyclopediaECS.objectTransparent[i] = objectBook[i].transparent;
            BlockEncyclopediaECS.objectSeamless[i] = objectBook[i].seamless;
            BlockEncyclopediaECS.objectLoad[i] = objectBook[i].hasLoadEvent;
            BlockEncyclopediaECS.objectInvisible[i] = objectBook[i].invisible;
            BlockEncyclopediaECS.objectMaterial[i] = objectBook[i].shaderIndex;
            BlockEncyclopediaECS.objectScaling[i] = objectBook[i].scaling;
            BlockEncyclopediaECS.hitboxScaling[i] = objectBook[i].hitboxScaling;
            BlockEncyclopediaECS.objectNeedRotation[i] = objectBook[i].needsRotation;
            BlockEncyclopediaECS.objectWashable[i] = objectBook[i].washable;
            BlockEncyclopediaECS.objectAffectLight[i] = objectBook[i].affectLight;
            BlockEncyclopediaECS.objectLuminosity[i] = objectBook[i].luminosity;
        }

        blockDefenses = new VoxelDefense[blockBook.Length];
        objectDefenses = new VoxelDefense[objectBook.Length];

        for(int i=0; i < blockBook.Length; i++)
            blockDefenses[i] = blockBook[i].GetDefense();
        for(int i=0; i < objectBook.Length; i++)
            objectDefenses[i] = objectBook[i].GetDefense();
	}

    // Writes the textures of every GROUND_COVER block in BlockEncyclopediaECS. They have none on the Server, and until their texture IDs are known
    private static void BuildTextureVariations(){
        List<int> tiles = new List<int>();
        int[] variations;

        for(int i=0; i < blockBook.Length; i++){
            variations = blockBook[i].GetTextureVariations();
            BlockEncyclopediaECS.blockVariationRange[i] = new int2(tiles.Count, variations != null ? variations.Length : 0);

            if(variations != null)
                tiles.AddRange(variations);
        }

        if(BlockEncyclopediaECS.blockVariationTiles.IsCreated)
            BlockEncyclopediaECS.blockVariationTiles.Dispose();

        // Native arrays can't be empty when given to jobs, so there is always at least one texture
        if(tiles.Count == 0)
            tiles.Add(0);

        BlockEncyclopediaECS.blockVariationTiles = new NativeArray<int>(tiles.ToArray(), Allocator.Persistent);
    }

    // Defense and resistances of a voxel against attacks (codes above ushort.MaxValue/2 are objects)
    public static VoxelDefense GetDefense(ushort code){
        if(code <= ushort.MaxValue/2)
            return blockDefenses[code];

        return objectDefenses[ushort.MaxValue - code];
    }

    public static bool IsIndestructible(ushort code){
        if(code <= ushort.MaxValue/2)
            return blockBook[code].indestructible;

        return objectBook[ushort.MaxValue - code].indestructible;
    }

    public static void Destroy(){
        BlockEncyclopediaECS.Destroy();
    }

    // naturallyRotated only works on OPAQUE blocks without needsRotation (their top always faces +Y). Otherwise it's ignored with an error
    private static bool IsNaturallyRotated(Blocks block){
        if(!block.naturallyRotated)
            return false;

        if(block.shaderIndex != ShaderIndex.OPAQUE || block.needsRotation){
            Debug.LogError($"[VoxelLoader] Block '{block.codename}' has naturallyRotated, which needs shaderIndex OPAQUE and needsRotation off. It was ignored");
            return false;
        }

        return true;
    }


    // Gets customBreak value from block
    public static bool CheckCustomBreak(ushort blockCode){
      if(blockCode <= ushort.MaxValue/2)
        return blockBook[blockCode].customBreak;
      else
        return objectBook[ushort.MaxValue - blockCode].customBreak;
    }

    // Gets customPlace value from block
    public static bool CheckCustomPlace(ushort blockCode){
      if(blockCode <= ushort.MaxValue/2)
        return blockBook[blockCode].customPlace;
      else
        return objectBook[ushort.MaxValue - blockCode].customPlace;
    }

    // Gets solid value from block
    public static bool CheckSolid(ushort? code){
        if(code == null)
            return false;

        if(code <= ushort.MaxValue/2)
            return blockBook[(ushort)code].solid;
        else
            return objectBook[ushort.MaxValue - (ushort)code].solid;
    }

    // Whether a block takes part in the chunk collider as a full cell, matching the collider faces written by MergeChunkMeshJob.
    // Always false for objects, even Solid Objects (see CheckAddsToCollider), and for invisible blocks like Air, which are never meshed
    public static bool CheckCollidable(ushort code){
        if(code > ushort.MaxValue/2)
            return false;
        if(blockBook[code].invisible)
            return false;

        ShaderIndex shader = blockBook[code].shaderIndex;

        return shader == ShaderIndex.OPAQUE || shader == ShaderIndex.ICE;
    }

    // Whether a voxel adds geometry to the chunk collider: collidable blocks, Solid Objects (GreedyColliderJob.AppendSolidObjects)
    // and solid Animated Objects, whose hitbox is their collision (GreedyColliderJob.AppendSolidHitboxes)
    public static bool CheckAddsToCollider(ushort code){
        if(code <= ushort.MaxValue/2)
            return CheckCollidable(code);

        BlocklikeObject obj = objectBook[ushort.MaxValue - code];

        if(obj.shaderIndex == ShaderIndex.ANIMATED_OBJECTS)
            return obj.solid;

        return obj.shaderIndex == ShaderIndex.ASSETS_SOLID;
    }

    // Whether a voxel is an Object drawn by the Animated Objects mesh of its chunk
    public static bool IsAnimatedObject(ushort code){
        if(code <= ushort.MaxValue/2)
            return false;

        int index = ushort.MaxValue - code;

        return index < objectBook.Length && objectBook[index].shaderIndex == ShaderIndex.ANIMATED_OBJECTS;
    }

    // Gets transparency value from block
    public static bool CheckTransparent(ushort? code){
        if(code == null)
            return false;

        if(code <= ushort.MaxValue/2)
            return blockBook[(ushort)code].transparent;
        else
            return objectBook[ushort.MaxValue - (ushort)code].transparent;
    }

    // Gets washable value from block
    public static bool CheckWashable(ushort code){
        if(code <= ushort.MaxValue/2)
            return blockBook[code].washable;
        else
            return objectBook[ushort.MaxValue - code].washable;
    }

    // Gets washable value from block
    public static bool CheckLiquid(ushort? code){
        if(code == null)
            return false;
            
        if(code <= ushort.MaxValue/2)
            return blockBook[(ushort)code].liquid;
        else
            return objectBook[ushort.MaxValue - (ushort)code].liquid;
    }

    // Gets name of given code
    public static string CheckName(ushort code){
        if(code <= ushort.MaxValue/2)
            return blockBook[code].name;
        else
            return objectBook[ushort.MaxValue - code].name;
    }

    // Gets affectLight from given code
    public static bool CheckAffectLight(ushort code){
        if(code <= ushort.MaxValue/2)
            return blockBook[code].affectLight;
        else
            return objectBook[ushort.MaxValue - code].affectLight;
    }

    // Get the damage received by a given block/object

	private void InitAtlases(){
		foreach(ShaderIndex atlas in (ShaderIndex[])Enum.GetValues(typeof(ShaderIndex))){
			atlasTextureNames.Add(atlas, new List<string>());
		}
	}

	private void ParseBlockList(){
		TextAsset textAsset = Resources.Load<TextAsset>(BLOCK_LIST_RESPATH);

		if(textAsset == null){
			Debug.LogError("Couldn't Locate the BLOCK_LIST while loading the TextureLoader");
			Application.Quit();
		}


		foreach(string line in textAsset.text.Replace("\r", "").Split("\n")){
			if(line.Length == 0)
				continue;
			if(line[0] == '#')
				continue;
			if(line[0] == ' ')
				continue;

			blockEntries.Add(line);
			amountOfBlocks++;
		}

		if(amountOfBlocks >= ushort.MaxValue/2){
			Debug.LogError($"This amount of blocks are not supported. Max amount is {ushort.MaxValue/2}, but found {amountOfBlocks}");
			Application.Quit();
		}
	}

	private void ParseObjectList(){
		TextAsset textAsset = Resources.Load<TextAsset>(OBJECT_LIST_RESPATH);

		if(textAsset == null){
			Debug.LogError("Couldn't Locate the OBJECT_LIST while loading the TextureLoader");
			Application.Quit();
		}


		foreach(string line in textAsset.text.Replace("\r", "").Split("\n")){
			if(line.Length == 0)
				continue;
			if(line[0] == '#')
				continue;
			if(line[0] == ' ')
				continue;

			objectEntries.Add(line);
			amountOfObjects++;
		}

		if(amountOfObjects >= ushort.MaxValue/2){
			Debug.LogError($"This amount of objects are not supported. Max amount is {ushort.MaxValue/2}, but found {amountOfObjects}");
			Application.Quit();
		}
	}

	private void LoadVoxels(){
		TextAsset textAsset;
		Blocks serializedBlock;
		BlocklikeObject serializedBLO;
		ShaderIndex shader;
		
		List<Blocks> blockList = new List<Blocks>();
		List<BlocklikeObject> objectList = new List<BlocklikeObject>();

		// Iterate through blocks
		foreach(string block in blockEntries){
			textAsset = Resources.Load<TextAsset>(BLOCK_RESPATH + block);

			if(textAsset != null){
				serializedBlock = VoxelDeserializer.DeserializeBlock(textAsset.text);
				shader = serializedBlock.shaderIndex;

				// If texture is not in atlas set yet
				if(!foundBlockTextureEntries.Contains(serializedBlock.tileTop)){
					if(serializedBlock.tileTop != "" && serializedBlock.tileTop != null){
						atlasTextureNames[shader].Add(serializedBlock.tileTop);
						foundBlockTextureEntries.Add(serializedBlock.tileTop);
					}
				}
				if(!foundBlockTextureEntries.Contains(serializedBlock.tileSide)){
					if(serializedBlock.tileSide != "" && serializedBlock.tileSide != null){
						atlasTextureNames[shader].Add(serializedBlock.tileSide);
						foundBlockTextureEntries.Add(serializedBlock.tileSide);
					}
				}
				if(!foundBlockTextureEntries.Contains(serializedBlock.tileBottom)){
					if(serializedBlock.tileBottom != "" && serializedBlock.tileBottom != null){
						atlasTextureNames[shader].Add(serializedBlock.tileBottom);
						foundBlockTextureEntries.Add(serializedBlock.tileBottom);
					}
				}

				FindTextureVariations(serializedBlock);

				blockList.Add(serializedBlock);
				AssignBlockID(block, true);
			}
		}

		// Iterate through Objects
		foreach(string obj in objectEntries){
			textAsset = Resources.Load<TextAsset>(OBJECT_RESPATH + obj);

			if(textAsset != null){
				serializedBLO = VoxelDeserializer.DeserializeObject(textAsset.text);
				shader = serializedBLO.shaderIndex;

				// If texture is not in atlas set yet
				if(!foundObjectTextureEntries.Contains(serializedBLO.GetTextureName())){
					if(serializedBLO.GetTextureName() != "" && serializedBLO.GetTextureName() != null){
						atlasTextureNames[shader].Add(serializedBLO.GetTextureName());
						foundObjectTextureEntries.Add(serializedBLO.GetTextureName());
					}
				}

				objectList.Add(serializedBLO);
				AssignBlockID(obj, false);
			}
		}

		blockBook = blockList.ToArray();
		objectBook = objectList.ToArray();

		blockGenerateEvent = new bool[blockBook.Length];
		objectGenerateEvent = new bool[objectBook.Length];

		for(int i=0; i < blockBook.Length; i++)
			blockGenerateEvent[i] = blockBook[i].HasGenerateEvent();
		for(int i=0; i < objectBook.Length; i++)
			objectGenerateEvent[i] = objectBook[i].HasGenerateEvent();
	}

	// Adds the textures of a GROUND_COVER block to its atlas. Any other block draws no variations, so having them is a mistake
	private void FindTextureVariations(Blocks block){
		bool hasVariations = block.tileVariations != null && block.tileVariations.Length > 0;

		if(block.shaderIndex != ShaderIndex.GROUND_COVER){
			if(hasVariations)
				Debug.LogError($"[VoxelLoader] Block '{block.codename}' has tileVariations, which only work with shaderIndex GROUND_COVER ({(int)ShaderIndex.GROUND_COVER}). They were ignored");
			return;
		}

		if(!hasVariations){
			Debug.LogError($"[VoxelLoader] Block '{block.codename}' is GROUND_COVER, which needs at least one texture in tileVariations. It won't be drawn");
			return;
		}

		foreach(string texture in block.tileVariations){
			if(foundBlockTextureEntries.Add(texture))
				atlasTextureNames[block.shaderIndex].Add(texture);
		}
	}

	private void AssignBlockID(string codename, bool isBlock){
		if(isBlock){
			codenameToBlockID.Add(codename, currentBlockID);
			currentBlockID++;
		}
		else{
			codenameToBlockID.Add(codename, (ushort)(ushort.MaxValue - currentObjectID));
			currentObjectID++;
		}
	}

	public override void RunPostDeserializationRoutine(){
		foreach(Blocks b in blockBook){
			b.SetupAfterSerialize(isClient);

			if(isClient)
				b.SetupTextureIDs();
		}
		foreach(BlocklikeObject b in objectBook){
			if(isClient)
				b.SetupTextureIDs();
			
			b.SetupAfterSerialize(isClient);
		}

		if(isClient)
			LoadSoundProfiles();
	}

	// Finds the sound profile each voxel names. Runs after AudioLoader has loaded them
	private static void LoadSoundProfiles(){
		blockSoundProfiles = new VoxelSoundProfile[blockBook.Length];
		objectSoundProfiles = new VoxelSoundProfile[objectBook.Length];

		for(int i=0; i < blockBook.Length; i++)
			blockSoundProfiles[i] = FindSoundProfile(blockBook[i].soundProfile, blockBook[i].codename);
		for(int i=0; i < objectBook.Length; i++)
			objectSoundProfiles[i] = FindSoundProfile(objectBook[i].soundProfile, objectBook[i].codename);
	}

	private static VoxelSoundProfile FindSoundProfile(string profile, string codename){
		VoxelSoundProfile found;

		if(string.IsNullOrEmpty(profile))
			return null;

		found = AudioLoader.GetVoxelSoundProfile(profile);

		if(found == null)
			Debug.LogError($"[VoxelLoader] {codename} uses the sound profile \"{profile}\", which isn't in VOXEL_SOUND_PROFILES. It will be silent");

		return found;
	}

	private void LoadTextureNormalIntensity(){
		string[] splitText;
		float normalIntensity;
		TextAsset textAsset = Resources.Load<TextAsset>(BLOCK_NORMAL_INTENSITY);

		if(textAsset != null){
			foreach(string line in textAsset.text.Split("\n")){
				splitText = line.Split("\t");

				if(splitText.Length < 2)
					continue;

				if(float.TryParse(splitText[1], NumberStyles.Float | NumberStyles.AllowThousands, parsingCulture, out normalIntensity)){
					texnameToNormalIntensity.Add(splitText[0], normalIntensity);
				}
				else{
					Debug.LogWarning($"PROBLEM READING NORMAL INTENSITY FROM LINE: {line}");
				}
			}
		}

		textAsset = Resources.Load<TextAsset>(OBJECT_NORMAL_INTENSITY);

		if(textAsset != null){
			foreach(string line in textAsset.text.Split("\n")){
				splitText = line.Split("\t");

				if(float.TryParse(splitText[1], NumberStyles.Float | NumberStyles.AllowThousands, parsingCulture, out normalIntensity)){
					texnameToNormalIntensity.Add(splitText[0], normalIntensity);
				}
				else{
					Debug.LogWarning($"PROBLEM READING NORMAL INTENSITY FROM LINE: {line}");
				}
			}
		}
	}

	private void CreateTextureAtlases(){
		List<Texture2D> textures = new List<Texture2D>();
		List<Texture2D> pbrTextures = new List<Texture2D>();
		Texture2D tex;
		Texture2D normal = new Texture2D(TEXTURE_SIZE, TEXTURE_SIZE);
		Texture2D pbr = new Texture2D(TEXTURE_SIZE, TEXTURE_SIZE);
		ushort currentTexID = 0;

		foreach(ShaderIndex shader in (ShaderIndex[])Enum.GetValues(typeof(ShaderIndex))){
			foreach(string textureName in atlasTextureNames[shader]){
				if(shader == ShaderIndex.ASSETS || shader == ShaderIndex.ASSETS_SOLID || shader == ShaderIndex.ANIMATED_OBJECTS){
					tex = Resources.Load<Texture2D>($"{OBJECT_RESPATH}{textureName}");
					pbr = Resources.Load<Texture2D>($"{OBJECT_RESPATH}{textureName}{PBR_SUFFIX}");
				}
				else{
					tex = Resources.Load<Texture2D>($"{BLOCK_RESPATH}{textureName}");
					pbr = Resources.Load<Texture2D>($"{BLOCK_RESPATH}{textureName}{PBR_SUFFIX}");
				}


				if(tex == null || pbr == null){
					Debug.Log($"PROBLEM WHEN TRYING TO LOAD TEXTURE: {textureName} in Shader {shader}");
					Application.Quit();
				}

				tex.name = textureName;
				pbr.name = textureName;

				textures.Add(tex);
				pbrTextures.Add(pbr);
				codenameToTexID.Add(textureName, currentTexID);
				currentTexID++;
			}
		
			float cutoff = ALPHA_CUTOFF.ContainsKey(shader) ? ALPHA_CUTOFF[shader] : -1f;
			float normalIntensity;

			textureArray.Add(shader, new Texture2DArray(TEXTURE_SIZE, TEXTURE_SIZE, Mathf.Max(1, textures.Count), TextureFormat.RGBA32, true));
			textureArray[shader].filterMode = FilterMode.Point;
			// Linear: normals are vectors, not colors. An sRGB array would "decode" them, so a flat normal would read as tilted
			normalArray.Add(shader, new Texture2DArray(TEXTURE_SIZE, TEXTURE_SIZE, Mathf.Max(1, textures.Count), TextureFormat.RGBA32, true, true));
			normalArray[shader].filterMode = FilterMode.Point;
			pbrArray.Add(shader, new Texture2DArray(TEXTURE_SIZE, TEXTURE_SIZE, Mathf.Max(1, textures.Count), TextureFormat.RGBA32, true));
			pbrArray[shader].filterMode = FilterMode.Point;

			// Build Atlas, Normals and PBR. Their mips are written here too (see WriteMipChains), so Apply must not recalculate them
			for(int i = 0; i < textures.Count; i++){
				if(!texnameToNormalIntensity.TryGetValue(textures[i].name, out normalIntensity))
					normalIntensity = 1f;

				AddImageToAtlas(textureArray[shader], normalArray[shader], pbrArray[shader], textures[i], pbrTextures[i], normalIntensity, cutoff, i);
			}

			currentTexID = 0;
			textures.Clear();
			pbrTextures.Clear();

			textureArray[shader].Apply(false);
			normalArray[shader].Apply(false);
			pbrArray[shader].Apply(false);
		}
	}

	// Writes a texture, the normal map made from it and its PBR texture to one layer of their arrays, with all of their mips
	private void AddImageToAtlas(Texture2DArray main, Texture2DArray normalMain, Texture2DArray pbrMain, Texture2D tex2d, Texture2D pbr2d, float normalIntensity, float cutoff, int layer){
		Texture2D final = ReadTexture(tex2d);
		Texture2D finalPBR = ReadTexture(pbr2d);
		Texture2D finalNormal = new Texture2D(TEXTURE_SIZE, TEXTURE_SIZE, TextureFormat.RGBA32, false, false);

		CalculateNormalMap(final, final.GetPixels(), finalNormal, normalIntensity);

		Color[] albedo = final.GetPixels();
		Color[] normal = finalNormal.GetPixels();
		Color[] pbr = finalPBR.GetPixels();

		main.SetPixels(albedo, layer);
		normalMain.SetPixels(normal, layer);
		pbrMain.SetPixels(pbr, layer);
		WriteMipChains(main, normalMain, pbrMain, albedo, normal, pbr, cutoff, layer);

		Object.Destroy(final);
		Object.Destroy(finalPBR);
		Object.Destroy(finalNormal);
	}

	// Readable copy of a texture at TEXTURE_SIZE, made through a temporary RenderTexture, since the textures in Resources aren't readable
	private Texture2D ReadTexture(Texture2D tex2d){
		RenderTexture rendTex = RenderTexture.GetTemporary(TEXTURE_SIZE, TEXTURE_SIZE, 0, RenderTextureFormat.Default, RenderTextureReadWrite.sRGB);
		Graphics.Blit(tex2d, rendTex);
		RenderTexture previous = RenderTexture.active;
		RenderTexture.active = rendTex;

		Texture2D final = new Texture2D(TEXTURE_SIZE, TEXTURE_SIZE, TextureFormat.RGBA32, false, false);
		final.wrapMode = TextureWrapMode.Clamp;
		final.ReadPixels(new Rect(0, 0, TEXTURE_SIZE, TEXTURE_SIZE), 0, 0);
		final.Apply();
		RenderTexture.active = previous;
		RenderTexture.ReleaseTemporary(rendTex);

		return final;
	}

	/*
	Writes mips 1 and up of one layer of the albedo, normal and PBR arrays. Each mip is a 2x2 average of the one above it. Unity's own mips (Apply) are a plain
	box filter that knows nothing about cutouts or normals. That shows here: the arrays are Point filtered, so a distant block shows the texels of its mip as they are:
	 - Albedo and PBR arrays are sRGB, so they're averaged decoded (linear), the way the GPU filters sRGB. Averaging the stored values darkens the smaller mips
	 - Colors, normals and PBR are weighted by the albedo's alpha, so the colors of transparent texels don't bleed into the visible ones
	 - Normals are averaged as vectors and renormalized, so distant bumps keep their direction instead of flattening (the graphs rebuild z from x and y)
	 - Shaders with an alpha cutoff (see ALPHA_CUTOFF) keep the share of texels that survive the clip (see CoverageScale), so canopies don't thin out at distance
	Every mip is averaged from the unscaled alpha of the one above, so the coverage scale of a mip doesn't pile up in the ones below it
	*/
	private void WriteMipChains(Texture2DArray albedoMain, Texture2DArray normalMain, Texture2DArray pbrMain, Color[] albedo, Color[] normal, Color[] pbr, float cutoff, int layer){
		int size = TEXTURE_SIZE;
		Vector4[] albedoLevel = new Vector4[albedo.Length];
		Vector4[] normalLevel = new Vector4[normal.Length];
		Vector4[] pbrLevel = new Vector4[pbr.Length];
		bool preserveCoverage = cutoff > 0f;
		float coverage = 0f;
		float scale;

		for(int i = 0; i < albedo.Length; i++){
			albedoLevel[i] = DecodeColor(albedo[i]);
			normalLevel[i] = DecodeNormal(normal[i]);
			pbrLevel[i] = DecodeColor(pbr[i]);
		}

		if(preserveCoverage)
			coverage = AlphaCoverage(albedoLevel, 1f, cutoff);

		for(int mip = 1; mip < albedoMain.mipmapCount; mip++){
			// Normals and PBR are weighted by the albedo of the level above, so the albedo is averaged last
			normalLevel = DownsampleLevel(normalLevel, albedoLevel, size);
			pbrLevel = DownsampleLevel(pbrLevel, albedoLevel, size);
			albedoLevel = DownsampleLevel(albedoLevel, albedoLevel, size);
			size = Mathf.Max(1, size / 2);

			for(int i = 0; i < normalLevel.Length; i++)
				normalLevel[i] = NormalizeNormal(normalLevel[i]);

			scale = preserveCoverage ? CoverageScale(albedoLevel, coverage, cutoff) : 1f;

			albedoMain.SetPixels(EncodeColors(albedoLevel, scale), layer, mip);
			normalMain.SetPixels(EncodeNormals(normalLevel), layer, mip);
			pbrMain.SetPixels(EncodeColors(pbrLevel, 1f), layer, mip);
		}
	}

	// 2x2 average of a level of size x size, into a level of half the size. xyz is weighted by the alpha of the albedo level (weights), alpha is a plain average
	private Vector4[] DownsampleLevel(Vector4[] level, Vector4[] weights, int size){
		int nextSize = Mathf.Max(1, size / 2);
		Vector4[] next = new Vector4[nextSize * nextSize];
		Vector3 sum;
		Vector3 weightedSum;
		Vector3 average;
		float weightTotal;
		float alpha;
		float weight;
		int index;

		for(int y = 0; y < nextSize; y++){
			for(int x = 0; x < nextSize; x++){
				sum = Vector3.zero;
				weightedSum = Vector3.zero;
				weightTotal = 0f;
				alpha = 0f;

				for(int dy = 0; dy < 2; dy++){
					for(int dx = 0; dx < 2; dx++){
						index = Mathf.Min(y * 2 + dy, size - 1) * size + Mathf.Min(x * 2 + dx, size - 1);
						weight = weights[index].w;

						sum += (Vector3)level[index];
						weightedSum += (Vector3)level[index] * weight;
						weightTotal += weight;
						alpha += level[index].w;
					}
				}

				// A fully transparent block of texels has no visible color to keep, so it gets the plain average
				average = weightTotal > 0f ? weightedSum / weightTotal : sum / 4f;
				next[y * nextSize + x] = new Vector4(average.x, average.y, average.z, alpha / 4f);
			}
		}

		return next;
	}

	/*
	Scale of a mip's alpha that brings its alpha coverage (the share of texels that survive the clip) closest to the coverage of the full texture (target).
	Averaging mixes cut out texels with visible ones, so the alpha of a canopy's small mips falls below the cutoff and the canopy thins out at distance.
	Coverage only grows with the scale, so it's a binary search. The scale stays 1 when that's as close, so textures with nothing to fix are left untouched
	*/
	private float CoverageScale(Vector4[] level, float target, float cutoff){
		float low = 0f;
		float high = 256f;
		float middle;
		float lowError;
		float highError;

		for(int i = 0; i < 24; i++){
			middle = (low + high) * 0.5f;

			if(AlphaCoverage(level, middle, cutoff) < target)
				low = middle;
			else
				high = middle;
		}

		lowError = Mathf.Abs(AlphaCoverage(level, low, cutoff) - target);
		highError = Mathf.Abs(AlphaCoverage(level, high, cutoff) - target);

		if(Mathf.Abs(AlphaCoverage(level, 1f, cutoff) - target) <= Mathf.Min(lowError, highError))
			return 1f;

		return lowError < highError ? low : high;
	}

	// Share of the texels of a level that survive the alpha clip once their alpha is scaled. Alpha is rounded to 8 bits like the array stores it, so this matches what the GPU reads
	private float AlphaCoverage(Vector4[] level, float scale, float cutoff){
		int survivors = 0;

		for(int i = 0; i < level.Length; i++){
			if(Mathf.Round(Mathf.Clamp01(level[i].w * scale) * 255f) / 255f >= cutoff)
				survivors++;
		}

		return (float)survivors / level.Length;
	}

	// sRGB texel to linear color, alpha untouched
	private Vector4 DecodeColor(Color color){
		Color linear = color.linear;
		return new Vector4(linear.r, linear.g, linear.b, linear.a);
	}

	// Normal map texel (0 to 1) to a tangent space vector (-1 to 1), alpha untouched
	private Vector4 DecodeNormal(Color color){
		return new Vector4(color.r * 2f - 1f, color.g * 2f - 1f, color.b * 2f - 1f, color.a);
	}

	// Averaged normals are shorter than 1. Texels whose normals cancel out face straight up
	private Vector4 NormalizeNormal(Vector4 normal){
		Vector3 vector = normal;

		if(vector.sqrMagnitude < 1e-8f)
			vector = Vector3.forward;

		vector.Normalize();
		return new Vector4(vector.x, vector.y, vector.z, normal.w);
	}

	// Linear colors back to sRGB texels, with their alpha scaled (see CoverageScale)
	private Color[] EncodeColors(Vector4[] level, float alphaScale){
		Color[] colors = new Color[level.Length];

		for(int i = 0; i < level.Length; i++)
			colors[i] = new Color(level[i].x, level[i].y, level[i].z, Mathf.Clamp01(level[i].w * alphaScale)).gamma;

		return colors;
	}

	// Tangent space vectors back to normal map texels
	private Color[] EncodeNormals(Vector4[] level){
		Color[] colors = new Color[level.Length];

		for(int i = 0; i < level.Length; i++)
			colors[i] = new Color(level[i].x * 0.5f + 0.5f, level[i].y * 0.5f + 0.5f, level[i].z * 0.5f + 0.5f, level[i].w);

		return colors;
	}

    // Tangent space normal map from the grayscale of the texture, used as a height map: brighter pixels are raised
    private void CalculateNormalMap(Texture2D source, Color[] pixels, Texture2D dest, float strength){
        for (int y = 0; y < source.height; y++)
        {
            for (int x = 0; x < source.width; x++)
            {
                float nx = SampleHeight(source, x - 1, y) - SampleHeight(source, x + 1, y);
                float ny = SampleHeight(source, x, y - 1) - SampleHeight(source, x, y + 1);
                float nz = 1.0f / strength;

                Vector3 normal = new Vector3(nx, ny, nz).normalized * 0.5f + new Vector3(0.5f, 0.5f, 0.5f);

                pixels[y * source.width + x] = new Color(normal.x, normal.y, normal.z, 1.0f);
            }
        }

        dest.SetPixels(pixels);
        dest.Apply();
    }

    private float SampleHeight(Texture2D tex, int x, int y){
	    x = Mathf.Clamp(x, 0, tex.width - 1);
	    y = Mathf.Clamp(y, 0, tex.height - 1);

	    Color pixel = tex.GetPixels(x, y, 1, 1)[0]; // Get a 1x1 pixel block

	    return pixel.grayscale;
    }

    private void SetPrefabPersistance(){
    	Object.DontDestroyOnLoad(prefabObjects); 
    }

}