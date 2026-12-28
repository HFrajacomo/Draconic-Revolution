using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations.Rigging;

/*
Character preview of the Character Creation menu, standing on the menu's stage with the size it has in game (see MenuStageHandler)
	Every part is its own SkinnedMeshRenderer with its own material: the part's texture coloured by CharacterMask
	(R = skin, G = primary, B = secondary), or the Face material for the face. The menu only hands colours to this class
*/
public class CharacterBuilderMenu{
	private GameObject parent;
	private Animator animator;
	private Dictionary<ModelType, GameObject> bodyParts;
	private Dictionary<ModelType, string> bodyPartName;
	private Dictionary<ModelType, Material> partMaterials;
	private List<GameObject> essentialParts;
	private List<Material> essentialMaterials;
	private Material addonMaterial;
	private GameObject armature;
	private Transform rootBone;
	private BoneRenderer boneRenderer;
	private RaceSettings raceSettings;
	private Material maskTemplate;
	private Material faceTemplate;
	private bool isMale;

	// Colours
	private Color skinColor = Color.white;
	private Dictionary<ModelType, Color> primaryColors = new Dictionary<ModelType, Color>();
	private Dictionary<ModelType, Color> secondaryColors = new Dictionary<ModelType, Color>();

	// Hairline
	private HairlinePlane hairlinePlane = new HairlinePlane(Vector3.zero, Vector3.zero, false);

	// Settings
	private static readonly string ARMATURE_NAME = "CharacterArmature";
	private static readonly Vector3 POS_1 = Vector3.zero;
	private static readonly Vector3 ROT_1 = new Vector3(270, 180, 20);
	private static readonly Vector3 SCL_1 = new Vector3(100,100,100);
	// Parts that are always there, in the order they are added
	private static readonly string[] ESSENTIALS = new string[]{"Base_Head"}; // The hands are part of the torso (the CLOTHES slot)

	public CharacterBuilderMenu(GameObject par, RuntimeAnimatorController animations, Race race, Material maskMaterial, Material faceMaterial, bool isMale=true){
		this.raceSettings = RaceManager.GetHuman();

		this.parent = par;
		this.animator = par.GetComponent<Animator>();
		this.animator.runtimeAnimatorController = animations;
		this.bodyParts = new Dictionary<ModelType, GameObject>();
		this.bodyPartName = new Dictionary<ModelType, string>();
		this.partMaterials = new Dictionary<ModelType, Material>();
		this.essentialParts = new List<GameObject>();
		this.essentialMaterials = new List<Material>();
		this.armature = ModelHandler.GetArmature();
		this.armature.transform.SetParent(this.parent.transform);
		this.maskTemplate = maskMaterial;
		this.faceTemplate = faceMaterial;
		this.isMale = isMale;

		this.armature.name = ARMATURE_NAME;

		this.parent.transform.localScale = this.raceSettings.scaling * Constants.PLAYER_MODEL_SCALING_FACTOR;

		FixArmature();
		PutAddon(race, isMale);
		AddEssentials(isMale);
		SetIdleStyle();
	}

	public GameObject Get(ModelType type){
		return this.bodyParts[type];
	}

	// The ModelInfo of the part shown in a slot, or false if the slot is empty
	public bool TryGetPartInfo(ModelType type, out ModelInfo info){
		info = default(ModelInfo);

		if(!this.bodyPartName.ContainsKey(type))
			return false;

		info = ModelHandler.GetModelInfo(type, this.bodyPartName[type]);
		return true;
	}

	public void ChangeRace(Race race, bool isMale){
		this.raceSettings = RaceManager.GetSettings(race);
		this.isMale = isMale;

		GameObject.DestroyImmediate(this.armature);

		this.armature = ModelHandler.GetArmature();

		this.armature.name = ARMATURE_NAME;

		this.armature.transform.SetParent(this.parent.transform);

		FixArmature();
		PutAddon(race, isMale);
		AddEssentials(isMale);
		ReloadModel();

		this.animator.Rebind();
	}

	public void ChangeGender(Race race, bool isMale){
		this.isMale = isMale;
		PutAddon(race, isMale);
		AddEssentials(isMale);
		StartIdleAnimation();
	}

