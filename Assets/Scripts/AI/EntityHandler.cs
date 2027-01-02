using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;

public class EntityHandler
{
	// Unity Reference
	private ChunkLoader cl;
	private PlayerModelHandler playerModelHandler;

	private Dictionary<ulong, CharacterSheet> playerSheet;
	// Blocks above the feet of a player its hurt sound comes from
	private static readonly float PLAYER_SOUND_HEIGHT = 1.2f;

	private Dictionary<ulong, GameObject> playerObject;
	private Dictionary<ulong, Transform> playerHead;

	private Dictionary<ulong, AnimationHandler> playerAnimations;
	private Dictionary<ulong, Dictionary<int, AnimationData>> pendingPlayerAnimations;
	private Dictionary<ulong, Dictionary<int, float>> pendingPlayerAnimatorParameters;
	private Dictionary<ulong, ushort> playerItem;
	private Dictionary<ulong, bool> playerItemOrActionInHand;
	// Item connected to the selected action of each player (0 when they hold an item), and its picture in their hand while they throw it
	private Dictionary<ulong, ushort> playerConnectedItem = new Dictionary<ulong, ushort>();
	private Dictionary<ulong, HeldThrowItem> playerHeldThrows = new Dictionary<ulong, HeldThrowItem>();
	private Dictionary<ulong, ItemEntity> dropObject;
	private Dictionary<ulong, GameObject> mobObject;
	// Animator and face of each MOB
	private Dictionary<ulong, MobVisual> mobVisuals;
	// MOBs whose health bar may be visible: they target the local player, were hurt recently, or their bar is fading out (EnemyHealthBars)
	private List<MobVisual> barVisuals;
	// Hitbox of each MOB (its definition's), used to refuse placing voxels inside it
	private Dictionary<ulong, Vector3> mobHitbox;
	private MobModelCache mobModels;
	private Dictionary<ulong, int> playerBattleStyle;
	private Dictionary<ulong, int> playerCarryStyle;
	private Dictionary<ulong, Dictionary<string, EntitySFXData>> playerActiveLoopSFX;
	private Dictionary<ulong, Dictionary<string, EntityVFXData>> playerActiveVFX;
	private HashSet<ulong> playerEffectsNeedReapply;
	private Dictionary<ulong, Dictionary<BoneAnchorType, AttachmentAnchorState>> playerAttachmentAnchors;
	private Dictionary<ulong, AttachmentItems> playerAttachmentItems;
	private Dictionary<ulong, PendingItemHold> pendingItemHolds;
	private List<ulong> cachedPendingHoldCodes;
	private List<string> cachedSFXNames = new List<string>();
	private GameObject droppedItemBase = GameObject.Find("----- PrefabModels -----/DroppedItemBase");

	private int currentTogglingCounter;

	private static readonly int MAX_COUNTER_VALUE = 4;
	private static readonly string SHEATHE_STATE = "Weapon Sheathe";
	private static readonly string CARRY_STOW_STATE = "Carry Stow";
	private static readonly float SHEATHE_START_GRACE_TIME = 0.5f;
	private static readonly float SHEATHE_MAX_WAIT_TIME = 3f;
	private static RuntimeAnimatorController BASE_CONTROLLER;


	public EntityHandler(ChunkLoader cl){
		this.playerSheet = new Dictionary<ulong, CharacterSheet>();
		this.playerObject = new Dictionary<ulong, GameObject>();
		this.playerHead = new Dictionary<ulong, Transform>();
		this.playerItem = new Dictionary<ulong, ushort>();
		this.dropObject = new Dictionary<ulong, ItemEntity>();
		this.mobObject = new Dictionary<ulong, GameObject>();
		this.mobVisuals = new Dictionary<ulong, MobVisual>();
		this.barVisuals = new List<MobVisual>();
		this.mobHitbox = new Dictionary<ulong, Vector3>();
		this.playerAnimations = new Dictionary<ulong, AnimationHandler>();
		this.pendingPlayerAnimations = new Dictionary<ulong, Dictionary<int, AnimationData>>();
		this.pendingPlayerAnimatorParameters = new Dictionary<ulong, Dictionary<int, float>>();
		this.playerBattleStyle = new Dictionary<ulong, int>();
		this.playerCarryStyle = new Dictionary<ulong, int>();
		this.playerActiveLoopSFX = new Dictionary<ulong, Dictionary<string, EntitySFXData>>();
		this.playerActiveVFX = new Dictionary<ulong, Dictionary<string, EntityVFXData>>();
		this.playerEffectsNeedReapply = new HashSet<ulong>();
		this.playerAttachmentAnchors = new Dictionary<ulong, Dictionary<BoneAnchorType, AttachmentAnchorState>>();
		this.playerAttachmentItems = new Dictionary<ulong, AttachmentItems>();
		this.playerItemOrActionInHand = new Dictionary<ulong, bool>();
		this.pendingItemHolds = new Dictionary<ulong, PendingItemHold>();
		this.cachedPendingHoldCodes = new List<ulong>();
		this.cl = cl;
		this.playerModelHandler = cl.playerModelHandler;
		this.mobModels = new MobModelCache(cl.playerModelHandler.characterMaskMaterial);
		BASE_CONTROLLER = AnimationLoader.GetController("BASE_Character");
	}

