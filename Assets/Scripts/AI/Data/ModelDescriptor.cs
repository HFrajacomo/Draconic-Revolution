using System;
using System.Collections.Generic;
using UnityEngine;

/*
How clients build and animate the entity's model (the "model" of an EntityDefinition). Read by the client's MobModelCache and MobVisual
	modelPath: the FBX under Resources. scale: its transform scale
	material: the template material under Resources (MonsterModels/MonsterMask). Every MOB of the definition shares one copy of it
	maskTexture: the 128² RGBA mask under Resources (R skin, G primary, B secondary), colored by skinColor, primaryColor and secondaryColor (hex, like #6E8B3D)
		Its A is a cut-out (clipped below 0.5), or the opacity of each texel when isTransparent

	Transparency: isTransparent draws it see-through (slimes, ghosts) with the transparent variant of material, the template whose path ends
	in "Transparent" (MonsterModels/MonsterMaskTransparent), whose surface settings are kept in that asset. How solid each texel is comes
	from the mask's alpha. Painted face texels stay solid

	Face: faceTexture is a strip of square frames. faceRect is the square of the mask (in pixels, from its top left) the face is UV'd into,
	where the shader draws the frame of the current expression. Frames use the Face colour code: blue takes eyeColor, red = blue takes hairColor
	expressions name frames. blinkFrame is the frame shown while blinking (-1 = never blinks). A blinkFrame outside the strip is ignored

	Animation: animatorController is an animation set of Resources/Animations (built by Editor Tools/Animations/Build Controllers)
	A stance names the animator states played while idle, moving and in the air (air empty = keep the grounded one)
	moveAnimationSpeed is the speed (blocks/s) the move clip shows at 1x: the clip is played faster or slower to match the real speed
	Brain states choose a stance (their "animation") and an expression. Empty ones are inherited from the parent state, else the defaults
	Death (MOBs, see AbstractAI.TickDeath): deathAnimation plays once when it dies, then fallenAnimation is held while it lies.
	Without them it keeps its last pose. deathExpression is its face from then on (left out: hurtExpression)

	Health bar: healthBarHeight is how many blocks above the feet the bar over the monster is drawn (EnemyHealthBars). Left out: hitbox height + 0.35

	Slash trails: while an action (MOBANIM) plays an animator state, each of its trails runs from start to end of the state's clip (normalized),
	following a bone of the anchors of the animation set, between baseOffset and tipOffset (blocks along the bone's axes). See Game Details/Slash_Trails.md
	Swing sounds: while an action plays an animator state, the swing sound of an attack is heard once its clip gets to time (normalized). See Game Details/Combat_Sounds.md
	Idle sounds: while it's alive, one of idleSounds is heard at random moments (MobVisual, MobSoundPlayer)
	Hurt sounds: one of hurtSounds is heard when its health goes down
	Death sounds: one of deathSounds is heard instead when its health gets to 0. Without them, the killing blow plays a hurt sound
*/
[AIDoc("How clients draw and animate the entity: its model, mask colors, face strip and animation stances")]
[Serializable]
public class ModelDescriptor{
	[AIDoc("FBX under Resources"), AIRef("RESOURCE")]
	public string modelPath;
	[AIDoc("Transform scale of the model")]
	public float scale;
	[AIDoc("Template material under Resources. Every entity of the kind shares one copy of it"), AIRef("RESOURCE")]
	public string material;
	[AIDoc("Drawn see-through with the material's transparent variant (its path + Transparent), as solid as the mask's alpha. Left out: opaque"), AIOptional]
	public bool isTransparent;
	[AIDoc("128x128 RGBA mask under Resources: R skin, G primary, B secondary, A cut-out (opacity when transparent)"), AIRef("RESOURCE")]
	public string maskTexture;
	[AIDoc("Color of the mask's red channel (skin), as #RRGGBB"), AIColor]
	public string skinColor;
	[AIDoc("Color of the mask's green channel (clothes), as #RRGGBB"), AIColor]
	public string primaryColor;
	[AIDoc("Color of the mask's blue channel (belts, details), as #RRGGBB"), AIColor]
	public string secondaryColor;
	[AIDoc("Color of the face's blue pixels (eyes), as #RRGGBB"), AIColor]
	public string eyeColor;
	[AIDoc("Color of the face's red = blue pixels (eyebrows), as #RRGGBB"), AIColor]
	public string hairColor;

