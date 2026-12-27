using UnityEngine;

/*
Client only. Animates the model of one MOB: its animator state and its face (see ModelDescriptor)
	A plain class ticked by EntityHandler.UpdateMobVisuals, so monsters cost no MonoBehaviour updates nor coroutines

	Animation: the stance of the MOB's brain state names the animator states to play. Each frame the wanted one is
	air (in the air, if the stance has one), else move (while the Server says it moves), else idle. A change crossfades to it by name
	While moving, the clip is played faster or slower so it matches the speed the MOB is shown moving at (moveAnimationSpeed)

	Face: the expression of the brain state picks a frame of the face strip, written in _ExpressionIndex through the renderers'
	MaterialPropertyBlocks (merged with EntityVoxelLight's), so every MOB of a definition shares one material
	Expressions with a blinkFrame blink: every blinkSeconds plus up to blinkRandomSeconds, for blinkDurationSeconds

	Health: the MOB's current and maximum health and poise as the Server sent them (MOBSPAWN, MOBHEALTH), drawn by EnemyHealthBars
	When MOBHEALTH lowers its health, the model's hurtExpression is shown for hurtSeconds (no blinking meanwhile),
	and its health bar shows for enemyBarHurtSeconds (COMBAT.json). The bar also shows while it targets the local player (MOBTARGET)
	The bar's fade and damage trail are kept here, animated by EnemyHealthBars

	Actions: MOBANIM plays an animator state once (an attack). It crossfades in, plays at normal speed until its clip ends,
	then the stance takes over again. States the controller doesn't have are ignored
	Slash trails: the model's trails of the action's state start and stop as its clip passes their start and end (SlashTrailRenderer).
	They also stop when the action ends early, is replaced, the MOB dies or leaves view
	Swing sounds: the model's swing sounds of the action's state play once, as its clip passes their time (CombatSoundPlayer)

	Idle sounds: while alive, it plays one of the model's idleSounds every minSeconds to maxSeconds (MobSoundPlayer). The first one comes
	at any moment before maxSeconds, so MOBs that spawn together don't sound together

	Death: when the Server's flags say it died (MobAI.FLAG_DEAD), it crossfades to the model's deathAnimation, then to fallenAnimation
	once that clip ends, and shows deathExpression (no blinking nor hurt faces). From then on stances, brain states and MOBANIM are ignored
	A MOB that arrives already dead (joined later, came into range) shows fallenAnimation directly
	Without those animator states its animator is frozen, so it keeps its last pose. The sinking is its position, sent by the Server
*/
public class MobVisual{
	public readonly GameObject root;
	private readonly ulong code;
	private readonly MobModelCache.MobKind kind;
	private readonly ModelDescriptor model;
	private readonly Animator animator;
	private readonly Renderer[] renderers;
	private readonly int[] materialCounts;

	private int stance;
	private int expression;
	private byte flags;
	private int playingHash;
	private bool wasActive;

	// Shown speed, from the root's movement
	private Vector3 lastPosition;
	private bool hasLastPosition;
	private float speed;

	// Health
	private ushort health;
	private ushort maxHealth;
	private ushort poise;
	private ushort maxPoise;
	private bool hasHealth;

	// Health bar (EnemyHealthBars). Times are Time.time
	public bool targetsLocalPlayer;
	public float barShowUntil;
	public float barAlpha;
	public float trailFraction = 1f;
	public float trailHoldUntil;
	// Fraction of the bar drained per second, set when the drain starts (0: not draining)
	public float trailSpeed;
	// Index in EntityHandler's list of bars that may be visible, -1 when not in it
	public int barIndex = -1;

	// Face
	private int shownFrame = -1;
	private bool blinking;
	private float blinkTimer;
	private float hurtTimer;

	// Animator state played once (MOBANIM). 0: none
	private int actionHash;
	private bool actionStarted;
	private float actionTimer;

