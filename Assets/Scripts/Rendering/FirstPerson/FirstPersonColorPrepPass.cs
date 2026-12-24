using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
Second half of the FirstPersonOverlay, at BeforeTransparent, right before HDRP's DrawRenderersCustomPass lights the FP-Viewmodel meshes
	Depth: water's depth prepass ran since FirstPersonDepthPass, so a blade under the surface has water's depth on its pixels. On the marked
		pixels the meshes' depth is written back: once with no depth test (some depth of the meshes), then with LessEqual (the nearest
		one, which is never behind the first). Water, drawn after, still covers the parts under its surface
	Screen-space textures: SSAO and SSR were computed for the world behind the meshes, so they're replaced by black (no occlusion,
		no reflection) for the colour pass. The transparent passes bind their own again
*/
public class FirstPersonColorPrepPass : CustomPass{
	private static readonly ShaderTagId[] DEPTH_TAGS = {new ShaderTagId("DepthForwardOnly"), new ShaderTagId("DepthOnly")};
	private static readonly int AMBIENT_OCCLUSION_ID = Shader.PropertyToID("_AmbientOcclusionTexture");
	private static readonly int SSR_LIGHTING_ID = Shader.PropertyToID("_SsrLightingTexture");

	public FirstPersonColorPrepPass(){
		this.name = "First Person Depth Restore";
	}

	protected override bool executeInSceneView => false;

	protected override void AggregateCullingParameters(ref ScriptableCullingParameters cullingParameters, HDCamera hdCamera){
		cullingParameters.cullingMask |= (uint)FirstPersonOverlay.VIEWMODEL_MASK;
	}

	protected override void Execute(CustomPassContext ctx){
		RTHandle black = TextureXR.GetBlackTexture();

		CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraDepthBuffer, ClearFlag.None);
		CustomPassUtils.DrawRenderers(ctx, DEPTH_TAGS, FirstPersonOverlay.VIEWMODEL_MASK, CustomPass.RenderQueueType.AllOpaque, overrideRenderState:FirstPersonOverlay.GetMarkedDepthState(CompareFunction.Always));
		CustomPassUtils.DrawRenderers(ctx, DEPTH_TAGS, FirstPersonOverlay.VIEWMODEL_MASK, CustomPass.RenderQueueType.AllOpaque, overrideRenderState:FirstPersonOverlay.GetMarkedDepthState(CompareFunction.LessEqual));
		CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraColorBuffer, ctx.cameraDepthBuffer, ClearFlag.None);

		ctx.cmd.SetGlobalTexture(AMBIENT_OCCLUSION_ID, black);
		ctx.cmd.SetGlobalTexture(SSR_LIGHTING_ID, black);
	}
}
