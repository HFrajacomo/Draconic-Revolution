using System;
using UnityEngine;

/*
Settings of the ambient sounds (see AmbientSoundHandler), deserialized from Resources/Audio/AMBIENT_SOUNDS.json.
Every field is explained in the JSON file
*/
[Serializable]
public class AmbientSoundSettings{
	public AmbientSoundEntry cave = new AmbientSoundEntry();
	public AmbientSoundEntry rain = new AmbientSoundEntry();
	public AmbientSoundEntry underwater = new AmbientSoundEntry();
	public AmbientSoundEntry wind = new AmbientSoundEntry();
	public AnchorSoundEntry lava = new AnchorSoundEntry();
	public AnchorSoundEntry leaves = new AnchorSoundEntry();
	public AnchorSoundEntry seawater = new AnchorSoundEntry();
	public AnchorSoundEntry water = new AnchorSoundEntry();

	public CaveDetectionSettings caveDetection = new CaveDetectionSettings();
	public RainCoverSettings rainCover = new RainCoverSettings();
	public WindSoundSettings windBehaviour = new WindSoundSettings();
	public AnchorSoundSettings anchorBehaviour = new AnchorSoundSettings();
	public UnderwaterMufflingSettings underwaterMuffling = new UnderwaterMufflingSettings();

	// Must run after the SOUNDS_LIST is loaded
	public void Validate(){
		this.cave.Validate("cave");
		this.rain.Validate("rain");
		this.underwater.Validate("underwater");
		this.wind.Validate("wind");
		this.lava.Validate("lava");
		this.leaves.Validate("leaves");
		this.seawater.Validate("seawater");
		this.water.Validate("water");
		this.caveDetection.Validate();
		this.rainCover.Validate();
		this.windBehaviour.Validate();
		this.anchorBehaviour.Validate();
		this.underwaterMuffling.Validate();
	}
}

// One ambient loop
[Serializable]
public class AmbientSoundEntry{
	public string sound = "";
	public float volume = 1f;
	public float fadeInSeconds = 2f;
	public float fadeOutSeconds = 2f;
	public float loopOverlapSeconds = 2f;

	public bool HasSound(){return this.sound != "";}

	public virtual void Validate(string section){
		AudioUsecase type;

		if(this.sound == null)
			this.sound = "";

		if(this.sound != "" && !AudioLoader.IsSound(this.sound)){
			Debug.LogError($"[AMBIENT_SOUNDS] {section} uses the unknown sound {this.sound}, so it will be silent");
			this.sound = "";
		}

		if(this.sound != ""){
			type = AudioLoader.GetSound(this.sound).GetUsecaseType();

			if(type != AudioUsecase.AMBIENCE_CLIP && type != AudioUsecase.AMBIENCE_3D){
				Debug.LogError($"[AMBIENT_SOUNDS] {section} uses {this.sound}, which isn't an AMBIENCE_CLIP or AMBIENCE_3D, so it will be silent");
				this.sound = "";
			}
		}

		this.volume = Mathf.Clamp(this.volume, 0f, VoxelSoundProfile.MAX_VOLUME);
		this.fadeInSeconds = Mathf.Max(this.fadeInSeconds, 0.01f);
		this.fadeOutSeconds = Mathf.Max(this.fadeOutSeconds, 0.01f);
		this.loopOverlapSeconds = Mathf.Max(this.loopOverlapSeconds, 0.05f);
	}
}

// One ambient loop heard near many voxels of some Anchors (see AnchorHandler). The AmbientSoundHandler checks the Anchor names
[Serializable]
public class AnchorSoundEntry : AmbientSoundEntry{
	public string[] anchors = new string[0];
	public float minAmount = 200f;
	public float fullAmount = 400f;

	public override void Validate(string section){
		base.Validate(section);

		if(this.anchors == null)
			this.anchors = new string[0];

		this.minAmount = Mathf.Max(this.minAmount, 1f);
		this.fullAmount = Mathf.Max(this.fullAmount, 1f);
	}
}

[Serializable]
public class CaveDetectionSettings{
	public float enclosedOpenness = 0.05f;
	public float openOpenness = 0.35f;
	public float darkLight = 4f;
	public float brightLight = 12f;
	public float minNaturalShare = 0.6f;
	public float fullNaturalShare = 0.85f;
	public string[] naturalBlocks = new string[0];

	public void Validate(){
		this.enclosedOpenness = Mathf.Clamp01(this.enclosedOpenness);
		this.openOpenness = Mathf.Max(this.openOpenness, this.enclosedOpenness + 0.01f);
		this.brightLight = Mathf.Max(this.brightLight, this.darkLight + 1f);
		this.minNaturalShare = Mathf.Clamp01(this.minNaturalShare);
		this.fullNaturalShare = Mathf.Max(this.fullNaturalShare, this.minNaturalShare + 0.01f);

		if(this.naturalBlocks == null)
			this.naturalBlocks = new string[0];
	}
}

[Serializable]
public class RainCoverSettings{
	public float maxDistance = 24f;
	public float muffleDistance = 4f;
	public float muffledCutoff = 1200f;
	public int searchRadius = 8;

	public void Validate(){
		this.maxDistance = Mathf.Max(this.maxDistance, 1f);
		this.muffleDistance = Mathf.Max(this.muffleDistance, 0.1f);
		this.muffledCutoff = Mathf.Clamp(this.muffledCutoff, 10f, AmbientSoundChannel.OPEN_CUTOFF);
		this.searchRadius = Mathf.Max(this.searchRadius, 1);
	}
}

[Serializable]
public class WindSoundSettings{
	public float calmVolume = 0.1f;
	public float calmPitch = 0.9f;
	public float strongPitch = 1.1f;
	public float spread = 120f;

	public void Validate(){
		this.calmVolume = Mathf.Clamp01(this.calmVolume);
		this.calmPitch = Mathf.Clamp(this.calmPitch, 0.1f, 3f);
		this.strongPitch = Mathf.Clamp(this.strongPitch, 0.1f, 3f);
		this.spread = Mathf.Clamp(this.spread, 0f, 180f);
	}
}

[Serializable]
public class AnchorSoundSettings{
	public string[] oceanBiomes = new string[0];
	public float keepShare = 0.8f;
	public float narrowSpread = 40f;
	public float wideSpread = 180f;
	public float narrowOneSidedness = 0.6f;
	public float leavesCalmVolume = 0.35f;

	public void Validate(){
		if(this.oceanBiomes == null)
			this.oceanBiomes = new string[0];

		this.keepShare = Mathf.Clamp01(this.keepShare);
		this.narrowSpread = Mathf.Clamp(this.narrowSpread, 0f, 180f);
		this.wideSpread = Mathf.Clamp(this.wideSpread, 0f, 180f);
		this.narrowOneSidedness = Mathf.Clamp(this.narrowOneSidedness, 0.01f, 1f);
		this.leavesCalmVolume = Mathf.Clamp01(this.leavesCalmVolume);
	}
}

[Serializable]
public class UnderwaterMufflingSettings{
	public float volume = 0.15f;
	public float cutoff = 500f;

	public void Validate(){
		this.volume = Mathf.Clamp01(this.volume);
		this.cutoff = Mathf.Clamp(this.cutoff, 10f, AmbientSoundChannel.OPEN_CUTOFF);
	}
}