	/*
	Runs through all entities in Handler to verify which ones are bordering RenderDistance and cannot be rendered
	*/
	public void RunEntityActivation(){
		currentTogglingCounter = currentTogglingCounter % MAX_COUNTER_VALUE;

		if(currentTogglingCounter == 0){
			foreach(ulong u in playerObject.Keys){
				SetPlayerActive(u, this.cl.playerPositionHandler.IsInPlayerRenderDistance(this.playerObject[u].transform.position));
				ApplyPendingPlayerAnimations(u);
			}
		}
		else if(currentTogglingCounter == 1){
			foreach(ItemEntity ie in dropObject.Values){
				ie.SetVisible(this.cl.playerPositionHandler.IsInPlayerRenderDistance(ie.transform.position));
			}
		}
		else if(currentTogglingCounter == 2){
			foreach(GameObject mob in this.mobObject.Values){
				mob.SetActive(this.cl.playerPositionHandler.IsInPlayerRenderDistance(mob.transform.position));
			}
		}

		currentTogglingCounter++;
	}

	public void RunSingleActivation(EntityType type, ulong code, float3 pos){
		if(!Contains(type, code))
			return;

		if(type == EntityType.PLAYER){
			SetPlayerActive(code, this.cl.playerPositionHandler.IsInPlayerRenderDistance(pos));
			ApplyPendingPlayerAnimations(code);
		}
		else if(type == EntityType.DROP){
			this.dropObject[code].SetVisible(this.cl.playerPositionHandler.IsInPlayerRenderDistance(pos));
		}
		else if(type == EntityType.MOB){
			this.mobObject[code].SetActive(this.cl.playerPositionHandler.IsInPlayerRenderDistance(pos));
		}
	}


	// Only works while there is no other EntityTypes here other than player
	public bool Contains(EntityType type, ulong code){
		if(type == EntityType.PLAYER)
			return this.playerObject.ContainsKey(code);
		else if(type == EntityType.DROP)
			return this.dropObject.ContainsKey(code);
		else if(type == EntityType.MOB)
			return this.mobObject.ContainsKey(code);
		return false;
	}

	// Whether a voxel (absolute world coordinates) is inside a remote player. Their positions are interpolated, so the Server has the final say
	public bool IsVoxelOccupiedByPlayer(int x, int y, int z){
		CharacterSheet sheet;
		Transform t;
		Race race;

		foreach(KeyValuePair<ulong, GameObject> pair in this.playerObject){
			if(pair.Value == null)
				continue;

			t = pair.Value.transform;
			race = this.playerSheet.TryGetValue(pair.Key, out sheet) && sheet != null ? sheet.GetRace() : Race.HUMAN;

			if(PlayerHitbox.OverlapsVoxel(WorldOrigin.ToAbsolute(t.position), t.eulerAngles.y, PlayerHitbox.GetScale(race), x, y, z))
				return true;
		}

		return false;
	}

	// Whether a voxel (absolute world coordinates) is inside a MOB. Their positions are interpolated, so the Server has the final say
	public bool IsVoxelOccupiedByMob(int x, int y, int z){
		GameObject mob;

		foreach(KeyValuePair<ulong, Vector3> pair in this.mobHitbox){
			if(!this.mobObject.TryGetValue(pair.Key, out mob) || mob == null)
				continue;

			if(EntityHitbox.OverlapsVoxel(WorldOrigin.ToAbsolute(mob.transform.position), pair.Value, x, y, z))
				return true;
		}

		return false;
	}

	/*
	Debug (SeeHitboxes): the hitbox of every entity of a type this client shows, in Unity coordinates. feet is the middle of the
	bottom of each box and sizes its size (its definition's hitbox). Entities out of render distance are left out
		PLAYER: the other players (the local player isn't one of them). MOB and DROP: every one shown. Other types add nothing
	*/
	public void GetHitboxes(EntityType type, List<Vector3> feet, List<Vector3> sizes){
		Vector3 size;
		GameObject mob;

		if(type == EntityType.PLAYER){
			size = EntityLoader.GetDefinition(PlayerAI.DEFINITION_NAME).hitbox;

			foreach(GameObject player in this.playerObject.Values){
				if(player == null || !player.activeSelf)
					continue;

				feet.Add(player.transform.position);
				sizes.Add(size);
			}
		}
		else if(type == EntityType.MOB){
			foreach(KeyValuePair<ulong, Vector3> pair in this.mobHitbox){
				if(!this.mobObject.TryGetValue(pair.Key, out mob) || mob == null || !mob.activeSelf)
					continue;

				feet.Add(mob.transform.position);
				sizes.Add(pair.Value);
			}
		}
		else if(type == EntityType.DROP){
			size = EntityLoader.GetDefinition(DroppedItemAI.DEFINITION_NAME).hitbox;

			foreach(ItemEntity drop in this.dropObject.Values){
				if(drop == null || !drop.IsVisible())
					continue;

				feet.Add(drop.transform.position);
				sizes.Add(size);
			}
		}
	}