	// Slash trails of the model (MobKind.trailHash), their bones and how far each got in the current action
	private readonly Transform[] trailBones;
	private readonly byte[] trailProgress;
	private SlashTrailRenderer trails;
	private static readonly byte TRAIL_WAITING = 0;
	private static readonly byte TRAIL_RUNNING = 1;
	private static readonly byte TRAIL_DONE = 2;

	// Which swing sounds of the model (MobKind.swingHash) were already heard in the current action
	private readonly bool[] swingPlayed;
	private CombatSoundPlayer combatSounds;

	// Seconds until its next idle sound, and the last one heard
	private float idleSoundTimer;
	private Sound lastIdleSound;

	// Death (MobAI.FLAG_DEAD). deathFallen: the death animation is over (or skipped), fallenAnimation is held
	private bool dead;
	private bool hasFlags;
	private bool deathStarted;
	private bool deathFallen;

	private static MaterialPropertyBlock block;
	private static readonly int EXPRESSION_ID = Shader.PropertyToID("_ExpressionIndex");
	// Seconds the shown speed takes to follow the real one (filters snapshot jitter)
	private static readonly float SPEED_SMOOTHING_SECONDS = 0.15f;
	// Movements longer than this in one frame are teleports (floating origin shifts, respawns), not speed
	private static readonly float MAX_FRAME_DISTANCE = 4f;
	private static readonly float MIN_ANIMATION_SPEED = 0.5f;
	private static readonly float MAX_ANIMATION_SPEED = 2.5f;
	// An action never lasts longer than this, even if its clip loops
	private static readonly float MAX_ACTION_SECONDS = 5f;


	public MobVisual(GameObject root, ulong code, MobModelCache.MobKind kind, Animator animator, Renderer[] renderers){
		this.root = root;
		this.code = code;
		this.kind = kind;
		this.model = kind.definition.model;
		this.animator = kind.HasAnimation() ? animator : null;
		this.renderers = renderers;
		this.materialCounts = new int[renderers.Length];

		for(int i=0; i < renderers.Length; i++)
			this.materialCounts[i] = renderers[i].sharedMaterials.Length;

		this.stance = this.model.defaultStanceIndex;
		this.expression = this.model.defaultExpressionIndex;

		if(block == null)
			block = new MaterialPropertyBlock();

		if(this.animator != null){
			this.animator.runtimeAnimatorController = kind.controller;
			this.animator.applyRootMotion = false;
			this.animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
			this.animator.keepAnimatorStateOnDisable = true;
		}

		this.trailBones = new Transform[kind.trailHash.Length];
		this.trailProgress = new byte[kind.trailHash.Length];
		this.swingPlayed = new bool[kind.swingHash.Length];

		for(int i=0; i < this.trailBones.Length; i++){
			if(this.animator != null && kind.trailBonePath[i] != null)
				this.trailBones[i] = this.animator.transform.Find(kind.trailBonePath[i]);
		}

		if(this.model.idleSounds != null)
			this.idleSoundTimer = Random.Range(0f, this.model.idleSounds.maxSeconds);

		ScheduleBlink();
		ShowFrame(GetExpressionFrame());
	}

	// True when its health went down (not the first value it received)
	public bool SetHealth(ushort health, ushort maxHealth, ushort poise, ushort maxPoise){
		bool hurt = this.hasHealth && health < this.health;
		float now = Time.time;

		this.health = health;
		this.maxHealth = maxHealth;
		this.poise = poise;
		this.maxPoise = maxPoise;

		// A blow that kills never shows the bar: the death (FLAG_DEAD) only arrives with its next flags, and there's nothing left to show
		if(hurt && health > 0){
			CombatConfig config = AttackLoader.GetConfig();

			this.barShowUntil = now + config.enemyBarHurtSeconds;
			// A new hit while the trail drains holds it again from where it is
			this.trailHoldUntil = now + config.damageTrailDelaySeconds;
			this.trailSpeed = 0f;
		}
		// The first value, and heals, move the trail with the health
		if(!this.hasHealth || GetHealthFraction() > this.trailFraction)
			this.trailFraction = GetHealthFraction();

		this.hasHealth = true;
		return hurt;
	}

