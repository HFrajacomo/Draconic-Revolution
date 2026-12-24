using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Rendering.RendererUtils;

/*
First half of the FirstPersonOverlay, at AfterOpaqueAndSky. Draws the FP-Viewmodel meshes into the camera's depth and motion vectors:
	- After the depth pyramid: SSR's rays (traced against it) go through the meshes as if they weren't there
	- Before the transparent depth prepass: water's depth still loses to a blade above it and wins over a blade under it, as before
	- The pixels the meshes win against the world get the stencil mark, so FirstPersonColorPrepPass draws exactly there
	- Motion vectors keep TAA and motion blur right on the meshes, which move with the camera
The colour buffer is left alone: it still holds the world behind the meshes, which is what goes into the colour pyramid
*/
public class FirstPersonDepthPass : CustomPass{
	private static readonly ShaderTagId[] DEPTH_TAGS = {new ShaderTagId("DepthForwardOnly"), new ShaderTagId("DepthOnly")};
	private static readonly ShaderTagId[] MOTION_VECTOR_TAGS = {new ShaderTagId("MotionVectors")};

	public FirstPersonDepthPass(){
		this.name = "First Person Depth";
	}

	protected override bool executeInSceneView => false;

	// The camera doesn't draw the layer, so the custom pass culling has to add it
	protected override void AggregateCullingParameters(ref ScriptableCullingParameters cullingParameters, HDCamera hdCamera){
		cullingParameters.cullingMask |= (uint)FirstPersonOverlay.VIEWMODEL_MASK;
	}

	protected override void Execute(CustomPassContext ctx){
		RenderStateBlock state = FirstPersonOverlay.GetMarkState();

		CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraDepthBuffer, ClearFlag.None);
		CustomPassUtils.DrawRenderers(ctx, DEPTH_TAGS, FirstPersonOverlay.VIEWMODEL_MASK, CustomPass.RenderQueueType.AllOpaque, overrideRenderState:state);

		if(ctx.cameraMotionVectorsBuffer != null && ctx.hdCamera.frameSettings.IsEnabled(FrameSettingsField.ObjectMotionVectors))
			DrawMotionVectors(ctx, state);

		CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraColorBuffer, ctx.cameraDepthBuffer, ClearFlag.None);
	}

	// Like HDRP's own motion vector pass: only meshes that moved are drawn, with their previous matrices
	private void DrawMotionVectors(CustomPassContext ctx, RenderStateBlock state){
		RendererListDesc desc = new RendererListDesc(MOTION_VECTOR_TAGS, ctx.cullingResults, ctx.hdCamera.camera){
			rendererConfiguration = PerObjectData.MotionVectors,
			renderQueueRange = RenderQueueRange.opaque,
			sortingCriteria = SortingCriteria.CommonOpaque,
			excludeObjectMotionVectors = false,
			layerMask = FirstPersonOverlay.VIEWMODEL_MASK,
			stateBlock = state
		};

		CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraMotionVectorsBuffer, ctx.cameraDepthBuffer, ClearFlag.None);
		CoreUtils.DrawRendererList(ctx.cmd, ctx.renderContext.CreateRendererList(desc));
	}
}