	/*
	Shows a model in its slot, replacing the one there, and returns its object
		A model without a mesh (like "<No Hat>") gets an empty object, so every slot always has one
	*/
	public GameObject Add(ModelType type, string name){
		GameObject obj = ModelHandler.GetModelObject(type, name);

		if(this.bodyParts.ContainsKey(type)){
			Discard(this.bodyParts[type]);
		}

		this.bodyPartName[type] = name;
		this.partMaterials.Remove(type);

		if(obj == null){
			obj = new GameObject();
			this.bodyParts[type] = obj;
			obj.transform.SetParent(this.parent.transform);
			obj.transform.localPosition = Vector3.zero;
			obj.transform.localScale = Vector3.one;
			obj.transform.localRotation = Quaternion.Euler(-90, 0, 0);

			if(type == ModelType.HEADGEAR){
				this.hairlinePlane.valid = false;
				RefreshHairlineApply();
				RefreshHairVisibility();
			}

			return obj;
		}

		SkinnedMeshRenderer current = AttachToArmature(obj);
		this.bodyParts[type] = obj;

		// Handling hat mesh and saving of the hairline plane
		if(type == ModelType.HEADGEAR){
			List<Vector3> planeVerts = GetVerticesForSubmesh(current.sharedMesh, current.sharedMesh.subMeshCount-1);
			Vector3 normal = GetFirstNormalInSubmesh(current.sharedMesh, current.sharedMesh.subMeshCount-1);

			if(planeVerts.Count < 4){
				this.hairlinePlane.valid = false;
			}
			else{
				this.hairlinePlane = new HairlinePlane(planeVerts[0], planeVerts[1], planeVerts[2], planeVerts[3], normal);
				current.sharedMesh.subMeshCount = current.sharedMesh.subMeshCount - 1;
			}
		}

		this.partMaterials[type] = CreatePartMaterial(type, name, obj);
		SetMaterial(current, this.partMaterials[type]);

		if(type == ModelType.HEADGEAR){
			RefreshHairlineApply();
			RefreshHairVisibility();
		}

		// Hide hair options
		if(type == ModelType.HAIR){
			if(this.bodyParts.ContainsKey(ModelType.HEADGEAR)){
				char hatSKCode = ModelHandler.GetHatCover(ModelType.HEADGEAR, this.bodyPartName[ModelType.HEADGEAR]);

				if(hatSKCode == 'N'){ // If covers hair
					obj.SetActive(true);
					ProcessHairMesh(current);
				}
				else{
					obj.SetActive(false);
				}
			}
		}

		StartIdleAnimation();
		return obj;
	}

	// Colours of a slot's model: G of its texture takes primary, B takes secondary.
	// The face is drawn by the Face shader: blue takes its primary (the eye colour), green its secondary, and red = blue the hair's primary
	public void SetPartColors(ModelType type, Color primary, Color secondary){
		Material mat;

		this.primaryColors[type] = primary;
		this.secondaryColors[type] = secondary;

		if(type == ModelType.HAIR && this.partMaterials.TryGetValue(ModelType.FACE, out mat))
			mat.SetColor("_HairColor", primary);

		if(!this.partMaterials.TryGetValue(type, out mat))
			return;

		if(type == ModelType.FACE){
			mat.SetColor("_Color", primary);
			mat.SetColor("_SecondaryColor", secondary);
		}
		else
			CharacterMaterialUtils.SetMaskColors(mat, this.skinColor, primary, secondary);
	}

	// Skin colour of every part. The head is all skin, and the race addon keeps its fixed colours (the Dragonling horns)
	public void SetSkinColor(Color skin){
		this.skinColor = skin;

		foreach(KeyValuePair<ModelType, Material> pair in this.partMaterials){
			if(pair.Key == ModelType.FACE)
				pair.Value.SetColor("_SkinColor", skin);
			else
				CharacterMaterialUtils.SetSkinColor(pair.Value, skin);
		}

		foreach(Material mat in this.essentialMaterials){
			CharacterMaterialUtils.SetMaskColors(mat, skin, skin, skin);
		}

		if(this.bodyPartName.ContainsKey(ModelType.ADDON)){
			Color primary, secondary;
			ModelHandler.GetBodyPartColors(ModelType.ADDON, this.bodyPartName[ModelType.ADDON], skin, out primary, out secondary);
			CharacterMaterialUtils.SetMaskColors(this.addonMaterial, skin, primary, secondary);
		}
	}