	public void AddPlayer(ulong code, float3 pos, float3 dir){
		GameObject go = GameObject.Instantiate(GameObject.Find("----- PrefabModels -----/PlayerModel"), new Vector3(pos.x, pos.y, pos.z), Quaternion.Euler(0, dir.y, 0));

		go.name = "Player_" + code;
		go.AddComponent<EntityVoxelLight>().SetChunkLoader(this.cl);
		this.playerObject.Add(code, go);
		this.playerHead.Add(code, go.transform.Find("Camera"));
		this.playerItem.Add(code, 0);
		this.playerItemOrActionInHand.Add(code, true);
		this.playerConnectedItem.Add(code, 0);
		this.playerAnimations.Add(code, null);
		this.pendingPlayerAnimations.Add(code, new Dictionary<int, AnimationData>());
		this.pendingPlayerAnimatorParameters.Add(code, new Dictionary<int, float>());
		this.playerBattleStyle.Add(code, -1);
		this.playerCarryStyle.Add(code, BattleStyleDeterminator.NO_CARRY);
		this.playerActiveLoopSFX.Add(code, new Dictionary<string, EntitySFXData>());
		this.playerActiveVFX.Add(code, new Dictionary<string, EntityVFXData>());
		this.playerAttachmentAnchors.Add(code, new Dictionary<BoneAnchorType, AttachmentAnchorState>());
		this.playerAttachmentItems.Add(code, AttachmentItems.NONE);
		RunSingleActivation(EntityType.PLAYER, code, pos);
	}

	public void AddPlayerSheet(ulong code, CharacterSheet sheet){
		if(this.playerSheet.ContainsKey(code)){
			this.playerSheet[code] = sheet;
		}
		else{
			this.playerSheet.Add(code, sheet);
		}
	}

	public bool UpdatePlayerModel(ulong code, CharacterAppearance app, bool isMale){
		if(this.playerObject.ContainsKey(code)){
			this.playerModelHandler.DeleteModel(this.playerObject[code]);

			this.playerObject[code] = this.playerModelHandler.BuildModel(this.playerObject[code], app, isMale, code);
			this.playerHead[code] = this.playerObject[code].transform.Find("Camera");
			this.playerAnimations[code] = this.playerObject[code].GetComponent<AnimationHandler>();

			if(code != Configurations.accountID){
				SetPlayerBattleStyle(code, this.playerSheet[code].GetBattleStyleCode());
			}

			// Model rebuild destroys SFX and VFX attached to bones
			this.playerEffectsNeedReapply.Add(code);
			ApplyPendingPlayerAnimations(code);

			return true;
		}
		return false;
	}

	public void SetPlayerBattleStyle(ulong code, int style){
		if(!this.playerBattleStyle.ContainsKey(code))
			return;

		int carryStyle = BattleStyleDeterminator.GetCarryStyleCode(style, this.playerAttachmentItems[code]);

		if(this.playerBattleStyle[code] == style && this.playerCarryStyle[code] == carryStyle)
			return;

		bool isMale = this.playerSheet[code].GetGender();
		this.playerBattleStyle[code] = style;
		this.playerCarryStyle[code] = carryStyle;

		BattleStyleData bsd = AnimationLoader.GetBattleStyle(style);

		// Cached override controller (StyleAnimationCache): no clips are loaded nor controllers built here
		this.playerAnimations[code].GetThirdPersonAnimator().runtimeAnimatorController = StyleAnimationCache.GetController(BASE_CONTROLLER, style, carryStyle);
		this.playerSheet[code].SetBattleStyleCode(style);
		this.playerAnimations[code].CreateAttachments(bsd, this.playerAttachmentItems[code], carryStyle);
		ApplyAttachmentAnchors(code);

		// Attachments are replaced, destroying SFX and VFX attached to them
		this.playerEffectsNeedReapply.Add(code);
		ApplyPendingPlayerAnimations(code);
	}

	/*
	Handles a BattleStyle change received from the Server, resetting attachments to their default anchors when the style or the carried off-hand style differs
		If both are the same, only the attachment materials are refreshed with the newly equipped items
		If the player model wasn't built yet, the data is kept and applied when the model is built
	*/
	public void ChangePlayerBattleStyle(ulong code, int style, AttachmentItems items){
		if(!this.playerBattleStyle.ContainsKey(code))
			return;

		AttachmentItems previousItems = this.playerAttachmentItems[code];
		bool itemsChanged = !previousItems.Equals(items);
		int knownStyle = GetKnownBattleStyle(code);
		int knownCarryStyle = knownStyle == -1 ? BattleStyleDeterminator.NO_CARRY : BattleStyleDeterminator.GetCarryStyleCode(knownStyle, previousItems);
		int carryStyle = BattleStyleDeterminator.GetCarryStyleCode(style, items);

		this.playerAttachmentItems[code] = items;

		// Attachments go back to their default anchors, destroying the VFX and anchored SFX in them, as it happens in the owner
		// Style changes always sheathe the weapon, so its moving voxel light goes away too
		if(knownStyle != style || knownCarryStyle != carryStyle){
			this.playerAttachmentAnchors[code].Clear();
			ClearPlayerVFX(code);
			ClearPlayerAnchoredSFX(code);
			this.cl.voxelLightHandler.Remove(new EntityID(EntityType.PLAYER, code));
		}

		if(this.playerAnimations[code] == null || !this.playerSheet.ContainsKey(code)){
			if(this.playerSheet.ContainsKey(code))
				this.playerSheet[code].SetBattleStyleCode(style);
			return;
		}

		if(this.playerBattleStyle[code] == style && this.playerCarryStyle[code] == carryStyle){
			if(itemsChanged)
				this.playerAnimations[code].RefreshAttachmentMaterials(items);
			return;
		}

		SetPlayerBattleStyle(code, style);
	}

