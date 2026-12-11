using System;
using UnityEngine;

public class StaticUnloader : MonoBehaviour{

	void Awake(){
		DontDestroyOnLoad(this.gameObject);
	}

	void OnApplicationQuit(){
		// Queued chunk saves need Compression, which is freed below
		RegionFileHandler.FlushAllHandlers();

		Compression.Destroy();
		VoxelLoader.Destroy();
	}

	// Generation jobs are completed by the ChunkLoader_Server when the application quits, and every OnApplicationQuit runs before any OnDestroy
	void OnDestroy(){
		WorldGenerationLoader.Destroy();
		BiomeLoader.Destroy();
		AnchorLoader.Destroy();
	}
}