	public ushort GetHealth(){return this.health;}
	public ushort GetMaxHealth(){return this.maxHealth;}
	public ushort GetPoise(){return this.poise;}
	public ushort GetMaxPoise(){return this.maxPoise;}
	public float GetHealthFraction(){return this.maxHealth == 0 ? 0f : (float)this.health / this.maxHealth;}
	public float GetPoiseFraction(){return this.maxPoise == 0 ? 0f : (float)this.poise / this.maxPoise;}
	// Blocks above the root (its feet) where its health bar is drawn
	public float GetBarHeight(){return this.model.healthBarHeight;}
	// The root is destroyed with the MOB
	public bool IsRemoved(){return this.root == null;}
	public bool IsDead(){return this.dead;}
	public bool IsGrounded(){return (this.flags & MobAI.FLAG_GROUNDED) != 0;}
	// Dead, or its health already reached 0: the Server killed it, and its death flag (FLAG_DEAD) is on its way
	public bool IsDying(){return this.dead || (this.hasHealth && this.health == 0);}

	// Its health went down: shows the hurt face for a while
	public void ShowHurt(){
		if(this.dead || this.model.hurtExpressionIndex < 0 || this.model.expressions.Length == 0)
			return;

		this.hurtTimer = this.model.hurtSeconds;
		this.blinking = false;
		ShowFrame(this.model.expressions[this.model.hurtExpressionIndex].frame);
	}

	// Plays an animator state once (MOBANIM), then goes back to the stance
	public void PlayAction(int stateHash){
		if(this.dead || this.animator == null || stateHash == 0 || !this.root.activeInHierarchy)
			return;
		if(!this.animator.HasState(0, stateHash))
			return;

		this.actionHash = stateHash;
		this.actionStarted = false;
		this.actionTimer = MAX_ACTION_SECONDS;
	}

	// Network flags of the MOB (MobAI.FLAG_*)
	public void SetFlags(byte flags){
		bool wasDead = this.dead;

		this.flags = flags;

		// The first flags come with its spawn: a MOB that arrives dead already lies
		if(!wasDead && (flags & MobAI.FLAG_DEAD) != 0)
			EnterDeath(!this.hasFlags);

		this.hasFlags = true;
	}

	// Brain state of the MOB: shows its stance and expression
	public void SetState(int state){
		if(this.dead)
			return;

		int newExpression = this.model.GetStateExpression(state);

		this.stance = this.model.GetStateStance(state);

		if(newExpression != this.expression){
			this.expression = newExpression;
			this.blinking = false;
			ScheduleBlink();

			// The hurt face stays until it's over
			if(this.hurtTimer <= 0f)
				ShowFrame(GetExpressionFrame());
		}
	}

	public void Tick(float deltaTime, SlashTrailRenderer trails, CombatSoundPlayer combatSounds, MobSoundPlayer mobSounds){
		bool active = this.root.activeInHierarchy;

		this.trails = trails;
		this.combatSounds = combatSounds;

		if(!active){
			this.wasActive = false;
			this.hasLastPosition = false;
			this.actionHash = 0;
			StopTrails();
			// Nobody saw it fall: it lies when it comes back into view
			if(this.dead)
				this.deathFallen = true;
			return;
		}

		UpdateSpeed(deltaTime);
		UpdateAnimation(deltaTime);
		UpdateBlink(deltaTime);
		UpdateIdleSounds(deltaTime, mobSounds);
		this.wasActive = true;
	}