	// Receives an attachment anchor switch for a remote player. Applied right away if the attachment exists, otherwise after attachments are created
	public void PlayerAttachmentAnchor(ulong code, BoneAnchorType origin, BoneAnchorType target, bool flip, float heightOffset){
		if(!this.playerAttachmentAnchors.ContainsKey(code))
			return;

		if(!AttachmentAnchorState.Apply(this.playerAttachmentAnchors[code], origin, target, flip, heightOffset))
			return;

		if(this.playerAnimations[code] != null && this.playerAnimations[code].ContainsAttachment(origin, false))
			this.playerAnimations[code].SwitchAttachments(false, origin, target, heightOffset, flip);
	}

	// Moves freshly created attachments from their default anchors to the ones informed by the Server
	private void ApplyAttachmentAnchors(ulong code){
		if(!this.playerAttachmentAnchors.ContainsKey(code))
			return;

		foreach(KeyValuePair<BoneAnchorType, AttachmentAnchorState> item in this.playerAttachmentAnchors[code]){
			this.playerAnimations[code].SwitchAttachments(false, item.Key, item.Value.anchor, item.Value.heightOffset, item.Value.flip);
		}
	}

	// Gets the last known BattleStyle of a player, even if the attachments were not created yet
	private int GetKnownBattleStyle(ulong code){
		if(this.playerBattleStyle[code] != -1)
			return this.playerBattleStyle[code];
		if(this.playerSheet.ContainsKey(code))
			return this.playerSheet[code].GetBattleStyleCode();
		return -1;
	}

	public void AddItem(ulong code, float3 pos, float3 dir, ItemStack its){
		ItemEntity newItemEntity = GameObject.Instantiate(this.droppedItemBase, pos, Quaternion.Euler(dir.x, dir.y, dir.z)).GetComponent<ItemEntity>();
		newItemEntity.SetItemStack(its);
		newItemEntity.gameObject.AddComponent<EntityVoxelLight>().SetChunkLoader(this.cl);

		this.dropObject.Add(code, newItemEntity);
		RunSingleActivation(EntityType.DROP, code, pos);
	}

	// Creates a MOB from the model of its definition. Returns false if it has no usable model (the MOB is then ignored by this client)
	public bool AddMob(ulong code, ushort definitionID, float3 pos, float yaw){
		MobVisual visual = this.mobModels.Instantiate(definitionID, code, new Vector3(pos.x, pos.y, pos.z), yaw);

		if(visual == null)
			return false;

		visual.root.AddComponent<EntityVoxelLight>().SetChunkLoader(this.cl);
		this.mobObject.Add(code, visual.root);
		this.mobVisuals.Add(code, visual);
		this.mobHitbox[code] = EntityLoader.GetDefinition(definitionID).hitbox;
		RunSingleActivation(EntityType.MOB, code, pos);
		return true;
	}

	public void SetMobTransform(ulong code, Vector3 pos, float yaw){
		GameObject mob;

		if(this.mobObject.TryGetValue(code, out mob))
			mob.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
	}

	public void SetMobFlags(ulong code, byte flags){
		MobVisual visual;

		if(this.mobVisuals.TryGetValue(code, out visual))
			visual.SetFlags(flags);
	}

	// Brain state of a MOB: changes its stance and expression
	public void SetMobState(ulong code, byte state){
		MobVisual visual;

		if(this.mobVisuals.TryGetValue(code, out visual))
			visual.SetState(state);
	}

	// Health and poise of a MOB, kept for health bars. Losing health shows its hurt face and its health bar, and plays its hurt sound, or its death sound at 0
	public void SetMobHealth(ulong code, ushort health, ushort maxHealth, ushort poise, ushort maxPoise){
		MobVisual visual;

		if(!this.mobVisuals.TryGetValue(code, out visual))
			return;

		if(visual.SetHealth(health, maxHealth, poise, maxPoise)){
			visual.ShowHurt();
			visual.PlayHurtSound(this.cl.mobSounds);

			// A killing blow shows no bar (MobVisual.IsDying)
			if(!visual.IsDying())
				AddBar(visual);
		}
	}

	// A player lost health or died (PLAYERHURT): plays its hurt or death sound, without a direction for the local player
	public void PlayerHurt(ulong code, bool died){
		GameObject player;

		if(this.cl.combatSounds == null)
			return;

		if(code == Configurations.accountID)
			this.cl.combatSounds.PlayPlayerHurt(this.cl.playerCharacter.transform.position, died, false);
		else if(this.playerObject.TryGetValue(code, out player) && player != null && player.activeInHierarchy)
			this.cl.combatSounds.PlayPlayerHurt(player.transform.position + Vector3.up * PLAYER_SOUND_HEIGHT, died, true);
	}

