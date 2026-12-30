using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

public static class CharacterMaterialUtils{
	private static readonly string DOUBLE_SIDED_PROPERTY = "_DoubleSidedEnable";
	private static readonly string DOUBLE_SIDED_KEYWORD = "_DOUBLESIDED_ON";

	// CharacterMask.shadergraph: R of the mask texture takes SKIN_COLOR, G takes PRIMARY_COLOR and B takes SECONDARY_COLOR
	private static readonly int MASK_TEXTURE = Shader.PropertyToID("_MaskTexture");
	private static readonly int SKIN_COLOR = Shader.PropertyToID("_SkinColor");
	private static readonly int PRIMARY_COLOR = Shader.PropertyToID("_PrimaryColor");
	private static readonly int SECONDARY_COLOR = Shader.PropertyToID("_SecondaryColor");

	private static Material validatedTemplate;

	/*
	A new instance of the CharacterMask material showing a model's texture with the given colours
		template is the CharacterMask material assigned in the scene
	*/
	public static Material CreateMaskMaterial(Material template, Texture texture, Color skin, Color primary, Color secondary, bool doubleSided){
		// Lets HDRP set the template's keywords (alpha clip) once, so every copy starts valid
		if(validatedTemplate != template){
			HDMaterial.ValidateMaterial(template);
			validatedTemplate = template;
		}

		Material material = Material.Instantiate(template);
		material.SetTexture(MASK_TEXTURE, texture);
		SetMaskColors(material, skin, primary, secondary);
		SetDoubleSided(material, doubleSided);

		return material;
	}

	public static void SetMaskColors(Material material, Color skin, Color primary, Color secondary){
		if(material == null)
			return;

		material.SetColor(SKIN_COLOR, skin);
		material.SetColor(PRIMARY_COLOR, primary);
		material.SetColor(SECONDARY_COLOR, secondary);
	}

	public static void SetSkinColor(Material material, Color skin){
		if(material == null)
			return;

		material.SetColor(SKIN_COLOR, skin);
	}

	public static bool IsMaskMaterial(Material material){
		return material != null && material.HasProperty(MASK_TEXTURE);
	}

	public static bool IsDoubleSided(Material material){
		return material != null && material.HasProperty(DOUBLE_SIDED_PROPERTY) && material.GetFloat(DOUBLE_SIDED_PROPERTY) > 0f;
	}

	// Toggles back face rendering on an HDRP (ShaderGraph) material instance, letting HDRP fix up the cull modes and keywords
	public static void SetDoubleSided(Material material, bool doubleSided){
		if(material == null)
			return;
		if(!material.HasProperty(DOUBLE_SIDED_PROPERTY))
			return;

		if((material.GetFloat(DOUBLE_SIDED_PROPERTY) > 0f) == doubleSided && material.IsKeywordEnabled(DOUBLE_SIDED_KEYWORD) == doubleSided)
			return;

		material.SetFloat(DOUBLE_SIDED_PROPERTY, doubleSided ? 1f : 0f);
		material.doubleSidedGI = doubleSided;

		HDMaterial.ValidateMaterial(material);
	}

	public static void SetDoubleSided(Material[] materials, bool doubleSided){
		if(materials == null)
			return;

		for(int i=0; i < materials.Length; i++){
			SetDoubleSided(materials[i], doubleSided);
		}
	}
}
