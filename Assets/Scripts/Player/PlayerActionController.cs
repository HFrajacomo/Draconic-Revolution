using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class PlayerActionController : MonoBehaviour {
	
	// Unity Reference
	public ChunkLoader cl;
	private AnimationHandler animationHandler;
	private PlayerMovement playerMovement;
	private Animator animator;
	private Animator animatorFP;

	// Flags
	private bool INIT = false;

	// Original Animators
	private RuntimeAnimatorController originalController;
	private RuntimeAnimatorController originalControllerFP;

	// Battle Style
	private int currentStyleCode;
	private int currentCarryCode = BattleStyleDeterminator.NO_CARRY;
	private bool currentCarryHasFP = false;
	private BattleStyleData currentStyle;
	private bool weaponSheathed = true;
	private int comboHit = 0;
	private AttachmentItems appliedAttachmentItems = AttachmentItems.NONE;
	private AttachmentItems pendingAttachmentItems = AttachmentItems.NONE;

	// Default Config
	private float hitWindowStart = .48f;
	private float attackExitTime = .8f;
	private HashSet<PlayerActionType> registeredAction;
	private Dictionary<PlayerActionType, int> registeredData;
	private HashSet<PlayerActionRestriction> restrictions;
	private Dictionary<PlayerActionRestriction, Coroutine> restrictionTimer;
	private HashSet<string> currentlyQueuedState;
	private List<string> playlist;
	private List<bool> overrideState;
	private List<bool> ignoreFP;
	private List<bool> ignoreTP;

	// NetCode
	private static List<AnimationData> statesPlayed;
	private NetMessage animationLayerMessage = new NetMessage(NetCode.SENDANIMATIONLAYER);
	private NetMessage animatorParameterMessage = new NetMessage(NetCode.SENDANIMATORPARAMETER);
	private Dictionary<string, float> lastParameterValue = new Dictionary<string, float>();
	private Dictionary<string, float> pendingParameterValue = new Dictionary<string, float>();
	private float nextParameterSend = 0f;

	// Sheathe Tracking
	private bool sheatheInProgress = false;
	private bool sheatheSeenTP = false;
	private bool sheatheSeenFP = false;
	private bool carryStowSeenTP = false;
	private bool carryStowSeenFP = false;
	private float sheatheTimeout = 0f;
	private static readonly string SHEATHE_STATE = "Weapon Sheathe";
	private static readonly string UNSHEATHE_STATE = "Weapon Unsheathe";
	private static readonly string CARRY_STOW_STATE = "Carry Stow";
	private static readonly string CARRY_DRAW_STATE = "Carry Draw";
	private static readonly string HAS_CARRY_PARAMETER = "HasCarry";
	private static readonly float SHEATHE_TIMEOUT_MARGIN = 0.25f;

	// Effects created by Animation Events of this player, removed if the events that would remove them are skipped
	private OwnedAnimationEffects ownedEffects = new OwnedAnimationEffects();

	// Animator Parameters
	private static readonly int IS_PLAYER_HASH = Animator.StringToHash("ISPLAYER");
	private static readonly int HAS_CARRY_HASH = Animator.StringToHash(HAS_CARRY_PARAMETER);
	private static readonly int SHEATHED_HASH = Animator.StringToHash("Sheathed");

	// Cache
	private float cachedTime;
	private PlayerMovementType lastMove;
	private int bottomLayerIndex = -1;
	private int lastBaseStateHash;
	private int lastBottomStateHash;
	private static readonly string BOTTOM_LAYER = "Bottom";
	// Death (see PlayerDeathHandler): only these states play while dead
	private bool isDead = false;
	private static readonly string DEATH_STATE = "Death";
	private static readonly string FALLEN_STATE = "Fallen";
	private static readonly string IDLE_STATE = "Idle";
	private static readonly string IDLE_WEAPON_STATE = "Idle Weapon";
	// Crafting (see CraftingEffects): its state plays in loop until the order is over
	private bool isCrafting = false;
	private static readonly string CRAFTING_STATE = "Crafting";
	private static readonly int CRAFTING_HASH = Animator.StringToHash(CRAFTING_STATE);
	// Throwing items (see PlayerThrow): the arm is held up while aiming, and a throw plays once over it
	private bool isThrowAiming = false;
	private bool isThrowing = false;
	private bool throwBlocksRun = false;
	public static readonly string THROW_AIM_STATE = "Throw Aim";
	public static readonly string THROW_STATE = "Throw";
	public static readonly string THROW_END_STATE = "Throw End";
	public static readonly int THROW_AIM_HASH = Animator.StringToHash(THROW_AIM_STATE);
	public static readonly int THROW_HASH = Animator.StringToHash(THROW_STATE);
	public static readonly int THROW_END_HASH = Animator.StringToHash(THROW_END_STATE);

	void Update(){
		if(!this.INIT)
			return;

		if(this.registeredAction.Contains(PlayerActionType.PRIMARY_ACTION)){
			if(this.comboHit >= 1){
				this.cachedTime = this.animationHandler.GetAnimationTime($"Attack {this.comboHit}");

				if(this.cachedTime != -1f){
					if(this.cachedTime >= this.hitWindowStart && this.cachedTime < this.attackExitTime && this.comboHit < this.currentStyle.GetComboHits()){
						this.comboHit++;
						AddAttackRestrictions();
						this.animator.SetInteger("Attack_Combo", this.comboHit);
						this.animatorFP.SetInteger("Attack_Combo", this.comboHit);
						this.registeredAction.Remove(PlayerActionType.PRIMARY_ACTION);
					}
				}
			}
			else if(this.comboHit == 0){
				this.comboHit++;
				this.animator.SetInteger("Attack_Combo", this.comboHit);
				this.animatorFP.SetInteger("Attack_Combo", this.comboHit);
				AddToPlaylist($"Attack {this.comboHit}");
				this.registeredAction.Remove(PlayerActionType.PRIMARY_ACTION);
				AddAttackRestrictions();
			}
		}

		SyncAnimatorParameters();
		RunNetcodeList();
	}

	/*
	Re-asserts the parameters that are only changed by state transitions of this controller
		Animators reset their parameters when (re)initialized, like when the Character is activated after joining,
		so values set while it was inactive would otherwise be lost
	*/
	private void SyncAnimatorParameters(){
		this.animator.SetBool(IS_PLAYER_HASH, true);
		this.animator.SetBool(HAS_CARRY_HASH, HasCarry());
		this.animator.SetBool(SHEATHED_HASH, this.weaponSheathed);
		this.animatorFP.SetBool(HAS_CARRY_HASH, this.currentCarryHasFP);
		this.animatorFP.SetBool(SHEATHED_HASH, this.weaponSheathed);
	}

	void LateUpdate(){
		if(!this.INIT)
			return;

		KeepCrafting();
		KeepThrowAim();
		RunPlaylist();
		TrackThrow();
		ResetCombo();
		TrackSheathe();
		SendPendingAnimatorValues();
	}

	public void Init(){
		if(this.INIT)
			return;

		this.INIT = true;
		this.animationHandler = this.gameObject.GetComponent<AnimationHandler>();
		this.playerMovement = this.gameObject.GetComponent<PlayerMovement>();
		this.animator = this.animationHandler.GetThirdPersonAnimator();
		this.animatorFP = this.animationHandler.GetFirstPersonAnimator();
		this.originalController = this.animator.runtimeAnimatorController;
		this.originalControllerFP = this.animatorFP.runtimeAnimatorController;
		this.registeredAction = new HashSet<PlayerActionType>();
		this.registeredData = new Dictionary<PlayerActionType, int>();
		this.playlist = new List<string>();
		this.overrideState = new List<bool>();
		this.ignoreFP = new List<bool>();
		this.ignoreTP = new List<bool>();
		this.restrictions = new HashSet<PlayerActionRestriction>();
		this.restrictionTimer = new Dictionary<PlayerActionRestriction, Coroutine>();
		this.currentlyQueuedState = new HashSet<string>();
		statesPlayed = new List<AnimationData>();
	}

	public void UseStyle(int style, bool skipCheck=false){
		if(!this.INIT)
			Init();

		if(!skipCheck){
			if(IsCurrentStyle(style)){
				if(this.registeredAction.Contains(PlayerActionType.USE_STYLE)){
					this.registeredAction.Remove(PlayerActionType.USE_STYLE);
					this.registeredData.Remove(PlayerActionType.USE_STYLE);
				}
				return;
			}

			if(this.registeredAction.Contains(PlayerActionType.USE_STYLE)){
				this.registeredData[PlayerActionType.USE_STYLE] = style;
				return;
			}
		}

		// The style change waits for a pending Sheathe, so its Animation Events aren't cut by the controller swap
		if(HasRestriction(PlayerActionRestriction.USE_STYLE) || IsSheathePending()){
			RegisterUseStyle(style);
			return;
		}

		if(!this.weaponSheathed){
			Sheathe(true);
			RegisterUseStyle(style);
			Sheathe(false);
			return;
		}
		
		ForceUseStyle(style);
	}
	public void UseStyle(string styleName){UseStyle(AnimationLoader.GetBattleStyle(styleName).GetCode());}

	/*
	Uses a style informed by the Server together with the items that skin its attachments
		If neither the style nor the carried off-hand style change, the current attachments are re-skinned right away
		Otherwise, the items are applied when the new style's attachments are created
	*/
	public void UseStyle(int style, AttachmentItems items){
		if(!this.INIT)
			Init();

		this.pendingAttachmentItems = items;

		if(IsCurrentStyle(style) && !this.appliedAttachmentItems.Equals(items)){
			this.appliedAttachmentItems = items;
			this.animationHandler.RefreshAttachmentMaterials(items);
		}

		UseStyle(style);
	}

	public void ForceUseStyle(int style){
		if(IsCurrentStyle(style)){
			this.registeredAction.Remove(PlayerActionType.USE_STYLE);
			this.registeredData.Remove(PlayerActionType.USE_STYLE);
			return;
		}


		// Attachments are rebuilt and the controllers restarted, so pending Animation Events that would remove the current effects never run
		ClearOwnedEffects();

		this.currentStyle = AnimationLoader.GetBattleStyle(style);
		this.currentStyleCode = style;
		this.appliedAttachmentItems = this.pendingAttachmentItems;
		this.currentCarryCode = BattleStyleDeterminator.GetCarryStyleCode(style, this.appliedAttachmentItems);
		this.animationHandler.CreateAttachments(this.currentStyle, this.appliedAttachmentItems, this.currentCarryCode);

		// The override controllers are built and their clips loaded once (StyleAnimationCache), so only the Animators are swapped here
		int carryCodeFP = StyleAnimationCache.GetFirstPersonCarry(this.currentCarryCode);
		AnimatorOverrideController controller = StyleAnimationCache.GetController(this.originalController, style, this.currentCarryCode);
		AnimatorOverrideController controllerFP = StyleAnimationCache.GetController(this.originalControllerFP, StyleAnimationCache.GetFirstPersonStyle(style), carryCodeFP);

		this.currentCarryHasFP = carryCodeFP != BattleStyleDeterminator.NO_CARRY;

		// Both are always assigned: the restart is what re-enters the First Person (Un)Sheathe transitions for the new attachments
		this.animator.runtimeAnimatorController = controller;
		this.animatorFP.runtimeAnimatorController = controllerFP;

		// Changing controllers restarts every layer and resets the Animator parameters, so they are set right away. They're also re-asserted every frame
		this.animationHandler.ClearPending();
		SyncAnimatorParameters();

		// The new attachments start in their default anchors, so a drawn weapon is drawn again by the new style
		if(!this.weaponSheathed)
			AddToPlaylist(UNSHEATHE_STATE, igFP:true);

		this.registeredAction.Remove(PlayerActionType.USE_STYLE);
		this.registeredData.Remove(PlayerActionType.USE_STYLE);
	}

	// A style is only the current one if the carried off-hand style that the pending items would produce is also the same
	private bool IsCurrentStyle(int style){
		return this.currentStyleCode == style && this.currentCarryCode == BattleStyleDeterminator.GetCarryStyleCode(style, this.pendingAttachmentItems);
	}

	private bool HasCarry(){return this.currentCarryCode != BattleStyleDeterminator.NO_CARRY;}

	// The carried off-hand item is stowed and drawn together with the kit, so the longest of both clips is used
	private float GetSheatheClipLength(bool sheathe, bool firstPerson=false){
		float length = this.animationHandler.GetClipLength(sheathe ? SHEATHE_STATE : UNSHEATHE_STATE, firstPerson:firstPerson);

		if(HasCarry())
			length = Mathf.Max(length, this.animationHandler.GetClipLength(sheathe ? CARRY_STOW_STATE : CARRY_DRAW_STATE, firstPerson:firstPerson));

		return length;
	}

	public void RemoveAllStyles(){
		ClearOwnedEffects();
		this.animator.runtimeAnimatorController = this.originalController;
		this.animatorFP.runtimeAnimatorController = this.originalControllerFP;
	}

	public void Sheathe(bool flag, bool skipCheck=false){
		if(!skipCheck){
			if(this.registeredAction.Contains(PlayerActionType.SHEATHE_ON)){
				if(!flag){
					this.registeredAction.Remove(PlayerActionType.SHEATHE_ON);
				}
				return;
			}

			if(this.registeredAction.Contains(PlayerActionType.SHEATHE_OFF)){
				if(flag){
					this.registeredAction.Remove(PlayerActionType.SHEATHE_OFF);
				}
				return;
			}
		}

		if(this.weaponSheathed == flag){
			if(flag && this.registeredAction.Contains(PlayerActionType.SHEATHE_ON))
				this.registeredAction.Remove(PlayerActionType.SHEATHE_ON);
			else if(!flag && this.registeredAction.Contains(PlayerActionType.SHEATHE_OFF))
				this.registeredAction.Remove(PlayerActionType.SHEATHE_OFF);
			return;
		}

		/*
		Sheathing during an attack is queued until the current attack ends
		Unsheathing during a Sheathe is queued until it fully ends, so the Sheathe's Animation Events (that remove the weapon's effects) aren't cut
		*/
		if(HasRestriction(PlayerActionRestriction.SHEATHE) || IsAttacking() || this.sheatheInProgress){
			RegisterSheathe(flag);
			return;
		}

		// Characters always join sheathed. Coroutines can't run while the Character is inactive, so requests made before the world is drawn are ignored
		if(!this.gameObject.activeInHierarchy)
			return;

		ForceSheathe(flag);
	}
	private void ForceSheathe(bool flag){
		// First person only draws a weapon from Empty, so the throwing arm must be out of the way first
		CutThrow();

		float animationTime = GetSheatheClipLength(flag) - 0.05f;

		RegisterRestriction(PlayerActionRestriction.SHEATHE, animationTime);
		RegisterRestriction(PlayerActionRestriction.USE_STYLE, animationTime);
		this.weaponSheathed = flag;
		this.animator.SetBool("Sheathed", this.weaponSheathed);
		this.animatorFP.SetBool("Sheathed", this.weaponSheathed);
		// Only the First Person controller enters (Un)Sheathe through transitions. The Third Person one is played explicitly, below
		this.animatorFP.SetBool("IsSheathing", true);

		if(IsAttacking())
			CancelCombo();

		RegisterRestriction(PlayerActionRestriction.PRIMARY, animationTime + 0.05f);

		/*
		The Third Person (Un)Sheathe is played regardless of what the Base layer is doing (idle, walking, airborne...), since its animation events
		move the attachments and create their effects for other clients too. Locomotion is moved to the Bottom layer by the movement re-sync
		*/
		AddToPlaylist(flag ? SHEATHE_STATE : UNSHEATHE_STATE, igFP:true);

		if(flag){
			// Discards buffered attacks so they can't start once the weapon is sheathed
			this.registeredAction.Remove(PlayerActionType.PRIMARY_ACTION);
			StartSheatheTracking();
		}
		else{
			this.sheatheInProgress = false;
		}

		// In case of this action being triggered by action queue
		if(flag){
			if(this.registeredAction.Contains(PlayerActionType.SHEATHE_ON)){
				this.registeredAction.Remove(PlayerActionType.SHEATHE_ON);
			}
		}
		else{
			if(this.registeredAction.Contains(PlayerActionType.SHEATHE_OFF)){
				this.registeredAction.Remove(PlayerActionType.SHEATHE_OFF);
			}
		}
	}

	// Swing of the current combo (1 to the style's combo_hits). 0 when not attacking
	public int GetComboHit(){return this.comboHit;}

	/*
	Returns true while a Sheathe is queued or its animation hasn't fully finished in every animator
		The SHEATHE restriction can't be used for this, since it's lifted before the end of the clip and its events
	*/
	public bool IsSheathePending(){
		if(!this.INIT)
			return false;

		return this.sheatheInProgress || this.registeredAction.Contains(PlayerActionType.SHEATHE_ON);
	}

	private void StartSheatheTracking(){
		this.sheatheInProgress = true;
		this.sheatheSeenTP = false;
		this.sheatheSeenFP = false;
		this.carryStowSeenTP = false;
		this.carryStowSeenFP = false;
		this.sheatheTimeout = Mathf.Max(GetSheatheClipLength(true), GetSheatheClipLength(true, firstPerson:true)) + SHEATHE_TIMEOUT_MARGIN;
	}

	// Runs on LateUpdate, after the Animators have updated and dispatched their Animation Events for the frame
	private void TrackSheathe(){
		if(!this.sheatheInProgress)
			return;

		this.sheatheTimeout -= Time.deltaTime;

		bool tpDone = IsSheatheStateDone(this.animator, SHEATHE_STATE, false, ref this.sheatheSeenTP);
		bool fpDone = IsSheatheStateDone(this.animatorFP, SHEATHE_STATE, true, ref this.sheatheSeenFP);

		if(HasCarry()){
			tpDone &= IsSheatheStateDone(this.animator, CARRY_STOW_STATE, false, ref this.carryStowSeenTP);

			if(this.currentCarryHasFP)
				fpDone &= IsSheatheStateDone(this.animatorFP, CARRY_STOW_STATE, true, ref this.carryStowSeenFP);
		}

		if((tpDone && fpDone) || this.sheatheTimeout <= 0f){
			this.sheatheInProgress = false;

			// Nothing created by Animation Events may stay on a sheathed weapon, even if an event was skipped
			if(this.weaponSheathed)
				ClearOwnedEffects();

			if(!HasRestriction(PlayerActionRestriction.SHEATHE))
				RunQueuedSheatheActions();
		}
	}

	public void RegisterOwnedSFX(string name, bool created, bool changedLocally, bool sent){this.ownedEffects.SetSFX(name, created, changedLocally, sent);}
	public void RegisterOwnedVFX(string name, bool created, bool changedLocally, bool sent){this.ownedEffects.SetVFX(name, created, changedLocally, sent);}
	public void RegisterOwnedVoxelLight(bool created, bool changedLocally, bool sent){this.ownedEffects.SetVoxelLight(created, changedLocally, sent);}

	private void ClearOwnedEffects(){
		if(this.cl == null)
			return;

		this.ownedEffects.ClearAll(this.cl, Configurations.accountID);
	}

	private bool IsSheatheStateDone(Animator anim, string state, bool firstPerson, ref bool seen){
		if(anim == null || !anim.isActiveAndEnabled)
			return true;

		float time = this.animationHandler.GetAnimationTime(state, firstPerson:firstPerson);

		if(time >= 0f)
			seen = true;
		if(time >= 1f)
			return true;

		return seen && time < 0f;
	}

	public void RegisterRestriction(PlayerActionRestriction rest, float timeout){
		this.restrictions.Add(rest);

		if(timeout < 0){
			Debug.LogWarning($"[PlayerActionController] Timeout provided was below zero: {timeout} -- Timeout will be changed to {timeout+1}");
			timeout += 1;
		}

		if(timeout > 0){
			if(this.restrictionTimer.ContainsKey(rest)){
				StopCoroutine(this.restrictionTimer[rest]);
				this.restrictionTimer.Remove(rest);
			}

			this.restrictionTimer.Add(rest, StartCoroutine(RestrictionRoutine(rest, timeout)));
		}
	}

	public void RemoveRestriction(PlayerActionRestriction rest){this.restrictions.Remove(rest);}

	/*
	The player died: queued actions and the combo end, and the SYSTEM restriction blocks movement and attacks until ExitDeath
		Until then, only the Death and Fallen states play (style changes from the emptied inventory can't play over the body)
	*/
	public void EnterDeath(){
		if(!this.INIT)
			return;

		this.isDead = true;
		this.restrictions.Add(PlayerActionRestriction.SYSTEM);
		this.registeredAction.Clear();
		this.registeredData.Clear();
		this.playlist.Clear();
		this.overrideState.Clear();
		this.ignoreFP.Clear();
		this.ignoreTP.Clear();

		if(IsAttacking())
			CancelCombo();

		StopThrow();
	}

	// Plays Death or Fallen over everything (third person only: the first-person arms are hidden while dead)
	public void PlayDeathState(bool fallen){
		AddToPlaylist(fallen ? FALLEN_STATE : DEATH_STATE, over:true, igFP:true);
	}

	// The player respawned: it stands up in Idle and can act again
	public void ExitDeath(){
		if(!this.INIT || !this.isDead)
			return;

		this.isDead = false;
		this.restrictions.Remove(PlayerActionRestriction.SYSTEM);
		AddToPlaylist(IDLE_STATE, over:true);
	}

	// Plays Crafting in loop in the third-person model, or stops it. The first-person arms do nothing
	public void SetCrafting(bool crafting){
		if(!this.INIT || this.isCrafting == crafting)
			return;

		this.isCrafting = crafting;

		// Idle takes its place. If the player is walking, the walk goes back to the whole body
		if(!crafting && this.animator != null && this.animationHandler.GetTargetStateHash(0) == CRAFTING_HASH)
			AddToPlaylist(this.weaponSheathed ? IDLE_STATE : IDLE_WEAPON_STATE, over:true, igFP:true);
	}

	// Attacks, drawing or putting away the weapon and new styles take the place of Crafting, so it's played again after them
	private void KeepCrafting(){
		if(!this.isCrafting || this.isDead || this.isThrowing || this.isThrowAiming || IsAttacking() || IsSheathePending() || HasRestriction(PlayerActionRestriction.SHEATHE))
			return;

		if(this.animationHandler.GetTargetStateHash(0) != CRAFTING_HASH)
			AddToPlaylist(CRAFTING_STATE, igFP:true);
	}

	// The arm can only aim or throw with the weapon put away, once that animation is over
	public bool CanPlayThrow(){
		return this.INIT && !this.isDead && this.weaponSheathed && !IsSheathePending() && !IsAttacking();
	}

	// True from PlayThrow until its animation ends or is cut
	public bool IsThrowing(){return this.isThrowing;}

	// True while the arm is held up to throw: Throw Aim played to its end, and no throw has started since
	public bool IsThrowAimReady(){
		return this.INIT && this.isThrowAiming && !this.isThrowing && this.animationHandler.HasFinishedBaseState(true, THROW_AIM_HASH);
	}

	// Raises the arm and holds it up, or puts it down. A throw being played isn't cut: the arm goes up again after it
	public void SetThrowAiming(bool aiming){
		if(!this.INIT || this.isThrowAiming == aiming)
			return;

		this.isThrowAiming = aiming;

		if(!aiming && !this.isThrowing)
			LowerThrowArm();

		RefreshThrowRestriction();
	}

	// Plays Throw from its start, even over a throw that is ending
	public void PlayThrow(){
		if(!CanPlayThrow())
			return;

		this.isThrowing = true;
		AddToPlaylist(THROW_STATE, over:true);
		RefreshThrowRestriction();
	}

	// Stops the aim and the throw, and the arm goes down. If the player keeps aiming, PlayerThrow asks for it again
	public void StopThrow(){
		if(!this.INIT || (!this.isThrowing && !this.isThrowAiming))
			return;

		this.isThrowing = false;
		this.isThrowAiming = false;
		LowerThrowArm();
		RefreshThrowRestriction();
	}

	// Takes the arm away at once, even while it's going down, for something that needs it now. Idle takes its place, and Empty in first person
	private void CutThrow(){
		int state;

		if(!this.INIT)
			return;

		this.isThrowing = false;
		this.isThrowAiming = false;
		RemoveThrowStates();
		RefreshThrowRestriction();

		state = this.animationHandler.GetTargetStateHash(0);

		if(state == THROW_AIM_HASH || state == THROW_HASH || state == THROW_END_HASH)
			this.animationHandler.Play(IDLE_STATE, overrideState:true);
	}

	// Throw End takes the place of Throw Aim and Throw, and leads to Idle (Empty in first person) by itself
	// Played at once and not queued, so what is queued for this frame plays over it
	private void LowerThrowArm(){
		float seconds;
		int state;

		RemoveThrowStates();

		// Death plays over the body by itself, but the hidden first-person arm must be down when the player respawns
		if(this.isDead){
			if(this.animationHandler.TryGetBaseState(true, out state, out seconds) && (state == THROW_AIM_HASH || state == THROW_HASH))
				this.animationHandler.PlayFirstPerson(THROW_END_STATE);

			return;
		}

		state = this.animationHandler.GetTargetStateHash(0);

		if(state == THROW_AIM_HASH || state == THROW_HASH)
			this.animationHandler.Play(THROW_END_STATE, overrideState:true);
	}

	private void RemoveThrowStates(){
		for(int i = this.playlist.Count - 1; i >= 0; i--){
			if(this.playlist[i] != THROW_AIM_STATE && this.playlist[i] != THROW_STATE)
				continue;

			this.playlist.RemoveAt(i);
			this.overrideState.RemoveAt(i);
			this.ignoreFP.RemoveAt(i);
			this.ignoreTP.RemoveAt(i);
		}
	}

	// Raises the arm once nothing else uses it: after a throw, after putting a weapon away and after a new style restarts the Animators
	private void KeepThrowAim(){
		if(!this.isThrowAiming || this.isThrowing || !CanPlayThrow())
			return;

		if(this.animationHandler.GetTargetStateHash(0) != THROW_AIM_HASH)
			AddToPlaylist(THROW_AIM_STATE, over:true);
	}

	// Runs after the playlist, so a throw that was just asked for is already the target state
	private void TrackThrow(){
		if(!this.isThrowing || this.animationHandler.GetTargetStateHash(0) == THROW_HASH)
			return;

		this.isThrowing = false;
		RefreshThrowRestriction();
	}

	// As with attacks, the player can walk and jump while aiming and throwing, but can't run
	private void RefreshThrowRestriction(){
		bool blocksRun = this.isThrowing || this.isThrowAiming;

		if(blocksRun == this.throwBlocksRun)
			return;

		this.throwBlocksRun = blocksRun;

		if(blocksRun)
			this.restrictions.Add(PlayerActionRestriction.RUN);
		else if(!IsAttacking())
			RemoveRestriction(PlayerActionRestriction.RUN);
	}

	public AnimationHandler GetAnimationHandler(){return this.animationHandler;}
	public bool IsDead(){return this.isDead;}
	public bool HasRestriction(PlayerActionRestriction rest){return this.restrictions.Contains(rest);}

	// Registers a primary action. Attacks are only possible with the weapon unsheathed and no Sheathe queued or in progress
	public void RegisterPrimaryAction(){
		if(!this.INIT || this.weaponSheathed || IsSheathePending())
			return;

		if(this.restrictions.Contains(PlayerActionRestriction.PRIMARY) || this.restrictions.Contains(PlayerActionRestriction.STUNNED) || this.restrictions.Contains(PlayerActionRestriction.SYSTEM))
			return;

		this.registeredAction.Add(PlayerActionType.PRIMARY_ACTION);
	}

	// Registers sheathing
	public void RegisterSheathe(bool flag){
		if(flag){
			this.registeredAction.Add(PlayerActionType.SHEATHE_ON);
			// Buffered attacks can't extend the combo once a Sheathe is queued
			this.registeredAction.Remove(PlayerActionType.PRIMARY_ACTION);
		}
		else
			this.registeredAction.Add(PlayerActionType.SHEATHE_OFF);
	}

	// Registers UseStyle
	public void RegisterUseStyle(int style){
		this.registeredAction.Add(PlayerActionType.USE_STYLE);
		this.registeredData.Add(PlayerActionType.USE_STYLE, style);
	}

	public void VerifyMovement(Vector3 facingDirection, Vector3 movementDirection, float runMomentum, float gravity, MovementFlags flags){
		float angle = Vector3.SignedAngle(facingDirection, movementDirection, Vector3.up);
		PlayerMovementType pmt;

		if(this.bottomLayerIndex < 0)
			this.bottomLayerIndex = this.animator.GetLayerIndex(BOTTOM_LAYER);

		this.animator.SetFloat("Run", runMomentum);
		this.animatorFP.SetBool("Run", runMomentum > 0);
		this.animator.SetFloat("Gravity", gravity);
		this.animator.SetBool("IsGrounded", flags.isGrounded);
		this.animator.SetBool("ShouldMove", movementDirection.magnitude != 0);

		SendAnimatorValue("Run", runMomentum);

		if(!flags.isGrounded && this.weaponSheathed)
			pmt = PlayerMovementType.AIR;
		else if(!flags.isGrounded && !this.weaponSheathed && Mathf.Abs(angle) <= 50 && movementDirection != Vector3.zero)
			pmt = PlayerMovementType.AIR_AGGRO_FORWARD;
		else if(!flags.isGrounded && !this.weaponSheathed)
			pmt = PlayerMovementType.AIR_AGGRO;
		else if(movementDirection.magnitude == 0 && this.weaponSheathed)
			pmt = PlayerMovementType.STILL;
		else if(movementDirection.magnitude == 0 && !this.weaponSheathed)
			pmt = PlayerMovementType.STILL_AGGRO;
		else if(Mathf.Abs(angle) >= 180)
			pmt = PlayerMovementType.BACKWARD;
		else if(Mathf.Abs(angle) <= 50 && this.weaponSheathed)
			pmt = PlayerMovementType.FORWARD_SHEATHED;
		else if(Mathf.Abs(angle) <= 50)
			pmt = PlayerMovementType.FORWARD;
		else if(angle > 0)
			pmt = PlayerMovementType.RIGHT;
		else
			pmt = PlayerMovementType.LEFT;

		if(pmt != this.lastMove)
			ProcessMovement(pmt, runMomentum > 0f);
		else if(ThirdPersonLocomotionLayersChanged())
			ProcessMovement(pmt, runMomentum > 0f, thirdPersonOnly:true);

		this.lastMove = pmt;
		this.lastBaseStateHash = this.animationHandler.GetTargetStateHash(0);
		this.lastBottomStateHash = this.animationHandler.GetTargetStateHash(this.bottomLayerIndex);
	}

	/*
	Locomotion is only requested when the movement type changes, so a request that couldn't be placed (e.g. the Base layer was busy sheathing)
	would be lost. Whenever the Base or Bottom layers change state, the current locomotion is requested again in the Third Person animator.
	Requests for states that are already playing do nothing
	*/
	private bool ThirdPersonLocomotionLayersChanged(){
		return this.animationHandler.GetTargetStateHash(0) != this.lastBaseStateHash ||
			this.animationHandler.GetTargetStateHash(this.bottomLayerIndex) != this.lastBottomStateHash;
	}

	public static void RegisterClientMessage(AnimationData data){PlayerActionController.statesPlayed.Insert(0, data);}

	// Used only in Menu
	public static void UseStyle(Animator animator, string styleName){
		RuntimeAnimatorController baseController = animator.runtimeAnimatorController;
		AnimatorOverrideController current = baseController as AnimatorOverrideController;

		// A style is always applied over the base controller, never over the previous style
		if(current != null)
			baseController = current.runtimeAnimatorController;

		animator.runtimeAnimatorController = StyleAnimationCache.GetController(baseController, AnimationLoader.GetBattleStyle(styleName).GetCode(), BattleStyleDeterminator.NO_CARRY);
	}

	private void RunNetcodeList(){
		for(int i = statesPlayed.Count - 1; i >= 0; i--){
			this.animationLayerMessage.SendAnimationLayer(statesPlayed[i]);
			this.cl.client.Send(this.animationLayerMessage);
			statesPlayed.RemoveAt(i);
		} 
	}

	private void RunPlaylist(){
		for(int i=0; i < this.playlist.Count; i++){
			this.animationHandler.Play(this.playlist[i], overrideState:this.overrideState[i], ignoreFP:this.ignoreFP[i], ignoreTP:this.ignoreTP[i]);
			this.currentlyQueuedState.Add(this.playlist[i]);
		}

		this.playlist.Clear();
		this.overrideState.Clear();
		this.ignoreFP.Clear();
		this.ignoreTP.Clear();
	}

    private IEnumerator RestrictionRoutine(PlayerActionRestriction rest, float timeout){
		yield return new WaitForSeconds(timeout);
		RemoveRestriction(rest);

		if(rest == PlayerActionRestriction.USE_STYLE){
			// A pending Sheathe runs the style change once it's over (see RunQueuedSheatheActions)
			if(this.registeredAction.Contains(PlayerActionType.USE_STYLE) && !IsSheathePending()){
				ForceUseStyle(this.registeredData[PlayerActionType.USE_STYLE]);
			}
		}
		else if(rest == PlayerActionRestriction.SHEATHE){
			RunQueuedSheatheActions();
		}
    }

	/*
	Runs the Style change and Sheathe requests that were queued while sheathing was blocked
		Nothing runs while a Sheathe is in progress: swapping controllers or unsheathing would cut the Sheathe's Animation Events,
		leaving the weapon's effects (light, SFX, VFX) behind. TrackSheathe calls this again once the Sheathe is over
		A queued Sheathe runs before the Style change, which then waits for it
	*/
	private void RunQueuedSheatheActions(){
		if(this.sheatheInProgress)
			return;

		if(this.registeredAction.Contains(PlayerActionType.SHEATHE_ON)){
			Sheathe(true, skipCheck:true);
		}
		if(this.registeredAction.Contains(PlayerActionType.USE_STYLE) && !IsSheathePending()){
			ForceUseStyle(this.registeredData[PlayerActionType.USE_STYLE]);
		}
		if(this.registeredAction.Contains(PlayerActionType.SHEATHE_OFF) && !IsSheathePending()){
			Sheathe(false, skipCheck:true);
		}
	}


	private void AddToPlaylist(string state, bool over=false, bool igFP=false, bool igTP=false){		
		if(this.isDead && state != DEATH_STATE && state != FALLEN_STATE)
			return;

		this.playlist.Add(state);
		this.overrideState.Add(over);
		this.ignoreFP.Add(igFP);
		this.ignoreTP.Add(igTP);
	}

	// thirdPersonOnly re-requests the locomotion of the Third Person animator without touching the First Person one
	private void ProcessMovement(PlayerMovementType pmt, bool isRunning, bool thirdPersonOnly=false){
		switch(pmt){
			case PlayerMovementType.STILL:
				AddToPlaylist("Idle", igFP:thirdPersonOnly);
				break;
			case PlayerMovementType.STILL_AGGRO:
				AddToPlaylist("Idle Weapon", igFP:thirdPersonOnly);
				break;
			case PlayerMovementType.FORWARD:
				AddToPlaylist("Moving Forward", igFP:thirdPersonOnly || !isRunning);
				break;
			case PlayerMovementType.FORWARD_SHEATHED:
				AddToPlaylist("Moving Forward", igFP:true);
				break;
			case PlayerMovementType.BACKWARD:
				AddToPlaylist("Walk Backward", igFP:thirdPersonOnly || !isRunning);
				break;
			case PlayerMovementType.LEFT:
				AddToPlaylist("Walk Left", igFP:thirdPersonOnly || !isRunning);
				break;
			case PlayerMovementType.RIGHT:
				AddToPlaylist("Walk Right", igFP:thirdPersonOnly || !isRunning);
				break;
			case PlayerMovementType.AIR:
				AddToPlaylist("On Air", igFP:thirdPersonOnly);
				break;
			// The weapon stays in the Base layer while the legs play On Air in the Bottom layer
			case PlayerMovementType.AIR_AGGRO:
				if(!thirdPersonOnly)
					AddToPlaylist("Idle Weapon", igTP:true);
				AddToPlaylist("On Air", igFP:true);
				break;
			case PlayerMovementType.AIR_AGGRO_FORWARD:
				AddToPlaylist("On Air", igFP:true);
				break;
			default:
				break;
		}
	}

	private void ResetCombo(){
		if(this.comboHit >= 1){
			this.cachedTime = this.animationHandler.GetAnimationTime($"Attack {this.comboHit}");

			if(this.cachedTime == -1 && !this.currentlyQueuedState.Contains($"Attack {this.comboHit}")){
				CancelCombo();

				if(!HasRestriction(PlayerActionRestriction.SHEATHE))
					RunQueuedSheatheActions();
			}
		}

		this.currentlyQueuedState.Clear();
	}

	private bool IsAttacking(){return this.comboHit > 0;}

	/*
	The player can walk in any direction and jump while attacking, but can't run until the combo ends
		Jumping keeps the swing: On Air yields the Base layer to the Attack and plays in the Bottom layer, as walking does
	*/
	private void AddAttackRestrictions(){
		this.restrictions.Add(PlayerActionRestriction.RUN);
	}

	// Single place where a combo is ended, so the restrictions applied by AddAttackRestrictions are always lifted
	private void CancelCombo(){
		this.comboHit = 0;
		this.registeredAction.Remove(PlayerActionType.PRIMARY_ACTION);
		RemoveRestriction(PlayerActionRestriction.RUN);
		this.animator.SetInteger("Attack_Combo", this.comboHit);
	}

	// Queues the value of an animator parameter to be sent, if it changed since the last one sent
	private void SendAnimatorValue(string parameter, float val){
		float lastValue;

		if(this.lastParameterValue.TryGetValue(parameter, out lastValue) && lastValue == val)
			this.pendingParameterValue.Remove(parameter);
		else
			this.pendingParameterValue[parameter] = val;
	}

	// Sends the newest value of the parameters that changed, at the rate of the player's position and not of its frames
	// The last value always reaches the Server, since it stays queued until it's sent
	private void SendPendingAnimatorValues(){
		if(this.pendingParameterValue.Count == 0 || Time.unscaledTime < this.nextParameterSend)
			return;
		if(this.cl.client == null)
			return;

		this.nextParameterSend = Time.unscaledTime + TimeOfDay.timeRate;

		foreach(KeyValuePair<string, float> parameter in this.pendingParameterValue){
			this.lastParameterValue[parameter.Key] = parameter.Value;
			this.animatorParameterMessage.SendAnimatorParameter(Animator.StringToHash(parameter.Key), parameter.Value);
			this.cl.client.Send(this.animatorParameterMessage);
		}

		this.pendingParameterValue.Clear();
	}
}