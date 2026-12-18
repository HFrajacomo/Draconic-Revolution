using System;

/*
How clients build the entity's model (the "model" of an EntityDefinition). Client only
	Declared now so definitions can be written. Phase 3 reads it to build a template object per entity kind:
	modelPath (FBX under Resources), shader, maskTexture (128² RGB mask), faceTexture (strip of expressions), scale and animatorController
*/
[Serializable]
public class ModelDescriptor{
	public string modelPath;
	public string shader;
	public string maskTexture;
	public string faceTexture;
	public float scale;
	public string animatorController;
}