	[AIDoc("Strip of 32x32 face frames under Resources, side by side. Empty: no face"), AIRef("RESOURCE")]
	public string faceTexture;
	[AIDoc("Square of the mask the face is UV'd into, in pixels from its top left")]
	public FaceRectDef faceRect;
	[AIDoc("Named faces: frame of the strip, and the frame shown while blinking")]
	public ExpressionDef[] expressions;
	[AIDoc("Face of states without an expression"), AIRef("EXPRESSION")]
	public string defaultExpression;
	[AIDoc("Least time between blinks")]
	public float blinkSeconds;
	[AIDoc("Up to this much more, at random, so entities don't blink together")]
	public float blinkRandomSeconds;
	[AIDoc("How long the eyes stay shut")]
	public float blinkDurationSeconds;
	[AIDoc("Face shown for hurtSeconds when its health goes down. Empty: the face doesn't change"), AIRef("EXPRESSION"), AIOptional]
	public string hurtExpression;
	[AIDoc("How long the hurt face lasts. Left out: 0.4"), AIOptional]
	public float hurtSeconds;
	[AIDoc("Blocks above the feet where its health bar is drawn. Left out: hitbox height + 0.35"), AIOptional]
	public float healthBarHeight;

	[AIDoc("Animation set of Resources/Animations (Build Controllers). Empty: not animated"), AIRef("ANIMATION_SET")]
	public string animatorController;
	[AIDoc("Animator states played while idle, moving and in the air")]
	public StanceDef[] stances;
	[AIDoc("Stance of states without an animation"), AIRef("STANCE")]
	public string defaultStance;
	[AIDoc("Animator state played once when it dies. Left out: it keeps its last pose"), AIRef("ANIMATOR_STATE"), AIOptional]
	public string deathAnimation;
	[AIDoc("Animator state held while it lies dead, after the death animation. Left out: it keeps its last pose"), AIRef("ANIMATOR_STATE"), AIOptional]
	public string fallenAnimation;
	[AIDoc("Face shown from its death on. Left out: hurtExpression"), AIRef("EXPRESSION"), AIOptional]
	public string deathExpression;
	[AIDoc("Crossfade time between animator states")]
	public float fadeSeconds;
	[AIDoc("Slash trails drawn while actions (attacks) play an animator state"), AIOptional]
	public SlashTrailDef[] trails;
	[AIDoc("Swing sounds heard while actions (attacks) play an animator state"), AIOptional]
	public SwingSoundDef[] swingSounds;
	[AIDoc("Sounds it makes at random while alive. Left out: none"), AIOptional]
	public IdleSoundsDef idleSounds;
	[AIDoc("SFX_3D sounds of SOUNDS_LIST.json heard when its health goes down, together with the attack's hit sound. One is picked at random. Left out: silent"), AIRef("SOUND"), AIOptional]
	public string[] hurtSounds;
	[AIDoc("Loudness of hurtSounds, from 0 to 5. 1 is the volume of any other 3D sound. Left out: 1"), AIOptional]
	public float hurtVolume = 1f;
	[AIDoc("SFX_3D sounds of SOUNDS_LIST.json heard when it dies, instead of hurtSounds. One is picked at random. Left out: the killing blow plays hurtSounds"), AIRef("SOUND"), AIOptional]
	public string[] deathSounds;
	[AIDoc("Loudness of deathSounds, from 0 to 5. 1 is the volume of any other 3D sound. Left out: 1"), AIOptional]
	public float deathVolume = 1f;

	// Blocks between the top of the hitbox and the health bar when healthBarHeight is left out
	public static readonly float DEFAULT_BAR_CLEARANCE = 0.35f;
	// Added to the material's path to find its transparent variant
	public static readonly string TRANSPARENT_SUFFIX = "Transparent";