	// The weapon of a player broke (WEAPONBREAK): plays its sound, without a direction for the local player
	public void PlayerWeaponBreak(ulong code){
		GameObject player;

		if(this.cl.combatSounds == null)
			return;

		if(code == Configurations.accountID)
			this.cl.combatSounds.PlayWeaponBreak(this.cl.playerCharacter.transform.position, false);
		else if(this.playerObject.TryGetValue(code, out player) && player != null && player.activeInHierarchy)
			this.cl.combatSounds.PlayWeaponBreak(player.transform.position + Vector3.up * PLAYER_SOUND_HEIGHT, true);
	}

	// The player a MOB targets (MOBTARGET, MOBSPAWN). A MOB that targets the local player shows its health bar
	public void SetMobTarget(ulong code, ulong accountID){
		MobVisual visual;

		if(!this.mobVisuals.TryGetValue(code, out visual))
			return;

		visual.targetsLocalPlayer = accountID != 0 && accountID == Configurations.accountID;

		if(visual.targetsLocalPlayer)
			AddBar(visual);
	}

	// MOBs whose health bar may be visible (EnemyHealthBars removes those whose bar faded out)
	public List<MobVisual> GetBarVisuals(){return this.barVisuals;}

	public void AddBar(MobVisual visual){
		if(visual.barIndex >= 0)
			return;

		visual.barIndex = this.barVisuals.Count;
		this.barVisuals.Add(visual);
	}

	public void RemoveBar(MobVisual visual){
		int index = visual.barIndex;
		int last = this.barVisuals.Count - 1;

		if(index < 0)
			return;

		this.barVisuals[index] = this.barVisuals[last];
		this.barVisuals[index].barIndex = index;
		this.barVisuals.RemoveAt(last);
		visual.barIndex = -1;
	}

	// A MOB plays an animator state once (MOBANIM)
	public void PlayMobAnimation(ulong code, int stateHash){
		MobVisual visual;

		if(this.mobVisuals.TryGetValue(code, out visual))
			visual.PlayAction(stateHash);
	}

	// Animates every MOB and its face. Once per frame, after SmoothMovement placed them
	public void UpdateMobVisuals(float deltaTime){
		foreach(MobVisual visual in this.mobVisuals.Values)
			visual.Tick(deltaTime, this.cl.slashTrails, this.cl.combatSounds, this.cl.mobSounds);
	}

	// Gives every shown remote player and living MOB to the FootstepHandler. Once per frame, after SmoothMovement placed them
	public void UpdateFootsteps(FootstepHandler footsteps){
		CharacterSheet sheet;
		MobVisual visual;
		Vector3 hitbox, scale;
		Race race;

		foreach(KeyValuePair<ulong, GameObject> pair in this.playerObject){
			if(pair.Value == null || !pair.Value.activeSelf)
				continue;

			race = this.playerSheet.TryGetValue(pair.Key, out sheet) && sheet != null ? sheet.GetRace() : Race.HUMAN;
			scale = PlayerHitbox.GetScale(race);
			footsteps.TickPlayer(pair.Key, pair.Value.transform.position, PlayerHitbox.GetHeight(scale), PlayerHitbox.GetRadius(scale));
		}

		foreach(KeyValuePair<ulong, GameObject> pair in this.mobObject){
			if(pair.Value == null || !pair.Value.activeSelf)
				continue;
			if(!this.mobVisuals.TryGetValue(pair.Key, out visual) || visual.IsDying())
				continue;
			if(!this.mobHitbox.TryGetValue(pair.Key, out hitbox))
				continue;

			footsteps.TickMob(pair.Key, pair.Value.transform.position, hitbox.y, hitbox.x * 0.5f, visual.IsGrounded());
		}
	}

	// States are identified by their short name hash (Animator.StringToHash)
	public void AnimateBone(ulong code, int stateHash, int layer){
		if(!this.playerAnimations.ContainsKey(code))
			return;

		if(!CanProcessPlayerAnimations(code)){
			this.pendingPlayerAnimations[code][layer] = new AnimationData(stateHash, layer);
			return;
		}

		this.playerAnimations[code].Play(stateHash, layer);
	}

	// Places a remote player in its interpolated pose. Yaw rotates the body and pitch rotates the head
	public void SetPlayerTransform(ulong code, Vector3 pos, float yaw, float pitch){
		if(!this.playerObject.ContainsKey(code))
			return;

		this.playerObject[code].transform.SetPositionAndRotation(pos, Quaternion.Euler(0, yaw, 0));

		if(this.playerHead[code] != null)
			this.playerHead[code].localRotation = Quaternion.Euler(pitch, 0, 0);

		EntityID id = new EntityID(EntityType.PLAYER, code);

		if(this.cl.voxelLightHandler.Contains(id)){
			this.cl.voxelLightHandler.UpdatePosition(id, pos);
		}
	}

	public Dictionary<ulong, ItemEntity>.ValueCollection GetDroppedItems(){
		return this.dropObject.Values;
	}

