using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;

public class CharacterBuilder{
	private GameObject parent;
	private GameObject cam;
	private GameObject thirdPersonRig;
	private GameObject firstPersonRig;
	private GameObject tpAnimGO;
	private GameObject fpAnimGO;
	private SkinnedMeshRenderer tpRenderer;
	private SkinnedMeshRenderer fpRenderer;
	private Animator tpAnimator;
	private Animator fpAnimator;
	private GameObject tpArmature;
	private GameObject fpArmature;

	private GameObject tpModelRoot;
	private GameObject fpModelRoot;

	private BoneRenderer boneRenderer;
	private CharacterAppearance appearance;
	private FaceExpressionAnimator faceAnimator;
	private bool isMale;
	private bool isPlayer;
	private HairlinePlane hairline = new HairlinePlane(Vector3.zero, Vector3.zero, false);

	// Mesh Cache
	private List<Material> meshMat = new List<Material>();

	private List<Vector3> meshVert = new List<Vector3>();
	private List<Vector3> meshNormal = new List<Vector3>();
	private List<Vector4> meshTangent = new List<Vector4>();
	private List<Vector2> meshUV = new List<Vector2>();
	private List<List<int>> meshTris = new List<List<int>>();
	private List<BoneWeight> meshBoneWeights = new List<BoneWeight>();
	private List<ShapeKeyDeltaData> meshSKData = new List<ShapeKeyDeltaData>();


	private List<Vector3> cachedVerts = new List<Vector3>();
	private List<Vector2> cachedUV = new List<Vector2>();
	private List<Vector3> cachedNormal = new List<Vector3>();
	private List<Vector4> cachedTangent = new List<Vector4>();
	private List<BoneWeight> cachedBW = new List<BoneWeight>();
	private List<int> cachedTris = new List<int>();

	// Statics
	private static GameObject EMPTY_OBJECT_PREFAB;

	// Bind poses of the combined mesh in CharacterSkeleton order, filled by the parts that use each bone
	private Matrix4x4[] combinedBindposes;
	private bool[] hasBindpose;
	private List<Matrix4x4> cachedBindposes = new List<Matrix4x4>();

	// Materials
	// Every part but the face: CharacterMask, which colours the part's texture (R = skin, G = primary, B = secondary)
	private static Material characterMaskMaterial;
	// Kept for the Dragonling parts, which don't exist for the current character models yet
	private static Material dragonSkinMaterial;
	private static Material faceMaterial;
	private static Material dragonHornMaterial;

	private static readonly string HEAD_ESSENTIAL = "Base_Head";

	// Settings
	private static readonly Vector3 POS_1 = new Vector3(0f, 0f, 0f);
	private static readonly Quaternion ROT_1 = Quaternion.Euler(new Vector3(270, 0, 0));
	private static readonly Vector3 SCL_1 = new Vector3(100f, 100f, 100f);
	private static readonly string EMPTY_OBJECT_PATHNAME = "----- PrefabModels -----/EmptyObject";


