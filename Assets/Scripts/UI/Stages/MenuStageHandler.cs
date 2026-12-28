using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
Client only. Shows a stage behind the menu that is open: a chunk with its sun, its sky and its own view of the menu camera (see Game Details/Menu_Stages.md).
MenuManager calls Show with the stage of every menu it opens. The menus' canvases follow the camera, so they stay in front of the stage.

Stages are built the first time they're shown and kept until the Menu scene closes. Menus without a stage look as if stages didn't exist: the camera goes back
to its place in the scene, and the sun and the volume of the stage are turned off
*/
public class MenuStageHandler : MonoBehaviour{
	[SerializeField]
	private Camera menuCamera;
	[SerializeField]
	private ChunkRenderer chunkRenderer;
	[SerializeField]
	private Light sun;

	private static readonly string VOLUME_NAME = "Menu Stage Volume";
	// Above the volume of the Menu scene (priority 0)
	private static readonly float VOLUME_PRIORITY = 10f;
	private static readonly float ZOOM_SPEED = 7f; // How fast the camera goes to a view. Higher is faster
	private static readonly float ZOOM_END = 0.002f; // Blocks from the view where it stops
	private static readonly int FLOOR_LIGHT_ID = Shader.PropertyToID("_SkyLightMultiplier");
	private static readonly int LIGHT_FLOOR_ID = Shader.PropertyToID("_VoxelLightFloor");
	private static readonly int LIGHT_AMBIENT_ID = Shader.PropertyToID("_VoxelLightAmbient");

	private Dictionary<string, MenuStage> stages = new Dictionary<string, MenuStage>();
	private MenuStage current;
	private string currentName = "";

	// Set by Init, the first time a stage is shown
	private bool initialized = false;
	private HDAdditionalLightData hdSun;
	private GameObject volumeObject;
	private VolumeProfile volumeProfile;
	private PhysicallyBasedSky sky;
	private HDShadowSettings shadows;

	// The camera as it is in the scene, for menus without a stage
	private Vector3 scenePosition;
	private Quaternion sceneRotation;
	private float sceneFieldOfView;
	private float framedAspect;

	// Where the camera is and where it's going to: the point it frames, and its distance to it
	private Vector3 focus;
	private Vector3 goalFocus;
	private float distance;
	private float goalDistance;


	// Shows a stage by its codename. An empty name shows none
	public void Show(string stageName){
		if(string.IsNullOrEmpty(stageName)){
			Hide();
			return;
		}

		if(this.current != null && this.currentName == stageName)
			return;

		if(!MenuStageLoader.Has(stageName)){
			Debug.LogError($"[Menu Stage {stageName}] isn't in STAGE_LIST");
			Hide();
			return;
		}

		if(!this.initialized)
			Init();

		if(this.current != null)
			this.current.SetActive(false);

		if(!this.stages.TryGetValue(stageName, out this.current)){
			this.current = new MenuStage(MenuStageLoader.Get(stageName), this.chunkRenderer);
			this.stages.Add(stageName, this.current);
		}

		this.currentName = stageName;
		this.current.SetActive(true);

		ApplyLight(this.current.GetProfile().light);
		SetView("");
		this.focus = this.goalFocus;
		this.distance = this.goalDistance;
		FrameCamera();
	}

	/*
	Moves the camera to one of the stage's views, or to its normal place if the stage has no view with that name
		actorHeight is the height of the actor compared to the one the views were made for, so they also fit short races
	*/
	public void SetView(string viewName, float actorHeight=1f){
		MenuStageProfile profile;

		if(this.current == null)
			return;

		profile = this.current.GetProfile();
		this.goalFocus = MenuStage.ToScene(profile.camera.target);
		this.goalDistance = profile.camera.distance;

		if(profile.views == null)
			return;

		foreach(MenuStageView view in profile.views){
			if(view.name == viewName){
				this.goalFocus.y = MenuStage.ToScene(profile.actor).y + view.height * actorHeight;
				this.goalDistance = view.distance;
				return;
			}
		}
	}

	public void Hide(){
		if(this.current == null)
			return;

		this.current.SetActive(false);
		this.current = null;
		this.currentName = "";

		this.sun.gameObject.SetActive(false);
		this.volumeObject.SetActive(false);
		this.menuCamera.transform.SetPositionAndRotation(this.scenePosition, this.sceneRotation);
		this.menuCamera.fieldOfView = this.sceneFieldOfView;
	}

	// Where the feet of the character are in the scene, or the scene's origin without a stage
	public Vector3 GetActorPosition(){
		if(this.current == null)
			return Vector3.zero;

		return MenuStage.ToScene(this.current.GetProfile().actor);
	}

