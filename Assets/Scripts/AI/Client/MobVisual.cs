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

	Health: the MOB's current and maximum health as the Server sent them (MOBSPAWN, MOBHEALTH), kept for health bars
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

	// Face
	private int shownFrame = -1;
	private bool blinking;
	private float blinkTimer;

	private static MaterialPropertyBlock block;
	private static readonly int EXPRESSION_ID = Shader.PropertyToID("_ExpressionIndex");
	// Seconds the shown speed takes to follow the real one (filters snapshot jitter)
	private static readonly float SPEED_SMOOTHING_SECONDS = 0.15f;
	// Movements longer than this in one frame are teleports (floating origin shifts, respawns), not speed
	private static readonly float MAX_FRAME_DISTANCE = 4f;
	private static readonly float MIN_ANIMATION_SPEED = 0.5f;
	private static readonly float MAX_ANIMATION_SPEED = 2.5f;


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

	public void SetHealth(ushort health, ushort maxHealth){
		this.health = health;
		this.maxHealth = maxHealth;
	}

	public ushort GetHealth(){return this.health;}
	public ushort GetMaxHealth(){return this.maxHealth;}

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
			ShowFrame(GetExpressionFrame());
		}
	}

	public void Tick(float deltaTime){
		bool active = this.root.activeInHierarchy;

		if(!active){
			this.wasActive = false;
			this.hasLastPosition = false;
			return;
		}

		UpdateSpeed(deltaTime);
		UpdateAnimation();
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

	private void UpdateAnimation(){
		StanceDef stanceDef;
		int wanted;
		bool moving;

		if(this.animator == null || !this.kind.CheckStates(this.animator))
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

	private void UpdateBlink(float deltaTime){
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
