using UnityEditor;
using UnityEngine;

/*
Editor only. Import settings of the textures of held items (Resources/ItemModels/Textures), applied on every (re)import so they can't drift
	They are pixel art painted at the characters' pixel size, so they use Point filtering, no compression and no mipmaps, like the character textures
	The alpha isn't transparency: 0 marks the metal that an item colours with _Color, and 255 everything else (see SOPs/add_new_item.md)
*/
public class ItemModelImportSettings : AssetPostprocessor{
	private static readonly string TEXTURE_FOLDER = "Assets/Resources/ItemModels/Textures/";

	void OnPreprocessTexture(){
		if(!this.assetPath.StartsWith(TEXTURE_FOLDER))
			return;

		TextureImporter importer = (TextureImporter)this.assetImporter;

		importer.textureType = TextureImporterType.Default;
		importer.textureShape = TextureImporterShape.Texture2D;
		importer.sRGBTexture = true;
		importer.alphaSource = TextureImporterAlphaSource.FromInput;
		importer.alphaIsTransparency = false;
		importer.mipmapEnabled = false;
		importer.filterMode = FilterMode.Point;
		importer.wrapMode = TextureWrapMode.Clamp;
		importer.npotScale = TextureImporterNPOTScale.None;
		importer.textureCompression = TextureImporterCompression.Uncompressed;
	}
}