	public void SetItemPosition(ulong code, Vector3 newPos){
		if(!this.dropObject.ContainsKey(code))
			return;

		this.dropObject[code].gameObject.transform.position = newPos;
	}

	// ...
	public void Remove(EntityType type, ulong code){
		// Deletion commands may arrive for entities this client never received or already removed
		if(!Contains(type, code))
			return;

		if(type == EntityType.PLAYER){
			UpdatePlayerItem(code, 0, 0, true, 1);
			ClearPlayerVFX(code);
			this.cl.voxelLightHandler.Remove(new EntityID(type, code));
			
			this.playerObject[code].SetActive(false);
			GameObject.Destroy(this.playerObject[code]);
			this.playerHead.Remove(code);
			this.playerObject.Remove(code);
			this.playerItem.Remove(code);
			this.playerItemOrActionInHand.Remove(code);
			this.playerConnectedItem.Remove(code);
			if(this.playerHeldThrows.TryGetValue(code, out HeldThrowItem removedThrow))
				removedThrow.Dispose();
			this.playerHeldThrows.Remove(code);
			this.playerSheet.Remove(code);
			this.playerAnimations.Remove(code);
			this.pendingPlayerAnimations.Remove(code);
			this.pendingPlayerAnimatorParameters.Remove(code);
			this.playerBattleStyle.Remove(code);
			this.playerCarryStyle.Remove(code);
			this.playerActiveLoopSFX.Remove(code);
			this.playerActiveVFX.Remove(code);
			this.playerEffectsNeedReapply.Remove(code);
			this.playerAttachmentAnchors.Remove(code);
			this.playerAttachmentItems.Remove(code);
			this.pendingItemHolds.Remove(code);
			this.cl.sfx.RemoveEntitySFX(new EntityID(type, code));
		}
		else if(type == EntityType.DROP){
			this.dropObject[code].gameObject.SetActive(false);
			GameObject.Destroy(this.dropObject[code].gameObject);
			this.dropObject.Remove(code);
		}
		else if(type == EntityType.MOB){
			this.mobObject[code].SetActive(false);
			GameObject.Destroy(this.mobObject[code]);
			this.mobObject.Remove(code);
			if(this.mobVisuals.TryGetValue(code, out MobVisual removedVisual))
				RemoveBar(removedVisual);
			this.mobVisuals.Remove(code);
			this.mobHitbox.Remove(code);
		}
	}

	public void ToggleItemAnimation(EntityType type, ulong code, float f){
		if(type == EntityType.DROP){
			if(this.dropObject.ContainsKey(code)){
				if(f == 1f){
					this.dropObject[code].PlayRotationAnimation();
				}
				else{
					this.dropObject[code].PlaySpinAnimation();
				}
			}
		}
	}

	// Parameters are identified by Animator.StringToHash
	public void SetAnimatorParameter(EntityType type, ulong code, int parameterHash, float val){
		if(!Contains(type, code))
			return;

		if(type == EntityType.PLAYER){
			if(!CanProcessPlayerAnimations(code)){
				this.pendingPlayerAnimatorParameters[code][parameterHash] = val;
				return;
			}

			this.playerAnimations[code].SetParameterValue(parameterHash, val, false);
		}
	}

	public CharacterSheet GetPlayerSheet(ulong code){
		return this.playerSheet[code];
	}

	public GameObject GetEntityObject(EntityID id){
		if(id.type == EntityType.PLAYER){
			if(id.code == this.cl.playerAccountID){
				return this.cl.audioListenerObject;
			}

			return this.playerObject[id.code];
		}
		if(id.type == EntityType.MOB)
			return this.mobObject[id.code];

		return this.playerObject[id.code];
	}

	public GameObject GetEntityMiddle(EntityID id){
		if(id.type == EntityType.PLAYER){
			return GetEntityObject(id).transform.Find("MiddlePoint").gameObject;
		}
		else{
			return GetEntityObject(id);
		}
	}

	public Light GetPointLight(EntityType type, ulong code){
		if(type == EntityType.PLAYER){
			if(this.playerObject.ContainsKey(code)){
				return this.playerObject[code].GetComponentInChildren<Light>();
			}
		}

		return null;
	}

	private bool CanProcessPlayerAnimations(ulong code){
		return this.playerAnimations.ContainsKey(code) &&
			this.playerAnimations[code] != null &&
			this.playerObject[code].activeInHierarchy &&
			this.playerAnimations[code].GetThirdPersonAnimator().isActiveAndEnabled;
	}

	private void ApplyPendingPlayerAnimations(ulong code){
		if(!CanProcessPlayerAnimations(code))
			return;

		foreach(AnimationData animationData in this.pendingPlayerAnimations[code].Values){
			this.playerAnimations[code].Play(animationData.stateHash, animationData.layer);
		}

		foreach(KeyValuePair<int, float> parameter in this.pendingPlayerAnimatorParameters[code]){
			this.playerAnimations[code].SetParameterValue(parameter.Key, parameter.Value, false);
		}

		this.pendingPlayerAnimations[code].Clear();
		this.pendingPlayerAnimatorParameters[code].Clear();

		if(this.playerEffectsNeedReapply.Contains(code)){
			this.playerEffectsNeedReapply.Remove(code);
			ReapplyPlayerLoopSFX(code);
			ReapplyPlayerVFX(code);
		}
	}