	private void UpdateIdleSounds(float deltaTime, MobSoundPlayer mobSounds){
		IdleSoundsDef idle = this.model.idleSounds;

		if(idle == null || mobSounds == null || IsDying())
			return;

		this.idleSoundTimer -= deltaTime;

		if(this.idleSoundTimer > 0f)
			return;

		this.idleSoundTimer = Random.Range(idle.minSeconds, idle.maxSeconds);
		this.lastIdleSound = mobSounds.PlayIdle(this.kind.definition.id, GetSoundPosition(), this.lastIdleSound);
	}

	// Its health went down: heard with the hit of the attack. The blow that kills it plays its death sound. Not while it's hidden
	public void PlayHurtSound(MobSoundPlayer mobSounds){
		if(mobSounds == null || !this.root.activeInHierarchy)
			return;

		if(IsDying())
			mobSounds.PlayDeath(this.kind.definition.id, GetSoundPosition());
		else
			mobSounds.PlayHurt(this.kind.definition.id, GetSoundPosition());
	}

	// The middle of its body
	private Vector3 GetSoundPosition(){
		return this.root.transform.position + Vector3.up * (this.kind.definition.hitbox.y * 0.5f);
	}

	private void UpdateSpeed(float deltaTime){
		Vector3 position = this.root.transform.position;
		float dx, dz, distance;

		if(!this.hasLastPosition || deltaTime <= 0f){
			this.lastPosition = position;
			this.hasLastPosition = true;
			return;
		}

		dx = position.x - this.lastPosition.x;
		dz = position.z - this.lastPosition.z;
		distance = Mathf.Sqrt(dx*dx + dz*dz);
		this.lastPosition = position;

		if(distance > MAX_FRAME_DISTANCE)
			return;

		this.speed += (distance / deltaTime - this.speed) * (1f - Mathf.Exp(-deltaTime / SPEED_SMOOTHING_SECONDS));
	}

	private void UpdateAnimation(float deltaTime){
		StanceDef stanceDef;
		int wanted;
		bool moving;

		if(this.animator == null || !this.kind.CheckStates(this.animator))
			return;

		if(this.dead){
			UpdateDeath(deltaTime);
			return;
		}

		if(UpdateAction(deltaTime))
			return;

		stanceDef = this.model.stances[this.stance];
		moving = (this.flags & MobAI.FLAG_MOVING) != 0;

		if((this.flags & MobAI.FLAG_GROUNDED) == 0 && this.kind.airHash[this.stance] != 0)
			wanted = this.kind.airHash[this.stance];
		else if(moving)
			wanted = this.kind.moveHash[this.stance];
		else
			wanted = this.kind.idleHash[this.stance];

		if(wanted != this.playingHash){
			// Coming back into view, or the first frame: no crossfade from a pose nobody saw
			if(this.playingHash == 0 || !this.wasActive)
				this.animator.Play(wanted, 0, 0f);
			else
				this.animator.CrossFadeInFixedTime(wanted, this.model.fadeSeconds, 0);

			this.playingHash = wanted;
		}

		if(moving && wanted == this.kind.moveHash[this.stance])
			this.animator.speed = Mathf.Clamp(this.speed / stanceDef.moveAnimationSpeed, MIN_ANIMATION_SPEED, MAX_ANIMATION_SPEED);
		else
			this.animator.speed = 1f;
	}

