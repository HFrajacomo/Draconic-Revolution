using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
Sky Capture (Debug Mode only): pressing F8 records the sky state HDRP used on each of the next CAPTURE_FRAMES frames and writes it to
SkyCapture_<date>.csv in Application.persistentDataPath (next to Player.log). Made to find the sky flicker of Standalone builds, where the
sky's ambient light and reflections drop out on some frames. Each row is taken right after the game camera renders, so it shows the
state that frame was lit with:
 - skyCubemap: entity ID of the cubemap HDRP bound for the sky's lighting (SkyManager.SetupAmbientProbe puts it in RenderSettings.skybox).
   An ID that alternates means HDRP is switching between two sky contexts
 - ambientR/G/B: L0 terms of the CPU ambient probe HDRP set for this render (RenderSettings.ambientProbe). With HDRP's Light Probe System
   on Adaptive Probe Volumes, renderers read HDRP's GPU probe instead (gpuAmbient)
 - mainLight: the directional light HDRP treats as the sun (it casts the shadows and lights the sky)
 - the sun, moon and Cloud Layer values that are part of HDRP's sky hash, and AmbientHandler's tick and transition state
 - apvL1/apvL2: whether the PROBE_VOLUMES_L1/L2 shader keywords were on (best effort: HDRP sets them through a command buffer)
 - gpuAmbientR/G/B: L0 of HDRP's GPU ambient probe (_AmbientProbeData[0..2].w, packed form), read back by SkyProbeCapturePass.
   Compare it from frame to frame, not with ambientR/G/B
 - skyUpR/G/B, skyHorizonR/G/B: the sky reflection (_SkyTexture) looking up and at the horizon, which the water reflects
GPU columns are empty for a frame whose readback didn't arrive. The file is written WRITE_DELAY_FRAMES after the last row, so the last
readbacks have time to come back.
Client only. Writes nothing per frame to the log, so the capture doesn't change the frame timing it is measuring
*/
public class SkyDiagnostics{
	// Unbound for now: F8 does nothing, even in Debug Mode. Set to true to use the Sky Capture again
	private static readonly bool CAPTURE_ENABLED = false;
	private static readonly int CAPTURE_FRAMES = 300;
	private static readonly int WRITE_DELAY_FRAMES = 10;
	private static readonly int SKYBOX_TEXTURE_ID = Shader.PropertyToID("_Tex");
	private static readonly string HEADER = "frame,realtime,unscaledDelta,skyCubemap,ambientR,ambientG,ambientB,mainLight,sunIntensity,sunRotX,moonEnabled,moonIntensity,cloudOrientation,cloudSpeed,cloudOpacityA,cloudOpacity,tick,isTransitioning,apvL1,apvL2,gpuAmbientR,gpuAmbientG,gpuAmbientB,skyUpR,skyUpG,skyUpB,skyHorizonR,skyHorizonG,skyHorizonB";

	private AmbientHandler handler;
	private Light sun;
	private Light moon;
	private CloudLayer clouds;
	private PlayerPositionHandler playerPositionHandler;

	private Camera gameCamera;
	private List<int> rowFrames;
	private List<string> rows; // CPU part of each row; the GPU part is joined in when the file is written
	private bool isCapturing = false;
	private int writeCountdown = -1; // Frames left until the file is written, or -1 when no write is pending

	private GameObject passObject;
	private SkyProbeCapturePass capturePass;

	public SkyDiagnostics(AmbientHandler handler, Light sun, Light moon, CloudLayer clouds, PlayerPositionHandler playerPositionHandler){
		this.handler = handler;
		this.sun = sun;
		this.moon = moon;
		this.clouds = clouds;
		this.playerPositionHandler = playerPositionHandler;
	}

	public void Update(){
		if(this.writeCountdown >= 0){
			if(this.writeCountdown == 0)
				WriteCapture();
			else
				this.writeCountdown--;

			return;
		}

		if(!CAPTURE_ENABLED || !Configurations.DEBUG_MODE || this.isCapturing)
			return;

		Keyboard keyboard = Keyboard.current;

		if(keyboard == null || !keyboard.f8Key.wasPressedThisFrame)
			return;

		StartCapture();
	}

	public void Dispose(){
		if(this.isCapturing)
			RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;

		this.isCapturing = false;
		this.writeCountdown = -1;
		this.rows = null;
		this.rowFrames = null;
		DestroyCapturePass();
	}

	private void StartCapture(){
		this.gameCamera = FindGameCamera();

		if(this.gameCamera == null){
			Debug.LogWarning("Sky capture: the game camera wasn't found");
			return;
		}

		this.rows = new List<string>(CAPTURE_FRAMES);
		this.rowFrames = new List<int>(CAPTURE_FRAMES);
		this.isCapturing = true;

		CreateCapturePass();

		RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
		Debug.Log("Sky capture started: recording " + CAPTURE_FRAMES + " frames");
	}

	private void CreateCapturePass(){
		this.passObject = new GameObject("SkyCapturePass");
		this.passObject.hideFlags = HideFlags.HideAndDontSave;

		CustomPassVolume volume = this.passObject.AddComponent<CustomPassVolume>();
		volume.isGlobal = true;
		volume.injectionPoint = CustomPassInjectionPoint.BeforeTransparent;

		this.capturePass = new SkyProbeCapturePass();
		this.capturePass.name = "Sky Capture";
		this.capturePass.SetCamera(this.gameCamera);
		volume.customPasses.Add(this.capturePass);
	}

	private void DestroyCapturePass(){
		if(this.passObject != null)
			UnityEngine.Object.Destroy(this.passObject);

		this.passObject = null;
		this.capturePass = null;
	}

