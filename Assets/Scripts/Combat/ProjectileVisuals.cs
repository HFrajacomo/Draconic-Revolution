using System.Collections.Generic;
using UnityEngine;

/*
Client only. Draws the projectiles the Server launched near this player (PROJSPAWN), owned by the ChunkLoader
	Each one is flown here from its launch point and velocity, with the gravity of its attack's AD_Projectile, so it needs no updates.
	It stops on the first solid voxel of this client's chunks, so it never visibly passes through a wall, and disappears at the Server's
	PROJEND (where the Server saw it stop), after maxDistance or when its chunk isn't loaded here
	Look: the AD_Projectile's item, drawn like a dropped item (a copy of DroppedItemBase without its animation), its texture (the same
	quad with that picture, always facing the camera), its prefab, or the item a player threw (thrownItem), drawn like a texture
	Visuals are pooled per look, so throwing doesn't allocate after the first few. Items and prefabs face where they fly and turn around their side by spinDegrees; textures and thrown items turn in place
	Throws of players have no animation to play the swing sound of their attack (COMBAT_SOUNDS), so it's played here
	The impact sound of its attack is played when PROJEND says that it hit something, where the Server saw it
	Hits and damage are only decided by the Server (ProjectileSystem)
*/
public class ProjectileVisuals{
	private ChunkLoader cl;
	private GameObject droppedItemBase;
	private List<Flying> flying = new List<Flying>();
	private Dictionary<string, Stack<GameObject>> pools = new Dictionary<string, Stack<GameObject>>();
	private Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>();
	private Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
	private GameObject root;

	// Seconds a projectile that stopped on a wall here stays visible, waiting for the Server's PROJEND
	private static readonly float STOPPED_SECONDS = 1f;
	private static readonly string ITEM_LOOK_PREFIX = "item:";
	private static readonly string TEXTURE_LOOK_PREFIX = "texture:";
	private static readonly string THROWN_LOOK_PREFIX = "thrown:";

	private class Flying{
		public uint id;
		public int attackCode;
		public AD_Projectile delivery;
		public GameObject gameObject;
		public string look;
		public Vector3 position;
		public Vector3 velocity;
		public float distanceLeft;
		public float spin;
		public bool billboard;
		public bool stopped;
		public float stoppedTime;
	}


	public ProjectileVisuals(ChunkLoader cl){
		this.cl = cl;
		this.droppedItemBase = GameObject.Find("----- PrefabModels -----/DroppedItemBase");
		this.root = new GameObject("Projectiles");
	}

	// PROJSPAWN. position is absolute, velocity in blocks/s. thrownItem: the item it's drawn as, for attacks with thrownItem
	public void Spawn(uint id, int attackCode, Vector3 position, Vector3 velocity, ushort thrownItem){
		AttackDefinition attack;
		AD_Projectile delivery;
		Flying projectile;
		GameObject visual;
		string look;

		if(!AttackLoader.IsValidCode(attackCode))
			return;

		attack = AttackLoader.Get(attackCode);
		delivery = attack.delivery as AD_Projectile;

		if(delivery == null)
			return;

		if(delivery.thrownItem){
			if(thrownItem == 0 || thrownItem >= ItemLoader.GetItemCount())
				return;
			if(this.cl.combatSounds != null)
				this.cl.combatSounds.PlaySwing(attackCode, WorldOrigin.ToUnity(position));
		}

		look = GetLook(delivery, thrownItem);
		visual = TakeVisual(look, delivery, thrownItem);

		if(visual == null)
			return;

		projectile = new Flying{
			id = id,
			attackCode = attackCode,
			delivery = delivery,
			gameObject = visual,
			look = look,
			position = position,
			velocity = velocity,
			distanceLeft = delivery.maxDistance,
			billboard = delivery.thrownItem || !string.IsNullOrEmpty(delivery.texture)
		};

		Place(projectile);
		this.flying.Add(projectile);
	}

