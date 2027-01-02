using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/*
Character models: the meshes of CharacterModels/Characters.fbx plus the textures that colour them, registered in the *_db files
	A model's texture says which colour each texel takes: R = skin, G = primary, B = secondary, A = cut-out.
	Textures are referenced by name, so several models (like every unclothed body part) can share one texture.
	See SOPs/add_new_character_model.md and DevScripts/Characters/README.md
*/
public static class ModelHandler{
	private static GameObject assets;
	private static Dictionary<string, GameObject> assetObjects = new Dictionary<string, GameObject>();

	private static Dictionary<ModelType, Dictionary<string, ModelInfo>> models = new Dictionary<ModelType, Dictionary<string, ModelInfo>>();
	private static Dictionary<ModelType, BiMap<ushort, string>> codeMaps = new Dictionary<ModelType, BiMap<ushort, string>>();
	private static Dictionary<ModelType, Dictionary<char, ushort>> defaultCodes = new Dictionary<ModelType, Dictionary<char, ushort>>();
	private static Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
	private static Dictionary<string, Texture2DArray> faceTextureMap = new Dictionary<string, Texture2DArray>();

	private static Texture2D dragonlingScales;

	private static readonly string ASSET_BUNDLE_RESPATH = "CharacterModels/Characters";
	private static readonly string TEXTURE_DIR = "CharacterModels/Textures";
	private static readonly string CLOTHES_DB = "CharacterModels/clothes_db";
	private static readonly string LEGS_DB = "CharacterModels/legs_db";
	private static readonly string BOOTS_DB = "CharacterModels/boots_db";
	private static readonly string HATS_DB = "CharacterModels/hats_db";
	private static readonly string HAIR_DB = "CharacterModels/hair_db";
	private static readonly string FACE_DB = "CharacterModels/faces_db";
	private static readonly string ADDONS_DB = "CharacterModels/addons_db";
	private static readonly string ESSENTIALS_DB = "CharacterModels/essentials_db";
	private static readonly string DRAGON_SCALES = "CharacterModels/FaceTextures/dragon_scales";
	private static readonly string ARMATURE = "CharacterArmature";
	private static readonly string NO_ENTRY = "-";

	// Every model texture is TEXTURE_RESOLUTION x TEXTURE_RESOLUTION. Face strips hold one frame of that size per expression
	// A const, so editor tools can read it without running the static constructor (which needs Play Mode)
	public const int TEXTURE_RESOLUTION = 128;
	// A face texel's channel counts as 0 up to this 8-bit level, the same slack as FACE_LEVEL_TOLERANCE in CharacterMask.hlsl
	private const byte FACE_LEVEL_TOLERANCE = 1;

	private static readonly Quaternion ROTATION = Quaternion.Euler(0, -90, 0);

	private static TextAsset cachedText;



	static ModelHandler(){
		assets = Resources.Load<GameObject>(ASSET_BUNDLE_RESPATH);
		assets = GameObject.Instantiate(assets);
		assets.transform.position = new Vector3(0,-999999,0);
		assets.name = "ModelAssets";

		IndexAssets();
		LoadModelInfo();

		GameObject.DontDestroyOnLoad(assets);
	}

	public static void Run(){}

	/*
	Finds every object of the model file by name, wherever it is in the hierarchy
		A mesh imported under the armature is moved next to it, so copies of the armature never carry model parts
	*/
	private static void IndexAssets(){
		Transform armature = null;

		foreach(Transform t in assets.GetComponentsInChildren<Transform>(true)){
			if(t.name == ARMATURE){
				armature = t;
				break;
			}
		}

		if(armature == null)
			Debug.LogError($"[ModelHandler] {ASSET_BUNDLE_RESPATH} has no {ARMATURE}");

		foreach(SkinnedMeshRenderer smr in assets.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
			if(armature != null && smr.transform.IsChildOf(armature))
				smr.transform.SetParent(assets.transform, true);
		}

		for(int i=0; i < assets.transform.childCount; i++){
			Transform child = assets.transform.GetChild(i);

			if(!assetObjects.ContainsKey(child.name))
				assetObjects.Add(child.name, child.gameObject);
		}
	}

	private static GameObject FindAsset(string objectName){
		GameObject go;

		if(assetObjects.TryGetValue(objectName, out go))
			return go;

		Debug.LogError($"[ModelHandler] {ASSET_BUNDLE_RESPATH} has no object named \"{objectName}\"");
		return null;
	}