	[NonSerialized] public Color skin;
	[NonSerialized] public Color primary;
	[NonSerialized] public Color secondary;
	[NonSerialized] public Color eyes;
	[NonSerialized] public Color hair;
	[NonSerialized] public bool hasFace;
	[NonSerialized] public bool hasAnimator;
	[NonSerialized] public int defaultExpressionIndex;
	// -1: no hurt face
	[NonSerialized] public int hurtExpressionIndex = -1;
	// -1: the face doesn't change when it dies
	[NonSerialized] public int deathExpressionIndex = -1;
	[NonSerialized] public int defaultStanceIndex;
	// Stance and expression of each brain state (by StateDef.index). A brain without states uses index 0 = the defaults
	[NonSerialized] public int[] stateStance;
	[NonSerialized] public int[] stateExpression;

	// Brain states are sent to clients in one byte
	public static readonly int MAX_STATES = 256;


	public void PostDeserialize(EntityDefinition definition){
		string context = definition.name + ".model";

		if(string.IsNullOrEmpty(this.modelPath))
			throw new DeserializationErrorException($"[ModelDescriptor] {context} has no modelPath");
		if(this.scale <= 0f)
			this.scale = 1f;

		if(this.isTransparent && string.IsNullOrEmpty(this.material))
			throw new DeserializationErrorException($"[ModelDescriptor] {context}: isTransparent needs a material, whose transparent variant is its path + {TRANSPARENT_SUFFIX}");

		this.skin = ParseColor(this.skinColor, context);
		this.primary = ParseColor(this.primaryColor, context);
		this.secondary = ParseColor(this.secondaryColor, context);
		this.eyes = ParseColor(this.eyeColor, context);
		this.hair = ParseColor(this.hairColor, context);

		if(this.expressions == null)
			this.expressions = new ExpressionDef[0];
		if(this.stances == null)
			this.stances = new StanceDef[0];
		if(this.blinkDurationSeconds <= 0f)
			this.blinkDurationSeconds = 0.15f;
		if(this.blinkSeconds <= 0f)
			this.blinkSeconds = 3f;
		if(this.blinkRandomSeconds < 0f)
			this.blinkRandomSeconds = 0f;
		if(this.fadeSeconds < 0f)
			this.fadeSeconds = 0f;

		this.hasFace = !string.IsNullOrEmpty(this.faceTexture);
		this.hasAnimator = !string.IsNullOrEmpty(this.animatorController);

		if(this.hasFace){
			if(this.faceRect == null || this.faceRect.size <= 0)
				throw new DeserializationErrorException($"[ModelDescriptor] {context}: a faceTexture needs a faceRect with a size");
			if(this.expressions.Length == 0)
				throw new DeserializationErrorException($"[ModelDescriptor] {context}: a faceTexture needs at least one expression");
		}

		CheckExpressions(context);
		CheckStances(context);
		CheckTrails(context);
		CheckSwingSounds(context);
		CheckSelfSounds(context);

		this.defaultExpressionIndex = string.IsNullOrEmpty(this.defaultExpression) ? 0 : FindExpression(this.defaultExpression, context);
		this.hurtExpressionIndex = string.IsNullOrEmpty(this.hurtExpression) ? -1 : FindExpression(this.hurtExpression, context);
		this.deathExpressionIndex = string.IsNullOrEmpty(this.deathExpression) ? this.hurtExpressionIndex : FindExpression(this.deathExpression, context);

		// Every MOB dies with a death animation (AbstractAI.TickDeath). Without one it still lies and sinks, frozen in its last pose
		if(definition.type == EntityType.MOB && this.hasAnimator && (string.IsNullOrEmpty(this.deathAnimation) || string.IsNullOrEmpty(this.fallenAnimation)))
			Debug.LogWarning($"[ModelDescriptor] {context} has no deathAnimation or fallenAnimation: its MOBs keep their last pose when they die");

		if(this.hurtSeconds <= 0f)
			this.hurtSeconds = 0.4f;
		if(this.healthBarHeight <= 0f)
			this.healthBarHeight = definition.hitbox.y + DEFAULT_BAR_CLEARANCE;
		this.defaultStanceIndex = string.IsNullOrEmpty(this.defaultStance) ? 0 : FindStance(this.defaultStance, context);
	}

