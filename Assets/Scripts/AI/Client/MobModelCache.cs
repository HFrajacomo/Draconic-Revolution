using System.Collections.Generic;
using UnityEngine;

/*
Client only. Builds the GameObjects of MOBs from the model of their EntityDefinition (ModelDescriptor)
	Each definition is a MobKind, built the first time one of its MOBs appears: its FBX, one material shared by every MOB of the kind,
	its AnimatorController and the hashes of its stances' animator states
	Material: a copy of the model's template material (MonsterModels/MonsterMask) with the definition's mask, face strip and colors
		A transparent model (isTransparent) copies the template's transparent variant (MonsterMaskTransparent) instead, as solid as its mask's alpha
	The model is a child of an empty root that carries the position and yaw, so the FBX keeps its own import rotation. Its scale is the descriptor's
	Each MOB gets a MobVisual that animates it and shows its face
*/
public class MobModelCache{
	private Material fallbackTemplate;
	private Dictionary<ushort, MobKind> kinds = new Dictionary<ushort, MobKind>();
	private HashSet<ushort> failed = new HashSet<ushort>();
	private List<Renderer> cachedRenderers = new List<Renderer>();

	private static readonly int FACE_TEXTURE = Shader.PropertyToID("_FaceTexture");
	private static readonly int FACE_RECT = Shader.PropertyToID("_FaceRect");
	private static readonly int FACE_FRAMES = Shader.PropertyToID("_FaceFrames");
	private static readonly int EYE_COLOR = Shader.PropertyToID("_EyeColor");
	private static readonly int HAIR_COLOR = Shader.PropertyToID("_HairColor");


	// characterMaskTemplate is used by models without a material of their own
	public MobModelCache(Material characterMaskTemplate){
		this.fallbackTemplate = characterMaskTemplate;
	}

