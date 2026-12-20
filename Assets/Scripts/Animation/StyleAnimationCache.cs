using System;
using System.Collections.Generic;
using UnityEngine;

/*
Owns every AnimationClip and AnimatorOverrideController used by BattleStyles and Carry Styles (client only)
	Clips are loaded once and pinned by these static references, so Resources.UnloadUnusedAssets never unloads them
	and their runtime Animation Events are applied only once per session
	Override controllers are built once per (base controller, style, carry) and shared by every Animator that uses them,
	so a style change only swaps the Animator to an existing controller instead of loading clips and building a new one
	Everything is preloaded by AnimationLoader. Anything that wasn't is built on its first use
*/
public static class StyleAnimationCache {
	private static readonly string DISPATCH_FUNCTION = "DispatchAnimationBehaviour";
	private static readonly string FIRST_PERSON_SUFFIX = "-FP";
	private static readonly string TP_CONTROLLER = "BASE_Character";
	private static readonly string FP_CONTROLLER = "BASE_Character_FP";
	private static readonly int NO_STYLE = -1;

	// Pinned clips by Resources name. Missing clips are kept as null, so they are only looked up once
	private static Dictionary<string, AnimationClip> clips = new Dictionary<string, AnimationClip>();
	// Clips whose runtime events were already applied in this session
	private static HashSet<string> clipsWithEvents = new HashSet<string>();

	// Override controllers by (base controller, style code, carry code)
	private static Dictionary<(RuntimeAnimatorController, int, int), AnimatorOverrideController> controllers = new Dictionary<(RuntimeAnimatorController, int, int), AnimatorOverrideController>();
	// Length of the clip that overrides each state of a cached controller
	private static Dictionary<RuntimeAnimatorController, Dictionary<string, float>> clipLengths = new Dictionary<RuntimeAnimatorController, Dictionary<string, float>>();

	// Third Person code -> First Person code (NO_STYLE / NO_CARRY when there is none)
	private static Dictionary<int, int> firstPersonStyles = new Dictionary<int, int>();
	private static Dictionary<int, int> firstPersonCarries = new Dictionary<int, int>();

	// Build buffers
	private static List<KeyValuePair<AnimationClip, AnimationClip>> overrideBuffer = new List<KeyValuePair<AnimationClip, AnimationClip>>();
	private static Dictionary<AnimationClip, int> overrideIndex = new Dictionary<AnimationClip, int>();


	/*
	Loads and pins the clips of every BattleStyle and available Carry Style, then builds the override controllers of every
	style and carry combination the player characters can use. Runs once, after AnimationLoader loaded the styles
	*/
	public static void Preload(){
		RuntimeAnimatorController tpController, fpController;
		BattleStyleData style;
		CarryStyleData carry;
		int fpStyle, fpCarry;

		Clear();

		for(int i=0; i < AnimationLoader.GetBattleStyleCount(); i++){
			PinClips(AnimationLoader.GetBattleStyle(i).GetOverrides());
		}

		for(int i=0; i < AnimationLoader.GetCarryStyleCount(); i++){
			carry = AnimationLoader.GetCarryStyle(i);

			if(carry.IsAvailable())
				PinClips(carry.GetOverrides());
		}

		AnimationLoader.TryGetController(TP_CONTROLLER, out tpController);
		AnimationLoader.TryGetController(FP_CONTROLLER, out fpController);

		for(int i=0; i < AnimationLoader.GetBattleStyleCount(); i++){
			style = AnimationLoader.GetBattleStyle(i);

			if(style.firstPerson)
				continue;

			fpStyle = FindFirstPersonStyle(i);

			if(tpController != null)
				GetController(tpController, i, BattleStyleDeterminator.NO_CARRY);
			if(fpController != null && fpStyle != NO_STYLE)
				GetController(fpController, fpStyle, BattleStyleDeterminator.NO_CARRY);

			if(!style.AllowsCarry())
				continue;

			for(int c=0; c < AnimationLoader.GetCarryStyleCount(); c++){
				carry = AnimationLoader.GetCarryStyle(c);

				if(carry.firstPerson || !carry.IsAvailable())
					continue;

				if(tpController != null)
					GetController(tpController, i, c);

				fpCarry = GetFirstPersonCarry(c);

				if(fpController != null && fpStyle != NO_STYLE && fpCarry != BattleStyleDeterminator.NO_CARRY)
					GetController(fpController, fpStyle, fpCarry);
			}
		}
	}

