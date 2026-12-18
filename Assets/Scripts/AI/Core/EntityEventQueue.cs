/*
FIFO ring buffer of EntityEvents owned by a single entity
	Must be used as a field (never copied), since it's a mutable struct
	The buffer is only allocated with the first event and doubles when full, so most entities allocate it once
*/
public struct EntityEventQueue{
	private EntityEvent[] buffer;
	private int head;
	private int count;

	private static readonly int INITIAL_CAPACITY = 4;

	public int Count{get{return this.count;}}

	public void Push(EntityEvent e){
		if(this.buffer == null)
			this.buffer = new EntityEvent[INITIAL_CAPACITY];
		else if(this.count == this.buffer.Length)
			Grow();

		this.buffer[(this.head + this.count) % this.buffer.Length] = e;
		this.count++;
	}

	public bool TryPop(out EntityEvent e){
		if(this.count == 0){
			e = default(EntityEvent);
			return false;
		}

		e = this.buffer[this.head];
		this.buffer[this.head].other = null;
		this.head = (this.head + 1) % this.buffer.Length;
		this.count--;
		return true;
	}

	public void Clear(){
		while(this.count > 0){
			this.buffer[this.head].other = null;
			this.head = (this.head + 1) % this.buffer.Length;
			this.count--;
		}

		this.head = 0;
	}

	private void Grow(){
		EntityEvent[] newBuffer = new EntityEvent[this.buffer.Length * 2];

		for(int i=0; i < this.count; i++)
			newBuffer[i] = this.buffer[(this.head + i) % this.buffer.Length];

		this.buffer = newBuffer;
		this.head = 0;
	}
}