	// Creates the object of a MOB, or returns null if its definition has no usable model
	public MobVisual Instantiate(ushort definitionID, ulong code, Vector3 pos, float yaw){
		EntityDefinition definition;
		MobKind kind;
		GameObject root, instance;
		Animator animator;

		if(definitionID >= EntityLoader.Count())
			return null;

		definition = EntityLoader.GetDefinition(definitionID);
		kind = GetKind(definition);

		if(kind == null)
			return null;

		root = new GameObject(definition.name + "_" + code);
		root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));

		instance = GameObject.Instantiate(kind.model, root.transform, false);
		instance.transform.localScale = kind.model.transform.localScale * definition.model.scale;

		instance.GetComponentsInChildren<Renderer>(true, this.cachedRenderers);

		if(kind.material != null){
			foreach(Renderer rend in this.cachedRenderers){
				Material[] shared = rend.sharedMaterials;

				for(int i=0; i < shared.Length; i++)
					shared[i] = kind.material;

				rend.sharedMaterials = shared;
			}
		}

		animator = instance.GetComponentInChildren<Animator>();

		if(animator == null && kind.HasAnimation())
			animator = instance.AddComponent<Animator>();
		if(animator != null && !kind.HasAnimation())
			animator.runtimeAnimatorController = null;

		return new MobVisual(root, code, kind, animator, this.cachedRenderers.ToArray());
	}

	private MobKind GetKind(EntityDefinition definition){
		MobKind kind;
		GameObject model;

		if(this.kinds.TryGetValue(definition.id, out kind))
			return kind;
		if(this.failed.Contains(definition.id))
			return null;

		if(!definition.hasModel){
			Debug.LogWarning("[MobModelCache] Entity " + definition.name + " has no model and can't be shown");
			this.failed.Add(definition.id);
			return null;
		}

		model = Resources.Load<GameObject>(definition.model.modelPath);

		if(model == null){
			Debug.LogError("[MobModelCache] Entity " + definition.name + ": model " + definition.model.modelPath + " wasn't found in Resources");
			this.failed.Add(definition.id);
			return null;
		}

		kind = new MobKind(definition, model);
		kind.material = CreateMaterial(definition, kind);
		LoadController(definition, kind);

		this.kinds.Add(definition.id, kind);
		return kind;
	}

	// Null keeps the materials imported with the FBX
	private Material CreateMaterial(EntityDefinition definition, MobKind kind){
		ModelDescriptor model = definition.model;
		Material template = this.fallbackTemplate;
		Material material;
		Texture2D mask, face;

		if(!string.IsNullOrEmpty(model.material)){
			template = Resources.Load<Material>(model.material);

			if(template == null){
				Debug.LogError("[MobModelCache] Entity " + definition.name + ": material " + model.material + " wasn't found in Resources");
				return null;
			}

			if(model.isTransparent){
				Material transparentTemplate = Resources.Load<Material>(model.material + ModelDescriptor.TRANSPARENT_SUFFIX);

				if(transparentTemplate == null)
					Debug.LogError("[MobModelCache] Entity " + definition.name + " is transparent, but material " + model.material + ModelDescriptor.TRANSPARENT_SUFFIX + " wasn't found in Resources. It's drawn opaque");
				else
					template = transparentTemplate;
			}
		}

		if(string.IsNullOrEmpty(model.maskTexture) || template == null)
			return null;

		mask = Resources.Load<Texture2D>(model.maskTexture);

		if(mask == null){
			Debug.LogError("[MobModelCache] Entity " + definition.name + ": mask texture " + model.maskTexture + " wasn't found in Resources");
			return null;
		}

		// The template decides whether back faces are drawn, like the rest of its surface settings
		material = CharacterMaterialUtils.CreateMaskMaterial(template, mask, model.skin, model.primary, model.secondary, CharacterMaterialUtils.IsDoubleSided(template));
		material.name = definition.name;

		if(!model.hasFace || !material.HasProperty(FACE_TEXTURE))
			return material;

		face = Resources.Load<Texture2D>(model.faceTexture);

		if(face == null){
			Debug.LogError("[MobModelCache] Entity " + definition.name + ": face texture " + model.faceTexture + " wasn't found in Resources");
			return material;
		}

		// Square frames side by side. The rect is in mask pixels from the top left; UVs start at the bottom left
		kind.faceFrames = Mathf.Max(1, face.width / Mathf.Max(1, face.height));
		material.SetTexture(FACE_TEXTURE, face);
		material.SetFloat(FACE_FRAMES, kind.faceFrames);
		material.SetVector(FACE_RECT, new Vector4(
			(float)model.faceRect.x / mask.width,
			1f - (float)(model.faceRect.y + model.faceRect.size) / mask.height,
			(float)model.faceRect.size / mask.width,
			(float)model.faceRect.size / mask.height));
		material.SetColor(EYE_COLOR, model.eyes);
		material.SetColor(HAIR_COLOR, model.hair);

		return material;
	}

	private void LoadController(EntityDefinition definition, MobKind kind){
		ModelDescriptor model = definition.model;
		RuntimeAnimatorController controller;

		if(!model.hasAnimator)
			return;

		if(!AnimationLoader.TryGetController(model.animatorController, out controller)){
			Debug.LogError("[MobModelCache] Entity " + definition.name + ": AnimatorController " + model.animatorController + " wasn't built. Run Editor Tools/Animations/Build Controllers. It stands still until then");
			return;
		}

		kind.controller = controller;
		kind.idleHash = new int[model.stances.Length];
		kind.moveHash = new int[model.stances.Length];
		kind.airHash = new int[model.stances.Length];

		for(int i=0; i < model.stances.Length; i++){
			kind.idleHash[i] = Animator.StringToHash(model.stances[i].idle);
			kind.moveHash[i] = Animator.StringToHash(model.stances[i].move);
			kind.airHash[i] = string.IsNullOrEmpty(model.stances[i].air) ? 0 : Animator.StringToHash(model.stances[i].air);
		}

		kind.deathHash = string.IsNullOrEmpty(model.deathAnimation) ? 0 : Animator.StringToHash(model.deathAnimation);
		kind.fallenHash = string.IsNullOrEmpty(model.fallenAnimation) ? 0 : Animator.StringToHash(model.fallenAnimation);

		LoadTrails(definition, kind);

		kind.swingHash = new int[model.swingSounds.Length];

		for(int i=0; i < model.swingSounds.Length; i++)
			kind.swingHash[i] = Animator.StringToHash(model.swingSounds[i].state);
	}

	// Animator state and bone path of each slash trail. A trail whose anchor the animation set doesn't have is never drawn (path null)
	private void LoadTrails(EntityDefinition definition, MobKind kind){
		SlashTrailDef[] trails = definition.model.trails;
		BoneAnchorPoint[] anchors = AnimationLoader.ContainsAnchor(definition.model.animatorController) ? AnimationLoader.GetAnchorMapping(definition.model.animatorController) : null;

		kind.trailHash = new int[trails.Length];
		kind.trailBonePath = new string[trails.Length];

		for(int i=0; i < trails.Length; i++){
			kind.trailHash[i] = Animator.StringToHash(trails[i].state);

			if(anchors != null){
				foreach(BoneAnchorPoint anchor in anchors){
					if(anchor.GetAnchorType() == trails[i].anchorType)
						kind.trailBonePath[i] = anchor.bonePath;
				}
			}

			if(kind.trailBonePath[i] == null)
				Debug.LogError("[MobModelCache] Entity " + definition.name + ": trail " + i + " follows anchor " + trails[i].anchor + ", which " + definition.model.animatorController + "/anchors.json doesn't have. It isn't drawn");
		}
	}

	// What every MOB of a definition shares
	public class MobKind{
		public readonly EntityDefinition definition;
		public readonly GameObject model;
		public Material material;
		public RuntimeAnimatorController controller;
		// Animator state hashes of each stance. 0 = no air state
		public int[] idleHash;
		public int[] moveHash;
		public int[] airHash;
		// Animator states of its death (played once) and of lying dead (held). 0 = none: it keeps its last pose
		public int deathHash;
		public int fallenHash;
		// Frames of the face strip. 0 = no face
		public int faceFrames;
		// Animator state hash and bone (path under the animator) of each of the model's slash trails. Path null: not drawn
		public int[] trailHash = new int[0];
		public string[] trailBonePath = new string[0];
		// Animator state hash of each of the model's swing sounds
		public int[] swingHash = new int[0];

		private bool statesChecked;
		private bool statesValid;

		public MobKind(EntityDefinition definition, GameObject model){
			this.definition = definition;
			this.model = model;
		}

		public bool HasAnimation(){
			return this.controller != null;
		}

		// Checked once, on the first animator that plays: every state named by a stance must exist in the controller
		public bool CheckStates(Animator animator){
			if(this.statesChecked)
				return this.statesValid;

			this.statesChecked = true;
			this.statesValid = true;

			for(int i=0; i < this.idleHash.Length; i++){
				StanceDef stance = this.definition.model.stances[i];

				if(!animator.HasState(0, this.idleHash[i]) || !animator.HasState(0, this.moveHash[i]) || (this.airHash[i] != 0 && !animator.HasState(0, this.airHash[i]))){
					Debug.LogError("[MobModelCache] Entity " + this.definition.name + ": stance " + stance.name + " names an animator state that " + this.definition.model.animatorController + " doesn't have. Its MOBs stand still");
					this.statesValid = false;
				}
			}

			// A missing death state only freezes the dead in their last pose
			if((this.deathHash != 0 && !animator.HasState(0, this.deathHash)) || (this.fallenHash != 0 && !animator.HasState(0, this.fallenHash))){
				Debug.LogWarning("[MobModelCache] Entity " + this.definition.name + ": deathAnimation or fallenAnimation names an animator state that " + this.definition.model.animatorController + " doesn't have. Its dead keep their last pose");
				this.deathHash = 0;
				this.fallenHash = 0;
			}

			return this.statesValid;
		}
	}
}