	// The camera goes to its view, and the window may be resized while a stage is shown
	void LateUpdate(){
		if(this.current == null)
			return;

		if(MoveToView() || this.menuCamera.aspect != this.framedAspect)
			FrameCamera();
	}

	// False if the camera is already there
	private bool MoveToView(){
		float step;

		if(this.focus == this.goalFocus && this.distance == this.goalDistance)
			return false;

		if((this.goalFocus - this.focus).magnitude + Mathf.Abs(this.goalDistance - this.distance) < ZOOM_END){
			this.focus = this.goalFocus;
			this.distance = this.goalDistance;
			return true;
		}

		step = 1f - Mathf.Exp(-ZOOM_SPEED * Time.unscaledDeltaTime);
		this.focus = Vector3.Lerp(this.focus, this.goalFocus, step);
		this.distance = Mathf.Lerp(this.distance, this.goalDistance, step);
		return true;
	}

	void OnDestroy(){
		foreach(MenuStage stage in this.stages.Values)
			stage.Destroy();

		this.stages.Clear();
		this.current = null;

		if(this.volumeProfile != null)
			Destroy(this.volumeProfile);
	}

	private void Init(){
		// A game that ended by an error may have left its floating origin
		WorldOrigin.Reset();
		ChunkBuildResources.Prepare();

		this.scenePosition = this.menuCamera.transform.position;
		this.sceneRotation = this.menuCamera.transform.rotation;
		this.sceneFieldOfView = this.menuCamera.fieldOfView;
		this.hdSun = this.sun.GetComponent<HDAdditionalLightData>();

		// Only the sky tints and the shadow distance. Exposure and color grading are drawn over the UI too, so they stay as the Menu scene has them
		this.volumeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
		this.sky = this.volumeProfile.Add<PhysicallyBasedSky>();
		this.shadows = this.volumeProfile.Add<HDShadowSettings>();

		this.volumeObject = new GameObject(VOLUME_NAME);
		this.volumeObject.transform.SetParent(this.transform);
		Volume volume = this.volumeObject.AddComponent<Volume>();
		volume.isGlobal = true;
		volume.priority = VOLUME_PRIORITY;
		volume.weight = 1f;
		volume.sharedProfile = this.volumeProfile;

		this.initialized = true;
	}

	// The sky and the sun of an ambience, as AmbientHandler shows them in game, but with the sun placed by the stage
	private void ApplyLight(MenuStageLight light){
		AmbientPreset ambience = AmbientLoader.Get(light.ambience);

		this.sky.horizonTint.Override(ambience.GetHorizonTint(light.time));
		this.sky.zenithTint.Override(ambience.GetZenithTint(light.time));
		this.sky.groundTint.Override(ambience.GetGroundTint());
		this.shadows.maxShadowDistance.Override(light.shadowDistance);
		this.volumeObject.SetActive(true);

		this.sun.color = ambience.GetSunColor(light.time);
		this.sun.intensity = ambience.GetSunIntensity(light.time) * light.sunStrength;
		this.sun.transform.rotation = Quaternion.Euler(light.sunRotation[0], light.sunRotation[1], 0f);
		GraphicsSettingsApplier.SetShadowLevel(this.hdSun, GraphicsQuality.ClampLevel(Configurations.shadowQuality, GraphicsQuality.SHADOW_LEVELS));
		this.sun.gameObject.SetActive(true);

		// The last game session may have ended in a cave or near moving lights
		ShaderLoader.ResetVoxelGlobals();
		Shader.SetGlobalFloat(FLOOR_LIGHT_ID, ambience.GetFloorLighting(light.time));
		Shader.SetGlobalFloat(LIGHT_FLOOR_ID, ambience.GetVoxelLightFloor());
		Shader.SetGlobalFloat(LIGHT_AMBIENT_ID, ambience.GetVoxelAmbient());
	}

	/*
	Places the camera so its focus is drawn at targetScreen, whatever the aspect ratio is. The camera is moved sideways instead of turned, so vertical lines
	stay vertical and the focus keeps the same distance and size
	*/
	private void FrameCamera(){
		MenuStageCamera view = this.current.GetProfile().camera;
		Quaternion rotation = Quaternion.Euler(view.pitch, view.yaw, 0f);
		float halfHeight = this.distance * Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad);
		float halfWidth = halfHeight * this.menuCamera.aspect;
		Vector3 offset = new Vector3((view.targetScreen[0] * 2f - 1f) * halfWidth, (view.targetScreen[1] * 2f - 1f) * halfHeight, this.distance);

		this.menuCamera.fieldOfView = view.fieldOfView;
		this.menuCamera.transform.SetPositionAndRotation(this.focus - rotation * offset, rotation);
		this.framedAspect = this.menuCamera.aspect;
	}
}