	// PROJEND. position is absolute. hit: it stopped on a creature or a voxel, and not because it flew too far. Clients that never got its PROJSPAWN ignore it
	public void End(uint id, Vector3 position, bool hit){
		for(int i=0; i < this.flying.Count; i++){
			if(this.flying[i].id != id)
				continue;

			if(hit && this.cl.combatSounds != null)
				this.cl.combatSounds.PlayImpact(this.flying[i].attackCode, WorldOrigin.ToUnity(position));

			Remove(i);
			return;
		}
	}

	// Once per frame, after the floating origin moved
	public void Update(float deltaTime){
		Flying projectile;

		for(int i=this.flying.Count-1; i >= 0; i--){
			projectile = this.flying[i];

			if(projectile.stopped){
				projectile.stoppedTime += deltaTime;

				if(projectile.stoppedTime >= STOPPED_SECONDS){
					Remove(i);
					continue;
				}

				Place(projectile);
				continue;
			}

			if(!Fly(projectile, deltaTime)){
				Remove(i);
				continue;
			}

			Place(projectile);
		}
	}

	// Moves it through one frame. False when it should disappear (flew maxDistance, left the loaded chunks)
	private bool Fly(Flying projectile, float deltaTime){
		Vector3 next;
		float length;
		ushort block;

		projectile.velocity.y -= projectile.delivery.gravity * deltaTime;
		next = projectile.position + projectile.velocity * deltaTime;
		length = (next - projectile.position).magnitude;
		projectile.distanceLeft -= length;
		projectile.spin += projectile.delivery.spinDegrees * deltaTime;

		if(projectile.distanceLeft <= 0f)
			return false;
		if(!TryGetBlock(next, out block))
			return false;

		// A wall here: it waits there for the Server's PROJEND
		if(VoxelLoader.CheckSolid(block)){
			projectile.stopped = true;
			return true;
		}

		projectile.position = next;
		return true;
	}

	private void Place(Flying projectile){
		Transform transform = projectile.gameObject.transform;
		Vector3 forward = projectile.velocity.sqrMagnitude > 0.0001f ? projectile.velocity.normalized : Vector3.forward;
		Camera camera = this.cl.playerRaycast != null ? this.cl.playerRaycast.playerCamera : null;

		transform.position = WorldOrigin.ToUnity(projectile.position);

		// Pictures face the camera, so they're never seen edge-on, and turn in place
		if(projectile.billboard && camera != null)
			transform.rotation = Quaternion.LookRotation(camera.transform.forward, camera.transform.up) * Quaternion.Euler(0f, 0f, projectile.spin);
		else
			transform.rotation = Quaternion.LookRotation(forward) * Quaternion.Euler(projectile.spin, 0f, 0f);
	}

	private bool TryGetBlock(Vector3 position, out ushort block){
		CastCoord coord = new CastCoord(position);
		ChunkPos pos = coord.GetChunkPos();

		block = 0;

		if(coord.GetWorldY() < 0)
			return false;
		if(!this.cl.Contains(pos))
			return false;

		block = this.cl.Get(pos).data.GetCell(coord.blockX, coord.blockY, coord.blockZ);
		return true;
	}

	private void Remove(int index){
		Flying projectile = this.flying[index];
		int last = this.flying.Count - 1;

		ReturnVisual(projectile.look, projectile.gameObject);
		this.flying[index] = this.flying[last];
		this.flying.RemoveAt(last);
	}

	// Pooling ----------------------------------------------

	private static string GetLook(AD_Projectile delivery, ushort thrownItem){
		if(delivery.thrownItem)
			return THROWN_LOOK_PREFIX + thrownItem;
		if(!string.IsNullOrEmpty(delivery.item))
			return ITEM_LOOK_PREFIX + delivery.item;
		if(!string.IsNullOrEmpty(delivery.texture))
			return TEXTURE_LOOK_PREFIX + delivery.texture;

		return delivery.prefab;
	}

