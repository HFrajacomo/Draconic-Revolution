using UnityEngine;

public enum PathStatus : byte {
	NONE,
	PENDING,
	READY,
	PARTIAL,
	FAILED
}

/*
The path of a walking entity (MobAI.path), filled by the PathScheduler. Allocated once per entity and reused by every search
	waypoints are feet positions (the top of the ground voxel under each step), from the first step to the end. index is the next one to reach
	READY reaches the goal. PARTIAL only gets closer to it (the goal was beyond the search window, or the search ran out of nodes)
	serial changes with every request and cancel, so results of older requests are thrown away
*/
public class EntityPath{
	public static readonly int CAPACITY = 128;

	public Vector3[] waypoints = new Vector3[CAPACITY];
	public int count;
	public int index;
	public PathStatus status = PathStatus.NONE;
	public uint serial;
	public Vector3 goal;
	// Tick of the last request. Starts far in the past (not long.MinValue, so subtracting it from a tick doesn't overflow)
	public long requestTick = long.MinValue / 4;
	// Waiting in the queue of the PathScheduler
	public bool queued;


	public bool HasWaypoints(){
		return (this.status == PathStatus.READY || this.status == PathStatus.PARTIAL) && this.index < this.count;
	}

	public bool IsFinished(){
		return (this.status == PathStatus.READY || this.status == PathStatus.PARTIAL) && this.index >= this.count;
	}

	public Vector3 GetCurrent(){
		return this.waypoints[this.index];
	}

	public Vector3 GetLast(){
		return this.waypoints[this.count - 1];
	}

	public void Clear(){
		this.count = 0;
		this.index = 0;
		this.status = PathStatus.NONE;
		this.serial++;
	}
}
