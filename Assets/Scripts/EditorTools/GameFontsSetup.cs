#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;
using UnityEditor;
using UnityEditor.SceneManagement;
using TMPro;

/*
Makes the game use the fonts in GameFonts (Editor Tools/Fonts/Apply Game Fonts). Safe to run again: it only changes what is not done yet
	1. Gives both font files LiberationSans as fallback, for the characters they lack (arrows, Cyrillic, Greek...) in legacy UI Text
	2. Makes a static SDF TMP font asset next to each font file, baked with every character the font has, unless it exists already.
	   An existing asset is kept, because the scenes reference it by GUID: change its atlas with TMP's Font Asset Creator, never by deleting it.
	   Every run sets its scale (GameFonts SIZE_SCALE) and its fallback (LiberationSans SDF)
	3. Makes Body TMP's default font (TMP Settings), the font of every new TMP text and of the AdminConsole
	4. In the Menu and Game scenes, gives every legacy UI Text and TMP text the Body font, or the Title font when its path is in TITLE_TEXTS.
	   Legacy Text sizes are multiplied by the SIZE_SCALE (TMP texts get it from the font asset), and Bold and Italic are removed:
	   these fonts have neither, so they would be faked, smearing the pixels. A text that already uses a game font is not touched
*/
public static class GameFontsSetup{
	private static readonly string DIALOG_TITLE = "Apply Game Fonts";
	private static readonly string[] SCENES = {"Assets/Scenes/Menu.unity", "Assets/Scenes/Game.unity"};
	private static readonly string RESOURCES_FOLDER = "Assets/Resources/";
	private static readonly string FALLBACK_FONT_ASSET = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
	private static readonly string FALLBACK_FONT_FILE = "Assets/TextMesh Pro/Fonts/LiberationSans.ttf";
	private static readonly string SDF_SHADER = "TextMeshPro/Distance Field";

	// Both are pixel fonts: Jacquard 24 is drawn on a grid of 43 font pixels per em, Jersey 15 on 27
	// 3 atlas pixels per font pixel keep their square corners sharp in the distance field. Padding is 10% of the sampling size, like TMP's default
	private static readonly int TITLE_SAMPLING_SIZE = 129;
	private static readonly int TITLE_PADDING = 13;
	private static readonly int BODY_SAMPLING_SIZE = 81;
	private static readonly int BODY_PADDING = 8;
	// Extra atlas pages are added when the characters do not fit in one
	private static readonly int ATLAS_SIZE = 2048;
	// Characters looked up in the fonts when baking: Latin, punctuation, currency, letterlike symbols, arrows and shapes
	private static readonly uint FIRST_CHARACTER = 0x20;
	private static readonly uint LAST_CHARACTER = 0x2FFF;

	// Scene paths (root/child/...) of the texts that get the Title font
	private static readonly HashSet<string> TITLE_TEXTS = new HashSet<string>{
		// Menu: the game's name and the title of each menu screen
		"InitialMenu/Content/VerticalGroup/GameLabel",
		"SelectWorldMenu/Content/MainLayout/Label",
		"CreateWorldMenu/Content/VerticalGroup/Label",
		"RenameWorldMenu/Content/Label",
		"ResetWorldMenu/Content/VerticalGroup/Label",
		"DeleteWorldMenu/Content/VerticalGroup/Label",
		"DefragmentWorldMenu/Content/Label",
		"MultiplayerMenu/Content/VerticalGroup/VerticalGroup/Label",
		"OptionsMenu/Content/MainLayout/OptionsLabel",
		"CharacterStatusMenu/Content/TopGroup/TopDiv/Label",
		"CharacterReligionMenu/Content/TopGroup/TopDiv/Label",
		// Game: the name of the item selected in the inventory
		"UI-Inventory/UI-Camera/MainPanel/DescriptionPanel/DetailName",
	};


	[MenuItem("Editor Tools/Fonts/Apply Game Fonts")]
	private static void Apply(){
		StringBuilder report = new StringBuilder();
		HashSet<string> titlesFound = new HashSet<string>();
		SceneSetup[] sceneSetup;
		Font titleFile, bodyFile;
		TMP_FontAsset titleFont, bodyFont, fallback;
		bool success = false;

		if(EditorApplication.isPlayingOrWillChangePlaymode){
			EditorUtility.DisplayDialog(DIALOG_TITLE, "Leave Play Mode first.", "OK");
			return;
		}

		// The scenes are opened one by one, so unsaved changes in the open ones are saved or dropped first
		if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
			return;

		titleFile = SetupFontFile(RESOURCES_FOLDER + GameFonts.TITLE_FONT_FILE_PATH + ".ttf", report);
		bodyFile = SetupFontFile(RESOURCES_FOLDER + GameFonts.BODY_FONT_FILE_PATH + ".ttf", report);
		fallback = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FALLBACK_FONT_ASSET);

