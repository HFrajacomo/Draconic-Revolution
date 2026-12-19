using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

/*
How every voxel changes the movement of walking bodies (WalkerBody) and the cost of paths through it (FindPathJob)
	Built once by the EntityLoader, after the VoxelLoader and NavTables. The numbers come from the same voxel behaviours that change
	the player's movement, so one voxel JSON tunes players and monsters together:
		Step (standing on the voxel): VX_PlayerMovementStepMultiplyBehaviour in onPlayerStepEnter (Ice)
		Body (the body is in the voxel): VX_PlayerMovementEnterMultiplyBehaviour in onPlayerBodyEnter, or else onPlayerHeadEnter (Leaves)
		Liquid (the middle of the body is in the liquid): VX_LiquidBehaviour in onPlayerBodyEnter (Water, Lava)
	Used fields: maxSpeed, momentumGrowth (acceleration), drag, minimumMomentumToStop, gravityAcceleration and onlyApplyOnce of the player
	movement behaviours, and onBodyMovementMultiplierMaxSpeed and onBodyMovementMultiplierDrag of liquids (0 or less counts as 1)
	Player-only fields are ignored: jumpHeight, gravityMaxAccelerationTime, maxRunningMomentum, runMomentumGrowth, runMomentumDecrease,
	povAdjustment, maximumImpactAngleTolerance, maximumAllowedMomentumAfterImpact and the other liquid multipliers. Jumps always clear the
	Jump height, so the pathfinder and the body agree

	Each slot is a byte index per voxel code (0: no effect) into a short list of distinct effects
	Path costs (GetNativePathCosts): x is the extra cost of standing on the voxel, max(0, 1/speed - 1) + max(0, 1 - acceleration), so voxels
	that are slow or hard to control (ice) cost more and faster ones never cost less. y is the extra cost of the body being in it, max(0, 1/speed - 1),
	from its body effect (leaves) and its liquid effect (water, for pathing profiles that enter liquids)
*/
public static class VoxelMoveEffects{
	private static byte[] stepIndex = new byte[NavTables.CODE_COUNT];
	private static byte[] bodyIndex = new byte[NavTables.CODE_COUNT];
	private static byte[] liquidIndex = new byte[NavTables.CODE_COUNT];
	private static List<VoxelMoveEffect> stepEffects = new List<VoxelMoveEffect>();
	private static List<VoxelMoveEffect> bodyEffects = new List<VoxelMoveEffect>();
	private static List<VoxelMoveEffect> liquidEffects = new List<VoxelMoveEffect>();

	private static NativeArray<float2> nativeCosts;
	private static bool hasNative = false;

	private static readonly int MAX_EFFECTS = 256;


	public static void Build(){
		int blocks = VoxelLoader.GetLoadedBlockCount();
		int objects = VoxelLoader.GetLoadedObjectCount();
		Blocks block;
		BlocklikeObject obj;
		ushort code;

		System.Array.Clear(stepIndex, 0, NavTables.CODE_COUNT);
		System.Array.Clear(bodyIndex, 0, NavTables.CODE_COUNT);
		System.Array.Clear(liquidIndex, 0, NavTables.CODE_COUNT);
		ResetList(stepEffects);
		ResetList(bodyEffects);
		ResetList(liquidEffects);

		for(int i=0; i < blocks; i++){
			block = VoxelLoader.GetBlock((ushort)i);
			ReadVoxel((ushort)i, block.codename, block.GetOnPlayerStepEnter(), block.GetOnPlayerBodyEnter(), block.GetOnPlayerHeadEnter());
		}

		for(int i=0; i < objects; i++){
			code = (ushort)(ushort.MaxValue - i);
			obj = VoxelLoader.GetObject(code);
			ReadVoxel(code, obj.codename, obj.GetOnPlayerStepEnter(), obj.GetOnPlayerBodyEnter(), obj.GetOnPlayerHeadEnter());
		}

		Dispose();
	}

	/*
	The multipliers for a body standing on ground (0 while airborne with no ground kept, or in a liquid), with its lowest and highest body
	voxels (top is 0 when the body takes one voxel) and the liquid its middle is in (0 for none)
		A body voxel code is counted once if its effect is onlyOnce, else once per voxel, as with players
	*/
	public static void Combine(ushort ground, ushort bottom, ushort top, ushort liquid, ref MoveModifiers mods){
		int index;

		mods.Reset();

		index = stepIndex[ground];

		if(index != 0)
			mods.Apply(stepEffects[index]);

		index = bodyIndex[bottom];

		if(index != 0)
			mods.Apply(bodyEffects[index]);

		index = bodyIndex[top];

		if(index != 0 && !(top == bottom && bodyEffects[index].onlyOnce))
			mods.Apply(bodyEffects[index]);

		index = liquidIndex[liquid];

		if(index != 0)
			mods.Apply(liquidEffects[index]);
	}

