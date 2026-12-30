using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations.Rigging;

/*
Turns the spine and the head of a character toward where it looks (its Eye Tracker), on top of its animations. The bones are in rigs.json
	State: each rig only works in its active_states ("normal" while alive, "dead" while the body falls and lies). When the state changes, the
		RigBuilder is built again with only the rigs of the new state, or stays disabled if there are none
	The weights of the constraints are never used for this: the Animator can write their old value back every frame, so a rig
		turned off by its weight keeps working
	Fade: the bones of the rigs that stopped go from where they were to where the animations put them in FADE_SECONDS, so the head doesn't snap
*/
public class ProceduralAnimationRigController {
	public static readonly string NORMAL_STATE = "normal";
	public static readonly string DEAD_STATE = "dead";
	private static readonly float FADE_SECONDS = 0.25f;

	private string controllerName;
	private string currentState = NORMAL_STATE;
	// Bones of the rigs that stopped, with the rotations they had, and how much of the fade is left (seconds)
	private List<Transform> fadingBones = new List<Transform>();
	private List<Quaternion> fadingRotations = new List<Quaternion>();
	private float fadeLeft = 0f;
	private GameObject parent;
	private GameObject animatorParent;
	private Transform eyeTracker;
	private Transform armature;
	private GameObject proceduralRig;
	private RigBuilder rigBuilder;
	private MultiAimData[] multiAimData;
	private List<MultiAimConstraint> multiAimConstraints;
	private GameObject camera;

	private static Transform parentEyeTrackers;

	public ProceduralAnimationRigController(GameObject characterObject, GameObject animatorParent, string controllerName){
		this.parent = characterObject;
		this.animatorParent = animatorParent;
		this.controllerName = controllerName;
		this.multiAimConstraints = new List<MultiAimConstraint>();

		Transform cam = this.parent.transform.parent.Find("Camera");

		if(cam == null)
			this.camera = this.parent.transform.parent.gameObject;
		else
			this.camera = cam.gameObject;
		
		this.armature = this.animatorParent.transform.Find(AnimationLoader.GetArmatureName(controllerName));

		if(parentEyeTrackers == null){
			parentEyeTrackers = GameObject.Find("EyeTrackers").transform;
		}

		GenerateEyeTrackerObject();
	}

	public void Delete(){
		GameObject.Destroy(this.eyeTracker.gameObject);
	}

	public GameObject GetEyeTracker(){return this.eyeTracker.gameObject;}
	public GameObject GetCamera(){return this.camera;}

	public void ChangeState(string state){
		bool active, wasActive;
		bool changed = false;
		bool anyActive = false;

		if(this.currentState == state)
			return;

		this.currentState = state;
		this.fadingBones.Clear();
		this.fadingRotations.Clear();
		this.fadeLeft = 0f;

		for(int i=0; i < this.multiAimConstraints.Count; i++){
			active = this.multiAimData[i].HasState(state);
			wasActive = this.multiAimConstraints[i].gameObject.activeSelf;
			anyActive |= active;

			if(active == wasActive)
				continue;

			if(wasActive){
				Transform bone = this.multiAimConstraints[i].data.constrainedObject;

				this.fadingBones.Add(bone);
				this.fadingRotations.Add(bone.localRotation);
				this.fadeLeft = FADE_SECONDS;
			}

			// Only constraints of active objects are built
			this.multiAimConstraints[i].gameObject.SetActive(active);
			changed = true;
		}

		if(!changed)
			return;

		this.rigBuilder.enabled = false;

		if(anyActive)
			TurnOn();
	}

	// Fades the bones of the rigs that stopped. Called every LateUpdate, after the Animator moved the bones
	public void LateUpdate(float deltaTime){
		if(this.fadeLeft <= 0f)
			return;

		this.fadeLeft -= deltaTime;

		if(this.fadeLeft <= 0f)
			return;

		for(int i=0; i < this.fadingBones.Count; i++){
			this.fadingBones[i].localRotation = Quaternion.Slerp(this.fadingBones[i].localRotation, this.fadingRotations[i], this.fadeLeft / FADE_SECONDS);
		}
	}

	// Enabling the RigBuilder builds its jobs again, which can reset the Animator's parameters, so they're put back
	private void TurnOn(){
		Animator animator = this.animatorParent.GetComponent<Animator>();
		AnimatorControllerParameter[] parameters = animator.parameters;
		float[] values = new float[parameters.Length];

		for(int i=0; i < parameters.Length; i++){
			if(parameters[i].type == AnimatorControllerParameterType.Float)
				values[i] = animator.GetFloat(parameters[i].nameHash);
			else if(parameters[i].type == AnimatorControllerParameterType.Int)
				values[i] = animator.GetInteger(parameters[i].nameHash);
			else if(parameters[i].type == AnimatorControllerParameterType.Bool)
				values[i] = animator.GetBool(parameters[i].nameHash) ? 1f : 0f;
		}

		this.rigBuilder.enabled = true;

		for(int i=0; i < parameters.Length; i++){
			if(parameters[i].type == AnimatorControllerParameterType.Float)
				animator.SetFloat(parameters[i].nameHash, values[i]);
			else if(parameters[i].type == AnimatorControllerParameterType.Int)
				animator.SetInteger(parameters[i].nameHash, (int)values[i]);
			else if(parameters[i].type == AnimatorControllerParameterType.Bool)
				animator.SetBool(parameters[i].nameHash, values[i] > 0.5f);
		}
	}

	public void AssignHeadTrackingSource(Transform t){
		WeightedTransformArray wta;
		MultiAimConstraintData data;

		for(int i=0; i < this.multiAimData.Length; i++){
			if(this.multiAimData[i].intensity == 0)
				continue;

			data = this.multiAimConstraints[i].data;
			wta = new WeightedTransformArray();

			wta.Add(new WeightedTransform(this.eyeTracker, 1 - this.multiAimData[i].intensity));
			wta.Add(new WeightedTransform(t, this.multiAimData[i].intensity));
			data.sourceObjects = wta;
			this.multiAimConstraints[i].data = data;
		}

		this.rigBuilder.Build();
	}

	public void Build(){
		if(!AnimationLoader.ContainsRig(this.controllerName))
			return;

		MultiAimConstraint current;
		Rig rig;

		this.proceduralRig = new GameObject();
		this.proceduralRig.name = "Procedural Rig";
		this.proceduralRig.transform.parent = this.animatorParent.transform;
		rig = this.proceduralRig.AddComponent<Rig>();
		this.rigBuilder = this.animatorParent.AddComponent<RigBuilder>();
		this.multiAimData = AnimationLoader.GetRig(this.controllerName);

		for(int i=0; i < this.multiAimData.Length; i++){
			GameObject go = new GameObject();
			go.name = multiAimData[i].rig_name;
			go.transform.parent = this.proceduralRig.transform;
			current = multiAimData[i].BuildConstraint(this.armature, go, this.eyeTracker);
			this.multiAimConstraints.Add(current);
		}

		this.rigBuilder.layers.Add(new RigLayer(rig));
		this.rigBuilder.Build();
	}

	private void GenerateEyeTrackerObject(){
		GameObject go = new GameObject();

		go.name = "Eye Tracker";
		go.transform.parent = parentEyeTrackers;
		go.transform.localPosition = new Vector3(0,0,10);
		go.AddComponent<CameraViewTarget>().SetCamera(this.camera.transform);

		this.eyeTracker = go.transform;
	}
}