	// Plays the action, if there is one. False when there's none (or it just ended), so the stance plays
	private bool UpdateAction(float deltaTime){
		AnimatorStateInfo info;

		if(this.actionHash == 0)
			return false;

		if(!this.actionStarted){
			// A new action replaces the one playing, and its trails
			StopTrails();

			for(int i=0; i < this.trailProgress.Length; i++)
				this.trailProgress[i] = TRAIL_WAITING;
			for(int i=0; i < this.swingPlayed.Length; i++)
				this.swingPlayed[i] = false;

			this.animator.CrossFadeInFixedTime(this.actionHash, this.model.fadeSeconds, 0);
			this.animator.speed = 1f;
			this.playingHash = this.actionHash;
			this.actionStarted = true;
			return true;
		}

		this.actionTimer -= deltaTime;
		info = this.animator.GetCurrentAnimatorStateInfo(0);
		UpdateTrails();
		UpdateSwingSounds();

		// Over when its clip ended (leaving the fade back to the stance inside it), or when it ran too long
		if(this.actionTimer <= 0f || (!this.animator.IsInTransition(0) && info.shortNameHash == this.actionHash && info.normalizedTime >= GetActionEnd(info))){
			this.actionHash = 0;
			StopTrails();
			return false;
		}

		return true;
	}

	// It died: shows the death face and drops whatever it was doing. lying: it arrived dead, so the death animation is skipped
	private void EnterDeath(bool lying){
		this.dead = true;
		this.actionHash = 0;
		StopTrails();
		this.hurtTimer = 0f;
		this.blinking = false;
		this.targetsLocalPlayer = false;
		this.barShowUntil = 0f;
		this.deathStarted = false;
		this.deathFallen = lying || this.kind.deathHash == 0;
		this.actionTimer = MAX_ACTION_SECONDS;

		if(this.model.deathExpressionIndex >= 0 && this.model.expressions.Length > 0)
			ShowFrame(this.model.expressions[this.model.deathExpressionIndex].frame);
	}

	// Death animation once, then the fallen pose held. Without them the animator is frozen in its last pose
	private void UpdateDeath(float deltaTime){
		AnimatorStateInfo info;

		// The controller turned out not to have the death state (MobKind.CheckStates)
		if(this.kind.deathHash == 0)
			this.deathFallen = true;

		if(!this.deathFallen){
			if(!this.deathStarted){
				if(!this.wasActive)
					this.animator.Play(this.kind.deathHash, 0, 0f);
				else
					this.animator.CrossFadeInFixedTime(this.kind.deathHash, this.model.fadeSeconds, 0);

				this.animator.speed = 1f;
				this.playingHash = this.kind.deathHash;
				this.deathStarted = true;
				return;
			}

			this.actionTimer -= deltaTime;
			info = this.animator.GetCurrentAnimatorStateInfo(0);

			if(this.actionTimer > 0f && (this.animator.IsInTransition(0) || info.shortNameHash != this.kind.deathHash || info.normalizedTime < GetActionEnd(info)))
				return;

			this.deathFallen = true;
		}

		// No fallen pose: holds the last frame shown
		if(this.kind.fallenHash == 0){
			this.animator.speed = 0f;
			return;
		}

		if(this.playingHash != this.kind.fallenHash){
			// Arrived dead or came back into view: no crossfade from a pose nobody saw
			if(this.playingHash == 0 || !this.wasActive || !this.deathStarted)
				this.animator.Play(this.kind.fallenHash, 0, 0f);
			else
				this.animator.CrossFadeInFixedTime(this.kind.fallenHash, this.model.fadeSeconds, 0);

			this.playingHash = this.kind.fallenHash;
		}

		this.animator.speed = 1f;
	}

	// How far the action's clip got (normalized). While crossfading in, the action is the animator's next state. False if it isn't playing
	private bool TryGetActionTime(out float time){
		AnimatorStateInfo info = this.animator.IsInTransition(0) ? this.animator.GetNextAnimatorStateInfo(0) : this.animator.GetCurrentAnimatorStateInfo(0);

		time = info.normalizedTime;
		return info.shortNameHash == this.actionHash;
	}

	// Plays the action's swing sounds as its clip passes their time
	private void UpdateSwingSounds(){
		SwingSoundDef swing;
		float time;

		if(this.combatSounds == null || this.swingPlayed.Length == 0 || !TryGetActionTime(out time))
			return;

		for(int i=0; i < this.swingPlayed.Length; i++){
			swing = this.model.swingSounds[i];

			if(this.swingPlayed[i] || this.kind.swingHash[i] != this.actionHash || time < swing.time)
				continue;

			this.combatSounds.PlaySwing(swing.attackCode, GetSoundPosition());
			this.swingPlayed[i] = true;
		}
	}

