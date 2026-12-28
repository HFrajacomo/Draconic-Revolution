using System.Collections.Generic;
using UnityEngine;

// Loads the stages registered in STAGE_LIST, the sets of blocks shown behind menus. Client only. Needs the voxels and the ambiences
public class MenuStageLoader : BaseLoader{
	private static readonly string STAGE_RESPATH = "UI/Stages/";
	private static readonly string STAGE_LIST_RESPATH = "UI/Stages/STAGE_LIST";
	// The menus' canvases are drawn this far from the camera (Plane Distance), so stages must be behind it
	private static readonly float CANVAS_DISTANCE = 1f;

	private static bool isClient;
	private static Dictionary<string, MenuStageProfile> stages = new Dictionary<string, MenuStageProfile>();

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
			catch(System.Exception e){
				Error(name, $"isn't a valid JSON: {e.Message}");
				continue;
			}

			if(Validate(name, profile))
				stages.Add(name, profile);
		}

		if(this.failed)
			Application.Quit();

		return !this.failed;
	}

	public static bool Has(string name){return stages.ContainsKey(name);}
	public static MenuStageProfile Get(string name){return stages[name];}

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

		if(p.blocks == null || p.blocks.Length == 0)
			errors.Add("blocks: needs at least one box");
		else{
			for(int i=0; i < p.blocks.Length; i++)
				ValidateBox(p.blocks[i], $"blocks[{i}]", errors);
		}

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
			CheckLength(p.light.sunRotation, 2, "light.sunRotation", errors);

			if(string.IsNullOrEmpty(p.light.ambience) || !AmbientLoader.Has(p.light.ambience))
				errors.Add($"light.ambience: '{p.light.ambience}' isn't in AMBIENT_LIST");
			if(p.light.shadowDistance <= 0f)
				errors.Add("light.shadowDistance: must be more than 0");
		}

		foreach(string error in errors)
			Error(name, error);

		return errors.Count == 0;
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

	private void ValidateBox(MenuStageBox box, string field, List<string> errors){
		ushort code;
		ShaderIndex shader;

		if(string.IsNullOrEmpty(box.voxel) || !VoxelLoader.HasVoxel(box.voxel))
			errors.Add($"{field}.voxel: '{box.voxel}' doesn't exist");
		else{
			code = VoxelLoader.GetBlockID(box.voxel);
			shader = VoxelLoader.IsBlock(code) ? VoxelLoader.GetBlock(code).shaderIndex : VoxelLoader.GetObject(code).shaderIndex;

			// Drawn by the FoliageRenderer and the AnimatedObjectHandler, which only exist in the Game scene
			if(shader == ShaderIndex.FOLIAGE || shader == ShaderIndex.ANIMATED_OBJECTS)
				errors.Add($"{field}.voxel: '{box.voxel}' is drawn with {shader}, which stages don't support");
		}

		CheckCorner(box.from, $"{field}.from", errors);
		CheckCorner(box.to, $"{field}.to", errors);
	}

	private void CheckCorner(int[] corner, string field, List<string> errors){
		if(corner == null || corner.Length != 3){
			errors.Add($"{field}: needs 3 values, [x, y, z]");
			return;
		}

		if(corner[0] < 0 || corner[0] >= Chunk.chunkWidth || corner[1] < 0 || corner[1] >= Chunk.chunkDepth || corner[2] < 0 || corner[2] >= Chunk.chunkWidth)
			errors.Add($"{field}: [{corner[0]}, {corner[1]}, {corner[2]}] is outside of the chunk");
	}

	private void CheckLength(float[] values, int length, string field, List<string> errors){
		if(values == null || values.Length != length)
			errors.Add($"{field}: needs {length} values");
	}
}
