using System;
using System.Collections.Generic;
using UnityEngine;

/*
Loads the stages registered in STAGE_LIST, the sets of blocks shown behind menus. Client only. Needs the voxels, the ambiences and the biomes.
Stages with a biome are the ones the Main Menu shows, one for every biome (see InitialMenu). Biomes without one show the stage of DEFAULT_BIOME_STAGE
*/
public class MenuStageLoader : BaseLoader{
	private static readonly string STAGE_RESPATH = "UI/Stages/";
	private static readonly string STAGE_LIST_RESPATH = "UI/Stages/STAGE_LIST";
	// The menus' canvases are drawn this far from the camera (Plane Distance), so stages must be behind it
	private static readonly float CANVAS_DISTANCE = 1f;
	private static readonly string DEFAULT_BIOME_STAGE = "BASE_Menu_Plains";
	private static readonly int MAX_SIZE = 5; // Chunks along x or z

	private static bool isClient;
	private static Dictionary<string, MenuStageProfile> stages = new Dictionary<string, MenuStageProfile>();
	private static Dictionary<string, string> biomeStages = new Dictionary<string, string>(); // Biome codename -> stage codename

	private bool failed = false;

	public MenuStageLoader(bool client){
		isClient = client;
	}

	public override bool Load(){
		if(!isClient)
			return false;

		TextAsset textAsset;
		MenuStageProfile profile;

		foreach(string name in LoaderList.Parse(STAGE_LIST_RESPATH, "STAGE_LIST")){
			textAsset = Resources.Load<TextAsset>($"{STAGE_RESPATH}{name}");

			if(textAsset == null){
				Error(name, "has no JSON information and wasn't loaded");
				continue;
			}

			try{
				profile = JsonUtility.FromJson<MenuStageProfile>(JsonFormatter.RemoveComments(textAsset.text));
			}
			catch(Exception e){
				Error(name, $"isn't a valid JSON: {e.Message}");
				continue;
			}

			if(Validate(name, profile)){
				stages.Add(name, profile);

				if(!string.IsNullOrEmpty(profile.biome))
					biomeStages.Add(profile.biome, name);
			}
		}

		if(!stages.ContainsKey(DEFAULT_BIOME_STAGE))
			Error(DEFAULT_BIOME_STAGE, "must be in STAGE_LIST: the Main Menu shows it when a biome has no stage");

		WarnMissingBiomes();

		if(this.failed)
			Application.Quit();

		return !this.failed;
	}

	public static bool Has(string name){return stages.ContainsKey(name);}
	public static MenuStageProfile Get(string name){return stages[name];}

	// The stage of a biome in the Main Menu, by the biome's codename. The Plains for biomes without one, or if the codename is empty
	public static string GetBiomeStage(string biome){
		string stage;

		if(!string.IsNullOrEmpty(biome) && biomeStages.TryGetValue(biome, out stage))
			return stage;

		return DEFAULT_BIOME_STAGE;
	}

	private void WarnMissingBiomes(){
		List<string> missing = new List<string>();

		for(int i=0; i < BiomeLoader.Count(); i++){
			if(!biomeStages.ContainsKey(BiomeLoader.GetBiome((byte)i).codename))
				missing.Add(BiomeLoader.GetBiome((byte)i).codename);
		}

		if(missing.Count > 0)
			Debug.LogWarning($"[Menu Stages] The Main Menu shows {DEFAULT_BIOME_STAGE} for the biomes without a stage: {string.Join(", ", missing)}");
	}

	private void Error(string name, string message){
		Debug.LogError($"[Menu Stage {name}] {message}");
		this.failed = true;
	}

