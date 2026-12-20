#if UNITY_EDITOR

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;

/*
A state of an animation set (states.json)
	Without clip, the state plays an empty placeholder clip named after it, replaced at runtime by override controllers (players' battle styles)
	With clip, the state plays that take of the set's FBX directly (its name without the armature, like "Goblin Idle"). Monster sets use it,
	since their states are played by name from code and never overridden
*/
[Serializable]
public class AnimationStateSettings {
	public string name;
	public string layer;
	public bool isBlendTree;
	public bool isDefaultState;
	public BlendTreeSettings blendTree;
	public string clip;

	public AnimatorState Build(AnimatorController animatorController, Dictionary<string, Motion> animations, string animationsClipPath, Dictionary<string, Motion> takes){
		AnimatorState state = new AnimatorState();
		AnimationClip clip = new AnimationClip();

		state.name = this.name;
		clip.name = this.name;

		if(!string.IsNullOrEmpty(this.clip)){
			if(takes != null && takes.ContainsKey(this.clip)){
				state.motion = takes[this.clip];
				return state;
			}

			Debug.LogError($"[AnimationStateSettings] State {this.name} of {animatorController.name} plays the take {this.clip}, which isn't in the FBX or isn't listed in the set's animations. It plays an empty clip");
		}

		if(this.isBlendTree){
			AnimationClip clipB = new AnimationClip();

			clip.name = $"{state.name}_A";
			clipB.name = $"{state.name}_B";

			if(!animations.ContainsKey($"{state.name}_A")){
				animations.Add($"{state.name}_A", clip);
				AssetDatabase.CreateAsset(clip, $"{animationsClipPath}{state.name}_A.anim");
			}

			if(!animations.ContainsKey($"{state.name}_B")){
				animations.Add($"{state.name}_B", clipB);
				AssetDatabase.CreateAsset(clipB, $"{animationsClipPath}{state.name}_B.anim");
			}

			BlendTree bt = this.blendTree.Build(this.name, animations);
			state.motion = bt;

			AnimatorControllerParameter acp = this.blendTree.blendParameter.Build();

			if(!CheckControllerHasParameter(acp.name, animatorController)){
				animatorController.AddParameter(acp);
			}

			AssetDatabase.AddObjectToAsset(bt, animatorController);
		}
		else{
			if(!animations.ContainsKey(state.name)){
				animations.Add(state.name, clip);
				AssetDatabase.CreateAsset(clip, $"{animationsClipPath}{state.name}.anim");
			}

			state.motion = animations[state.name];
		}

		return state;
	}

	public void PostDeserializationSetup(){
		if(this.layer == "")
			this.layer = "Base Layer";

		if(this.isBlendTree)
			this.blendTree.PostDeserializationSetup();
	}

	private bool CheckControllerHasParameter(string name, AnimatorController controller){
		for(int i=0; i < controller.parameters.Length; i++){
			if(controller.parameters[i].name == name){
				return true;
			}
		}
		return false;
	}
}

#endif