	// Starts and stops the action's trails as its clip passes their start and end
	private void UpdateTrails(){
		SlashTrailDef trail;
		float time;

		if(this.trails == null || this.trailBones.Length == 0 || !TryGetActionTime(out time))
			return;

		for(int i=0; i < this.trailBones.Length; i++){
			if(this.kind.trailHash[i] != this.actionHash || this.trailBones[i] == null)
				continue;

			trail = this.model.trails[i];

			if(this.trailProgress[i] == TRAIL_WAITING && time >= trail.start){
				this.trails.StartTrail(GetTrailKey(i), trail.profile, this.trailBones[i], this.animator.transform, this.root.transform, trail.baseOffset, trail.tipOffset, true, this.root.layer);
				this.trailProgress[i] = TRAIL_RUNNING;
			}

			if(this.trailProgress[i] == TRAIL_RUNNING && time >= trail.end){
				this.trails.StopTrail(GetTrailKey(i));
				this.trailProgress[i] = TRAIL_DONE;
			}
		}
	}

	// The running trails fade out
	private void StopTrails(){
		for(int i=0; i < this.trailProgress.Length; i++){
			if(this.trailProgress[i] == TRAIL_RUNNING && this.trails != null)
				this.trails.StopTrail(GetTrailKey(i));

			this.trailProgress[i] = TRAIL_DONE;
		}
	}

	private SlashTrailKey GetTrailKey(int index){
		return new SlashTrailKey(this.code, SlashTrailKey.MOB, index);
	}

	private float GetActionEnd(AnimatorStateInfo info){
		if(info.length <= 0f)
			return 1f;

		return Mathf.Clamp01(1f - this.model.fadeSeconds / info.length);
	}

	private void UpdateBlink(float deltaTime){
		// The dead keep their death face
		if(this.dead)
			return;

		if(this.hurtTimer > 0f){
			this.hurtTimer -= deltaTime;

			if(this.hurtTimer > 0f)
				return;

			ScheduleBlink();
			ShowFrame(GetExpressionFrame());
		}

		if(GetBlinkFrame() < 0)
			return;

		this.blinkTimer -= deltaTime;

		if(this.blinkTimer > 0f)
			return;

		this.blinking = !this.blinking;

		if(this.blinking)
			this.blinkTimer = this.model.blinkDurationSeconds;
		else
			ScheduleBlink();

		ShowFrame(this.blinking ? GetBlinkFrame() : GetExpressionFrame());
	}

	private void ScheduleBlink(){
		this.blinkTimer = this.model.blinkSeconds + Random.value * this.model.blinkRandomSeconds;
	}

	private int GetExpressionFrame(){
		if(this.model.expressions.Length == 0)
			return 0;

		return this.model.expressions[this.expression].frame;
	}

	// -1 when the expression doesn't blink, or its blink frame isn't in the strip
	private int GetBlinkFrame(){
		int frame;

		if(this.model.expressions.Length == 0)
			return -1;

		frame = this.model.expressions[this.expression].blinkFrame;

		if(frame < 0 || frame >= this.kind.faceFrames)
			return -1;

		return frame;
	}

	private void ShowFrame(int frame){
		if(frame == this.shownFrame || this.kind.faceFrames == 0)
			return;

		this.shownFrame = frame;

		for(int r=0; r < this.renderers.Length; r++){
			for(int i=0; i < this.materialCounts[r]; i++){
				this.renderers[r].GetPropertyBlock(block, i);
				block.SetFloat(EXPRESSION_ID, frame);
				this.renderers[r].SetPropertyBlock(block, i);
			}
		}
	}
}