	private Material CreatePartMaterial(ModelType type, string name, GameObject obj){
		Color primary = this.primaryColors.ContainsKey(type) ? this.primaryColors[type] : Color.white;
		Color secondary = this.secondaryColors.ContainsKey(type) ? this.secondaryColors[type] : Color.white;
		bool doubleSided = ModelHandler.IsDoubleSided(type, name);

		if(type != ModelType.FACE)
			return CharacterMaterialUtils.CreateMaskMaterial(this.maskTemplate, ModelHandler.GetTexture(type, name), this.skinColor, primary, secondary, doubleSided);

		// Faces are drawn by the Face shader with their strip of expressions
		Material mat = Material.Instantiate(this.faceTemplate);
		mat.SetTexture("_FaceTexture", ModelHandler.GetFaceTextureArray(name));
		mat.SetTexture("_DragonScales", ModelHandler.GetDragonlingScales());
		mat.SetColor("_SkinColor", this.skinColor);
		mat.SetColor("_Color", primary);
		mat.SetColor("_SecondaryColor", secondary);
		mat.SetColor("_HairColor", this.primaryColors.ContainsKey(ModelType.HAIR) ? this.primaryColors[ModelType.HAIR] : Color.white);
		mat.SetFloat("_Dragonling", 0f); // No Dragonling face for the current character models yet
		CharacterMaterialUtils.SetDoubleSided(mat, doubleSided);

		obj.AddComponent<FaceExpressionAnimator>().SetMaterial(mat);
		return mat;
	}

	// Destroys a part with the mesh and the material that were made for it, which nothing else uses
	private static void Discard(GameObject part){
		SkinnedMeshRenderer renderer = part.GetComponent<SkinnedMeshRenderer>();
		Mesh mesh = null;
		Material material = null;

		if(renderer != null){
			mesh = renderer.sharedMesh;
			material = renderer.sharedMaterial;
		}

		GameObject.DestroyImmediate(part);

		if(mesh != null)
			UnityEngine.Object.Destroy(mesh);
		if(material != null)
			UnityEngine.Object.Destroy(material);
	}

	/*
	Draws only the parts of some slots, for the pictures of the models (CharacterPictures). ESSENTIAL is the head, ADDON the ears or horns
		Parts added later are drawn, whatever their slot is
	*/
	public void DrawOnly(ModelType[] types){
		foreach(KeyValuePair<ModelType, GameObject> pair in this.bodyParts)
			SetDrawn(pair.Value, System.Array.IndexOf(types, pair.Key) >= 0);

		foreach(GameObject part in this.essentialParts)
			SetDrawn(part, System.Array.IndexOf(types, ModelType.ESSENTIAL) >= 0);
	}

	private static void SetDrawn(GameObject part, bool drawn){
		Renderer renderer = part.GetComponent<Renderer>();

		if(renderer != null)
			renderer.enabled = drawn;
	}

	// One material for every submesh of the part
	private void SetMaterial(SkinnedMeshRenderer smr, Material mat){
		Material[] materials = new Material[Mathf.Max(1, smr.sharedMesh.subMeshCount)];

		for(int i=0; i < materials.Length; i++){
			materials[i] = mat;
		}

		smr.sharedMaterials = materials;
	}

	// Puts a model object on the preview's armature: it keeps its own mesh and bind poses, so its bones are matched by its own bone names
	private SkinnedMeshRenderer AttachToArmature(GameObject obj){
		obj.transform.SetParent(this.parent.transform);
		obj.transform.localScale = this.raceSettings.scaling;
		obj.transform.eulerAngles = ROT_1;
		obj.transform.localPosition = POS_1;

		SkinnedMeshRenderer current = obj.GetComponent<SkinnedMeshRenderer>();
		Transform[] newBones = ModelHandler.GetArmatureBones(this.armature.transform, CharacterSkeleton.BuildMap(current.bones));

		#if UNITY_EDITOR
			if(boneRenderer.transforms == null)
				boneRenderer.transforms = newBones;
		#endif

		Mesh mesh = CopyMesh(current.sharedMesh, current);
		mesh.name = current.sharedMesh.name;
		current.sharedMesh = mesh;
		current.rootBone = this.rootBone;
		current.bones = newBones;

		return current;
	}

