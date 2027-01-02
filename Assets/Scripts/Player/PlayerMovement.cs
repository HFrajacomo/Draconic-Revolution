using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerMovement : MonoBehaviour
{
    // Unity Reference
    public ChunkLoader cl;
    public CharacterController controller;
    public MainControllerManager controls;
    private PlayerSheetController playerSheetController;
    private PlayerActionController playerActionController;

    // Movement Preset
    private BaseMovePreset movementOrchestrator;

    // Movement variables
    private float momentum;
    private Vector3 velocity = Vector3.zero;
    private Vector3 direction;
    private Vector3 finalMovement;
    private float movementAlignment;
    private float runMomentumBoost;

    // Knockback
    public float knockbackAlignment;
    public Vector3 knockbackForce = Vector3.zero;
    public float knockbackMomentum;

    // Gravity
    public float gravityMomentum;

    // Flags
    [NonSerialized]
    public MovementFlags? flags;
    // From the moment a jump fires until the player lands. Walking or sliding off a ledge never sets it
    private bool inJump;
    // While teleporting (a respawn): the player doesn't move nor fall until the ground at the destination is drawn (see Freeze)
    private bool frozen;


    void OnDestroy(){
        this.controller = null;

        // Null if the player left before entering the world, like when the Server closes while it loads
        if(this.movementOrchestrator != null)
            this.movementOrchestrator.Reset();
    }

    void FixedUpdate(){
        if(this.movementOrchestrator == null || this.flags == null || this.frozen)
            return;

        float gravityBeforeJump;

        this.gravityMomentum = this.movementOrchestrator.CalculateGravityAcceleration((MovementFlags)this.flags, this.gravityMomentum);
        gravityBeforeJump = this.gravityMomentum;
        this.gravityMomentum = this.movementOrchestrator.CalculateJump((MovementFlags)this.flags, this.gravityMomentum);

        if(this.gravityMomentum > gravityBeforeJump)
            this.inJump = true;
    }

    // Update is called once per frame
    void Update(){
        if(this.movementOrchestrator == null || this.frozen)
            return;

        this.flags = new MovementFlags{
            isGrounded = this.controller.isGrounded,
            isJumping = this.controls.jumping && !this.playerActionController.HasRestriction(PlayerActionRestriction.MOVEMENT) && !this.playerActionController.HasRestriction(PlayerActionRestriction.JUMP) && !this.playerActionController.HasRestriction(PlayerActionRestriction.SYSTEM),
            isShifting = MainControllerManager.shifting,
            isControlling = MainControllerManager.ctrl,
            canRun = !this.playerActionController.HasRestriction(PlayerActionRestriction.RUN),
            collision = this.controller.collisionFlags
        };

        if(this.controller.isGrounded && this.gravityMomentum <= 0f)
            this.inJump = false;

        this.direction = this.movementOrchestrator.CalculateDirection(this.transform, this.controls.movementX, this.controls.movementZ);
        this.movementAlignment = this.movementOrchestrator.CalculateMovementAlignment(this.velocity, this.direction, this.velocity);

        // Update movement values only if no restriction is applied to player
        if(!(this.playerActionController.HasRestriction(PlayerActionRestriction.MOVEMENT) ||
           this.playerActionController.HasRestriction(PlayerActionRestriction.STUNNED) ||
           this.playerActionController.HasRestriction(PlayerActionRestriction.SYSTEM))){

            this.momentum = this.movementOrchestrator.CalculateMomentum(this.direction, this.momentum, this.knockbackMomentum, this.movementAlignment, (MovementFlags)this.flags);
            this.runMomentumBoost = this.movementOrchestrator.CalculateRunMomentumBoost(this.transform, this.direction, this.runMomentumBoost, this.momentum, this.movementAlignment, (MovementFlags)this.flags);
            this.velocity = this.movementOrchestrator.CalculateFinalVelocity(this.direction, this.velocity, this.momentum, this.runMomentumBoost, this.movementAlignment, (MovementFlags)this.flags);
            this.finalMovement = this.movementOrchestrator.CalculateFinalMovement(this.velocity, this.knockbackForce, this.knockbackMomentum, this.gravityMomentum);

            this.controller.Move(this.finalMovement * Time.deltaTime);

            this.knockbackMomentum = this.movementOrchestrator.CalculateKnockbackMomentumDecay(this.knockbackMomentum);

            this.movementOrchestrator.UpdateFOV(this.cl.playerRaycast.playerCamera, this.runMomentumBoost);

            this.playerActionController.VerifyMovement(this.transform.forward, this.direction, this.runMomentumBoost/this.movementOrchestrator.GetMaxRunningMomentum(), Mathf.Clamp(this.gravityMomentum/15f, -5f, 5f), (MovementFlags)this.flags);
        }
        else{
            this.direction = Vector3.zero;
            this.runMomentumBoost = 0f;
            this.momentum = this.movementOrchestrator.CalculateMomentum(this.direction, this.momentum, this.knockbackMomentum, this.movementAlignment, (MovementFlags)this.flags);
            this.movementOrchestrator.UpdateFOV(this.cl.playerRaycast.playerCamera, this.runMomentumBoost);
            this.velocity = this.movementOrchestrator.CalculateFinalVelocity(this.direction, this.velocity, this.momentum, this.runMomentumBoost, this.movementAlignment, (MovementFlags)this.flags);
            this.finalMovement = this.movementOrchestrator.CalculateFinalMovement(this.velocity, this.knockbackForce, this.knockbackMomentum, this.gravityMomentum);

            this.controller.Move(this.finalMovement * Time.deltaTime);

            this.knockbackMomentum = this.movementOrchestrator.CalculateKnockbackMomentumDecay(this.knockbackMomentum);
        }


        //Debug.Log($"Dir: {this.direction} -- Velocity: {this.velocity} -- Alignment: {this.movementAlignment} -- Momentum: {this.momentum} -- RunBoost: {this.runMomentumBoost}");
        //Debug.Log(this.movementOrchestrator.Length());
    }

    public void Init(){
        this.playerSheetController = this.cl.playerSheetController;
        this.playerActionController = this.cl.playerActionController;
        this.movementOrchestrator = new NormalMovePreset(this.cl.playerSheetController.GetSheet());
    }

    public bool IsGrounded(){return this.controller.isGrounded;}

    /*
    Holds the player still (no input, gravity nor knockback) and drops all momentum, for a teleport
        The CharacterController is off meanwhile, so the transform can be moved directly
    */
    public void Freeze(){
        this.frozen = true;
        this.momentum = 0f;
        this.runMomentumBoost = 0f;
        this.velocity = Vector3.zero;
        this.finalMovement = Vector3.zero;
        this.knockbackForce = Vector3.zero;
        this.knockbackMomentum = 0f;
        this.gravityMomentum = 0f;
        this.inJump = false;
        this.controller.enabled = false;
    }

    public void Unfreeze(){
        this.controller.enabled = true;
        this.frozen = false;
    }

    public bool IsFrozen(){return this.frozen;}
    public bool IsFreecam(){return this.movementOrchestrator is FreecamMovePreset;}
    public bool IsInJump(){return this.inJump;}

    // Whether the player's hitbox is inside a voxel (absolute world coordinates). While jumping, the voxel at their feet is free to be placed in
    public bool OccupiesVoxel(int x, int y, int z){
        Race race = Race.HUMAN;
        Transform t = this.controller.transform;

        if(this.playerSheetController != null && this.playerSheetController.GetSheet() != null)
            race = this.playerSheetController.GetSheet().GetRace();

        return PlayerHitbox.OverlapsVoxel(WorldOrigin.ToAbsolute(t.position), t.eulerAngles.y, PlayerHitbox.GetScale(race), x, y, z, ignoreFeetVoxel:this.inJump);
    }

    // Flags only exist after the first Update, so block events that run before it (like spawning underwater) see no jump
    public bool IsJumping(){return this.flags != null && ((MovementFlags)this.flags).isJumping;}

    /*
    Lifts the player so the bottom of their hitbox rests on a height. Used when a block the player placed got its collider while
    their feet were inside it, since a CharacterController inside a mesh collider has no faces to stand on and falls through the terrain.
    The space above isn't checked: clipping the head into terrain is preferred over falling through it
    */
    public void PlaceFeetOn(float top){
        if(this.movementOrchestrator == null || this.movementOrchestrator is FreecamMovePreset)
            return;
        if(!this.controller.enabled || !this.controller.gameObject.activeInHierarchy)
            return;

        float lift = top + this.controller.skinWidth - this.controller.bounds.min.y;

        if(lift <= 0f)
            return;

        Transform t = this.controller.transform;

        this.controller.enabled = false;
        t.position = t.position + Vector3.up * lift;
        this.controller.enabled = true;

        // Keeps the upward speed of a jump, but not the fall speed that would push the player back into the block
        this.gravityMomentum = Mathf.Max(this.gravityMomentum, 0f);
    }

    public void ChangeMoveset(Moveset moveSet){
        CharacterSheet sheet = this.playerSheetController.GetSheet();

        switch(moveSet){
            case Moveset.NORMAL:
                this.movementOrchestrator = new NormalMovePreset(sheet);
                break;
            case Moveset.FREECAM:
                this.movementOrchestrator = new FreecamMovePreset(sheet);
                break;
            case Moveset.SWIM:
                this.movementOrchestrator = new SwimmingMovePreset(sheet);
                break;
            default:
                this.movementOrchestrator = new NormalMovePreset(sheet);
                break;
        }
    }

    // The attributes of the player changed
    public void RefreshSpeed(){
        if(this.movementOrchestrator != null)
            this.movementOrchestrator.RefreshSpeed();
    }

    public Vector3 GetLookDirection(){return this.transform.forward;}
    public Vector3 GetForwardDirection(){return this.movementOrchestrator.CalculateDirection(this.transform, this.controls.movementX, this.controls.movementZ);}

    public void AddModifier(MovePresetProperty prop, MathOperation op){
        this.movementOrchestrator.AddModifier(prop, op);
    }
    public bool CheckModifier(MovePresetProperty prop, MathOperation op){return this.movementOrchestrator.CheckModifierExists(prop, op);}
    public void RemoveModifier(MovePresetProperty prop, MathOperation op){this.movementOrchestrator.RemoveModifier(prop, op);}

    public void AddKnockback(Vector3 dir, float momentum){
        // If has no other knockback happening
        if(this.knockbackMomentum == 0f){
            this.knockbackAlignment = this.movementOrchestrator.CalculateMovementAlignment(this.velocity, dir, this.velocity);
            this.knockbackMomentum = this.movementOrchestrator.ProcessKnockbackMomentum(momentum);
            this.knockbackForce = dir.normalized;
        }
        // Handles multiple knockback at the same time
        else{
            this.knockbackForce = (this.knockbackForce * this.knockbackMomentum) + (dir * momentum);
            this.knockbackMomentum = this.movementOrchestrator.ProcessKnockbackMomentum(this.knockbackForce.magnitude);
            this.knockbackForce = this.knockbackForce.normalized;
            this.knockbackAlignment = this.movementOrchestrator.CalculateMovementAlignment(this.velocity, this.knockbackForce, this.velocity);
        }

        // Adjust gravity momentum
        if(this.gravityMomentum < 0f){
            this.gravityMomentum += Mathf.Max(this.knockbackForce.y * this.knockbackMomentum, 0f);
        }

        // Fast Stop
        if(this.knockbackAlignment <= 0){
            this.momentum = Mathf.Max(this.momentum * (this.knockbackAlignment * momentum), 0f);
        }
    }

    // Headbumping Mechanics
    private void OnControllerColliderHit(ControllerColliderHit hit){
        if((this.controller.collisionFlags & CollisionFlags.Sides) != 0){
            this.momentum = this.movementOrchestrator.CalculateImpact(this.velocity, this.momentum, hit.normal);
            this.knockbackMomentum = this.movementOrchestrator.CalculateImpact(this.knockbackForce, this.knockbackMomentum, hit.normal);
            this.runMomentumBoost = this.movementOrchestrator.CalculateImpact(this.velocity, this.runMomentumBoost, hit.normal);
        }

        if((this.controller.collisionFlags & CollisionFlags.Above) != 0){
            this.gravityMomentum = Mathf.Min(this.gravityMomentum, 0f);
        }
    }
}