		if(fallback == null)
			report.AppendLine($"WARNING: {FALLBACK_FONT_ASSET} was not found: characters the fonts lack will show as boxes");

		if(titleFile == null || bodyFile == null){
			Finish(report, false);
			return;
		}

		titleFont = SetupFontAsset(titleFile, RESOURCES_FOLDER + GameFonts.TITLE_FONT_PATH + ".asset", TITLE_SAMPLING_SIZE, TITLE_PADDING, GameFonts.TITLE_SIZE_SCALE, fallback, report);
		bodyFont = SetupFontAsset(bodyFile, RESOURCES_FOLDER + GameFonts.BODY_FONT_PATH + ".asset", BODY_SAMPLING_SIZE, BODY_PADDING, GameFonts.BODY_SIZE_SCALE, fallback, report);

		if(titleFont == null || bodyFont == null){
			AssetDatabase.SaveAssets();
			Finish(report, false);
			return;
		}

		SetDefaultFont(bodyFont, report);
		AssetDatabase.SaveAssets();

		sceneSetup = EditorSceneManager.GetSceneManagerSetup();

		try{
			foreach(string scenePath in SCENES){
				Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
				ApplyToScene(scene, titleFont, bodyFont, titleFile, bodyFile, titlesFound, report);
			}

			success = true;
		}
		catch(Exception e){
			report.AppendLine("ERROR: " + e);
		}
		finally{
			if(sceneSetup.Length > 0)
				EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);
		}

		foreach(string path in TITLE_TEXTS){
			if(!titlesFound.Contains(path))
				report.AppendLine($"WARNING: title text {path} was not found in the scenes: it was renamed or moved, so update TITLE_TEXTS");
		}

		Finish(report, success);
	}

	private static void Finish(StringBuilder report, bool success){
		if(success)
			Debug.Log("[GameFontsSetup] Done\n" + report);
		else
			Debug.LogError("[GameFontsSetup] Stopped\n" + report);

		EditorUtility.DisplayDialog(DIALOG_TITLE, (success ? "Done." : "Stopped, nothing more was changed.") + " The Console has the details.\n\n" + report, "OK");
	}

	/*
	Import settings of a font file, for legacy UI Text and for baking its TMP font asset
		Include Font Data: TMP needs the font's outlines to bake
		Dynamic: legacy Text draws any size and character
		Fallback: LiberationSans, for the characters the font lacks
	*/
	private static Font SetupFontFile(string path, StringBuilder report){
		TrueTypeFontImporter importer = AssetImporter.GetAtPath(path) as TrueTypeFontImporter;
		Font fallback = AssetDatabase.LoadAssetAtPath<Font>(FALLBACK_FONT_FILE);
		bool changed = false;

		if(importer == null){
			report.AppendLine($"ERROR: font file {path} was not found");
			return null;
		}

		if(!importer.includeFontData){
			importer.includeFontData = true;
			changed = true;
		}

		if(importer.fontTextureCase != FontTextureCase.Dynamic){
			importer.fontTextureCase = FontTextureCase.Dynamic;
			changed = true;
		}

		if(fallback != null && (importer.fontReferences == null || importer.fontReferences.Length != 1 || importer.fontReferences[0] != fallback)){
			importer.fontReferences = new Font[]{fallback};
			changed = true;
		}

		if(changed){
			importer.SaveAndReimport();
			report.AppendLine($"Updated the import settings of {path}");
		}

		return AssetDatabase.LoadAssetAtPath<Font>(path);
	}

	// Creates the font asset if it does not exist, then sets its scale and fallback
	private static TMP_FontAsset SetupFontAsset(Font file, string path, int samplingSize, int padding, float scale, TMP_FontAsset fallback, StringBuilder report){
		TMP_FontAsset asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
		SerializedObject serialized;
		SerializedProperty scaleProperty;

		if(asset == null){
			asset = CreateFontAsset(file, path, samplingSize, padding, report);

			if(asset == null)
				return null;
		}

		serialized = new SerializedObject(asset);
		scaleProperty = serialized.FindProperty("m_FaceInfo.m_Scale");

		if(scaleProperty == null)
			report.AppendLine($"WARNING: could not set the scale of {path}: set Face Info > Scale to {scale} in its Inspector");
		else if(!Mathf.Approximately(scaleProperty.floatValue, scale)){
			scaleProperty.floatValue = scale;
			serialized.ApplyModifiedPropertiesWithoutUndo();
			report.AppendLine($"Set the scale of {path} to {scale}");
		}

		if(fallback != null && (asset.fallbackFontAssetTable == null || asset.fallbackFontAssetTable.Count != 1 || asset.fallbackFontAssetTable[0] != fallback)){
			asset.fallbackFontAssetTable = new List<TMP_FontAsset>{fallback};
			report.AppendLine($"Set the fallback of {path} to {fallback.name}");
		}

		EditorUtility.SetDirty(asset);
		return asset;
	}

	/*
	Makes a static SDF font asset with every character of the font, the way TMP's own Create > Font Asset does, then bakes it
		Static: the atlas never changes in the game, so the font file is not needed in builds and no glyph is rendered at runtime
	*/
	private static TMP_FontAsset CreateFontAsset(Font file, string path, int samplingSize, int padding, StringBuilder report){
		string assetName = Path.GetFileNameWithoutExtension(path);
		TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(file, samplingSize, padding, GlyphRenderMode.SDFAA, ATLAS_SIZE, ATLAS_SIZE, AtlasPopulationMode.Dynamic, true);
		Shader shader = Shader.Find(SDF_SHADER);
		string characters, missing;
		bool readableChanged = true;

		if(asset == null){
			report.AppendLine($"ERROR: TMP could not read {AssetDatabase.GetAssetPath(file)}");
			return null;
		}

		// The full SDF shader, like TMP's own font assets, so outline, underlay and glow work
		if(shader != null)
			asset.material.shader = shader;

		asset.name = assetName;
		asset.atlasTextures[0].name = assetName + " Atlas";
		asset.material.name = assetName + " Atlas Material";

		AssetDatabase.CreateAsset(asset, path);
		AssetDatabase.AddObjectToAsset(asset.atlasTextures[0], asset);
		AssetDatabase.AddObjectToAsset(asset.material, asset);

		characters = GetCharacters(file, samplingSize);
		asset.TryAddCharacters(characters, out missing);

		// Atlas pages added for the characters that did not fit in the first one. TMP adds them to the asset itself, this makes sure
		for(int i = 0; i < asset.atlasTextures.Length; i++){
			Texture2D page = asset.atlasTextures[i];

			if(page == null)
				continue;

			if(!AssetDatabase.Contains(page)){
				page.name = assetName + " Atlas " + i;
				AssetDatabase.AddObjectToAsset(page, asset);
			}

			page.Apply(false, false);
			EditorUtility.SetDirty(page);
		}

		asset.atlasPopulationMode = AtlasPopulationMode.Static;
		EditorUtility.SetDirty(asset.material);
		EditorUtility.SetDirty(asset);
		AssetDatabase.SaveAssets();

		// Like TMP does for static font assets: no CPU copy of the atlas is kept in builds
		foreach(Texture2D page in asset.atlasTextures){
			if(page != null && !SetAtlasNotReadable(page))
				readableChanged = false;
		}

		report.AppendLine($"Created {path}: {asset.characterTable.Count} characters on {asset.atlasTextures.Length} atlas page(s)");

		if(!string.IsNullOrEmpty(missing))
			report.AppendLine($"WARNING: {missing.Length} characters of {assetName} did not fit in the atlas: {missing}");

		if(!readableChanged)
			report.AppendLine($"Note: the atlas of {assetName} stays CPU readable (TMP's helper was not found). It only costs memory");

		return asset;
	}

	// Every character the font file has between FIRST_CHARACTER and LAST_CHARACTER, without control characters
	private static string GetCharacters(Font file, int samplingSize){
		StringBuilder characters = new StringBuilder();

		FontEngine.InitializeFontEngine();

		if(FontEngine.LoadFontFace(file, samplingSize) != FontEngineError.Success)
			return "";

		for(uint unicode = FIRST_CHARACTER; unicode <= LAST_CHARACTER; unicode++){
			if(unicode >= 0x7F && unicode < 0xA0)
				continue;

			if(FontEngine.TryGetGlyphWithUnicodeValue(unicode, GlyphLoadFlags.LOAD_NO_BITMAP, out Glyph glyph) && glyph.index != 0)
				characters.Append((char)unicode);
		}

		return characters.ToString();
	}

	// TMP's own helper (FontEngineEditorUtilities.SetAtlasTextureIsReadable) is not public, so it is found by name in the Editor
	// module that holds it (asked by name: scanning AppDomain assemblies can meet unloaded ones in Unity). False if missing
	private static readonly string FONT_ENGINE_EDITOR_UTILITIES = "UnityEditor.TextCore.LowLevel.FontEngineEditorUtilities, UnityEditor.TextCoreFontEngineModule";

	private static bool SetAtlasNotReadable(Texture2D texture){
		Type type;
		MethodInfo method;

		if(!texture.isReadable)
			return true;

		type = Type.GetType(FONT_ENGINE_EDITOR_UTILITIES, false);

		if(type == null)
			return false;

		method = type.GetMethod("SetAtlasTextureIsReadable", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new Type[]{typeof(Texture2D), typeof(bool)}, null);

		if(method == null)
			return false;

		method.Invoke(null, new object[]{texture, false});
		return true;
	}

	private static void SetDefaultFont(TMP_FontAsset font, StringBuilder report){
		TMP_Settings settings = TMP_Settings.instance;
		SerializedObject serialized;
		SerializedProperty property;

		if(settings == null){
			report.AppendLine("WARNING: TMP Settings were not found: set its Default Font Asset to " + font.name);
			return;
		}

		serialized = new SerializedObject(settings);
		property = serialized.FindProperty("m_defaultFontAsset");

		if(property == null || property.objectReferenceValue == font)
			return;

		property.objectReferenceValue = font;
		serialized.ApplyModifiedPropertiesWithoutUndo();
		EditorUtility.SetDirty(settings);
		report.AppendLine("Set TMP's default font to " + font.name);
	}

	private static void ApplyToScene(Scene scene, TMP_FontAsset titleFont, TMP_FontAsset bodyFont, Font titleFile, Font bodyFile, HashSet<string> titlesFound, StringBuilder report){
		int legacyCount = 0;
		int tmpCount = 0;
		int titleCount = 0;

		foreach(GameObject root in scene.GetRootGameObjects()){
			foreach(Text text in root.GetComponentsInChildren<Text>(true)){
				bool isTitle = IsTitle(text.transform, titlesFound);
				float scale = isTitle ? GameFonts.TITLE_SIZE_SCALE : GameFonts.BODY_SIZE_SCALE;

				if(text.font == titleFile || text.font == bodyFile)
					continue;

				text.font = isTitle ? titleFile : bodyFile;
				text.fontSize = ScaleSize(text.fontSize, scale);
				text.resizeTextMinSize = ScaleSize(text.resizeTextMinSize, scale);
				text.resizeTextMaxSize = ScaleSize(text.resizeTextMaxSize, scale);
				text.fontStyle = FontStyle.Normal;
				MarkChanged(text);

				legacyCount++;
				if(isTitle)
					titleCount++;
			}

			foreach(TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true)){
				bool isTitle = IsTitle(text.transform, titlesFound);
				TMP_FontAsset font = isTitle ? titleFont : bodyFont;

				if(text.font == titleFont || text.font == bodyFont)
					continue;

				text.font = font;
				text.fontSharedMaterial = font.material;
				text.fontStyle &= ~(FontStyles.Bold | FontStyles.Italic);
				MarkChanged(text);

				tmpCount++;
				if(isTitle)
					titleCount++;
			}
		}

		if(legacyCount + tmpCount > 0){
			EditorSceneManager.MarkSceneDirty(scene);
			EditorSceneManager.SaveScene(scene);
		}

		report.AppendLine($"{scene.name}: changed {legacyCount} legacy Text and {tmpCount} TMP texts, {titleCount} of them titles");
	}

	private static bool IsTitle(Transform transform, HashSet<string> titlesFound){
		string path = GetPath(transform);

		if(!TITLE_TEXTS.Contains(path))
			return false;

		titlesFound.Add(path);
		return true;
	}

	private static string GetPath(Transform transform){
		string path = transform.name;

		while(transform.parent != null){
			transform = transform.parent;
			path = transform.name + "/" + path;
		}

		return path;
	}

	private static int ScaleSize(int size, float scale){
		return Mathf.RoundToInt(size * scale);
	}

	private static void MarkChanged(Component component){
		EditorUtility.SetDirty(component);

		if(PrefabUtility.IsPartOfPrefabInstance(component))
			PrefabUtility.RecordPrefabInstancePropertyModifications(component);
	}
}

#endif