	// A copy of the model's object, or null if the model draws nothing (like "<No Hat>")
	public static GameObject GetModelObject(ModelType type, string name){
		ModelInfo mi = GetModelInfo(type, name);

		if(!mi.hasModel)
			return null;

		GameObject go = FindAsset(mi.blenderReference);

		if(go == null)
			return null;

		return GameObject.Instantiate(go);
	}

	public static List<Vector3> GetVertices(ModelType type, string name){
		List<Vector3> verts = new List<Vector3>();
		ModelInfo mi = GetModelInfo(type, name);

		if(!mi.hasModel)
			return verts;

		FindAsset(mi.blenderReference).GetComponent<SkinnedMeshRenderer>().sharedMesh.GetVertices(verts);

		return verts;
	}

	// The model's texture, loaded once and shared by every model that registers the same name
	public static Texture2D GetTexture(ModelType type, string name){
		return LoadTexture(GetModelInfo(type, name).texture, type == ModelType.FACE);
	}

	public static Texture2D GetTexture(ModelType type, ushort code){
		return GetTexture(type, GetName(type, code));
	}

	// Model textures are TEXTURE_RESOLUTION x TEXTURE_RESOLUTION. A face strip is TEXTURE_RESOLUTION tall and holds one TEXTURE_RESOLUTION wide frame per expression
	private static bool HasValidSize(Texture2D tex, bool faceStrip){
		if(faceStrip)
			return tex.height == TEXTURE_RESOLUTION && tex.width >= TEXTURE_RESOLUTION && tex.width % TEXTURE_RESOLUTION == 0;

		return tex.width == TEXTURE_RESOLUTION && tex.height == TEXTURE_RESOLUTION;
	}

	private static void LogInvalidSize(string textureName, Texture2D tex, bool faceStrip){
		if(faceStrip)
			Debug.LogError($"[ModelHandler] Face strip {TEXTURE_DIR}/{textureName} is {tex.width}x{tex.height}. It must be {TEXTURE_RESOLUTION} tall and a multiple of {TEXTURE_RESOLUTION} wide (one {TEXTURE_RESOLUTION}x{TEXTURE_RESOLUTION} frame per expression)");
		else
			Debug.LogError($"[ModelHandler] {TEXTURE_DIR}/{textureName} is {tex.width}x{tex.height}. Model textures must be {TEXTURE_RESOLUTION}x{TEXTURE_RESOLUTION}");
	}

	private static Texture2D LoadTexture(string textureName, bool faceStrip=false){
		Texture2D tex;

		if(textureName == null || textureName == NO_ENTRY)
			return null;

		if(textures.TryGetValue(textureName, out tex))
			return tex;

		tex = Resources.Load<Texture2D>($"{TEXTURE_DIR}/{textureName}");

		if(tex == null){
			Debug.LogError($"[ModelHandler] Failed to load model texture: {TEXTURE_DIR}/{textureName}");
			return null;
		}

		if(!HasValidSize(tex, faceStrip))
			LogInvalidSize(textureName, tex, faceStrip);

		tex.filterMode = FilterMode.Point;
		tex.wrapMode = TextureWrapMode.Clamp;
		textures.Add(textureName, tex);

		return tex;
	}

	// Which of the primary (G) and secondary (B) colours a texture uses, so the Character Creator only shows the pickers that do something
	private static void GetChannelUse(string textureName, out bool usesPrimary, out bool usesSecondary){
		usesPrimary = false;
		usesSecondary = false;

		Texture2D tex = LoadTexture(textureName);

		if(tex == null)
			return;

		if(!tex.isReadable){
			Debug.LogWarning($"[ModelHandler] {TEXTURE_DIR}/{textureName} isn't readable (Read/Write is set by CharacterImportSettings on import). Both colours are offered for it");
			usesPrimary = true;
			usesSecondary = true;
			return;
		}

		Color32[] pixels = tex.GetPixels32();

		for(int i=0; i < pixels.Length; i++){
			if(pixels[i].a == 0)
				continue;
			if(pixels[i].g > 0)
				usesPrimary = true;
			if(pixels[i].b > 0)
				usesSecondary = true;
		}
	}

