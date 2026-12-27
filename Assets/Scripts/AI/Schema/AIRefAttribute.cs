using System;

/*
Marks a string (or string array) field that names something else, so the AI Editor offers the names that exist and validates them
	Kinds of the same file: STATE (brain states), PERCEPTION (perception names), STANCE and EXPRESSION (model)
	Kinds of other files: VOXEL (blocks and objects), BIOME, ENTITY (any entity), MOB (MOB entities), RESOURCE (path under Resources),
	ANIMATION_SET (an animation set of Resources/Animations), ANIMATOR_STATE (a state of the model's animation set),
	TRAIL (a slash trail profile of Resources/VFX/Trails/TRAIL_LIST.txt), SOUND (an SFX_3D of Resources/Audio/SOUNDS_LIST.json)
	Metadata only: nothing reads it at runtime
*/
[AttributeUsage(AttributeTargets.Field, Inherited = false)]
public class AIRefAttribute : System.Attribute{
	public readonly string kind;

	public AIRefAttribute(string kind){
		this.kind = kind;
	}
}