	private Camera FindGameCamera(){
		if(this.playerPositionHandler == null || this.playerPositionHandler.cameraTransform == null)
			return null;

		Camera cam = this.playerPositionHandler.cameraTransform.GetComponent<Camera>();

		if(cam == null)
			cam = this.playerPositionHandler.cameraTransform.GetComponentInChildren<Camera>();

		return cam;
	}

	private void OnEndCameraRendering(ScriptableRenderContext context, Camera cam){
		if(!this.isCapturing || cam != this.gameCamera)
			return;

		this.rowFrames.Add(Time.frameCount);
		this.rows.Add(BuildRow());

		if(this.rows.Count >= CAPTURE_FRAMES)
			FinishCapture();
	}

	private string BuildRow(){
		CultureInfo inv = CultureInfo.InvariantCulture;
		StringBuilder row = new StringBuilder(220);
		SphericalHarmonicsL2 probe = RenderSettings.ambientProbe;
		HDRenderPipeline hdrp = RenderPipelineManager.currentPipeline as HDRenderPipeline;
		Light mainLight = hdrp != null ? hdrp.GetMainLight() : null;

		row.Append(Time.frameCount.ToString(inv)).Append(',');
		row.Append(Time.realtimeSinceStartup.ToString("F4", inv)).Append(',');
		row.Append(Time.unscaledDeltaTime.ToString("F5", inv)).Append(',');
		row.Append(GetSkyCubemapID()).Append(',');
		row.Append(probe[0, 0].ToString("F5", inv)).Append(',');
		row.Append(probe[1, 0].ToString("F5", inv)).Append(',');
		row.Append(probe[2, 0].ToString("F5", inv)).Append(',');
		row.Append(mainLight != null ? mainLight.name : "none").Append(',');
		row.Append(this.sun != null ? this.sun.intensity.ToString("F4", inv) : "-").Append(',');
		row.Append(this.sun != null ? this.sun.transform.rotation.eulerAngles.x.ToString("F3", inv) : "-").Append(',');
		row.Append(this.moon != null ? (this.moon.enabled ? "1" : "0") : "-").Append(',');
		row.Append(this.moon != null ? this.moon.intensity.ToString("F4", inv) : "-").Append(',');

		if(this.clouds != null){
			row.Append(this.clouds.layerA.scrollOrientation.value.customValue.ToString("F3", inv)).Append(',');
			row.Append(this.clouds.layerA.scrollSpeed.value.customValue.ToString("F3", inv)).Append(',');
			row.Append(this.clouds.layerA.opacityA.value.ToString("F4", inv)).Append(',');
			row.Append(this.clouds.opacity.value.ToString("F4", inv)).Append(',');
		}
		else{
			row.Append("-,-,-,-,");
		}

		row.Append(this.handler.GetCurrentTick().ToString(inv)).Append(',');
		row.Append(this.handler.IsTransitioning() ? "1" : "0").Append(',');
		row.Append(Shader.IsKeywordEnabled("PROBE_VOLUMES_L1") ? "1" : "0").Append(',');
		row.Append(Shader.IsKeywordEnabled("PROBE_VOLUMES_L2") ? "1" : "0");

		return row.ToString();
	}

	// Entity ID of the bound sky cubemap, as text. Only compared between rows, to see if it changes
	private string GetSkyCubemapID(){
		Material skybox = RenderSettings.skybox;

		if(skybox == null || !skybox.HasProperty(SKYBOX_TEXTURE_ID))
			return "none";

		Texture tex = skybox.GetTexture(SKYBOX_TEXTURE_ID);
		return tex != null ? tex.GetEntityId().ToString() : "none";
	}

	// Stops recording; the file is written a few frames later, once the last GPU readbacks are back
	private void FinishCapture(){
		RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
		this.isCapturing = false;
		this.writeCountdown = WRITE_DELAY_FRAMES;
	}

	private void WriteCapture(){
		this.writeCountdown = -1;

		CultureInfo inv = CultureInfo.InvariantCulture;
		StringBuilder file = new StringBuilder(CAPTURE_FRAMES * 320);
		file.AppendLine(HEADER);

		for(int i = 0; i < this.rows.Count; i++){
			file.Append(this.rows[i]);

			Vector4[] gpu = this.capturePass != null ? this.capturePass.GetResult(this.rowFrames[i]) : null;

			if(gpu != null && gpu.Length >= SkyProbeCapturePass.OUTPUT_SIZE){
				file.Append(',').Append(gpu[0].w.ToString("F5", inv));
				file.Append(',').Append(gpu[1].w.ToString("F5", inv));
				file.Append(',').Append(gpu[2].w.ToString("F5", inv));
				AppendColor(file, gpu[7], inv);
				AppendColor(file, gpu[8], inv);
			}
			else{
				file.Append(",,,,,,,,,");
			}

			file.AppendLine();
		}

		string path = Path.Combine(Application.persistentDataPath, "SkyCapture_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", inv) + ".csv");

		try{
			File.WriteAllText(path, file.ToString());
			Debug.Log("Sky capture written to " + path);
		}
		catch(Exception e){
			Debug.LogWarning("Sky capture couldn't be written to " + path + ": " + e.Message);
		}

		this.rows = null;
		this.rowFrames = null;
		DestroyCapturePass();
	}

	private void AppendColor(StringBuilder file, Vector4 color, CultureInfo inv){
		file.Append(',').Append(color.x.ToString("F5", inv));
		file.Append(',').Append(color.y.ToString("F5", inv));
		file.Append(',').Append(color.z.ToString("F5", inv));
	}
}