	/*
	Which colours a face strip uses, read the way the Face shader reads it (FaceMask in CharacterMask.hlsl):
		pure blue = primary (the eye colour), pure green = secondary. Transparent texels are skin
	*/
	private static void GetFaceChannelUse(string textureName, out bool usesPrimary, out bool usesSecondary){
		usesPrimary = false;
		usesSecondary = false;

		Texture2D tex = LoadTexture(textureName, true);

		if(tex == null)
			return;

		if(!tex.isReadable){
			Debug.LogWarning($"[ModelHandler] {TEXTURE_DIR}/{textureName} isn't readable (Read/Write is set by CharacterImportSettings on import). Both colours are offered for it");
			usesPrimary = true;
			usesSecondary = true;
			return;
		}

		Color32[] pixels = tex.GetPixels32();

		for(int i=0; i < pixels.Length; i++){
			if(pixels[i].a == 0)
				continue;
			if(pixels[i].r <= FACE_LEVEL_TOLERANCE && pixels[i].g <= FACE_LEVEL_TOLERANCE && pixels[i].b > FACE_LEVEL_TOLERANCE)
				usesPrimary = true;
			if(pixels[i].r <= FACE_LEVEL_TOLERANCE && pixels[i].b <= FACE_LEVEL_TOLERANCE && pixels[i].g > FACE_LEVEL_TOLERANCE)
				usesSecondary = true;
		}
	}

	/*
	The face strip as a texture array: one TEXTURE_RESOLUTION frame per expression (FaceExpressionAnimator picks the frame)
		Faces are drawn by the Face shader (FaceMask in CharacterMask.hlsl), not by the RGB mask. Its colour code:
		transparent = skin, only red = skin x R, only blue = primary x B (the eye colour), only green = secondary x G,
		red = blue (no green) = hair colour x R, grey (R = G = B) and anything else are drawn as they are
	*/
	public static Texture2DArray GetFaceTextureArray(string name){
		Texture2DArray texArray;

		if(name == null)
			return null;

		string textureName = GetModelInfo(ModelType.FACE, name).texture;

		if(faceTextureMap.TryGetValue(textureName, out texArray))
			return texArray;

		Texture2D tex = Resources.Load<Texture2D>($"{TEXTURE_DIR}/{textureName}");

		if(tex == null){
			Debug.LogError($"[ModelHandler] Failed to load face texture: {TEXTURE_DIR}/{textureName} -- Name: {name}");
			return null;
		}

		// A strip of the wrong size can't be cut into frames
		if(!HasValidSize(tex, true)){
			LogInvalidSize(textureName, tex, true);
			return null;
		}

		int quantity = tex.width / TEXTURE_RESOLUTION;

		texArray = new Texture2DArray(TEXTURE_RESOLUTION, TEXTURE_RESOLUTION, quantity, tex.format, false);
		texArray.filterMode = FilterMode.Point;
		texArray.wrapMode = TextureWrapMode.Clamp;

		for(int i=0; i < quantity; i++){
			Graphics.CopyTexture(tex, 0, 0, i * TEXTURE_RESOLUTION, 0, TEXTURE_RESOLUTION, TEXTURE_RESOLUTION, texArray, i, 0, 0, 0);
		}

		faceTextureMap[textureName] = texArray;

		return texArray;
	}

	public static Texture2DArray GetFaceTextureArray(ushort code){
		return GetFaceTextureArray(GetName(ModelType.FACE, code));
	}

	public static Texture2D GetDragonlingScales(){
		if(dragonlingScales == null){
			Texture2D tex = Resources.Load<Texture2D>(DRAGON_SCALES);

			if(tex == null){
				Debug.LogError($"[ModelHandler] Failed to load face texture: {DRAGON_SCALES}");
				return Texture2D.whiteTexture;
			}

			dragonlingScales = tex;
		}

		return dragonlingScales;
	}

	/*
	Colours of a part without colour pickers (head, race addons), given the skin colour
		An addon's G and B take the fixed colours of its addons_db line (the Dragonling horns are always 111111), or the skin where it has none
	*/
	public static void GetBodyPartColors(ModelType type, string name, Color skin, out Color primary, out Color secondary){
		GetModelInfo(type, name).GetBodyPartColors(skin, out primary, out secondary);
	}

	public static bool HasModel(ModelType type, string name){
		return GetModelInfo(type, name).hasModel;
	}

	public static bool HasModel(ModelType type, ushort code){
		return HasModel(type, GetName(type, code));
	}

	public static bool IsDoubleSided(ModelType type, string name){
		return GetModelInfo(type, name).doubleSided;
	}