	/*
	Gives every brain state its stance and expression. Called after the brain was deserialized
		A state's empty animation or expression is taken from its parents, then from the defaults
	*/
	public void ResolveStates(EntityDefinition definition){
		string context = definition.name + ".model";
		HierarchicalStateMachineBrain machine = definition.brain as HierarchicalStateMachineBrain;
		StateDef[] states = machine != null ? machine.states : new StateDef[0];
		int count = Math.Max(1, states.Length);

		if(states.Length > MAX_STATES)
			throw new DeserializationErrorException($"[ModelDescriptor] {context}: entities with a model can have at most {MAX_STATES} brain states (they're sent to clients in one byte)");

		this.stateStance = new int[count];
		this.stateExpression = new int[count];

		for(int i=0; i < count; i++){
			this.stateStance[i] = this.defaultStanceIndex;
			this.stateExpression[i] = this.defaultExpressionIndex;
		}

		for(int i=0; i < states.Length; i++){
			string animation = null;
			string expression = null;

			for(int s = i; s >= 0 && (animation == null || expression == null); s = states[s].parentIndex){
				if(animation == null && !string.IsNullOrEmpty(states[s].animation))
					animation = states[s].animation;
				if(expression == null && !string.IsNullOrEmpty(states[s].expression))
					expression = states[s].expression;
			}

			if(animation != null)
				this.stateStance[i] = FindStance(animation, $"{context} (state {states[i].name})");
			if(expression != null)
				this.stateExpression[i] = FindExpression(expression, $"{context} (state {states[i].name})");
		}
	}

	public int GetStateStance(int state){
		return state >= 0 && state < this.stateStance.Length ? this.stateStance[state] : this.defaultStanceIndex;
	}

	public int GetStateExpression(int state){
		return state >= 0 && state < this.stateExpression.Length ? this.stateExpression[state] : this.defaultExpressionIndex;
	}

	private void CheckExpressions(string context){
		HashSet<string> names = new HashSet<string>();

		foreach(ExpressionDef expression in this.expressions){
			if(string.IsNullOrEmpty(expression.name))
				throw new DeserializationErrorException($"[ModelDescriptor] {context}: an expression has no name");
			if(!names.Add(expression.name))
				throw new DeserializationErrorException($"[ModelDescriptor] {context}: expression {expression.name} is declared twice");
			if(expression.frame < 0)
				throw new DeserializationErrorException($"[ModelDescriptor] {context}: expression {expression.name} has a negative frame");
		}
	}

	private void CheckStances(string context){
		HashSet<string> names = new HashSet<string>();

		foreach(StanceDef stance in this.stances){
			if(string.IsNullOrEmpty(stance.name))
				throw new DeserializationErrorException($"[ModelDescriptor] {context}: a stance has no name");
			if(!names.Add(stance.name))
				throw new DeserializationErrorException($"[ModelDescriptor] {context}: stance {stance.name} is declared twice");
			if(string.IsNullOrEmpty(stance.idle) || string.IsNullOrEmpty(stance.move))
				throw new DeserializationErrorException($"[ModelDescriptor] {context}: stance {stance.name} needs an idle and a move animator state");
			if(stance.moveAnimationSpeed <= 0f)
				throw new DeserializationErrorException($"[ModelDescriptor] {context}: stance {stance.name} needs a moveAnimationSpeed bigger than 0");
		}

		if(this.hasAnimator && this.stances.Length == 0)
			throw new DeserializationErrorException($"[ModelDescriptor] {context}: an animatorController needs at least one stance");
	}