	// Gets a pinned clip by its name in Resources/AnimationClips. Null if it doesn't exist
	public static AnimationClip GetClip(string name){
		AnimationClip clip;

		if(clips.TryGetValue(name, out clip))
			return clip;

		clip = Resources.Load<AnimationClip>($"{AnimationLoader.ANIMATION_CLIP_RESFOLDER}{name}");
		clips.Add(name, clip);

		return clip;
	}

	/*
	Gets the pinned clip that overrides the state of a pair, with its Animation Events applied
		The first pair with events that uses a clip gives it its events. Null if the pair doesn't override its state
	*/
	public static AnimationClip GetFinalClip(StateClipPair pair){
		if(pair.clip == "")
			return null;

		AnimationClip clip = GetClip(pair.clip);

		if(clip == null)
			throw new AnimationImportException($"[StyleAnimationCache] Failed to load clip: {pair.clip}");

		if(pair.events != null && pair.events.Count > 0 && clipsWithEvents.Add(pair.clip))
			ApplyEvents(clip, pair);

		return clip;
	}

	// Gets the override controller of a style (and carry, or NO_CARRY) on top of a base controller, building it on its first use
	public static AnimatorOverrideController GetController(RuntimeAnimatorController baseController, int styleCode, int carryCode){
		AnimatorOverrideController controller;
		(RuntimeAnimatorController, int, int) key = (baseController, styleCode, carryCode);

		if(controllers.TryGetValue(key, out controller))
			return controller;

		controller = BuildController(baseController, styleCode, carryCode);
		controllers.Add(key, controller);

		return controller;
	}

	// Length of the clip that overrides a state in a cached controller. Returns defaultValue if the state isn't overridden or the controller isn't cached
	public static float GetClipLength(RuntimeAnimatorController controller, string state, float defaultValue){
		Dictionary<string, float> lengths;
		float length;

		if(controller == null || !clipLengths.TryGetValue(controller, out lengths))
			return defaultValue;

		if(lengths.TryGetValue(state, out length))
			return length;

		return defaultValue;
	}

	// Code of the First Person version of a Third Person BattleStyle
	public static int GetFirstPersonStyle(int styleCode){
		int fpStyle = FindFirstPersonStyle(styleCode);

		if(fpStyle == NO_STYLE)
			throw new AnimationImportException($"[StyleAnimationCache] BattleStyle {AnimationLoader.GetBattleStyle(styleCode).GetName()} has no First Person version ({AnimationLoader.GetBattleStyle(styleCode).GetName()}{FIRST_PERSON_SUFFIX})");

		return fpStyle;
	}

	// Code of the available First Person version of a Third Person Carry Style, or NO_CARRY if there is none
	public static int GetFirstPersonCarry(int carryCode){
		int fpCarry;
		string fpName;

		if(carryCode == BattleStyleDeterminator.NO_CARRY)
			return BattleStyleDeterminator.NO_CARRY;

		if(firstPersonCarries.TryGetValue(carryCode, out fpCarry))
			return fpCarry;

		fpName = $"{AnimationLoader.GetCarryStyle(carryCode).GetName()}{FIRST_PERSON_SUFFIX}";
		fpCarry = BattleStyleDeterminator.NO_CARRY;

		if(AnimationLoader.ContainsCarryStyle(fpName) && AnimationLoader.GetCarryStyle(fpName).IsAvailable())
			fpCarry = AnimationLoader.GetCarryStyle(fpName).GetCode();

		firstPersonCarries.Add(carryCode, fpCarry);

		return fpCarry;
	}

	// Code of the First Person version of a BattleStyle, or NO_STYLE if there is none
	private static int FindFirstPersonStyle(int styleCode){
		int fpStyle;
		string fpName;

		if(firstPersonStyles.TryGetValue(styleCode, out fpStyle))
			return fpStyle;

		fpName = $"{AnimationLoader.GetBattleStyle(styleCode).GetName()}{FIRST_PERSON_SUFFIX}";
		fpStyle = NO_STYLE;

		if(AnimationLoader.ContainsBattleStyle(fpName))
			fpStyle = AnimationLoader.GetBattleStyle(fpName).GetCode();

		firstPersonStyles.Add(styleCode, fpStyle);

		return fpStyle;
	}

