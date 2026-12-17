using UnityEngine;

/*
One line of a *_db file: a model is a mesh of Characters.fbx plus the texture that colours it
	The texture's channels say which colour each texel takes: R = skin, G = primary, B = secondary (A cuts it out)
	Faces are the exception: their texture is a strip of expression frames drawn by the Face shader
*/
public struct ModelInfo{
	public ModelType type;
	public string name;
	public string blenderReference;
	public char sex; // M, F
	public string texture; // File name in Resources/CharacterModels/Textures. Several models may share one texture
	public char coverHair; // N = no, Y = Totally, P = Partially, so hair needs to trigger shape keys
	public bool hasModel; // If should be drawn at all (like bald hair or not)
	public bool doubleSided; // If the model should render back faces
	public bool usesPrimary; // Its texture has texels coloured by the primary colour (G)
	public bool usesSecondary; // Its texture has texels coloured by the secondary colour (B)
	// Addons have no colour pickers: their G and B take these fixed colours, or the skin colour when there is none
	public bool hasFixedPrimary;
	public bool hasFixedSecondary;
	public Color fixedPrimary;
	public Color fixedSecondary;

	public ModelInfo(ModelType t, string n, string br, char s, string tex, char ch, bool hm, bool ds, bool usesPrimary, bool usesSecondary, bool hasFixedPrimary=false, Color fixedPrimary=default, bool hasFixedSecondary=false, Color fixedSecondary=default){
		this.type = t;
		this.name = n;
		this.blenderReference = br;
		this.sex = s;
		this.texture = tex;
		this.coverHair = ch;
		this.hasModel = hm;
		this.doubleSided = ds;
		this.usesPrimary = usesPrimary;
		this.usesSecondary = usesSecondary;
		this.hasFixedPrimary = hasFixedPrimary;
		this.fixedPrimary = fixedPrimary;
		this.hasFixedSecondary = hasFixedSecondary;
		this.fixedSecondary = fixedSecondary;
	}

	// Colours of a part without colour pickers (head, addons): its fixed colours, or the skin colour where it has none
	public void GetBodyPartColors(Color skin, out Color primary, out Color secondary){
		primary = this.hasFixedPrimary ? this.fixedPrimary : skin;
		secondary = this.hasFixedSecondary ? this.fixedSecondary : skin;
	}

	public string GetHandlerName(){
		return this.name + "/" + this.sex;
	}

	public override string ToString(){
		return this.name + "/" + this.sex;
	}
}