	private void CheckTrails(string context){
		if(this.trails == null){
			this.trails = new SlashTrailDef[0];
			return;
		}

		for(int i=0; i < this.trails.Length; i++){
			SlashTrailDef trail = this.trails[i];
			string at = $"{context}: trail {i}";

			if(trail == null)
				throw new DeserializationErrorException($"[ModelDescriptor] {at} is empty");
			if(string.IsNullOrEmpty(trail.state))
				throw new DeserializationErrorException($"[ModelDescriptor] {at} needs the animator state it's drawn in");
			if(trail.start < 0f || trail.end > 1f || trail.start >= trail.end)
				throw new DeserializationErrorException($"[ModelDescriptor] {at} needs 0 <= start < end <= 1");
			if(!Enum.TryParse<BoneAnchorType>(trail.anchor, false, out trail.anchorType))
				throw new DeserializationErrorException($"[ModelDescriptor] {at}: anchor {trail.anchor} isn't a BoneAnchorType");
			if(trail.tipOffset == Vector3.zero)
				throw new DeserializationErrorException($"[ModelDescriptor] {at} needs a tipOffset");
			if(string.IsNullOrEmpty(trail.profile))
				throw new DeserializationErrorException($"[ModelDescriptor] {at} needs a profile (Resources/VFX/Trails)");
		}
	}

	// Without idle sounds, idleSounds is null, and without hurt or death sounds their arrays are empty. The names are checked by the client's MobSoundPlayer: the Server doesn't load sounds
	private void CheckSelfSounds(string context){
		if(this.hurtSounds == null)
			this.hurtSounds = new string[0];
		if(this.deathSounds == null)
			this.deathSounds = new string[0];

		if(this.idleSounds == null)
			return;

		if(this.idleSounds.sounds == null || this.idleSounds.sounds.Length == 0){
			this.idleSounds = null;
			return;
		}

		if(this.idleSounds.minSeconds <= 0f || this.idleSounds.maxSeconds < this.idleSounds.minSeconds)
			throw new DeserializationErrorException($"[ModelDescriptor] {context}: idleSounds needs 0 < minSeconds <= maxSeconds");
	}

	private void CheckSwingSounds(string context){
		if(this.swingSounds == null){
			this.swingSounds = new SwingSoundDef[0];
			return;
		}

		for(int i=0; i < this.swingSounds.Length; i++){
			SwingSoundDef swing = this.swingSounds[i];
			string at = $"{context}: swing sound {i}";

			if(swing == null)
				throw new DeserializationErrorException($"[ModelDescriptor] {at} is empty");
			if(string.IsNullOrEmpty(swing.state))
				throw new DeserializationErrorException($"[ModelDescriptor] {at} needs the animator state it's heard in");
			if(swing.time < 0f || swing.time >= 1f)
				throw new DeserializationErrorException($"[ModelDescriptor] {at} needs 0 <= time < 1");

			swing.attackCode = AttackLoader.Find(swing.attack, at).code;
		}
	}

	private int FindExpression(string name, string context){
		for(int i=0; i < this.expressions.Length; i++){
			if(this.expressions[i].name == name)
				return i;
		}

		throw new DeserializationErrorException($"[ModelDescriptor] {context}: expression {name} doesn't exist");
	}

	private int FindStance(string name, string context){
		for(int i=0; i < this.stances.Length; i++){
			if(this.stances[i].name == name)
				return i;
		}

		throw new DeserializationErrorException($"[ModelDescriptor] {context}: stance {name} doesn't exist");
	}

	private static Color ParseColor(string hex, string context){
		Color color;

		if(string.IsNullOrEmpty(hex))
			return Color.white;
		if(!ColorUtility.TryParseHtmlString(hex, out color))
			throw new DeserializationErrorException($"[ModelDescriptor] {context}: {hex} isn't a color. Use #RRGGBB");

		return color;
	}
}

// Square of the mask a face is UV'd into, in pixels from the mask's top left corner
[AIDoc("Square of the mask a face is UV'd into, in pixels from the mask's top left corner")]
[Serializable]
public class FaceRectDef{
	[AIDoc("Left of the square, in pixels")]
	public int x;
	[AIDoc("Top of the square, in pixels")]
	public int y;
	[AIDoc("Side of the square, in pixels")]
	public int size;
}

