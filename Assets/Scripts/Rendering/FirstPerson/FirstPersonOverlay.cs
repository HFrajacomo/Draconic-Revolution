using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
Client only. Draws the local player's first-person meshes (arms and FP attachments) as an overlay that Screen Space Reflections never see.
See Game Details/First_Person_Overlay.md
	Why: HDRP's SSR marches rays (also the ones going back toward the camera) through the depth pyramid and takes their colour from the
		previous frame's colour pyramid. A first-person weapon drawn like the rest of the scene is in both, so water showed copies of it
	How: the opaque FP meshes are on the FP-Viewmodel layer, which the player camera doesn't draw. Custom passes draw it instead:
		AfterOpaqueAndSky (FirstPersonDepthPass): depth, motion vectors and a stencil mark. The depth pyramid is already made, but water's
			depth prepass isn't, so water still covers a blade dipped under its surface
		BeforeTransparent (FirstPersonColorPrepPass, then HDRP's DrawRenderersCustomPass): the marked pixels get the meshes' depth back over
			water's, then the meshes are lit in forward. The colour pyramid is already made, so SSR never samples them
	FP VFX and FP slash trails stay on the FP-Character layer: they're transparent, and transparent objects never reach SSR's pyramids
	The opaque forward pass needs Lit Shader Mode = Both in the HDRP asset: Deferred Only strips it from builds
	Only the player camera runs the passes (targetCamera), so the Scene view and other cameras are untouched
*/
public class FirstPersonOverlay{
	// Opaque meshes of the first-person rig. The player camera never draws this layer itself
	public static readonly int VIEWMODEL_LAYER = 14;
	public static readonly int VIEWMODEL_MASK = 1 << 14;
	// First-person objects the camera draws normally: transparent VFX and slash trails (and the rig's bones)
	public static readonly int FIRST_PERSON_LAYER = 12;
	// HDRP's UserBit0: HDRP never writes it and its stencil clear after the opaques keeps it, so it lasts from one pass to the other
	public static readonly int STENCIL_MARK = (int)UserStencilUsage.UserBit0;

	private static readonly string HOLDER_NAME = "First Person Overlay";

	private GameObject holder;
	private CustomPassVolume depthVolume;
	private CustomPassVolume colorVolume;


	public FirstPersonOverlay(ChunkLoader cl){
		Camera camera = cl.cam.GetComponent<Camera>();

		if(camera == null){
			Debug.LogError("[FirstPersonOverlay] The player camera wasn't found, the first-person rig won't be drawn");
			return;
		}

		camera.cullingMask &= ~VIEWMODEL_MASK;

		this.holder = new GameObject(HOLDER_NAME);
		this.holder.transform.SetParent(cl.transform, false);

		this.depthVolume = CreateVolume(camera, CustomPassInjectionPoint.AfterOpaqueAndSky);
		this.depthVolume.customPasses.Add(new FirstPersonDepthPass());

		this.colorVolume = CreateVolume(camera, CustomPassInjectionPoint.BeforeTransparent);
		this.colorVolume.customPasses.Add(new FirstPersonColorPrepPass());
		this.colorVolume.customPasses.Add(CreateColorPass());
	}

	// Hides or shows the first-person rig (the death camera hides it)
	public void SetVisible(bool visible){
		if(this.depthVolume != null)
			this.depthVolume.enabled = visible;
		if(this.colorVolume != null)
			this.colorVolume.enabled = visible;
	}

	public void Dispose(){
		if(this.holder != null)
			Object.Destroy(this.holder);

		this.holder = null;
		this.depthVolume = null;
		this.colorVolume = null;
	}

	// Puts every renderer of a first-person object on the FP-Viewmodel layer
	public static void SetViewmodelLayer(GameObject go){
		go.layer = VIEWMODEL_LAYER;

		foreach(Renderer renderer in go.GetComponentsInChildren<Renderer>(true))
			renderer.gameObject.layer = VIEWMODEL_LAYER;
	}

	// Depth test against the world, depth write, and the stencil mark on the pixels the meshes win
	public static RenderStateBlock GetMarkState(){
		RenderStateBlock state = new RenderStateBlock(RenderStateMask.Depth | RenderStateMask.Stencil);

		state.depthState = new DepthState(true, CompareFunction.LessEqual);
		state.stencilState = new StencilState(true, 0, (byte)STENCIL_MARK, CompareFunction.Always, StencilOp.Replace, StencilOp.Keep, StencilOp.Keep);
		state.stencilReference = STENCIL_MARK;
		return state;
	}

	// Depth write on the marked pixels only. The stencil isn't written
	public static RenderStateBlock GetMarkedDepthState(CompareFunction depthTest){
		RenderStateBlock state = new RenderStateBlock(RenderStateMask.Depth | RenderStateMask.Stencil);

		state.depthState = new DepthState(true, depthTest);
		state.stencilState = GetMarkedStencil();
		state.stencilReference = STENCIL_MARK;
		return state;
	}

	private static StencilState GetMarkedStencil(){
		return new StencilState(true, (byte)STENCIL_MARK, 0, CompareFunction.Equal, StencilOp.Keep, StencilOp.Keep, StencilOp.Keep);
	}

	private CustomPassVolume CreateVolume(Camera camera, CustomPassInjectionPoint injectionPoint){
		CustomPassVolume volume = this.holder.AddComponent<CustomPassVolume>();

		volume.isGlobal = true;
		volume.injectionPoint = injectionPoint;
		volume.targetCamera = camera;
		return volume;
	}

	/*
	The lit colour, on the marked pixels where the depth is the meshes' own. HDRP's DrawRenderersCustomPass sets up the forward light lists
	(its RenderForwardRendererList is internal, so a pass of ours couldn't)
	The queue must be All, even though the layer only has opaque meshes: with an opaque queue, HDRP lights them with the 16x16 pixel tile
	lists, which drop every light that doesn't reach the world behind the meshes, and leave dark squares on them. Any other queue
	uses the clustered lists, which also cover what's in front of the world
	*/
	private static DrawRenderersCustomPass CreateColorPass(){
		DrawRenderersCustomPass pass = new DrawRenderersCustomPass();

		pass.name = "First Person Color";
		pass.layerMask = VIEWMODEL_MASK;
		pass.renderQueueType = CustomPass.RenderQueueType.All;
		pass.shaderPass = DrawRenderersCustomPass.ShaderPass.Forward;
		pass.overrideMode = DrawRenderersCustomPass.OverrideMaterialMode.None;
		pass.overrideDepthState = true;
		pass.depthCompareFunction = CompareFunction.LessEqual;
		pass.depthWrite = false;
		pass.overrideStencil = true;
		pass.stencilReferenceValue = STENCIL_MARK;
		pass.stencilReadMask = STENCIL_MARK;
		pass.stencilWriteMask = 0;
		pass.stencilCompareFunction = CompareFunction.Equal;
		pass.stencilPassOperation = StencilOp.Keep;
		pass.stencilFailOperation = StencilOp.Keep;
		pass.stencilDepthFailOperation = StencilOp.Keep;
		return pass;
	}
}
