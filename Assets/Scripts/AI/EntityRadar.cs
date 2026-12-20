using System.Collections.Generic;
using UnityEngine;

/*
Runs the scans of PerceptionProfiles
	Broad phase: the registry's lists of the target types in the chunks that the range touches
	Narrow phase: distance, field of view, the profile's filters, then line of sight (the most expensive test) last.
	Accepted entities become SEES_ENTITY events of the scanner. nearestOnly keeps only the nearest one, and skips the rays of farther candidates
	tracksTarget refreshes the brain's target memory when the target is accepted, and posts TARGET_LOST once when it's gone or unseen for too long
	Scans never change other entities, so the chunk lists can't change while they are walked
*/
public static class EntityRadar{
	private static readonly int WORLD_TOP = Chunk.chunkDepth * (Chunk.chunkMaxY + 1) - 1;

	public static void Scan(PerceptionProfile profile, AbstractAI ai, int index){
		EntityHandler_Server handler = ai.GetHandler();

		if(profile.scanIntervalTicks > 1 && (handler.currentTick + (long)(ai.entityCode % (ulong)profile.scanIntervalTicks)) % profile.scanIntervalTicks != 0)
			return;

		EntityRegistry registry = handler.registry;
		Vector3 eye = ai.GetEyePosition();
		float range = profile.range;
		int minX = ChunkOf(eye.x - range);
		int maxX = ChunkOf(eye.x + range);
		int minZ = ChunkOf(eye.z - range);
		int maxZ = ChunkOf(eye.z + range);
		int minY = LayerOf(eye.y - range);
		int maxY = LayerOf(eye.y + range);
		List<int> slots;
		AbstractAI other;
		AbstractAI tracked = profile.tracksTarget ? ai.brainState.GetValidTarget() : null;
		AbstractAI best = null;
		Vector3 delta;
		Vector3 bestDelta = Vector3.zero;
		float sqr;
		float bestSqr = float.MaxValue;
		int meta;
		int bestMeta = 0;
		bool accepted;
		bool trackedSeen = false;

		for(int x=minX; x <= maxX; x++){
			for(int z=minZ; z <= maxZ; z++){
				for(int y=minY; y <= maxY; y++){
					for(int t=0; t < profile.targetTypes.Length; t++){
						slots = registry.GetChunkSlots(new ChunkPos(x, z, y), profile.targetTypes[t]);

						if(slots == null)
							continue;

						for(int i=0; i < slots.Count; i++){
							other = registry.Get(slots[i]);

							if(other == ai || other.markedForDelete)
								continue;

							delta = other.position - eye;

							if(delta.x > range || delta.x < -range || delta.y > range || delta.y < -range || delta.z > range || delta.z < -range)
								continue;
							sqr = delta.sqrMagnitude;

							if(sqr > profile.rangeSqr)
								continue;
							if(profile.nearestOnly && sqr >= bestSqr && other != tracked)
								continue;
							if(!InFieldOfView(profile, ai, delta))
								continue;

							meta = 0;
							accepted = true;

							for(int f=0; f < profile.filters.Length; f++){
								if(!profile.filters[f].Accept(ai, other, ref meta)){
									accepted = false;
									break;
								}
							}

							if(!accepted)
								continue;
							if(profile.lineOfSightMode == LineOfSightMode.RAY && !CanSee(profile, handler.terrain, eye, other))
								continue;

							if(other == tracked)
								trackedSeen = true;

							if(!profile.nearestOnly){
								ai.events.Push(new EntityEvent(EntityEventType.SEES_ENTITY, other, delta, meta, index));
							}
							else if(sqr < bestSqr){
								best = other;
								bestSqr = sqr;
								bestDelta = delta;
								bestMeta = meta;
							}
						}
					}
				}
			}
		}

		if(best != null)
			ai.events.Push(new EntityEvent(EntityEventType.SEES_ENTITY, best, bestDelta, bestMeta, index));

		if(profile.tracksTarget)
			UpdateTargetMemory(profile, ai, tracked, trackedSeen, handler.currentTick);
	}

	// The middle of the other entity, or its eyes when the middle is hidden (behind a low wall)
	private static bool CanSee(PerceptionProfile profile, TerrainReader terrain, Vector3 eye, AbstractAI other){
		bool[] blockers = profile.GetViewBlockers();

		if(LineOfSight.IsClear(terrain, blockers, eye, other.GetCenterPosition()))
			return true;

		return LineOfSight.IsClear(terrain, blockers, eye, other.GetEyePosition());
	}

	private static void UpdateTargetMemory(PerceptionProfile profile, AbstractAI ai, AbstractAI tracked, bool seen, long now){
		if(!ai.brainState.HasTarget())
			return;

		if(tracked != null && seen){
			ai.brainState.targetLastSeenPosition = tracked.position;
			ai.brainState.targetLastSeenTick = now;
			ai.brainState.targetLostPosted = false;
			return;
		}

		if(ai.brainState.targetLostPosted)
			return;

		if(tracked == null || now - ai.brainState.targetLastSeenTick > profile.memoryTicks){
			ai.brainState.targetLostPosted = true;
			ai.events.Push(new EntityEvent(EntityEventType.TARGET_LOST));
		}
	}

	// rotation.y is the yaw of the entity in degrees
	private static bool InFieldOfView(PerceptionProfile profile, AbstractAI ai, Vector3 delta){
		float horizontal;

		if(!profile.limitedHorizontal && !profile.limitedVertical)
			return true;

		float length = delta.magnitude;

		if(length < 0.0001f)
			return true;

		if(profile.limitedVertical && Mathf.Abs(delta.y) / length > profile.sinHalfVertical)
			return false;

		if(profile.limitedHorizontal){
			horizontal = Mathf.Sqrt(delta.x*delta.x + delta.z*delta.z);

			if(horizontal < 0.0001f)
				return true;

			float yaw = ai.rotation.y * Mathf.Deg2Rad;
			float dot = (delta.x * Mathf.Sin(yaw) + delta.z * Mathf.Cos(yaw)) / horizontal;

			if(dot < profile.cosHalfHorizontal)
				return false;
		}

		return true;
	}

	// Chunk of a world coordinate (voxels are centered on integers)
	private static int ChunkOf(float value){
		return Mathf.FloorToInt((value + 0.5f) / Chunk.chunkWidth);
	}

	private static int LayerOf(float value){
		int y = Mathf.FloorToInt(value + 0.5f);

		if(y < 0)
			return 0;
		if(y > WORLD_TOP)
			return Chunk.chunkMaxY;

		return y / Chunk.chunkDepth;
	}
}
