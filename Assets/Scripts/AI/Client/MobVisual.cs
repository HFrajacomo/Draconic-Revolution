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
*/
public class MobVisual{
	public readonly GameObject root;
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


	public MobVisual(GameObject root, MobModelCache.MobKind kind, Animator animator, Renderer[] renderers){
		this.root = root;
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

		if(hurt){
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

	// Its health went down: shows the hurt face for a while
	public void ShowHurt(){
		if(this.model.hurtExpressionIndex < 0 || this.model.expressions.Length == 0)
			return;

		this.hurtTimer = this.model.hurtSeconds;
		this.blinking = false;
		ShowFrame(this.model.expressions[this.model.hurtExpressionIndex].frame);
	}

	// Plays an animator state once (MOBANIM), then goes back to the stance
	public void PlayAction(int stateHash){
		if(this.animator == null || stateHash == 0 || !this.root.activeInHierarchy)
			return;
		if(!this.animator.HasState(0, stateHash))
			return;

		this.actionHash = stateHash;
		this.actionStarted = false;
		this.actionTimer = MAX_ACTION_SECONDS;
	}

	// Network flags of the MOB (MobAI.FLAG_*)
	public void SetFlags(byte flags){
		this.flags = flags;
	}

	// Brain state of the MOB: shows its stance and expression
	public void SetState(int state){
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

	public void Tick(float deltaTime){
		bool active = this.root.activeInHierarchy;

		if(!active){
			this.wasActive = false;
			this.hasLastPosition = false;
			this.actionHash = 0;
			return;
		}

		UpdateSpeed(deltaTime);
		UpdateAnimation(deltaTime);
		UpdateBlink(deltaTime);
		this.wasActive = true;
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
			this.animator.CrossFadeInFixedTime(this.actionHash, this.model.fadeSeconds, 0);
			this.animator.speed = 1f;
			this.playingHash = this.actionHash;
			this.actionStarted = true;
			return true;
		}

		this.actionTimer -= deltaTime;
		info = this.animator.GetCurrentAnimatorStateInfo(0);

		// Over when its clip ended (leaving the fade back to the stance inside it), or when it ran too long
		if(this.actionTimer <= 0f || (!this.animator.IsInTransition(0) && info.shortNameHash == this.actionHash && info.normalizedTime >= GetActionEnd(info))){
			this.actionHash = 0;
			return false;
		}

		return true;
	}

	private float GetActionEnd(AnimatorStateInfo info){
		if(info.length <= 0f)
			return 1f;

		return Mathf.Clamp01(1f - this.model.fadeSeconds / info.length);
	}

	private void UpdateBlink(float deltaTime){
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