	// The Burst copy of the path costs, made on the first call (only where paths are searched)
	public static NativeArray<float2> GetNativePathCosts(){
		float2[] costs;
		VoxelMoveEffect effect;

		if(hasNative)
			return nativeCosts;

		costs = new float2[NavTables.CODE_COUNT];

		for(int code=0; code < NavTables.CODE_COUNT; code++){
			if(stepIndex[code] != 0){
				effect = stepEffects[stepIndex[code]];
				costs[code].x = math.max(0f, 1f / effect.speed - 1f) + math.max(0f, 1f - effect.acceleration);
			}
			if(bodyIndex[code] != 0){
				effect = bodyEffects[bodyIndex[code]];
				costs[code].y += math.max(0f, 1f / effect.speed - 1f);
			}
			if(liquidIndex[code] != 0){
				effect = liquidEffects[liquidIndex[code]];
				costs[code].y += math.max(0f, 1f / effect.speed - 1f);
			}
		}

		nativeCosts = new NativeArray<float2>(costs, Allocator.Persistent);
		hasNative = true;
		return nativeCosts;
	}

	public static void Dispose(){
		if(!hasNative)
			return;

		nativeCosts.Dispose();
		hasNative = false;
	}

	private static void ReadVoxel(ushort code, string name, List<VoxelBehaviour> step, List<VoxelBehaviour> body, List<VoxelBehaviour> head){
		VoxelMoveEffect effect;

		if(ReadStep(step, out effect))
			stepIndex[code] = Register(stepEffects, effect, name, "step");
		if(ReadBody(body, out effect) || ReadBody(head, out effect))
			bodyIndex[code] = Register(bodyEffects, effect, name, "body");
		if(ReadLiquid(body, out effect))
			liquidIndex[code] = Register(liquidEffects, effect, name, "liquid");
	}

	private static bool ReadStep(List<VoxelBehaviour> list, out VoxelMoveEffect effect){
		bool found = false;

		effect = VoxelMoveEffect.Identity();

		if(list == null)
			return false;

		foreach(VoxelBehaviour behaviour in list){
			if(behaviour is VX_PlayerMovementStepMultiplyBehaviour s){
				effect.Multiply(s.maxSpeed, s.momentumGrowth, s.drag, s.minimumMomentumToStop, s.gravityAcceleration);
				found = true;
			}
		}

		return found;
	}

	private static bool ReadBody(List<VoxelBehaviour> list, out VoxelMoveEffect effect){
		bool found = false;

		effect = VoxelMoveEffect.Identity();

		if(list == null)
			return false;

		foreach(VoxelBehaviour behaviour in list){
			if(behaviour is VX_PlayerMovementEnterMultiplyBehaviour b){
				effect.Multiply(b.maxSpeed, b.momentumGrowth, b.drag, b.minimumMomentumToStop, b.gravityAcceleration);
				effect.onlyOnce |= b.onlyApplyOnce;
				found = true;
			}
		}

		return found;
	}

	private static bool ReadLiquid(List<VoxelBehaviour> list, out VoxelMoveEffect effect){
		bool found = false;

		effect = VoxelMoveEffect.Identity();

		if(list == null)
			return false;

		foreach(VoxelBehaviour behaviour in list){
			if(behaviour is VX_LiquidBehaviour l){
				effect.Multiply(OrOne(l.onBodyMovementMultiplierMaxSpeed), 1f, OrOne(l.onBodyMovementMultiplierDrag), 1f, 1f);
				found = true;
			}
		}

		return found;
	}

	// Index of an effect in its list, adding it if no equal one is there
	private static byte Register(List<VoxelMoveEffect> list, VoxelMoveEffect effect, string name, string slot){
		if(effect.speed <= 0f || effect.acceleration <= 0f || effect.drag <= 0f || effect.stopMomentum < 0f || effect.gravity <= 0f)
			throw new DeserializationErrorException($"[VoxelMoveEffects] Voxel {name}: its {slot} movement multipliers must be bigger than 0 (minimumMomentumToStop can be 0)");

		for(int i=1; i < list.Count; i++){
			if(list[i].SameAs(effect))
				return (byte)i;
		}

		if(list.Count >= MAX_EFFECTS)
			throw new DeserializationErrorException($"[VoxelMoveEffects] Voxel {name}: more than {MAX_EFFECTS - 1} different {slot} movement effects");

		list.Add(effect);
		return (byte)(list.Count - 1);
	}

	// Index 0 is "no effect"
	private static void ResetList(List<VoxelMoveEffect> list){
		list.Clear();
		list.Add(VoxelMoveEffect.Identity());
	}

	private static float OrOne(float value){
		return value > 0f ? value : 1f;
	}
}