	public CharacterBuilder(GameObject par, RuntimeAnimatorController tpAnimations, RuntimeAnimatorController fpAnimations, CharacterAppearance app, Material characterMask, Material dragonhorn, Material dragonskin, Material face, bool isMale, bool isPlayerCharacter){
		if(EMPTY_OBJECT_PREFAB == null)
			EMPTY_OBJECT_PREFAB = GameObject.Find(EMPTY_OBJECT_PATHNAME);

		this.parent = par;
		this.cam = this.parent.transform.Find("Camera").gameObject;
		this.isMale = isMale;
		this.isPlayer = isPlayerCharacter;
		this.appearance = ModelHandler.ValidateAppearance(app);

		this.thirdPersonRig = SetupNewGO("TP-Rig", this.parent.transform);
		this.tpAnimGO = SetupNewGO("Animator", this.thirdPersonRig.transform);

		this.tpArmature = ModelHandler.GetArmature(rotated:true);
		this.tpArmature.transform.SetParent(this.tpAnimGO.transform);

		this.tpModelRoot = GameObject.Instantiate(EMPTY_OBJECT_PREFAB);
		this.tpModelRoot.transform.SetParent(this.tpAnimGO.transform);
		this.tpModelRoot.name = "Model";

		if(this.isPlayer)
			this.tpModelRoot.layer = 9;

		this.tpRenderer = this.tpModelRoot.AddComponent<SkinnedMeshRenderer>();

		characterMaskMaterial = characterMask;
		dragonSkinMaterial = dragonskin;
		faceMaterial = face;
		dragonHornMaterial = dragonhorn;

		if(this.isPlayer){
			this.firstPersonRig = SetupNewGO("FP-Rig", this.cam.transform);
			this.firstPersonRig.transform.localPosition = new Vector3(0, -3.8f, 0);
			this.fpAnimGO = SetupNewGO("Animator", this.firstPersonRig.transform);
			this.fpModelRoot = SetupNewGO("Model", this.fpAnimGO.transform);

			this.fpRenderer = this.fpModelRoot.AddComponent<SkinnedMeshRenderer>();
			
			this.fpArmature = ModelHandler.GetArmature(rotated:true);
			this.fpArmature.transform.SetParent(this.fpAnimGO.transform);

			// The arms' mesh is drawn by the FirstPersonOverlay, out of reach of Screen Space Reflections
			this.firstPersonRig.layer = FirstPersonOverlay.FIRST_PERSON_LAYER;
			this.fpModelRoot.layer = FirstPersonOverlay.VIEWMODEL_LAYER;
			this.fpArmature.layer = FirstPersonOverlay.FIRST_PERSON_LAYER;

			this.fpAnimator = this.fpAnimGO.AddComponent<Animator>();
			this.fpAnimator.runtimeAnimatorController = fpAnimations;
		}

		this.tpAnimator = this.tpAnimGO.AddComponent<Animator>();
		this.tpAnimator.runtimeAnimatorController = tpAnimations;

		FixArmature();
		this.faceAnimator = this.tpModelRoot.AddComponent<FaceExpressionAnimator>();
	}

	// Whenever clothes are being changed
	public void ChangeAppearanceAndBuild(CharacterAppearance app){
		this.appearance = ModelHandler.ValidateAppearance(app);
		Build();
	}

	public GameObject GetThirdPersonAnimatorObject(){return this.tpAnimGO;}
	public GameObject GetFirstPersonAnimatorObject(){return this.fpAnimGO;}
	public GameObject GetThirdPersonModelObject(){return this.tpModelRoot;}

	public void StartAnimation(){
		this.faceAnimator.Play(0);
	}

	/**
	 * Builds the character model from CharacterAppearance by doing Combined Skinned Meshing (Mesh Stitching)
	 * Every part becomes one submesh with its own material: the part's texture coloured by CharacterMask (the face uses the Face shader)
	 */
	public void Build(){
		Mesh combinedMesh = new Mesh();
		combinedMesh.name = "PlayerMesh";
		char hatCover = ModelHandler.GetHatCover(ModelType.HEADGEAR, this.appearance.hat.GetFullName(ModelType.HEADGEAR));

		ResetBindposes();
		this.hairline = new HairlinePlane(Vector3.zero, Vector3.zero, false);

		// The hat goes first: its hairline plane squashes the hair under it
		AddClothing(ModelType.HEADGEAR);

		if(hatCover == 'N')
			AddClothing(ModelType.HAIR);

		AddClothing(ModelType.CLOTHES);
		AddClothing(ModelType.LEGS);
		AddClothing(ModelType.FOOTGEAR);
		AddBodyPart(ModelType.ADDON, GetAddonName(this.appearance.race));
		AddClothing(ModelType.FACE);
		AddBodyPart(ModelType.ESSENTIAL, GetEssentialName(HEAD_ESSENTIAL));

		combinedMesh.bindposes = this.combinedBindposes;
		BuildMesh(combinedMesh);

		Transform[] newBonesTP = ModelHandler.GetArmatureBones(this.tpArmature.transform, CharacterSkeleton.GetBoneMap());
		#if UNITY_EDITOR
			if(boneRenderer.transforms == null)
				boneRenderer.transforms = newBonesTP;
		#endif

		this.tpRenderer.sharedMesh = combinedMesh;
		this.tpRenderer.rootBone = newBonesTP[CharacterSkeleton.GetRootIndex()];
		this.tpRenderer.bones = newBonesTP;
		this.tpRenderer.materials = this.meshMat.ToArray();
		this.meshMat.Clear();

		if(this.tpRenderer.gameObject.GetComponent<ShapeKeyAnimator>() == null)
			this.tpRenderer.gameObject.AddComponent<ShapeKeyAnimator>();

		// First Person Model: the arms are the torso part, which includes the hands
		if(this.isPlayer){
			Bounds bounds = this.fpRenderer.localBounds;
			bounds.Expand(Vector3.one);

			Mesh fpMesh = new Mesh();
			fpMesh.name = "PlayerArmsMesh";

			ResetBindposes();
			AddClothing(ModelType.CLOTHES);

			fpMesh.bindposes = this.combinedBindposes;
			BuildMesh(fpMesh);

			Transform[] newBonesFP = ModelHandler.GetArmatureBones(this.fpArmature.transform, CharacterSkeleton.GetBoneMap());

			this.fpRenderer.sharedMesh = fpMesh;
			this.fpRenderer.rootBone = newBonesFP[CharacterSkeleton.GetRootIndex()];
			this.fpRenderer.bones = newBonesFP;
			this.fpRenderer.materials = this.meshMat.ToArray();
			this.fpRenderer.shadowCastingMode = ShadowCastingMode.Off;
			this.fpRenderer.localBounds = bounds;
			this.meshMat.Clear();
		}

		EntityVoxelLight.MarkDirty(this.tpRenderer.gameObject);
	}