	public static bool IsDoubleSided(ModelType type, ushort code){
		return IsDoubleSided(type, GetName(type, code));
	}

	public static char GetHatCover(ModelType type, string name){
		if(type != ModelType.HEADGEAR)
			return ' ';
		return GetModelInfo(type, name).coverHair;
	}

	public static GameObject GetModelByCode(ModelType type, ushort code){
		return GetModelObject(type, GetName(type, code));
	}

	public static string GetModelName(ModelType type, ushort code){
		if(!IsValidCode(type, code))
			return "";
		return GetName(type, code).Split("/")[0];
	}

	// The loaded CharacterArmature that every model was exported with. Never modify it
	public static Transform GetArmatureTemplate(){
		return FindAsset(ARMATURE).transform;
	}

	public static GameObject GetArmature(bool rotated=false){
		GameObject go;

		if(rotated)
			go = GameObject.Instantiate(FindAsset(ARMATURE), Vector3.zero, ROTATION);
		else
			go = GameObject.Instantiate(FindAsset(ARMATURE));

		go.name = ARMATURE;
		return go;
	}

	public static ModelInfo GetModelInfo(ModelType type, string name){
		return models[type][name];
	}

	public static List<ModelInfo> GetAllModelInfoList(ModelType t, bool filterByGender=false, char gender = 'M'){
		List<ModelInfo> outList = new List<ModelInfo>();

		foreach(ModelInfo mi in models[t].Values){
			outList.Add(mi);
		}

		// Filters
		if(filterByGender)
			outList = FilterGenderModels(outList, gender);

		return outList;
	}

	public static List<ModelInfo> FilterGenderModels(List<ModelInfo> modelList, char gender){
		List<ModelInfo> outList = new List<ModelInfo>();

		foreach(ModelInfo mi in modelList){
			if(mi.sex == gender)
				outList.Add(mi);
		}

		return outList;
	}

	public static Transform[] GetArmatureBones(Transform armature, Dictionary<string, int> mapping){
		List<Transform> listTransforms = new List<Transform>();
		Transform[] array = new Transform[mapping.Count];

		// Gets Hips
		armature.GetComponentsInChildren<Transform>(listTransforms);

		foreach(Transform t in listTransforms){
			if(!t.name.EndsWith("end")){
				if(mapping.ContainsKey(t.name)){
					array[mapping[t.name]] = t;
				}
			}
		}

		return array;
	}

	public static ushort GetCode(ModelType t, string name){
		return codeMaps[t].Get(name);
	}

	public static string GetName(ModelType t, ushort code){
		return codeMaps[t].Get(code);
	}

	public static bool IsValidCode(ModelType t, ushort code){
		return codeMaps.ContainsKey(t) && codeMaps[t].Contains(code);
	}

	/*
	The code itself if it exists, or else the slot's default (the first model of that sex in its db file)
		Saved characters keep the codes of the models they were made with, so a code of a model that was removed falls back to the default
	*/
	public static ushort ValidateCode(ModelType t, ushort code, bool isMale){
		if(IsValidCode(t, code))
			return code;

		ushort fallback = defaultCodes[t][isMale ? 'M' : 'F'];
		Debug.LogWarning($"[ModelHandler] {t} model code {code} doesn't exist. Using {GetName(t, fallback)} instead");
		return fallback;
	}

	public static ClothingInfo ValidateClothing(ModelType t, ClothingInfo info){
		info.code = ValidateCode(t, info.code, info.isMale);
		return info;
	}

	// Appearance with every model code checked by ValidateCode
	public static CharacterAppearance ValidateAppearance(CharacterAppearance app){
		app.hat = ValidateClothing(ModelType.HEADGEAR, app.hat);
		app.torso = ValidateClothing(ModelType.CLOTHES, app.torso);
		app.legs = ValidateClothing(ModelType.LEGS, app.legs);
		app.boots = ValidateClothing(ModelType.FOOTGEAR, app.boots);
		app.face = ValidateClothing(ModelType.FACE, app.face);
		app.hair = ValidateClothing(ModelType.HAIR, app.hair);
		return app;
	}