	// Sets the active state of a player object, flagging its looping SFX and VFX to be rebuilt when it becomes visible again
	private void SetPlayerActive(ulong code, bool active){
		if(active && !this.playerObject[code].activeSelf)
			this.playerEffectsNeedReapply.Add(code);

		this.playerObject[code].SetActive(active);
	}

	/*
	Receives an SFX operation for a remote player
		Looping SFX are tracked so they can be rebuilt if the player model is not ready, rebuilt or out of sight
		One-shot SFX are dropped if the player can't currently be processed
	*/
	public void PlayerSFX(ulong code, EntityEffectOperation operation, EntitySFXData sfx){
		if(!this.playerObject.ContainsKey(code))
			return;

		EntityID id = new EntityID(EntityType.PLAYER, code);

		if(operation == EntityEffectOperation.DESTROY){
			this.playerActiveLoopSFX[code].Remove(sfx.name);
			this.cl.sfx.RemoveEntitySFX(id, sfx.name);
			return;
		}

		if(!AudioLoader.IsSound(sfx.name))
			return;

		if(sfx.isLoop)
			this.playerActiveLoopSFX[code][sfx.name] = sfx;

		if(!CanProcessPlayerAnimations(code)){
			if(sfx.isLoop)
				this.playerEffectsNeedReapply.Add(code);
			return;
		}

		LoadPlayerSFX(code, sfx);
	}

	// Rebuilds all looping SFX of a remote player
	private void ReapplyPlayerLoopSFX(ulong code){
		if(!this.playerActiveLoopSFX.ContainsKey(code))
			return;

		EntityID id = new EntityID(EntityType.PLAYER, code);

		foreach(EntitySFXData sfx in this.playerActiveLoopSFX[code].Values){
			this.cl.sfx.RemoveEntitySFX(id, sfx.name);
			LoadPlayerSFX(code, sfx);
		}
	}

	private void LoadPlayerSFX(ulong code, EntitySFXData sfx){
		Transform parent = null;

		if(sfx.hasAnchor){
			GameObject attachment = this.playerAnimations[code].GetAttachment(sfx.anchor, false);

			if(attachment != null)
				parent = attachment.transform;
		}

		this.cl.sfx.LoadEntitySFX(sfx.name, new EntityID(EntityType.PLAYER, code), parent:parent, localPosition:sfx.GetOffset());
	}

	/*
	Receives a VFX operation for a remote player
		Active VFX are tracked so they can be rebuilt if the player model is not ready, rebuilt or out of sight
		They are built in the Third Person attachment of their anchor
	*/
	public void PlayerVFX(ulong code, EntityEffectOperation operation, EntityVFXData vfx){
		if(!this.playerObject.ContainsKey(code))
			return;

		if(operation == EntityEffectOperation.DESTROY){
			this.playerActiveVFX[code].Remove(vfx.name);
			this.cl.vfx.Remove(code, vfx.name);
			return;
		}

		if(operation != EntityEffectOperation.CREATE)
			return;

		this.playerActiveVFX[code][vfx.name] = vfx;

		if(!CanProcessPlayerAnimations(code)){
			this.playerEffectsNeedReapply.Add(code);
			return;
		}

		LoadPlayerVFX(code, vfx);
	}

	// Rebuilds all VFX of a remote player. VFXLoader replaces any previous VFX with the same name
	private void ReapplyPlayerVFX(ulong code){
		if(!this.playerActiveVFX.ContainsKey(code))
			return;

		foreach(EntityVFXData vfx in this.playerActiveVFX[code].Values){
			LoadPlayerVFX(code, vfx);
		}
	}

	private void LoadPlayerVFX(ulong code, EntityVFXData vfx){
		GameObject visualEffect = vfx.Build(this.playerAnimations[code].GetAttachment(vfx.anchor, false), false);

		if(visualEffect != null)
			this.cl.vfx.Add(code, visualEffect);
	}

	// Stops tracking and removes every VFX of a remote player
	private void ClearPlayerVFX(ulong code){
		if(!this.playerActiveVFX.ContainsKey(code))
			return;

		foreach(string name in this.playerActiveVFX[code].Keys){
			this.cl.vfx.Remove(code, name);
		}

		this.playerActiveVFX[code].Clear();
	}

	// Stops tracking and removes every looping SFX of a remote player that is attached to a bone anchor, so they aren't rebuilt in new attachments
	private void ClearPlayerAnchoredSFX(ulong code){
		if(!this.playerActiveLoopSFX.ContainsKey(code))
			return;

		EntityID id = new EntityID(EntityType.PLAYER, code);

		this.cachedSFXNames.Clear();

		foreach(EntitySFXData sfx in this.playerActiveLoopSFX[code].Values){
			if(sfx.hasAnchor)
				this.cachedSFXNames.Add(sfx.name);
		}

		foreach(string name in this.cachedSFXNames){
			this.playerActiveLoopSFX[code].Remove(name);
			this.cl.sfx.RemoveEntitySFX(id, name);
		}
	}