	// Adds the appearance's model of a slot, coloured by its ClothingInfo. Slots without a model (no hat, no hair) add nothing
	private void AddClothing(ModelType type){
		ClothingInfo info = this.appearance.GetInfo(type);
		string name = ModelHandler.GetName(type, info.code);

		if(!ModelHandler.HasModel(type, name))
			return;

		if(type == ModelType.FACE)
			AddPart(type, name, CreateFaceMaterial(info));
		else
			AddPart(type, name, CharacterMaterialUtils.CreateMaskMaterial(characterMaskMaterial, ModelHandler.GetTexture(type, name), this.appearance.skinColor, info.primary, info.secondary, ModelHandler.IsDoubleSided(type, name)));
	}

	// Adds a part that is always there (head, race addon): it has no colour pickers, so its colours are its fixed ones (the Dragonling horns) or the skin colour
	private void AddBodyPart(ModelType type, string name){
		if(!ModelHandler.HasModel(type, name))
			return;

		Color skin = this.appearance.skinColor;
		Color primary, secondary;
		ModelHandler.GetBodyPartColors(type, name, skin, out primary, out secondary);
		AddPart(type, name, CharacterMaterialUtils.CreateMaskMaterial(characterMaskMaterial, ModelHandler.GetTexture(type, name), skin, primary, secondary, ModelHandler.IsDoubleSided(type, name)));
	}

	private void AddPart(ModelType type, string name, Material material){
		GameObject go = ModelHandler.GetModelObject(type, name);

		if(go == null)
			return;

		SkinnedMeshRenderer modelRenderer = go.GetComponent<SkinnedMeshRenderer>();

		if(type == ModelType.HEADGEAR)
			SetHairline(modelRenderer.sharedMesh);

		SaveShapeKeys(modelRenderer.sharedMesh);
		AddGeometryToMesh(modelRenderer.sharedMesh, modelRenderer, type, material);
		GameObject.Destroy(go);
	}

	private GameObject SetupNewGO(string name, Transform parent){
		GameObject go = new GameObject();
		go.transform.SetParent(parent);
		go.name = name;
		go.transform.localPosition = Vector3.zero;
		go.transform.localRotation = Quaternion.identity;
		go.transform.localScale = Vector3.one;

		return go;
	}

	// Copy ShapeKeys data from a given mesh and saves to cache
	private void SaveShapeKeys(Mesh mesh){
        for (int i = 0; i < mesh.blendShapeCount; i++){
            string shapeName = mesh.GetBlendShapeName(i);
            float weight = mesh.GetBlendShapeFrameWeight(i, 0);

            this.meshSKData.Add(new ShapeKeyDeltaData(shapeName, i, weight, mesh, this.meshVert.Count));
        }
	}

	// Loads the ShapeKeys into the combined mesh
	private void ApplyShapeKeys(Mesh mesh){
		ShapeKeyDeltaData.CopyBlendShapes(this.meshSKData, mesh);
	}

