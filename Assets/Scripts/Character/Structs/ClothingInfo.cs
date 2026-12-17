using UnityEngine;

public struct ClothingInfo{
	public bool isMale;
	public ushort code;
	public Color primary;
	public Color secondary;

	/*
	Colours a model's texture is painted with: R = skin, G = primary, B = secondary
		The skin colour comes from CharacterAppearance.skinColor
	*/
	public ClothingInfo(ushort c, Color p, Color s, bool isMale){
		this.code = c;
		this.primary = p;
		this.secondary = s;
		this.isMale = isMale;
	}

	public string GetFullName(ModelType type){
		if(isMale)
			return $"{ModelHandler.GetModelName(type, this.code)}/M";
		return $"{ModelHandler.GetModelName(type, this.code)}/F";
	}

	public string ToString(ModelType type){
		return ModelHandler.GetModelName(type, this.code) + " P: " + primary.ToString() + " S: " + secondary.ToString();
	}
}