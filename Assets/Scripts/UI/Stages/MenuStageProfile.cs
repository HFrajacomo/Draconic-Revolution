using System;

/*
Data of a stage, read from its JSON in Resources/UI/Stages (see SOPs/add_new_menu_stage.md, and BASE_CharacterCreation.json for the meaning of every field).
Checked by the MenuStageLoader, so stages that reach the menus are always valid
*/
[Serializable]
public class MenuStageProfile{
	public MenuStageBox[] blocks;
	public float[] actor;
	public MenuStageCamera camera;
	public MenuStageView[] views; // Optional
	public MenuStageLight light;
}

[Serializable]
public class MenuStageBox{
	public string voxel;
	public int[] from;
	public int[] to;
	public ushort state = 0;
}

[Serializable]
public class MenuStageCamera{
	public float[] target;
	public float[] targetScreen;
	public float distance;
	public float pitch;
	public float yaw;
	public float fieldOfView;
}

// A closer look at the actor. Everything else is as in the MenuStageCamera
[Serializable]
public class MenuStageView{
	public string name;
	public float height;
	public float distance;
}

[Serializable]
public class MenuStageLight{
	public string ambience;
	public float time;
	public float[] sunRotation;
	public float sunStrength;
	public float shadowDistance;
}
