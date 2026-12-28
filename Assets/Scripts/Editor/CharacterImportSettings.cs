using UnityEditor;
using UnityEngine;

/*
Editor only. Import settings of the character models, applied on every (re)import so they can't drift
	Resources/CharacterModels/Textures: 128x128 pixel art read by ModelHandler at load, so Point filtering, no mipmaps,
		uncompressed RGBA32, Clamp and Read/Write on
		Masks (R = skin, G = primary, B = secondary, A = cut-out) are linear so their channel values reach the shader unchanged
		C3_Face is a colour image read by the Face shader, so it stays sRGB (its Texture2DArray is sRGB too)
	Resources/CharacterModels/Characters.fbx: Generic rig without an Avatar, Read/Write on for CharacterBuilder's stitching,
		no vertex welding, blend shapes on and no materials (every part gets its material from the builders).
		It is also the source of every character animation: Editor Tools > Animations > Build Controllers copies its takes
		into Resources/AnimationClips. The takes are baked with a key on every frame, so they are imported with Keyframe
		Reduction within the errors below, and the constant scale curves (no character clip animates scale) are removed.
		Before changing the errors, back up Resources/AnimationClips and check the new clips against it with
		DevScripts/Animations/check_clip_reduction.py
	FaceTextures and the db files in CharacterModels are not touched
*/
public class CharacterImportSettings : AssetPostprocessor{
	private static readonly string TEXTURE_FOLDER = "Assets/Resources/CharacterModels/Textures/";
	private static readonly string MODEL_PATH = "Assets/Resources/CharacterModels/Characters.fbx";
	private static readonly string FACE_PREFIX = "C3_Face";
	// Keyframe Reduction errors: degrees for rotation, percent for position and scale. Lower is more faithful and bigger
	// Rotation must stay well under the slow turns of an idle (a few degrees), or the legs lose the turns that hold the feet in
	// place while the hips sway, and the whole character slides. The FBX must also be exported with Simplify at 0
	private static readonly float ROTATION_ERROR = 0.05f;
	private static readonly float POSITION_ERROR = 0.5f;
	private static readonly float SCALE_ERROR = 0.5f;

	void OnPreprocessTexture(){
		if(!this.assetPath.StartsWith(TEXTURE_FOLDER))
			return;

		TextureImporter importer = (TextureImporter)this.assetImporter;
		string fileName = System.IO.Path.GetFileNameWithoutExtension(this.assetPath);

		importer.textureType = TextureImporterType.Default;
		importer.textureShape = TextureImporterShape.Texture2D;
		importer.sRGBTexture = fileName.StartsWith(FACE_PREFIX);
		importer.alphaSource = TextureImporterAlphaSource.FromInput;
		importer.alphaIsTransparency = false;
		importer.mipmapEnabled = false;
		importer.filterMode = FilterMode.Point;
		importer.wrapMode = TextureWrapMode.Clamp;
		importer.npotScale = TextureImporterNPOTScale.None;
		importer.isReadable = true;
		importer.textureCompression = TextureImporterCompression.Uncompressed;

		TextureImporterPlatformSettings standalone = importer.GetPlatformTextureSettings("Standalone");
		standalone.overridden = true;
		standalone.format = TextureImporterFormat.RGBA32;
		standalone.maxTextureSize = 2048;
		importer.SetPlatformTextureSettings(standalone);
	}

	void OnPreprocessModel(){
		if(!string.Equals(this.assetPath, MODEL_PATH, System.StringComparison.OrdinalIgnoreCase))
			return;

		ModelImporter importer = (ModelImporter)this.assetImporter;

		// Model
		importer.globalScale = 1f;
		importer.useFileScale = true;
		importer.bakeAxisConversion = false;
		importer.meshCompression = ModelImporterMeshCompression.Off;
		importer.isReadable = true;
		importer.weldVertices = false;
		importer.keepQuads = false;
		importer.importBlendShapes = true;
		importer.importVisibility = true;
		importer.importCameras = false;
		importer.importLights = false;
		importer.sortHierarchyByName = true;
		importer.preserveHierarchy = false;
		importer.skinWeights = ModelImporterSkinWeights.Standard;
		importer.materialImportMode = ModelImporterMaterialImportMode.None;

		// Rig
		importer.animationType = ModelImporterAnimationType.Generic;
		importer.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
		importer.optimizeBones = true;
		importer.motionNodeName = "";

		// Animation: every take, with its keys reduced
		importer.importAnimation = true;
		importer.animationCompression = ModelImporterAnimationCompression.KeyframeReduction;
		importer.resampleCurves = true;
		importer.animationRotationError = ROTATION_ERROR;
		importer.animationPositionError = POSITION_ERROR;
		importer.animationScaleError = SCALE_ERROR;
		importer.removeConstantScaleCurves = true;
		importer.importAnimatedCustomProperties = false;
		importer.importConstraints = false;
		importer.animationWrapMode = WrapMode.Default;
	}
}
