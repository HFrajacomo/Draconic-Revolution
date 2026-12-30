using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/*
Editor only. Binds a tiny zeroed global buffer to every StructuredBuffer that the game's shaders read.
At runtime the renderers (FoliageRenderer, ItemShadowRenderer, ChunkAnimatedObjects and AnimatedObjectTables) always bind their real buffers
to their own material copies. But the editor also draws the bare material assets, for Project window and Inspector previews
(AssetPreviewUpdater, also inside asset import workers) and Shader Graph previews. Without a buffer, DX12 skips those draws and logs
"Vertex Shader ... requires a buffer (SRV) ... but none provided". A global buffer is only used where a material doesn't set its own,
so these never replace the real buffers.
Shaders that read a new StructuredBuffer must add it to FALLBACK_NAMES and FALLBACK_STRIDES
*/
[InitializeOnLoad]
public static class ShaderBufferFallback{
	private static readonly string[] FALLBACK_NAMES = new string[]{
		"_VisibleFoliage",           // FoliageCommon.hlsl
		"_GroundCoverMesh",          // GroundCover.hlsl
		"_ItemShadowPivots",         // ItemShadow.shader
		"_AnimatedSlots",            // AnimatedObjects.hlsl
		"_AnimatedObjectClips",      // AnimatedObjects.hlsl
		"_AnimatedObjectFrames"      // AnimatedObjects.hlsl
	};
	private static readonly int[] FALLBACK_STRIDES = new int[]{
		FoliageRenderer.VISIBLE_STRIDE,
		GroundCoverMesh.WALL_STRIDE,
		ItemShadowRenderer.PIVOT_STRIDE,
		AnimatedSlot.SIZE,
		AnimatedClipInfo.SIZE,
		AnimatedObjectTables.ROW_SIZE
	};

	private static GraphicsBuffer[] buffers;


	static ShaderBufferFallback(){
		AssemblyReloadEvents.beforeAssemblyReload += Release;
		EditorApplication.quitting += Release;
		EditorApplication.playModeStateChanged += OnPlayModeChanged;

		// Right away, so import workers have them too when they draw asset previews
		Bind();
	}

	private static void Bind(){
		if(SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
			return;

		Release();
		buffers = new GraphicsBuffer[FALLBACK_NAMES.Length];

		for(int i=0; i < FALLBACK_NAMES.Length; i++){
			buffers[i] = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, FALLBACK_STRIDES[i]);
			buffers[i].SetData(new float[FALLBACK_STRIDES[i] / sizeof(float)]);
			Shader.SetGlobalBuffer(FALLBACK_NAMES[i], buffers[i]);
		}
	}

	// Leaving play mode disposes the runtime buffers, which may still be bound as globals (see AnimatedObjectTables)
	private static void OnPlayModeChanged(PlayModeStateChange state){
		if(state == PlayModeStateChange.EnteredEditMode)
			Bind();
	}

	private static void Release(){
		if(buffers == null)
			return;

		for(int i=0; i < buffers.Length; i++){
			if(buffers[i] != null)
				buffers[i].Release();
		}

		buffers = null;
	}
}
