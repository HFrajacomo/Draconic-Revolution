using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

using Random = System.Random;


public class ItemEntity : MonoBehaviour {
	private static readonly string NAME = "DroppedItem";
	private static readonly Random rng = new Random();

    public GameObject droppedItemHierarchy;
	private MeshFilter meshFilter;
	private MeshRenderer meshRenderer;
	private Mesh mesh;
	private Material[] materialInstances; // Instanced by this renderer, so they must be destroyed with it
	private ItemStack its;
	// Drawn instead of the item's picture (projectiles with a texture, see ProjectileVisuals)
	private Texture2D textureOverride;
	private Vector3 initialForce = new Vector3(0f, 0f, 0f);
	private Animator animator;
	private bool isRotation = false;

	private static readonly string ANIMATION_MEGASPIN = "DroppedItemMegaSpin";
	private static readonly string ANIMATION_ROTATION = "DroppedItemRotation";

	void Awake(){
		this.gameObject.transform.parent = this.droppedItemHierarchy.transform;
		// The mesh is in a child, so the animation clips move it relative to the networked root
		this.meshFilter = GetComponentInChildren<MeshFilter>(true);
		this.meshRenderer = GetComponentInChildren<MeshRenderer>(true);
		this.animator = this.gameObject.GetComponent<Animator>();
		this.gameObject.name = ItemEntity.NAME;
		this.mesh = new Mesh();
		this.animator.applyRootMotion = false;
		// Rotation is only animated on the child, so the spawn direction would otherwise tilt it for good
		this.transform.rotation = Quaternion.identity;
	}

	void Start(){
		BuildMesh();
	}

	void OnDestroy(){
		if(this.mesh != null)
			Destroy(this.mesh);

		if(this.materialInstances != null){
			for(int i=0; i < this.materialInstances.Length; i++)
				Destroy(this.materialInstances[i]);
		}

		this.mesh = null;
		this.materialInstances = null;
	}

	public void SetVisible(bool flag){
		this.meshRenderer.enabled = flag;
	}

	public bool IsVisible(){
		return this.meshRenderer.enabled;
	}

	// Includes the animated offset (bobbing), unlike transform.position
	public Vector3 GetModelPosition(){
		return this.meshRenderer.transform.position;
	}

	public void PlaySpinAnimation(){
		if(isRotation){
			this.isRotation = false;
			this.animator.Play(ANIMATION_MEGASPIN);
		}
	}

	public void PlayRotationAnimation(){
		if(!isRotation){
			this.isRotation = true;
			this.animator.Play(ANIMATION_ROTATION);
		}
	}

	public void RandomForce(){
		float x = ItemEntity.rng.Next(-100, 100)*0.01f;
		float y = ItemEntity.rng.Next(0, 100)*0.01f;
		float z = ItemEntity.rng.Next(-100, 100)*0.01f;

		this.initialForce = new Vector3(x, y, z);
	}

	public void AddForce(Vector3 force){
		this.initialForce = force;
	}

	public void SetItemStack(ItemStack its){
		this.its = its;
	}

	// Draws this picture instead of an item's. Call before the first frame (Start builds the mesh)
	public void SetTexture(Texture2D texture){
		this.textureOverride = texture;
	}


	public void BuildMesh(){
		if(this.its == null && this.textureOverride == null)
			return;

		if(this.mesh == null)
			return;

		this.mesh.subMeshCount = 2;
		this.mesh.SetVertices(ItemMeshData.vertices);
		this.mesh.SetTriangles(ItemMeshData.imageTris, 0);
		UpdateMeshUV();
		this.mesh.RecalculateNormals();

		if(this.materialInstances == null){
			this.materialInstances = this.meshRenderer.materials;
			EntityVoxelLight.MarkDirty(this.gameObject);
		}

		this.materialInstances[0].SetTexture("_Texture", this.textureOverride != null ? this.textureOverride : ItemLoader.GetSprite(this.its));

		this.meshFilter.sharedMesh = this.mesh;
	}

	public void ChangeItem(Item item){
		UpdateMeshUV();
	}

	private void UpdateMeshUV(){
		this.mesh.SetUVs(0, Icon.GetItemEntityUV());
	}

	public ItemStack GetItemStack(){
		return this.its;
	}

	private bool CheckDestroy(byte itemsTaken){
		if(itemsTaken >= this.its.GetAmount()){
			GameObject.Destroy(this.gameObject);
			return true;
		}
		return false;
	}
}