	private static void LoadModelInfo(){
		cachedText = Resources.Load<TextAsset>(CLOTHES_DB);
		ProcessTextAsset(ModelType.CLOTHES, CLOTHES_DB, cachedText.ToString());
		cachedText = Resources.Load<TextAsset>(LEGS_DB);
		ProcessTextAsset(ModelType.LEGS, LEGS_DB, cachedText.ToString());
		cachedText = Resources.Load<TextAsset>(BOOTS_DB);
		ProcessTextAsset(ModelType.FOOTGEAR, BOOTS_DB, cachedText.ToString());
		cachedText = Resources.Load<TextAsset>(HATS_DB);
		ProcessTextAsset(ModelType.HEADGEAR, HATS_DB, cachedText.ToString());
		cachedText = Resources.Load<TextAsset>(HAIR_DB);
		ProcessTextAsset(ModelType.HAIR, HAIR_DB, cachedText.ToString());
		cachedText = Resources.Load<TextAsset>(FACE_DB);
		ProcessTextAsset(ModelType.FACE, FACE_DB, cachedText.ToString());
		cachedText = Resources.Load<TextAsset>(ADDONS_DB);
		ProcessTextAsset(ModelType.ADDON, ADDONS_DB, cachedText.ToString());
		cachedText = Resources.Load<TextAsset>(ESSENTIALS_DB);
		ProcessTextAsset(ModelType.ESSENTIAL, ESSENTIALS_DB, cachedText.ToString());
	}

	/*
	 * Column layout of every *_db file (tab-separated). "-" fills Blender_obj_name and Texture of entries without a model
	 *   ESSENTIAL, FACE:                          Name	Blender_obj_name	Sex	Texture	DoubleSided
	 *   CLOTHES, LEGS, FOOTGEAR:                  Name	Blender_obj_name	Sex	Texture	DoubleSided	Skill
	 *   ADDON:                                    Name	Blender_obj_name	Sex	Texture	Primary	Secondary	DoubleSided
	 *   HAIR:                                     Name	Blender_obj_name	Sex	Texture	HasModel	DoubleSided
	 *   HEADGEAR:                                 Name	Blender_obj_name	Sex	Texture	CoverHair	HasModel	DoubleSided	Skill
	 * An addon's Primary and Secondary are fixed sRGB hex colours (like 111111), or "-" for the skin colour
	 * Skill is a SkillType (like MINING): character creation only lets characters with that Main or Secondary skill wear the model. "-" is for everyone
	 */
	private static int GetDBColumnCount(ModelType t){
		switch(t){
			case ModelType.HEADGEAR:
				return 8;
			case ModelType.ADDON:
				return 7;
			case ModelType.HAIR:
			case ModelType.CLOTHES:
			case ModelType.LEGS:
			case ModelType.FOOTGEAR:
				return 6;
			default:
				return 5;
		}
	}

	// Skill is the last column of what can be worn
	private static bool HasSkillColumn(ModelType t){
		return t == ModelType.CLOTHES || t == ModelType.LEGS || t == ModelType.FOOTGEAR || t == ModelType.HEADGEAR;
	}

