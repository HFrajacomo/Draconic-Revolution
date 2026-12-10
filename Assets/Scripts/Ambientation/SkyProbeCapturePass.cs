using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
GPU side of the Sky Capture (see SkyDiagnostics). Debug Mode only: SkyDiagnostics puts it in a temporary global CustomPassVolume while an
F8 capture is recording. Each frame of the game camera it runs SkyProbeCapture.compute, which copies HDRP's GPU ambient probe and two samples
of the sky reflection, and reads the result back asynchronously. Results are kept by frame number so they can be joined with the CPU rows
*/
public class SkyProbeCapturePass : CustomPass{
	public static readonly int OUTPUT_SIZE = 9; // float4s: 7 for the ambient probe, 1 for the sky looking up, 1 for the horizon
	private static readonly string COMPUTE_RESPATH = "Compute/SkyProbeCapture";
	private static readonly int OUTPUT_ID = Shader.PropertyToID("_SkyCaptureOutput");

	private Camera gameCamera;
	private ComputeShader compute;
	private int kernel;
	private GraphicsBuffer output;
	private Dictionary<int, Vector4[]> results = new Dictionary<int, Vector4[]>();

	public void SetCamera(Camera cam){
		this.gameCamera = cam;
	}

	// Readback of a frame, or null if it hasn't arrived (or failed)
	public Vector4[] GetResult(int frame){
		Vector4[] result;
		return this.results.TryGetValue(frame, out result) ? result : null;
	}

	protected override void Setup(ScriptableRenderContext renderContext, CommandBuffer cmd){
		this.compute = Resources.Load<ComputeShader>(COMPUTE_RESPATH);

		if(this.compute == null){
			Debug.LogWarning("Sky capture: " + COMPUTE_RESPATH + " wasn't found, the GPU columns will be empty");
			return;
		}

		this.kernel = this.compute.FindKernel("CSMain");
		this.output = new GraphicsBuffer(GraphicsBuffer.Target.Structured, OUTPUT_SIZE, 16);
	}

	protected override void Execute(CustomPassContext ctx){
		if(this.compute == null || ctx.hdCamera.camera != this.gameCamera)
			return;

		int frame = Time.frameCount;

		ctx.cmd.SetComputeBufferParam(this.compute, this.kernel, OUTPUT_ID, this.output);
		ctx.cmd.DispatchCompute(this.compute, this.kernel, 1, 1, 1);
		ctx.cmd.RequestAsyncReadback(this.output, (AsyncGPUReadbackRequest request) => OnReadback(request, frame));
	}

	private void OnReadback(AsyncGPUReadbackRequest request, int frame){
		if(request.hasError)
			return;

		this.results[frame] = request.GetData<Vector4>().ToArray();
	}

	protected override void Cleanup(){
		if(this.output != null){
			this.output.Release();
			this.output = null;
		}

		this.results.Clear();
	}
}