	// Adds every submesh of a part as one submesh of the combined mesh, drawn with the part's material
	private void AddGeometryToMesh(Mesh newMesh, SkinnedMeshRenderer rend, ModelType type, Material material){
		int vertsCount = this.meshVert.Count;
		int submeshCount = newMesh.subMeshCount;
		List<int> tris = new List<int>();

		newMesh.GetVertices(this.cachedVerts);

		// Hat-hair hiding
		if(type == ModelType.HAIR)
			ProcessHairMesh(this.cachedVerts);

		this.meshVert.AddRange(this.cachedVerts);
		newMesh.GetUVs(0, this.cachedUV);
		this.meshUV.AddRange(this.cachedUV);
		newMesh.GetNormals(this.cachedNormal);
		this.meshNormal.AddRange(this.cachedNormal);
		newMesh.GetTangents(this.cachedTangent);
		this.meshTangent.AddRange(this.cachedTangent);
		newMesh.GetBoneWeights(this.cachedBW);
		RemapBoneWeights(newMesh, rend);
		this.meshBoneWeights.AddRange(this.cachedBW);

		// Removes hairline submesh
		if(type == ModelType.HEADGEAR){
			RemoveLastFour(this.meshVert);
			RemoveLastFour(this.meshUV);
			RemoveLastFour(this.meshNormal);
			RemoveLastFour(this.meshTangent);
			RemoveTill(this.meshBoneWeights, this.meshVert.Count);
			submeshCount--;
		}

		for(int i=0; i < submeshCount; i++){
			newMesh.GetTriangles(this.cachedTris, i);
			tris.AddRange(this.cachedTris);
		}

		ReassignTriangles(tris, vertsCount);
		this.meshTris.Add(tris);
		this.meshMat.Add(material);
	}

	private void ProcessHairMesh(List<Vector3> hairVerts){
		if(!this.hairline.valid)
			return;

		for(int i=0; i < hairVerts.Count; i++){
			if(!this.hairline.GetSide(hairVerts[i])){
				continue;
			}

			hairVerts[i] = this.hairline.GetClosestPoint(hairVerts[i]);

		}
	}

	// Removes the last 4 elements from a list. Used for removing data from hairplane submesh
	private void RemoveLastFour<T>(List<T> lista){
		if(lista.Count == 0)
			return;

		for(int i=0; i < 4; i++){
			lista.RemoveAt(lista.Count-1);
		}
	}

	// Removes the last elements until List is of size x
	private void RemoveTill<T>(List<T> lista, int x){
		if(lista.Count == 0 || x < 0)
			return;

		if(lista.Count <= x)
			return;

		for(;lista.Count > x;){
			lista.RemoveAt(x);
		}
	}

	private void BuildMesh(Mesh mesh){
		mesh.SetVertices(this.meshVert);
		mesh.SetUVs(0, this.meshUV);
		mesh.SetNormals(this.meshNormal);
		mesh.SetTangents(this.meshTangent);

		mesh.boneWeights = this.meshBoneWeights.ToArray();

		mesh.subMeshCount = this.meshTris.Count;

		for(int i=0; i < this.meshTris.Count; i++){
			mesh.SetTriangles(this.meshTris[i], i);
		}

		ApplyShapeKeys(mesh);

		this.meshVert.Clear();
		this.meshUV.Clear();
		this.meshNormal.Clear();
		this.meshTangent.Clear();
		this.cachedVerts.Clear();
		this.cachedUV.Clear();
		this.cachedNormal.Clear();
		this.cachedTangent.Clear();
		this.meshTris.Clear();
		this.meshBoneWeights.Clear();
		this.cachedBW.Clear();
		this.meshSKData.Clear();
	}