	// Receives the creation or destruction of the moving voxel light of a remote player. Its position follows the player in SetPlayerTransform
	public void PlayerVoxelLight(ulong code, EntityEffectOperation operation, float radius){
		if(!this.playerObject.ContainsKey(code))
			return;

		EntityID id = new EntityID(EntityType.PLAYER, code);

		if(operation == EntityEffectOperation.CREATE)
			this.cl.voxelLightHandler.Add(id, this.playerObject[code].transform.position, radius);
		else if(operation == EntityEffectOperation.DESTROY)
			this.cl.voxelLightHandler.Remove(id);
	}

	/*
	Runs the Unhold event of the previous item/action and the Hold event of the new one for a remote player
		If the previous action sheathes the weapon, the Item's OnHoldClient is deferred until the Sheathe animation is over
		If a deferred Hold never ran, its Unhold is skipped
	*/
	public void UpdatePlayerItem(ulong playerCode, ushort id, ushort connectedItemId, bool isItem, byte quantity){
		if(!this.playerItem.ContainsKey(playerCode)){
			return;
		}

		// Two slots with the same action can use different items, like two kinds of pebbles
		this.playerConnectedItem[playerCode] = isItem ? (ushort)0 : connectedItemId;

		if(this.playerItem[playerCode] == id && this.playerItemOrActionInHand[playerCode] == isItem){
			return;
		}

		ushort oldItem = this.playerItem[playerCode];
		bool oldIsItem = this.playerItemOrActionInHand[playerCode];
		bool oldHoldWasPending = this.pendingItemHolds.Remove(playerCode);
		bool isSheathing = false;

		if(oldIsItem){
			if(!oldHoldWasPending)
				ItemLoader.GetItem(oldItem).OnUnholdClient(this.cl, new ItemStack(oldItem, 1), playerCode);
		}
		else{
			EntityAction oldAction = ActionLoader.GetAction(oldItem);
			oldAction.OnUnholdClient(this.cl, new ItemStack(connectedItemId, 1), playerCode);
			isSheathing = oldAction.SheathesOnUnhold();
		}

		this.playerItem[playerCode] = id;
		this.playerItemOrActionInHand[playerCode] = isItem;

		if(isItem){
			if(isSheathing && CanProcessPlayerAnimations(playerCode))
				this.pendingItemHolds.Add(playerCode, new PendingItemHold(id, quantity));
			else
				ItemLoader.GetItem(id).OnHoldClient(this.cl, new ItemStack(id, quantity), playerCode);
		}
		else{
			ActionLoader.GetAction(id).OnHoldClient(this.cl, new ItemStack(connectedItemId, 1), playerCode);
		}
	}

	// Runs every frame, after the Animators: shows what other players are about to throw in their hands (HeldThrowItem)
	public void UpdateHeldThrowItems(){
		HeldThrowItem held;

		foreach(KeyValuePair<ulong, ushort> pair in this.playerConnectedItem){
			if(pair.Key == Configurations.accountID)
				continue;

			if(!this.playerHeldThrows.TryGetValue(pair.Key, out held)){
				if(pair.Value == 0 || ItemLoader.GetItem(pair.Value).GetThrowAttack() == null)
					continue;

				held = new HeldThrowItem(this.cl, false);
				this.playerHeldThrows.Add(pair.Key, held);
			}

			if(CanProcessPlayerAnimations(pair.Key))
				held.LateUpdate(this.playerAnimations[pair.Key], pair.Value);
			else
				held.Hide();
		}
	}

	/*
	Runs every frame, releasing deferred Item Holds once the remote player's Sheathe animation is over
		The Sheathe animation state may arrive after the item change, so a grace time is given for it to start
	*/
	public void RunPendingItemHolds(){
		if(this.pendingItemHolds.Count == 0)
			return;

		PendingItemHold hold;

		this.cachedPendingHoldCodes.Clear();
		this.cachedPendingHoldCodes.AddRange(this.pendingItemHolds.Keys);

		foreach(ulong code in this.cachedPendingHoldCodes){
			hold = this.pendingItemHolds[code];
			hold.elapsed += Time.deltaTime;

			if(IsPendingHoldReady(code, ref hold)){
				this.pendingItemHolds.Remove(code);
				ItemLoader.GetItem(hold.id).OnHoldClient(this.cl, new ItemStack(hold.id, hold.quantity), code);
			}
			else{
				this.pendingItemHolds[code] = hold;
			}
		}
	}

	private bool IsPendingHoldReady(ulong code, ref PendingItemHold hold){
		if(hold.elapsed >= SHEATHE_MAX_WAIT_TIME || !CanProcessPlayerAnimations(code))
			return true;

		// The carried off-hand item is stowed together with the kit and may finish after the main Sheathe
		float carryTime = this.playerAnimations[code].GetAnimationTime(CARRY_STOW_STATE);

		if(carryTime >= 0f && carryTime < 1f)
			return false;

		float time = this.playerAnimations[code].GetAnimationTime(SHEATHE_STATE);

		if(time >= 0f)
			hold.sawSheathe = true;
		if(time >= 1f)
			return true;
		if(hold.sawSheathe)
			return time < 0f;

		return hold.elapsed >= SHEATHE_START_GRACE_TIME;
	}
}