	private static void ProcessTextAsset(ModelType t, string dbPath, string text){
		string[] lines = text.Split("\r\n");
		string[] lineElements;
		string line;
		string name;
		int columnCount = GetDBColumnCount(t);
		char sex;
		char coverHair;
		bool hasModel;
		bool doubleSided;
		bool usesPrimary, usesSecondary;
		bool hasFixedPrimary, hasFixedSecondary;
		Color fixedPrimary, fixedSecondary;
		SkillType? skill;
		string texture;

		ushort i = 0;

		if(!models.ContainsKey(t))
			models.Add(t, new Dictionary<string, ModelInfo>());
		if(!codeMaps.ContainsKey(t))
			codeMaps.Add(t, new BiMap<ushort, string>());
		if(!defaultCodes.ContainsKey(t))
			defaultCodes.Add(t, new Dictionary<char, ushort>());

		for(int lineIndex=0; lineIndex < lines.Length; lineIndex++){
			line = lines[lineIndex];

			if(line.Length == 0)
				continue;
			if(line[0] == '#')
				continue;

			lineElements = line.Split('\t');

			if(lineElements.Length != columnCount)
				throw new System.FormatException($"[ModelHandler] {dbPath} line {lineIndex+1}: expected {columnCount} tab-separated columns but found {lineElements.Length} -> \"{line}\"");

			sex = ParseDBChar(lineElements[2], "Sex", dbPath, lineIndex);
			texture = lineElements[3];
			coverHair = 'N';
			hasModel = true;
			hasFixedPrimary = false;
			hasFixedSecondary = false;
			fixedPrimary = Color.white;
			fixedSecondary = Color.white;

			switch(t){
				case ModelType.HEADGEAR:
					coverHair = ParseDBChar(lineElements[4], "CoverHair", dbPath, lineIndex);
					hasModel = ParseDBYesNo(lineElements[5], "HasModel", dbPath, lineIndex);
					break;
				case ModelType.ADDON:
					hasFixedPrimary = ParseDBColor(lineElements[4], "Primary", dbPath, lineIndex, out fixedPrimary);
					hasFixedSecondary = ParseDBColor(lineElements[5], "Secondary", dbPath, lineIndex, out fixedSecondary);
					break;
				case ModelType.HAIR:
					hasModel = ParseDBYesNo(lineElements[4], "HasModel", dbPath, lineIndex);
					break;
				default:
					break;
			}

			if(HasSkillColumn(t)){
				doubleSided = ParseDBYesNo(lineElements[columnCount-2], "DoubleSided", dbPath, lineIndex);
				skill = ParseDBSkill(lineElements[columnCount-1], "Skill", dbPath, lineIndex);
			}
			else{
				doubleSided = ParseDBYesNo(lineElements[columnCount-1], "DoubleSided", dbPath, lineIndex);
				skill = null;
			}

			if(hasModel && (lineElements[1] == NO_ENTRY || texture == NO_ENTRY))
				throw new System.FormatException($"[ModelHandler] {dbPath} line {lineIndex+1}: a model that is drawn needs a Blender object and a Texture -> \"{line}\"");

			// Faces are drawn by the Face shader: pure blue texels take the primary (the eye colour), pure green ones the secondary
			if(!hasModel){
				usesPrimary = false;
				usesSecondary = false;
			}
			else if(t == ModelType.FACE){
				GetFaceChannelUse(texture, out usesPrimary, out usesSecondary);
			}
			else{
				GetChannelUse(texture, out usesPrimary, out usesSecondary);
			}

			name = BuildName(lineElements);

			models[t].Add(name, new ModelInfo(t, lineElements[0], lineElements[1], sex, texture, coverHair, hasModel, doubleSided, usesPrimary, usesSecondary, hasFixedPrimary, fixedPrimary, hasFixedSecondary, fixedSecondary, skill));
			codeMaps[t].Add(i, name);

			if(!defaultCodes[t].ContainsKey(sex))
				defaultCodes[t].Add(sex, i);

			i++;
		}
	}

	private static string BuildName(string[] miSerialized){
		return miSerialized[0] + "/" + miSerialized[2][0];
	}

	private static char ParseDBChar(string value, string column, string dbPath, int lineIndex){
		if(value.Length != 1)
			throw new System.FormatException($"[ModelHandler] {dbPath} line {lineIndex+1}: column '{column}' must be a single character but was \"{value}\"");

		return value[0];
	}

	private static bool ParseDBYesNo(string value, string column, string dbPath, int lineIndex){
		if(value == "Y")
			return true;
		if(value == "N")
			return false;

		throw new System.FormatException($"[ModelHandler] {dbPath} line {lineIndex+1}: column '{column}' must be 'Y' or 'N' but was \"{value}\"");
	}

	// The name of a SkillType (like MINING). "-" means none: returns null
	private static SkillType? ParseDBSkill(string value, string column, string dbPath, int lineIndex){
		SkillType skill;

		if(value == NO_ENTRY)
			return null;

		// TryParse also takes numbers, which aren't names
		if(System.Enum.TryParse(value, out skill) && skill.ToString() == value)
			return skill;

		throw new System.FormatException($"[ModelHandler] {dbPath} line {lineIndex+1}: column '{column}' must be a SkillType (like MINING) or '-' but was \"{value}\"");
	}

	// A fixed colour as an sRGB hex (like 111111). "-" means none (the skin colour is used): returns false
	private static bool ParseDBColor(string value, string column, string dbPath, int lineIndex, out Color color){
		color = Color.white;

		if(value == NO_ENTRY)
			return false;

		if(value.Length == 6 && ColorUtility.TryParseHtmlString("#" + value, out color))
			return true;

		throw new System.FormatException($"[ModelHandler] {dbPath} line {lineIndex+1}: column '{column}' must be a 6-digit hex colour (like 111111) or '-' but was \"{value}\"");
	}
}