	private void RefreshHairlineApply(){
		if(this.bodyParts.ContainsKey(ModelType.HAIR) && this.bodyParts.ContainsKey(ModelType.HEADGEAR)){
			if(ModelHandler.HasModel(ModelType.HAIR, this.bodyPartName[ModelType.HAIR])){
				if(ModelHandler.GetHatCover(ModelType.HEADGEAR, this.bodyPartName[ModelType.HEADGEAR]) == 'N'){
					SkinnedMeshRenderer hairRenderer = this.bodyParts[ModelType.HAIR].GetComponent<SkinnedMeshRenderer>();

					hairRenderer.sharedMesh.SetVertices(ModelHandler.GetVertices(ModelType.HAIR, this.bodyPartName[ModelType.HAIR]));
					ProcessHairMesh(hairRenderer);
				}
			}
		}
	}

	private void RefreshHairVisibility(){
		if(!this.bodyParts.ContainsKey(ModelType.HAIR) || !this.bodyParts.ContainsKey(ModelType.HEADGEAR))
			return;

		bool showHair = ModelHandler.GetHatCover(ModelType.HEADGEAR, this.bodyPartName[ModelType.HEADGEAR]) == 'N';
		this.bodyParts[ModelType.HAIR].SetActive(showHair);
	}

	public void ChangeArmature(){
		FixArmature();
		this.animator.Rebind();
	}

	public void StartIdleAnimation(){
		if(this.animator.gameObject.activeInHierarchy){
			this.animator.Rebind();
			this.animator.Update(0f);
			this.animator.Play("Idle");
		}
	}

	private void ProcessHairMesh(SkinnedMeshRenderer hair){
		if(!this.hairlinePlane.valid)
			return;

		List<Vector3> hairVerts = new List<Vector3>();
		hair.sharedMesh.GetVertices(hairVerts);

		for(int i=0; i < hairVerts.Count; i++){
			if(!this.hairlinePlane.GetSide(hairVerts[i])){
				continue;
			}

			hairVerts[i] = this.hairlinePlane.GetClosestPoint(hairVerts[i]);

		}

		hair.sharedMesh.SetVertices(hairVerts);
	}

    private List<Vector3> GetVerticesForSubmesh(Mesh mesh, int submeshIndex){
        // Get all vertex indices for the specified submesh
        int[] submeshIndices = mesh.GetTriangles(submeshIndex);

        // Get all vertices in the mesh
        Vector3[] allVertices = mesh.vertices;

        // Use a hash set to collect unique vertices
        HashSet<Vector3> submeshVertices = new HashSet<Vector3>();

        // Add vertices used by the submesh
        foreach (int index in submeshIndices)
        {
            submeshVertices.Add(allVertices[index]);
        }

        // Return as a list
        return new List<Vector3>(submeshVertices);
    }

    private Vector3 GetFirstNormalInSubmesh(Mesh mesh, int submeshIndex){
    	int normalIndice = mesh.GetTriangles(submeshIndex)[0];
    	return mesh.normals[normalIndice];
    }

	// The head: always there, coloured by the skin only
	private void AddEssentials(bool isMale){
		foreach(GameObject go in this.essentialParts){
			Discard(go);
		}

		this.essentialParts.Clear();
		this.essentialMaterials.Clear();

		foreach(string essential in ESSENTIALS){
			string name = essential + (isMale ? "/M" : "/F");
			GameObject obj = ModelHandler.GetModelObject(ModelType.ESSENTIAL, name);

			if(obj == null)
				continue;

			obj.name = essential.ToUpper();

			SkinnedMeshRenderer current = AttachToArmature(obj);
			Material mat = CharacterMaterialUtils.CreateMaskMaterial(this.maskTemplate, ModelHandler.GetTexture(ModelType.ESSENTIAL, name), this.skinColor, this.skinColor, this.skinColor, ModelHandler.IsDoubleSided(ModelType.ESSENTIAL, name));
			SetMaterial(current, mat);

			this.essentialParts.Add(obj);
			this.essentialMaterials.Add(mat);
		}
	}

