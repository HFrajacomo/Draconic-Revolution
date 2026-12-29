using System.Collections.Generic;
using UnityEngine;

/*
Client only. Keeps the bodies of unloaded chunks (see ChunkBody) for the next chunks that load, so travelling doesn't create and destroy
GameObjects, meshes and arrays all the time. Bodies in the pool are empty: they hold no geometry and nothing of the chunks they came from
*/
public class ChunkPool{
	private ChunkRenderer renderer;
	private Stack<ChunkBody> bodies = new Stack<ChunkBody>();
	private int limit;
	private bool isDisposed = false;


	public ChunkPool(ChunkRenderer renderer, int radius){
		this.renderer = renderer;
		SetRadius(radius);
	}

	// Radius of the StreamWindow. The limit is what unloads when the player crosses into the next chunk: a row of both vertical layers
	public void SetRadius(int radius){
		this.limit = Mathf.Clamp(2 * (radius*2 + 1), Constants.CLIENT_CHUNK_POOL_MIN, Constants.CLIENT_CHUNK_POOL_MAX);

		while(this.bodies.Count > this.limit)
			this.bodies.Pop().Destroy();
	}

	public ChunkBody Rent(){
		if(this.bodies.Count > 0)
			return this.bodies.Pop();

		return new ChunkBody(this.renderer);
	}

	public void Return(ChunkBody body){
		if(this.isDisposed || this.bodies.Count >= this.limit){
			body.Destroy();
			return;
		}

		body.Clear();
		this.bodies.Push(body);
	}

	public void Dispose(){
		this.isDisposed = true;

		while(this.bodies.Count > 0)
			this.bodies.Pop().Destroy();
	}
}
