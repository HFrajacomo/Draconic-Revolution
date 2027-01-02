using System.Collections.Generic;
using UnityEngine;

/*
Client only. How the character being created looks: race, gender, skin, and the model and colors of every part
	Models are kept by their name in the *_db files, without the gender, so a part stays the same when the gender changes
*/
public class CharacterLook{
	// Parts the player chooses, in the order they're put on the character
	public static readonly ModelType[] PARTS = new ModelType[]{ModelType.HEADGEAR, ModelType.LEGS, ModelType.FOOTGEAR, ModelType.CLOTHES, ModelType.HAIR, ModelType.FACE};
	public static readonly int SKIN_PRESETS = 3;

	private static readonly Dictionary<ModelType, string> DEFAULT_MODELS = new Dictionary<ModelType, string>(){
		{ModelType.CLOTHES, "<No Top>"},
		{ModelType.LEGS, "<No Pants>"},
		{ModelType.FOOTGEAR, "<No Boots>"},
		{ModelType.HEADGEAR, "<No Hat>"},
		{ModelType.HAIR, "<No Hair>"},
		{ModelType.FACE, "Gentle Face"}
	};

	// Primary and Secondary
	private static readonly Dictionary<ModelType, Color[]> DEFAULT_COLORS = new Dictionary<ModelType, Color[]>(){
		{ModelType.CLOTHES, new Color[]{new Color(.57f, .55f, .275f), new Color(.761f, .54f, .286f)}},
		{ModelType.LEGS, new Color[]{new Color(.447f, .49f, .37f), new Color(.588f, .43f, .2f)}},
		{ModelType.FOOTGEAR, new Color[]{new Color(.478f, .26f, .14f), new Color(.388f, .353f, .333f)}},
		{ModelType.HEADGEAR, new Color[]{new Color(.51f, .396f, .27f), new Color(.485f, .333f, .204f)}},
		{ModelType.HAIR, new Color[]{new Color(.54f, .37f, .2f), new Color(.7f, .6f, .5f)}},
		{ModelType.FACE, new Color[]{new Color(.7f, .42f, .114f), new Color(.62f, .34f, .28f)}}
	};

	private Race race;
	private bool isMale;
	private int skinPreset; // 0 to 2
	private float skinTone; // From the first (0) to the second (1) color of the preset
	private Dictionary<ModelType, string> models = new Dictionary<ModelType, string>();
	private Dictionary<ModelType, Color[]> colors = new Dictionary<ModelType, Color[]>();


	public CharacterLook(){
		Reset();
	}

	public void Reset(){
		this.isMale = true;
		SetRace(Race.HUMAN);

		foreach(ModelType type in PARTS){
			this.models[type] = DEFAULT_MODELS[type];
			this.colors[type] = (Color[])DEFAULT_COLORS[type].Clone();
		}
	}

	public Race GetRace(){return this.race;}
	public bool IsMale(){return this.isMale;}
	public int GetSkinPreset(){return this.skinPreset;}
	public float GetSkinTone(){return this.skinTone;}
	public string GetModel(ModelType type){return this.models[type];}
	public Color GetColor(ModelType type, int index){return this.colors[type][index];}

	// Name of a part's model in ModelHandler, which has one for each gender
	public string GetHandlerName(ModelType type){return this.models[type] + GenderSuffix();}
	public string GetDefaultHandlerName(ModelType type){return DEFAULT_MODELS[type] + GenderSuffix();}

	public ModelInfo GetModelInfo(ModelType type){
		return ModelHandler.GetModelInfo(type, GetHandlerName(type));
	}

	public List<ModelInfo> GetAvailableModels(ModelType type){
		return ModelHandler.GetAllModelInfoList(type, filterByGender:true, gender:this.isMale ? 'M' : 'F');
	}

	public Color GetSkin(){
		Gradient gradient = GetSkinGradient(this.skinPreset);

		return Color.Lerp(gradient.color1, gradient.color2, this.skinTone);
	}

	public Gradient GetSkinGradient(int preset){
		RaceSettings settings = RaceManager.GetSettings(this.race);

		return preset == 0 ? settings.gradient1 : preset == 1 ? settings.gradient2 : settings.gradient3;
	}

	// Races have their own skin tones, so the skin goes back to the first one
	public void SetRace(Race newRace){
		this.race = newRace;
		SetSkin(0, 1f);
	}

	public void SetSkin(int preset, float tone){
		this.skinPreset = preset;
		this.skinTone = tone;
	}

	// Parts whose model doesn't exist for the new gender go back to the default one
	public void SetGender(bool male){
		this.isMale = male;

		foreach(ModelType type in PARTS){
			bool found = false;

			foreach(ModelInfo info in GetAvailableModels(type))
				found |= info.name == this.models[type];

			if(!found)
				TakeOff(type);
		}
	}

	public void SetModel(ModelType type, string name){
		this.models[type] = name;
	}

	// Goes back to the default model, like "<No Top>"
	public void TakeOff(ModelType type){
		this.models[type] = DEFAULT_MODELS[type];
	}

	public void SetColor(ModelType type, int index, Color color){
		this.colors[type][index] = color;
	}

	// The color buttons only show for colors that paint something of the model. The hair's also paints the eyebrows, so it's there even without hair
	public bool UsesColor(ModelType type, int index){
		ModelInfo info = GetModelInfo(type);

		if(index == 0)
			return info.usesPrimary || type == ModelType.HAIR;

		return info.usesSecondary;
	}

	// Gives everything to CharacterCreationData
	public void Save(){
		CharacterCreationData.SetRace(this.race);
		CharacterCreationData.SetMale(this.isMale);
		CharacterCreationData.SetRaceAttributes(this.race);

		foreach(ModelType type in PARTS)
			CharacterCreationData.SetBodyPart(type, ModelHandler.GetCode(type, GetHandlerName(type)));

		CharacterCreationData.SetClothesColor1(GetColor(ModelType.CLOTHES, 0));
		CharacterCreationData.SetClothesColor2(GetColor(ModelType.CLOTHES, 1));
		CharacterCreationData.SetLegsColor1(GetColor(ModelType.LEGS, 0));
		CharacterCreationData.SetLegsColor2(GetColor(ModelType.LEGS, 1));
		CharacterCreationData.SetBootsColor1(GetColor(ModelType.FOOTGEAR, 0));
		CharacterCreationData.SetBootsColor2(GetColor(ModelType.FOOTGEAR, 1));
		CharacterCreationData.SetHatsColor1(GetColor(ModelType.HEADGEAR, 0));
		CharacterCreationData.SetHatsColor2(GetColor(ModelType.HEADGEAR, 1));
		CharacterCreationData.SetFaceColor1(GetColor(ModelType.FACE, 0));
		CharacterCreationData.SetFaceColor2(GetColor(ModelType.FACE, 1));
		CharacterCreationData.SetHairColor1(GetColor(ModelType.HAIR, 0));
		CharacterCreationData.SetHairColor2(GetColor(ModelType.HAIR, 1));

		CharacterCreationData.SetSkinPreset((byte)(this.skinPreset + 1));
		CharacterCreationData.SetSkinColorLerp(this.skinTone);
		CharacterCreationData.SetSkin(GetSkin());
	}

	private string GenderSuffix(){
		return this.isMale ? "/M" : "/F";
	}
}