	private GameObject TakeVisual(string look, AD_Projectile delivery, ushort thrownItem){
		Stack<GameObject> pool;
		GameObject visual;

		if(this.pools.TryGetValue(look, out pool) && pool.Count > 0){
			visual = pool.Pop();

			if(visual != null){
				visual.SetActive(true);
				return visual;
			}
		}

		if(delivery.thrownItem)
			visual = MakeItemVisual(thrownItem, null);
		else if(!string.IsNullOrEmpty(delivery.item))
			visual = MakeItemVisual(delivery.itemID, null);
		else if(!string.IsNullOrEmpty(delivery.texture))
			visual = MakeTextureVisual(delivery.texture);
		else
			visual = MakePrefabVisual(delivery.prefab);

		if(visual != null){
			visual.transform.SetParent(this.root.transform, false);
			visual.AddComponent<EntityVoxelLight>().SetChunkLoader(this.cl);
		}

		return visual;
	}

	private void ReturnVisual(string look, GameObject visual){
		Stack<GameObject> pool;

		if(visual == null)
			return;

		visual.SetActive(false);

		if(!this.pools.TryGetValue(look, out pool)){
			pool = new Stack<GameObject>();
			this.pools.Add(look, pool);
		}

		pool.Push(visual);
	}

	// The picture of an item for something that isn't flying, like the item held before a throw (HeldThrowItem). Its caller places and destroys it
	public GameObject CreateItemVisual(ushort itemID){
		GameObject visual = MakeItemVisual(itemID, null);

		if(visual == null)
			return null;

		visual.transform.SetParent(this.root.transform, false);
		visual.AddComponent<EntityVoxelLight>().SetChunkLoader(this.cl);
		return visual;
	}

	// Like a dropped item, without the animation that bobs and turns dropped items. texture: drawn instead of the item's picture
	private GameObject MakeItemVisual(ushort itemID, Texture2D texture){
		GameObject visual;
		ItemEntity itemEntity;
		Animator animator;

		if(this.droppedItemBase == null){
			Debug.LogError("[ProjectileVisuals] ----- PrefabModels -----/DroppedItemBase is missing: item projectiles can't be drawn");
			return null;
		}

		visual = GameObject.Instantiate(this.droppedItemBase);
		visual.name = "ItemProjectile";
		itemEntity = visual.GetComponent<ItemEntity>();
		animator = visual.GetComponent<Animator>();

		if(itemEntity != null && texture != null)
			itemEntity.SetTexture(texture);
		else if(itemEntity != null)
			itemEntity.SetItemStack(new ItemStack(itemID, 1));
		if(animator != null)
			animator.enabled = false;

		return visual;
	}

	// The dropped item quad with a picture of Resources on it
	private GameObject MakeTextureVisual(string path){
		Texture2D texture;

		if(!this.textures.TryGetValue(path, out texture)){
			texture = Resources.Load<Texture2D>(path);
			this.textures.Add(path, texture);

			if(texture == null)
				Debug.LogError($"[ProjectileVisuals] Resources/{path} isn't a texture: projectiles using it can't be drawn");
		}

		if(texture == null)
			return null;

		return MakeItemVisual(0, texture);
	}

	private GameObject MakePrefabVisual(string path){
		GameObject prefab;

		if(!this.prefabs.TryGetValue(path, out prefab)){
			prefab = Resources.Load<GameObject>(path);
			this.prefabs.Add(path, prefab);

			if(prefab == null)
				Debug.LogError($"[ProjectileVisuals] Resources/{path} isn't a prefab: projectiles using it can't be drawn");
		}

		if(prefab == null)
			return null;

		return GameObject.Instantiate(prefab);
	}

	// Destroys every visual (the session ended)
	public void Dispose(){
		this.flying.Clear();
		this.pools.Clear();
		this.prefabs.Clear();
		this.textures.Clear();

		if(this.root != null)
			GameObject.Destroy(this.root);

		this.root = null;
	}
}
