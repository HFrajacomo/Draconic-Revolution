using System.Collections.Generic;

// A timer waiting in the EntityTimerQueue
public struct EntityTimer{
	public long tick;
	public int slot;
	public uint incarnation;
	public uint version;
	public ushort timerIndex;

	public EntityTimer(long tick, int slot, uint incarnation, uint version, ushort timerIndex){
		this.tick = tick;
		this.slot = slot;
		this.incarnation = incarnation;
		this.version = version;
		this.timerIndex = timerIndex;
	}
}

/*
Binary min-heap of entity timers, ordered by the tick they fire in
	Timers are never searched for or removed: when an entity reschedules (its age was reset) it bumps its timer version,
	and popped timers whose slot, incarnation or version don't match anymore are discarded by EntityHandler_Server
*/
public class EntityTimerQueue{
	private List<EntityTimer> heap = new List<EntityTimer>();

	public int Count{get{return this.heap.Count;}}

	public void Push(EntityTimer timer){
		int i = this.heap.Count;
		int parent;

		this.heap.Add(timer);

		while(i > 0){
			parent = (i - 1) / 2;

			if(this.heap[parent].tick <= timer.tick)
				break;

			this.heap[i] = this.heap[parent];
			i = parent;
		}

		this.heap[i] = timer;
	}

	// Pops the earliest timer if it fires at or before the given tick
	public bool TryPopDue(long currentTick, out EntityTimer timer){
		if(this.heap.Count == 0 || this.heap[0].tick > currentTick){
			timer = default(EntityTimer);
			return false;
		}

		timer = this.heap[0];

		int last = this.heap.Count - 1;
		EntityTimer moved = this.heap[last];
		this.heap.RemoveAt(last);

		if(last == 0)
			return true;

		int i = 0;
		int child;

		while(true){
			child = i * 2 + 1;

			if(child >= last)
				break;
			if(child + 1 < last && this.heap[child + 1].tick < this.heap[child].tick)
				child++;
			if(this.heap[child].tick >= moved.tick)
				break;

			this.heap[i] = this.heap[child];
			i = child;
		}

		this.heap[i] = moved;
		return true;
	}

	public void Clear(){
		this.heap.Clear();
	}
}
