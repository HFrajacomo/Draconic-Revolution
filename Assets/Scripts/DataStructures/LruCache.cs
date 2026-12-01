using System;
using System.Collections.Generic;

// Keeps up to a capacity of values, evicting the least recently used one. Evicted values are given to onEvict
public class LruCache<TKey, TValue>{
	private struct Entry{
		public TKey key;
		public TValue value;
	}

	private int capacity;
	private Dictionary<TKey, LinkedListNode<Entry>> map;
	private LinkedList<Entry> order = new LinkedList<Entry>(); // Most recently used first
	private Action<TValue> onEvict;


	public LruCache(int capacity, Action<TValue> onEvict=null){
		this.capacity = Math.Max(1, capacity);
		this.map = new Dictionary<TKey, LinkedListNode<Entry>>(this.capacity);
		this.onEvict = onEvict;
	}

	public int Count(){return this.map.Count;}
	public bool Contains(TKey key){return this.map.ContainsKey(key);}

	public bool TryGet(TKey key, out TValue value){
		LinkedListNode<Entry> node;

		if(!this.map.TryGetValue(key, out node)){
			value = default(TValue);
			return false;
		}

		this.order.Remove(node);
		this.order.AddFirst(node);
		value = node.Value.value;
		return true;
	}

	// Removes a value without evicting it
	public bool TryTake(TKey key, out TValue value){
		LinkedListNode<Entry> node;

		if(!this.map.TryGetValue(key, out node)){
			value = default(TValue);
			return false;
		}

		this.map.Remove(key);
		this.order.Remove(node);
		value = node.Value.value;
		return true;
	}

	// Adds or replaces a value. A replaced value is evicted
	public void Put(TKey key, TValue value){
		LinkedListNode<Entry> node;
		Entry entry = new Entry{key = key, value = value};

		if(this.map.TryGetValue(key, out node)){
			if(this.onEvict != null && !ReferenceEquals(node.Value.value, value))
				this.onEvict(node.Value.value);

			node.Value = entry;
			this.order.Remove(node);
			this.order.AddFirst(node);
			return;
		}

		// The evicted node is reused for the new entry
		if(this.map.Count >= this.capacity){
			node = this.order.Last;
			this.order.RemoveLast();
			this.map.Remove(node.Value.key);

			if(this.onEvict != null)
				this.onEvict(node.Value.value);

			node.Value = entry;
		}
		else{
			node = new LinkedListNode<Entry>(entry);
		}

		this.order.AddFirst(node);
		this.map.Add(key, node);
	}

	// Evicts every value
	public void Clear(){
		if(this.onEvict != null){
			foreach(Entry entry in this.order)
				this.onEvict(entry.value);
		}

		this.map.Clear();
		this.order.Clear();
	}
}
