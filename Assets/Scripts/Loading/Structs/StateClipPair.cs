using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public struct StateClipPair{
	public string state;
	public string clip;
	public List<AnimationEventData> events;
	private bool firstPerson;

	// Clips are pinned by StyleAnimationCache, which also applies the events of the final clip once
	public AnimationClip FetchStateClip(){return StyleAnimationCache.GetClip(this.state);}
	public AnimationClip FetchFinalClip(){return StyleAnimationCache.GetFinalClip(this);}

	public void SetFirstPerson(bool firstPerson){this.firstPerson = firstPerson;}
	public bool GetFirstPerson(){return this.firstPerson;}

	public override string ToString(){
		return "{" + this.state.ToString() + ": " + this.clip.ToString() + "}";
	}
}