	private bool Validate(string name, MenuStageProfile p){
		List<string> errors = new List<string>();

		if(p == null){
			Error(name, "is empty");
			return false;
		}

		if(ValidateSize(p, errors))
			ValidateLand(p, errors);

		ValidatePlace(p, errors);
		CheckLength(p.actor, 3, "actor", errors);

		if(p.camera == null)
			errors.Add("camera: is missing");
		else{
			CheckLength(p.camera.target, 3, "camera.target", errors);
			CheckLength(p.camera.targetScreen, 2, "camera.targetScreen", errors);

			if(p.camera.distance <= CANVAS_DISTANCE)
				errors.Add($"camera.distance: must be more than {CANVAS_DISTANCE}, where the menu is drawn");
			if(p.camera.fieldOfView <= 0f || p.camera.fieldOfView >= 180f)
				errors.Add("camera.fieldOfView: must be between 0 and 180");
		}

		ValidateViews(p, errors);

		if(p.light == null)
			errors.Add("light: is missing");
		else{
			if(!string.IsNullOrEmpty(p.light.ambience)){
				if(!string.IsNullOrEmpty(p.biome))
					errors.Add("light.ambience: only for stages without a biome. The others have the ambience of theirs");
				else if(!AmbientLoader.Has(p.light.ambience))
					errors.Add($"light.ambience: '{p.light.ambience}' isn't in AMBIENT_LIST");
			}
			else if(string.IsNullOrEmpty(p.biome))
				errors.Add("light.ambience: is missing, and the stage has no biome");

			if(p.light.time < 0f || p.light.time >= 1440f)
				errors.Add("light.time: must be a minute of the day, from 0 to 1439");
			if(p.light.height <= 0f || p.light.height >= Chunk.chunkDepth)
				errors.Add($"light.height: must be more than 0 and less than {Chunk.chunkDepth}");
			if(p.light.shadowDistance <= 0f)
				errors.Add("light.shadowDistance: must be more than 0");
		}

		foreach(string error in errors)
			Error(name, error);

		return errors.Count == 0;
	}

	private bool ValidateSize(MenuStageProfile p, List<string> errors){
		int[] size = p.GetSize();

		if(size.Length == 2 && size[0] >= 1 && size[0] <= MAX_SIZE && size[1] >= 1 && size[1] <= MAX_SIZE)
			return true;

		errors.Add($"size: needs 2 values from 1 to {MAX_SIZE}, the chunks along x and z");
		return false;
	}

	private void ValidatePlace(MenuStageProfile p, List<string> errors){
		if(!string.IsNullOrEmpty(p.layer) && Array.IndexOf(Enum.GetNames(typeof(ChunkDepthID)), p.layer) < 0)
			errors.Add($"layer: '{p.layer}' must be {string.Join(", ", Enum.GetNames(typeof(ChunkDepthID)))}");

		if(string.IsNullOrEmpty(p.biome))
			return;

		if(!BiomeLoader.HasCodename(p.biome))
			errors.Add($"biome: '{p.biome}' isn't in BIOME_LIST");
		else if(biomeStages.ContainsKey(p.biome))
			errors.Add($"biome: '{p.biome}' already has a stage, {biomeStages[p.biome]}");
	}

	// Everything the blocks are made from (see MenuStageBlocks)
	private void ValidateLand(MenuStageProfile p, List<string> errors){
		if(!p.HasTerrain() && MenuStageProfile.IsEmpty(p.blocks))
			errors.Add("terrain, blocks: needs at least one of them");

		if(p.HasTerrain())
			ValidateTerrain(p.terrain, "terrain", errors);
		if(p.HasCeiling())
			ValidateTerrain(p.ceiling, "ceiling", errors);

		if(p.HasLiquid()){
			CheckVoxel(p.liquid.voxel, "liquid.voxel", errors);

			if(p.liquid.HasShore())
				CheckVoxel(p.liquid.shore.voxel, "liquid.shore.voxel", errors);

			if(p.liquid.HasCover()){
				CheckVoxel(p.liquid.cover.voxel, "liquid.cover.voxel", errors);

				if(p.liquid.cover.scale <= 0)
					errors.Add("liquid.cover.scale: must be more than 0");
			}
		}

		if(p.structures != null){
			for(int i=0; i < p.structures.Length; i++)
				ValidateStructure(p, p.structures[i], $"structures[{i}]", errors);
		}

		if(p.blocks != null){
			for(int i=0; i < p.blocks.Length; i++){
				CheckVoxel(p.blocks[i].voxel, $"blocks[{i}].voxel", errors);
				CheckCorner(p, p.blocks[i].from, $"blocks[{i}].from", errors);
				CheckCorner(p, p.blocks[i].to, $"blocks[{i}].to", errors);
			}
		}

		if(p.HasGrass()){
			CheckVoxel(MenuStageBlocks.GRASS_VOXEL, "grass", errors);

			for(int i=0; i < p.grass.on.Length; i++)
				CheckVoxel(p.grass.on[i], $"grass.on[{i}]", errors);
		}
	}

