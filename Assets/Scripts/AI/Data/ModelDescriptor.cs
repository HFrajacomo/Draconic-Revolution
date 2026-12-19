using System;
using System.Collections.Generic;
using UnityEngine;

/*
How clients build and animate the entity's model (the "model" of an EntityDefinition). Read by the client's MobModelCache and MobVisual
	modelPath: the FBX under Resources. scale: its transform scale
	material: the template material under Resources (MonsterModels/MonsterMask). Every MOB of the definition shares one copy of it
	maskTexture: the 128² RGB mask under Resources (R skin, G primary, B secondary), colored by skinColor, primaryColor and secondaryColor (hex, like #6E8B3D)

	Face: faceTexture is a strip of square frames. faceRect is the square of the mask (in pixels, from its top left) the face is UV'd into,
	where the shader draws the frame of the current expression. Frames use the Face colour code: blue takes eyeColor, red = blue takes hairColor
	expressions name frames. blinkFrame is the frame shown while blinking (-1 = never blinks). A blinkFrame outside the strip is ignored

	Animation: animatorController is an animation set of Resources/Animations (built by Editor Tools/Animations/Build Controllers)
	A stance names the animator states played while idle, moving and in the air (air empty = keep the grounded one)
	moveAnimationSpeed is the speed (blocks/s) the move clip shows at 1x: the clip is played faster or slower to match the real speed
	Brain states choose a stance (their "animation") and an expression. Empty ones are inherited from the parent state, else the defaults
*/
[Serializable]
public class ModelDescriptor{
	public string modelPath;
	public float scale;
	public string material;
	public string maskTexture;
	public string skinColor;
	public string primaryColor;
	public string secondaryColor;
	public string eyeColor;
	public string hairColor;

	public string faceTexture;
	public FaceRectDef faceRect;
	public ExpressionDef[] expressions;
	public string defaultExpression;
	public float blinkSeconds;
	public float blinkRandomSeconds;
	public float blinkDurationSeconds;

	public string animatorController;
	public StanceDef[] stances;
	public string defaultStance;
	public float fadeSeconds;

	[NonSerialized] public Color skin;
	[NonSerialized] public Color primary;
	[NonSerialized] public Color secondary;
	[NonSerialized] public Color eyes;
	[NonSerialized] public Color hair;
	[NonSerialized] public bool hasFace;
	[NonSerialized] public bool hasAnimator;
	[NonSerialized] public int defaultExpressionIndex;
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

		this.defaultExpressionIndex = string.IsNullOrEmpty(this.defaultExpression) ? 0 : FindExpression(this.defaultExpression, context);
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
[Serializable]
public class FaceRectDef{
	public int x;
	public int y;
	public int size;
}

// A named face: frame of the face strip, and the frame shown while blinking (-1 = never blinks)
[Serializable]
public class ExpressionDef{
	public string name;
	public int frame;
	public int blinkFrame = -1;
}

// Animator states played in a stance, and the speed (blocks/s) its move clip shows at 1x
[Serializable]
public class StanceDef{
	public string name;
	public string idle;
	public string move;
	public string air;
	public float moveAnimationSpeed;
}