	private void SetHairline(Mesh hatMesh){
		List<Vector3> planeVerts = GetVerticesForSubmesh(hatMesh, hatMesh.subMeshCount-1);
		Vector3 normal = GetFirstNormalInSubmesh(hatMesh, hatMesh.subMeshCount-1);

		if(planeVerts.Count < 4)
			return;
		
		this.hairline = new HairlinePlane(planeVerts[0], planeVerts[1], planeVerts[2], planeVerts[3], normal);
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

	private void ReassignTriangles(List<int> tris, int vertsCount){
		for(int i=0; i < tris.Count; i++){
			tris[i] += vertsCount;
		}
	}

	private void ResetBindposes(){
		int count = CharacterSkeleton.GetBoneCount();

		if(this.combinedBindposes == null || this.combinedBindposes.Length != count){
			this.combinedBindposes = new Matrix4x4[count];
			this.hasBindpose = new bool[count];
		}

		for(int i=0; i < count; i++){
			this.combinedBindposes[i] = Matrix4x4.identity;
			this.hasBindpose[i] = false;
		}
	}

	/*
	Moves the bone weights in cachedBW from the part's own bone order to CharacterSkeleton's order, and takes the bind poses of its bones
		Every part must have been exported in the same rest pose (Editor Tools > Characters > Validate Models), so the first part with a bone provides its bind pose
	*/
	private void RemapBoneWeights(Mesh partMesh, SkinnedMeshRenderer rend){
		int[] remap = CharacterSkeleton.GetRemap(rend.bones, partMesh.name);
		BoneWeight bw;

		partMesh.GetBindposes(this.cachedBindposes);

		for(int i=0; i < remap.Length && i < this.cachedBindposes.Count; i++){
			if(this.hasBindpose[remap[i]])
				continue;

			this.combinedBindposes[remap[i]] = this.cachedBindposes[i];
			this.hasBindpose[remap[i]] = true;
		}

		for(int i=0; i < this.cachedBW.Count; i++){
			bw = this.cachedBW[i];
			bw.boneIndex0 = remap[bw.boneIndex0];
			bw.boneIndex1 = remap[bw.boneIndex1];
			bw.boneIndex2 = remap[bw.boneIndex2];
			bw.boneIndex3 = remap[bw.boneIndex3];
			this.cachedBW[i] = bw;
		}
	}

	private void FixArmature(){
		this.tpArmature.transform.localRotation = ROT_1;
		this.tpArmature.transform.localPosition = POS_1;
		this.tpArmature.transform.localScale = SCL_1;
		this.boneRenderer = this.tpArmature.AddComponent<BoneRenderer>();

		if(this.isPlayer){
			this.fpArmature.transform.localRotation = ROT_1;
			this.fpArmature.transform.localPosition = POS_1;
			this.fpArmature.transform.localScale = SCL_1;
		}
	}

	/*
	Faces are drawn by the Face shader (FaceMask in CharacterMask.hlsl): transparent and pure red texels take the skin,
	pure blue the face's primary (the eye colour), pure green the face's secondary, red = blue the hair's primary,
	and greys (and anything else) are drawn as they are
	*/
	private Material CreateFaceMaterial(ClothingInfo info){
		Material newMaterial = Material.Instantiate(faceMaterial);
		newMaterial.SetTexture("_FaceTexture", ModelHandler.GetFaceTextureArray(info.code));
		newMaterial.SetColor("_SkinColor", this.appearance.skinColor);
		newMaterial.SetColor("_Color", info.primary);
		newMaterial.SetColor("_SecondaryColor", info.secondary);
		newMaterial.SetColor("_HairColor", this.appearance.GetInfo(ModelType.HAIR).primary);
		newMaterial.SetFloat("_Dragonling", 0f); // No Dragonling face for the current character models yet
		CharacterMaterialUtils.SetDoubleSided(newMaterial, ModelHandler.IsDoubleSided(ModelType.FACE, info.code));

		this.faceAnimator.SetMaterial(newMaterial);
		return newMaterial;
	}

	private string GetEssentialName(string essential){
		if(this.isMale)
			return essential + "/M";
		return essential + "/F";
	}

	private string GetAddonName(Race r){
		switch(r){
			case Race.HUMAN:
				if(this.isMale)
					return "Base_Ears/M";
				else
					return "Base_Ears/F";
			case Race.ELF:
				if(this.isMale)
					return "Elven_Ears/M";
				else
					return "Elven_Ears/F";
			case Race.DWARF:
				if(this.isMale)
					return "Base_Ears/M";
				else
					return "Base_Ears/F";
			case Race.ORC:
				if(this.isMale)
					return "Orcish_Ears/M";
				else
					return "Orcish_Ears/F";
			case Race.DRAGONLING:
				if(this.isMale)
					return "Dragonling_Horns/M";
				else
					return "Dragonling_Horns/F";
			case Race.HALFLING:
				if(this.isMale)
					return "Base_Ears/M";
				else
					return "Base_Ears/F";
			default:
				if(this.isMale)
					return "Base_Ears/M";
				else
					return "Base_Ears/F";
		}
	}
}