	// Race addon (ears, horns). No colour pickers: coloured by the skin and its fixed colours from addons_db (the Dragonling horns are always 111111)
	private void PutAddon(Race race, bool isMale){
		if(this.bodyParts.ContainsKey(ModelType.ADDON)){
			Discard(this.bodyParts[ModelType.ADDON]);
			this.bodyParts.Remove(ModelType.ADDON);
		}

		this.bodyPartName.Remove(ModelType.ADDON);
		this.addonMaterial = null;

		if(race == Race.UNDEAD)
			return;

		string name = GetAddonName(race) + (isMale ? "/M" : "/F");
		GameObject obj = ModelHandler.GetModelObject(ModelType.ADDON, name);

		if(obj == null)
			return;

		obj.name = "ADDON";

		SkinnedMeshRenderer current = AttachToArmature(obj);
		Color primary, secondary;
		ModelHandler.GetBodyPartColors(ModelType.ADDON, name, this.skinColor, out primary, out secondary);
		Material mat = CharacterMaterialUtils.CreateMaskMaterial(this.maskTemplate, ModelHandler.GetTexture(ModelType.ADDON, name), this.skinColor, primary, secondary, ModelHandler.IsDoubleSided(ModelType.ADDON, name));
		SetMaterial(current, mat);

		this.bodyParts[ModelType.ADDON] = obj;
		this.bodyPartName[ModelType.ADDON] = name;
		this.addonMaterial = mat;
	}

	public bool IsPartDoubleSided(ModelType type){
		if(!this.bodyPartName.ContainsKey(type))
			return false;

		return ModelHandler.IsDoubleSided(type, this.bodyPartName[type]);
	}

	private string GetAddonName(Race r){
		switch(r){
			case Race.HUMAN:
				return "Base_Ears";
			case Race.ELF:
				return "Elven_Ears";
			case Race.DWARF:
				return "Base_Ears";
			case Race.ORC:
				return "Orcish_Ears";
			case Race.DRAGONLING:
				return "Dragonling_Horns";
			case Race.HALFLING:
				return "Base_Ears";
			default:
				return "Base_Ears";
		}
	}

	// Shows every slot again on the current armature (after a race change)
	private void ReloadModel(){
		List<ModelType> slots = new List<ModelType>(this.bodyPartName.Keys);

		foreach(ModelType type in slots){
			if(type == ModelType.ADDON)
				continue;

			Add(type, this.bodyPartName[type]);
		}
	}

	private void FixArmature(){
		this.parent.transform.localScale = this.raceSettings.scaling * Constants.PLAYER_MODEL_SCALING_FACTOR;
		this.armature.transform.localScale = SCL_1;
		this.armature.transform.eulerAngles = ROT_1;
		this.armature.transform.localPosition = POS_1;
		this.boneRenderer = this.armature.AddComponent<BoneRenderer>();

		LoadRootBone();
	}

	private void LoadRootBone(){
		this.rootBone = this.armature.transform.Find("Hips").transform;
	}

	private Mesh CopyMesh(Mesh mesh, SkinnedMeshRenderer rend){
        Mesh newMesh = new Mesh();

        newMesh.subMeshCount = mesh.subMeshCount;
        newMesh.vertices = mesh.vertices;
        newMesh.uv = mesh.uv;
        newMesh.normals = mesh.normals;
        newMesh.colors = mesh.colors;
        newMesh.tangents = mesh.tangents;

        newMesh.boneWeights = mesh.boneWeights;
        newMesh.bindposes = mesh.bindposes;

        CopyTriangles(mesh, newMesh);
        CopyShapeKeys(mesh, newMesh);

        return newMesh;
	}

	private void CopyShapeKeys(Mesh prefab, Mesh newMesh){
        for (int i = 0; i < prefab.blendShapeCount; i++){
            string shapeName = prefab.GetBlendShapeName(i);
            int frameCount = prefab.GetBlendShapeFrameCount(i);

            for (int j = 0; j < frameCount; j++){
                float weight = prefab.GetBlendShapeFrameWeight(i, j);
                Vector3[] deltaVertices = new Vector3[prefab.vertexCount];
                Vector3[] deltaNormals = new Vector3[prefab.vertexCount];
                Vector3[] deltaTangents = new Vector3[prefab.vertexCount];

                prefab.GetBlendShapeFrameVertices(i, j, deltaVertices, deltaNormals, deltaTangents);
                newMesh.AddBlendShapeFrame(shapeName, weight, deltaVertices, deltaNormals, deltaTangents);
            }
        }
	}

	private void CopyTriangles(Mesh prefab, Mesh newMesh){
		for(int i=0; i < prefab.subMeshCount; i++){
			newMesh.SetTriangles(prefab.GetTriangles(i), i);
		}
	}

	private void SetIdleStyle(){
		PlayerActionController.UseStyle(this.animator, "BASE_Idle");
	}
}