// A named face: frame of the face strip, and the frame shown while blinking (-1 = never blinks)
[AIDoc("A named face: a frame of the face strip, and the frame shown while blinking")]
[Serializable]
public class ExpressionDef{
	[AIDoc("Name states use to show this face")]
	public string name;
	[AIDoc("Frame of the face strip")]
	public int frame;
	[AIDoc("Frame shown while blinking. -1: never blinks")]
	public int blinkFrame = -1;
}

// Animator states played in a stance, and the speed (blocks/s) its move clip shows at 1x
[AIDoc("Animator states played in a stance, and the speed its move clip shows at 1x")]
[Serializable]
public class StanceDef{
	[AIDoc("Name states use to show this stance")]
	public string name;
	[AIDoc("Animator state played while standing still"), AIRef("ANIMATOR_STATE")]
	public string idle;
	[AIDoc("Animator state played while moving"), AIRef("ANIMATOR_STATE")]
	public string move;
	[AIDoc("Animator state played in the air. Empty: keeps the grounded one"), AIRef("ANIMATOR_STATE")]
	public string air;
	[AIDoc("Blocks/s the move clip shows at 1x, so it's played faster or slower to match the speed")]
	public float moveAnimationSpeed;
}

// A slash trail of a MOB's action: drawn while the action plays state, from start to end of its clip, along a bone
[AIDoc("A slash trail drawn while an action (attack) plays an animator state, following a bone of the animation set's anchors")]
[Serializable]
public class SlashTrailDef{
	[AIDoc("Animator state of the action (MOBANIM) it's drawn in"), AIRef("ANIMATOR_STATE")]
	public string state;
	[AIDoc("When it starts, as a fraction of the state's clip (0 to 1)")]
	public float start;
	[AIDoc("When it stops and fades out, as a fraction of the state's clip (0 to 1, after start)")]
	public float end;
	[AIDoc("Anchor of the animation set whose bone it follows (anchors.json)"), AIEnum(typeof(BoneAnchorType))]
	public string anchor;
	[AIDoc("Base of the blade (or claw), in blocks along the bone's axes")]
	public Vector3 baseOffset;
	[AIDoc("Tip of the blade (or claw), in blocks along the bone's axes")]
	public Vector3 tipOffset;
	[AIDoc("How it looks: a trail of Resources/VFX/Trails/TRAIL_LIST.txt"), AIRef("TRAIL")]
	public string profile;

	[NonSerialized] public BoneAnchorType anchorType;
}

// The swing sound of a MOB's action: heard once while the action plays state, when its clip gets to time
[AIDoc("The swing sound of an attack, heard once while an action (attack) plays an animator state")]
[Serializable]
public class SwingSoundDef{
	[AIDoc("Animator state of the action (MOBANIM) it's heard in"), AIRef("ANIMATOR_STATE")]
	public string state;
	[AIDoc("When it's heard, as a fraction of the state's clip (0 to 1)")]
	public float time;
	[AIDoc("Attack whose swingSounds are played (Resources/Audio/COMBAT_SOUNDS.json)"), AIRef("ATTACK")]
	public string attack;

	[NonSerialized] public int attackCode;
}

// Sounds a monster makes at random while it's alive. Each client picks its own moments
[AIDoc("Sounds an entity makes at random while it's alive")]
[Serializable]
public class IdleSoundsDef{
	[AIDoc("SFX_3D sounds of Resources/Audio/SOUNDS_LIST.json. One is picked at random, never the last one again"), AIRef("SOUND")]
	public string[] sounds;
	[AIDoc("Loudness, from 0 to 5. 1 is the volume of any other 3D sound")]
	public float volume = 1f;
	[AIDoc("Least time between two sounds")]
	public float minSeconds;
	[AIDoc("Most time between two sounds")]
	public float maxSeconds;
}