	// The style overrides are applied first and the carry overrides on top of them. All of them are applied in a single call
	private static AnimatorOverrideController BuildController(RuntimeAnimatorController baseController, int styleCode, int carryCode){
		AnimatorOverrideController controller = new AnimatorOverrideController(baseController);
		Dictionary<string, float> lengths = new Dictionary<string, float>();
		BattleStyleData style = AnimationLoader.GetBattleStyle(styleCode);

		controller.name = carryCode == BattleStyleDeterminator.NO_CARRY ? style.GetName() : $"{style.GetName()} + {AnimationLoader.GetCarryStyle(carryCode).GetName()}";

		overrideBuffer.Clear();
		overrideIndex.Clear();

		AddOverrides(style.GetOverrides(), lengths, style.GetName());

		if(carryCode != BattleStyleDeterminator.NO_CARRY)
			AddOverrides(AnimationLoader.GetCarryStyle(carryCode).GetOverrides(), lengths, AnimationLoader.GetCarryStyle(carryCode).GetName());

		controller.ApplyOverrides(overrideBuffer);
		clipLengths.Add(controller, lengths);

		overrideBuffer.Clear();
		overrideIndex.Clear();

		return controller;
	}

	// A later override of the same state replaces the earlier one
	private static void AddOverrides(StateClipPair[] pairs, Dictionary<string, float> lengths, string styleName){
		AnimationClip stateClip, finalClip;
		KeyValuePair<AnimationClip, AnimationClip> entry;
		int index;

		if(pairs == null)
			return;

		for(int i=0; i < pairs.Length; i++){
			stateClip = GetClip(pairs[i].state);

			if(stateClip == null){
				Debug.LogWarning($"[StyleAnimationCache] Style {styleName} overrides state '{pairs[i].state}', but its placeholder clip doesn't exist. Rebuild the controllers with Editor Tools/Animations/Build Controllers");
				continue;
			}

			finalClip = GetFinalClip(pairs[i]);
			entry = new KeyValuePair<AnimationClip, AnimationClip>(stateClip, finalClip);

			if(overrideIndex.TryGetValue(stateClip, out index)){
				overrideBuffer[index] = entry;
			}
			else{
				overrideIndex.Add(stateClip, overrideBuffer.Count);
				overrideBuffer.Add(entry);
			}

			if(finalClip == null)
				lengths.Remove(pairs[i].state);
			else
				lengths[pairs[i].state] = finalClip.length;
		}
	}

	private static void PinClips(StateClipPair[] pairs){
		if(pairs == null)
			return;

		for(int i=0; i < pairs.Length; i++){
			GetClip(pairs[i].state);
			GetFinalClip(pairs[i]);
		}
	}

	/*
	Adds the AnimationBehaviours of a pair to its clip as Animation Events
		Events added by a previous session are removed first: in the Editor, a clip can keep them between Play Mode sessions
		while the AnimationBehaviours they dispatch to are gone
	*/
	private static void ApplyEvents(AnimationClip clip, StateClipPair pair){
		AnimationBehaviour behaviour;

		RemoveDispatchEvents(clip);

		for(int i=0; i < pair.events.Count; i++){
			behaviour = AnimationBehaviourDeserializer.Deserialize(pair.events[i], pair.GetFirstPerson());
			behaviour.PostDeserializationSetup();
			behaviour.ApplyToClip(clip, i);
		}
	}

	private static void RemoveDispatchEvents(AnimationClip clip){
		AnimationEvent[] events = clip.events;
		AnimationEvent[] kept;
		int count = 0;

		for(int i=0; i < events.Length; i++){
			if(events[i].functionName != DISPATCH_FUNCTION)
				count++;
		}

		if(count == events.Length)
			return;

		kept = new AnimationEvent[count];
		count = 0;

		for(int i=0; i < events.Length; i++){
			if(events[i].functionName != DISPATCH_FUNCTION)
				kept[count++] = events[i];
		}

		clip.events = kept;
	}

	private static void Clear(){
		clips.Clear();
		clipsWithEvents.Clear();
		controllers.Clear();
		clipLengths.Clear();
		firstPersonStyles.Clear();
		firstPersonCarries.Clear();
	}
}