	private void ValidateTerrain(MenuStageTerrain t, string field, List<string> errors){
		for(int i=0; i < t.layers.Length; i++)
			CheckVoxel(t.layers[i].voxel, $"{field}.layers[{i}].voxel", errors);

		ValidateHills(t.hills, $"{field}.hills", errors);
		ValidateHills(t.flats, $"{field}.flats", errors);

		if(t.bands != null){
			for(int i=0; i < t.bands.Length; i++)
				CheckVoxel(t.bands[i].voxel, $"{field}.bands[{i}].voxel", errors);
		}

		if(t.patches == null)
			return;

		for(int i=0; i < t.patches.Length; i++){
			CheckVoxel(t.patches[i].voxel, $"{field}.patches[{i}].voxel", errors);

			if(t.patches[i].scale <= 0)
				errors.Add($"{field}.patches[{i}].scale: must be more than 0");
		}
	}

	private void ValidateHills(MenuStageHill[] hills, string field, List<string> errors){
		if(hills == null)
			return;

		for(int i=0; i < hills.Length; i++){
			if(hills[i].at == null || hills[i].at.Length != 2)
				errors.Add($"{field}[{i}].at: needs 2 values, [x, z]");
			if(hills[i].radius <= 0)
				errors.Add($"{field}[{i}].radius: must be more than 0");
		}
	}

	private void ValidateStructure(MenuStageProfile p, MenuStageStructure structure, string field, List<string> errors){
		if(string.IsNullOrEmpty(structure.name) || !StructureLoader.IsListed(structure.name))
			errors.Add($"{field}.name: '{structure.name}' isn't in STRUCTURE_LIST");
		if(structure.rotation < 0 || structure.rotation > 3)
			errors.Add($"{field}.rotation: must be from 0 to 3");

		if(structure.at == null || (structure.at.Length != 2 && structure.at.Length != 3))
			errors.Add($"{field}.at: needs [x, z] or [x, y, z]");
		else if(!IsColumnInside(p, structure.at[0], structure.at[structure.at.Length - 1]))
			errors.Add($"{field}.at: is outside of the stage");
	}

	private void ValidateViews(MenuStageProfile p, List<string> errors){
		HashSet<string> names = new HashSet<string>();

		if(p.views == null)
			return;

		for(int i=0; i < p.views.Length; i++){
			if(string.IsNullOrEmpty(p.views[i].name))
				errors.Add($"views[{i}].name: is missing");
			else if(!names.Add(p.views[i].name))
				errors.Add($"views[{i}].name: '{p.views[i].name}' is repeated");

			if(p.views[i].distance <= CANVAS_DISTANCE)
				errors.Add($"views[{i}].distance: must be more than {CANVAS_DISTANCE}, where the menu is drawn");
		}
	}

	private void CheckVoxel(string voxel, string field, List<string> errors){
		ushort code;

		if(string.IsNullOrEmpty(voxel) || !VoxelLoader.HasVoxel(voxel)){
			errors.Add($"{field}: '{voxel}' doesn't exist");
			return;
		}

		code = VoxelLoader.GetBlockID(voxel);

		// Drawn by the AnimatedObjectHandler, which only exists in the Game scene
		if(VoxelLoader.IsAnimatedObject(code))
			errors.Add($"{field}: '{voxel}' is an animated object, which stages don't support");

		// Drawn by the FoliageRenderer, which stages only have when they have grass
		if(VoxelLoader.IsBlock(code) && VoxelLoader.GetBlock(code).shaderIndex == ShaderIndex.FOLIAGE && field != "grass")
			errors.Add($"{field}: '{voxel}' is Foliage, which only the grass of the stage can place");
		if(VoxelLoader.IsBlock(code) && VoxelLoader.GetBlock(code).shaderIndex == ShaderIndex.GROUND_COVER)
			errors.Add($"{field}: '{voxel}' is Ground Cover, which stages don't support");
	}

	private bool IsColumnInside(MenuStageProfile p, int x, int z){
		return x >= 0 && x < p.GetSize()[0] * Chunk.chunkWidth && z >= 0 && z < p.GetSize()[1] * Chunk.chunkWidth;
	}

	private void CheckCorner(MenuStageProfile p, int[] corner, string field, List<string> errors){
		if(corner == null || corner.Length != 3){
			errors.Add($"{field}: needs 3 values, [x, y, z]");
			return;
		}

		if(!IsColumnInside(p, corner[0], corner[2]) || corner[1] < 0 || corner[1] >= MenuStageBlocks.HEIGHT)
			errors.Add($"{field}: [{corner[0]}, {corner[1]}, {corner[2]}] is outside of the stage");
	}

	private void CheckLength(float[] values, int length, string field, List<string> errors){
		if(values == null || values.Length != length)
			errors.Add($"{field}: needs {length} values");
	}
}
