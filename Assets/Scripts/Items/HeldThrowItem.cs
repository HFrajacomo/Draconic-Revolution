using UnityEngine;

/*
Client only. The item a character is about to throw, drawn in its right hand until it flies: the same picture as the projectile (ProjectileVisuals)
	One per character: the local player's first-person hand (PlayerThrow) and the third-person hand of other players (EntityHandler). The local
	player's own third-person body has none, since its camera never draws that body
	Nothing tells the others when to show it. They already get the states of the Animator (SENDANIMATIONLAYER) and the item of the selected action
	(SENDITEMINHAND): it's seen during Throw Aim, during Throw until the releaseSeconds of the item's attack, and during Throw End, which
	only follows an aim or a throw that didn't release the item
	Placed in LateUpdate, after the Animators moved the hand. The bone gives a place but never a parent: characters of some races aren't scaled
	the same in every axis, which would bend the picture
*/
public class HeldThrowItem{
	private ChunkLoader cl;
	private bool firstPerson;
	private GameObject visual;
	private ItemEntity itemEntity;
	private ushort itemID = 0;
	private bool shown = false;

	// From the Item.R bone to the middle of the closed hand, in the bone's own axes and units (one is 100 units of the model in Blender)
	private static readonly Vector3 HAND_OFFSET = new Vector3(0.00126f, 0f, 0.00038f);
	// Side of the picture, in the bone's units. The pebble covers about two thirds of it
	private static readonly float PICTURE_SIZE = 0.0025f;


	public HeldThrowItem(ChunkLoader cl, bool firstPerson){
		this.cl = cl;
		this.firstPerson = firstPerson;
	}

	// Once per frame. item: what this character would throw, 0 when nothing
	public void LateUpdate(AnimationHandler character, ushort item){
		Transform hand = null;
		Camera camera = this.cl.playerRaycast != null ? this.cl.playerRaycast.playerCamera : null;

		if(camera != null && item != 0 && IsInHand(character, item))
			hand = character.GetAnchorBone(BoneAnchorType.BASE_CHARACTER_HAND_RIGHT, this.firstPerson);

		if(hand == null || !SetItem(item)){
			Hide();
			return;
		}

		if(!this.shown){
			this.shown = true;
			this.visual.SetActive(true);
		}

		// The model of the picture is 1 block wide
		this.visual.transform.localScale = Vector3.one * (Mathf.Abs(hand.lossyScale.x) * PICTURE_SIZE);
		this.visual.transform.SetPositionAndRotation(hand.TransformPoint(HAND_OFFSET), Quaternion.LookRotation(camera.transform.forward, camera.transform.up));
	}

	public void Hide(){
		if(!this.shown)
			return;

		this.shown = false;

		if(this.visual != null)
			this.visual.SetActive(false);
	}

	public void Dispose(){
		if(this.visual != null)
			GameObject.Destroy(this.visual);

		this.visual = null;
		this.itemEntity = null;
		this.itemID = 0;
		this.shown = false;
	}

	private bool IsInHand(AnimationHandler character, ushort item){
		AttackDefinition attack;
		float seconds;
		int state;

		if(character == null || !character.TryGetBaseState(this.firstPerson, out state, out seconds))
			return false;
		if(state != PlayerActionController.THROW_AIM_HASH && state != PlayerActionController.THROW_HASH && state != PlayerActionController.THROW_END_HASH)
			return false;
		if(item >= ItemLoader.GetItemCount())
			return false;

		attack = ItemLoader.GetItem(item).GetThrowAttack();

		if(attack == null)
			return false;

		return state != PlayerActionController.THROW_HASH || seconds < attack.releaseSeconds;
	}

	// Makes the picture the first time, then only changes what it shows
	private bool SetItem(ushort item){
		if(this.visual != null && this.itemID == item)
			return true;

		if(this.visual == null){
			if(this.cl.projectileVisuals == null)
				return false;

			this.visual = this.cl.projectileVisuals.CreateItemVisual(item);

			if(this.visual == null)
				return false;

			this.visual.name = "HeldThrowItem";
			this.itemEntity = this.visual.GetComponent<ItemEntity>();
			this.shown = true;

			// Opaque first-person meshes are drawn by the FirstPersonOverlay
			if(this.firstPerson)
				FirstPersonOverlay.SetViewmodelLayer(this.visual);
		}

		this.itemID = item;
		this.itemEntity.SetItemStack(new ItemStack(item, 1));
		this.itemEntity.BuildMesh();
		return true;
	}
}
