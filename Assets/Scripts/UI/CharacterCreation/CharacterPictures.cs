using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.UI;

/*
Client only. Takes the pictures of the models shown in the Appearance step, so new models get theirs without extra work. See Game Details/Character_Creation.md
	A second character stands far behind the menu's camera, where only the camera of this class sees it. It puts on one model at a time, with the skin and
	the colors the player chose. Each picture takes two frames: one to put the model on, and one to pose and draw it
	Pictures are kept, and only taken again if something they show changed since. Nothing runs while every picture that is shown is ready
*/
public class CharacterPictures : MonoBehaviour{
	private class Picture{
		public Texture2D texture;
		public string look;
	}

	// Drawn at twice the size of the picture and averaged, which smooths the edges
	private static readonly int PICTURE_SIZE = 256;
	private static readonly int RENDER_SIZE = PICTURE_SIZE * 2;

	private static readonly Vector3 DISTANCE_FROM_ACTOR = new Vector3(0f, 0f, -60f);
	private static readonly float FIELD_OF_VIEW = 20f;
	private static readonly float FAR_PLANE = 20f;
	// The first frames of a camera may not have the light of the sky yet, so they're drawn and not used
	private static readonly int WARM_UP_FRAMES = 4;
	// No model has it, as it's cut out by comparing with the exact color of the corner
	private static readonly Color BACKGROUND = new Color(0f, 1f, 0f);

	// What each picture frames: the height of its center over the feet and the height it shows, in units of the models
	private static readonly Dictionary<ModelType, Vector2> FRAMES = new Dictionary<ModelType, Vector2>(){
		{ModelType.FACE, new Vector2(3.72f, 1.25f)},
		{ModelType.HAIR, new Vector2(3.6f, 1.55f)},
		{ModelType.HEADGEAR, new Vector2(3.72f, 1.5f)},
		{ModelType.CLOTHES, new Vector2(2.72f, 2.05f)},
		{ModelType.LEGS, new Vector2(1.16f, 2.1f)},
		{ModelType.FOOTGEAR, new Vector2(.42f, 1.45f)}
	};

	// Parts of the head are shown on the head, without a hat to hide the hair. The other parts are shown alone
	private static readonly ModelType[] HEAD = new ModelType[]{ModelType.ESSENTIAL, ModelType.ADDON, ModelType.HEADGEAR, ModelType.FACE, ModelType.HAIR};

	private static readonly FrameSettingsField[] UNUSED_EFFECTS = new FrameSettingsField[]{
		FrameSettingsField.Postprocess, // The picture is part of the menu, which has its own
		FrameSettingsField.AtmosphericScattering,
		FrameSettingsField.Volumetrics,
		FrameSettingsField.SSR,
		FrameSettingsField.ContactShadows,
		FrameSettingsField.ShadowMaps,
		FrameSettingsField.MotionVectors
	};

	private CharacterLook look;
	private Material maskMaterial;
	private Material faceMaterial;

	private GameObject actor;
	private CharacterBuilderMenu builder;
	private Race actorRace;
	private bool actorIsMale;
	private Camera pictureCamera;
	private RenderTexture target;
	private Texture2D readback;
	private Color32[] pixels;

	private Dictionary<string, Picture> pictures = new Dictionary<string, Picture>();

	// What is on the screen. names is null if there's nothing
	private ModelType type;
	private string[] names; // Of the models in ModelHandler
	private string[] keys; // In the pictures
	private RawImage[] images;
	private string wantedLook;

	private int preparing = -1; // Index of the picture being taken
	private int framesLeft = 0;
	private bool warm = false;


	public static CharacterPictures Create(CharacterLook look, Vector3 actorPosition, Quaternion facing, Material maskMaterial, Material faceMaterial){
		CharacterPictures pictures = new GameObject("CharacterPictures").AddComponent<CharacterPictures>();

		pictures.transform.position = actorPosition + DISTANCE_FROM_ACTOR;
		pictures.look = look;
		pictures.maskMaterial = maskMaterial;
		pictures.faceMaterial = faceMaterial;
		pictures.actor = new GameObject("PictureActor");
		pictures.actor.transform.SetParent(pictures.transform, false);
		pictures.actor.transform.rotation = facing;
		pictures.actor.AddComponent<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
		pictures.actor.SetActive(false);
		pictures.BuildCamera();
		return pictures;
	}

	/*
	Shows the pictures of models of a part. An image is hidden until its picture is taken, and keeps the old one until the new one is ready
		Called again whenever the look of the character may have changed
	*/
	public void Show(ModelType newType, string[] newNames, RawImage[] newImages){
		string newLook = DescribeLook(newType);

		if(this.names != newNames || this.wantedLook != newLook)
			this.preparing = -1;

		if(this.names != newNames){
			this.type = newType;
			this.names = newNames;
			this.images = newImages;
			this.keys = new string[newNames.Length];

			for(int i=0; i < newNames.Length; i++){
				Picture picture;

				this.keys[i] = newType + "/" + newNames[i];
				SetImage(newImages[i], this.pictures.TryGetValue(this.keys[i], out picture) ? picture.texture : null);
			}
		}

		this.wantedLook = newLook;
	}

	// Stops taking pictures, and keeps the ones it has
	public void Stop(){
		this.names = null;
		Rest();
	}

	void LateUpdate(){
		int next;

		if(this.names == null)
			return;

		if(this.preparing >= 0){
			this.framesLeft--;

			if(this.framesLeft > 0){
				this.pictureCamera.Render();
				return;
			}

			TakePicture(this.preparing);
			this.warm = true;
			this.preparing = -1;
		}

		next = FindOutdated();

		if(next < 0){
			Rest();
			return;
		}

		PutOn(this.names[next]);
		this.preparing = next;
		this.framesLeft = this.warm ? 1 : WARM_UP_FRAMES;
	}

	void OnDestroy(){
		foreach(Picture picture in this.pictures.Values)
			Destroy(picture.texture);

		this.pictures.Clear();

		if(this.pictureCamera != null)
			this.pictureCamera.targetTexture = null;

		if(this.target != null){
			this.target.Release();
			Destroy(this.target);
		}

		Destroy(this.readback);
	}

	private void Rest(){
		this.preparing = -1;
		this.warm = false;

		if(this.actor.activeSelf)
			this.actor.SetActive(false);
	}

	private int FindOutdated(){
		for(int i=0; i < this.keys.Length; i++){
			Picture picture;

			if(!this.pictures.TryGetValue(this.keys[i], out picture) || picture.look != this.wantedLook)
				return i;
		}

		return -1;
	}

	private static void SetImage(RawImage image, Texture2D texture){
		image.texture = texture;
		image.enabled = texture != null;
	}

	private static bool IsOnHead(ModelType part){
		return System.Array.IndexOf(HEAD, part) >= 0;
	}

	// Everything the pictures of a part show besides the model itself. Pictures with another description are old
	private string DescribeLook(ModelType part){
		StringBuilder text = new StringBuilder();

		text.Append(this.look.IsMale()).Append(ColorUtility.ToHtmlStringRGB(this.look.GetSkin()));

		if(!IsOnHead(part)){
			AppendColors(text, part);
			return text.ToString();
		}

		text.Append(this.look.GetRace());

		foreach(ModelType other in HEAD){
			if(other == ModelType.ESSENTIAL || other == ModelType.ADDON || (other == ModelType.HEADGEAR && part != ModelType.HEADGEAR))
				continue;

			if(other != part)
				text.Append(this.look.GetModel(other));

			AppendColors(text, other);
		}

		return text.ToString();
	}

	private void AppendColors(StringBuilder text, ModelType part){
		text.Append('/').Append(ColorUtility.ToHtmlStringRGB(this.look.GetColor(part, 0)));
		text.Append('/').Append(ColorUtility.ToHtmlStringRGB(this.look.GetColor(part, 1)));
	}

	// Dresses the actor for a picture. It's posed by its Animator before the next frame's LateUpdate
	private void PutOn(string name){
		bool onHead = IsOnHead(this.type);
		Vector2 frame = FRAMES[this.type] * Constants.PLAYER_MODEL_SCALING_FACTOR;
		float distance = frame.y * 0.5f / Mathf.Tan(FIELD_OF_VIEW * 0.5f * Mathf.Deg2Rad);

		this.actor.SetActive(true);

		if(this.builder == null){
			this.actorRace = this.look.GetRace();
			this.actorIsMale = this.look.IsMale();
			this.builder = new CharacterBuilderMenu(this.actor, AnimationLoader.GetController("BASE_Character"), this.actorRace, this.maskMaterial, this.faceMaterial, isMale:this.actorIsMale);
		}

		this.builder.SetSkinColor(this.look.GetSkin());

		foreach(ModelType part in CharacterLook.PARTS)
			this.builder.SetPartColors(part, this.look.GetColor(part, 0), this.look.GetColor(part, 1));

		if(this.actorRace != this.look.GetRace() || this.actorIsMale != this.look.IsMale()){
			this.actorRace = this.look.GetRace();
			this.actorIsMale = this.look.IsMale();
			this.builder.ChangeRace(this.actorRace, this.actorIsMale);
		}

		// Every race has the same height here, so the pictures frame the same place
		this.actor.transform.localScale = Vector3.one * Constants.PLAYER_MODEL_SCALING_FACTOR;

		if(onHead){
			this.builder.Add(ModelType.HEADGEAR, GetNameFor(ModelType.HEADGEAR, name));
			this.builder.Add(ModelType.HAIR, GetNameFor(ModelType.HAIR, name));
			this.builder.Add(ModelType.FACE, GetNameFor(ModelType.FACE, name));
		}
		else
			this.builder.Add(this.type, name);

		this.builder.DrawOnly(onHead ? HEAD : new ModelType[]{this.type});
		this.builder.StartIdleAnimation();
		HoldStill();

		this.pictureCamera.transform.position = this.transform.position + new Vector3(0f, frame.x, -distance);
	}

	private string GetNameFor(ModelType part, string name){
		if(part == this.type)
			return name;
		if(part == ModelType.HEADGEAR)
			return this.look.GetDefaultHandlerName(part);

		return this.look.GetHandlerName(part);
	}

	// Models are skinned for the picture itself instead of by what other cameras see, and faces don't blink
	private void HoldStill(){
		foreach(SkinnedMeshRenderer model in this.actor.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
			model.updateWhenOffscreen = true;
			model.forceMatrixRecalculationPerRender = true;
		}

		foreach(FaceExpressionAnimator face in this.actor.GetComponentsInChildren<FaceExpressionAnimator>(true)){
			face.enabled = false;
			face.GetComponent<SkinnedMeshRenderer>().sharedMaterial.SetFloat("_ExpressionIndex", 0f);
		}
	}

	private void TakePicture(int index){
		RenderTexture active = RenderTexture.active;
		Picture picture;

		this.pictureCamera.Render();

		RenderTexture.active = this.target;
		this.readback.ReadPixels(new Rect(0f, 0f, RENDER_SIZE, RENDER_SIZE), 0, 0, false);
		RenderTexture.active = active;

		if(!this.pictures.TryGetValue(this.keys[index], out picture)){
			picture = new Picture();
			picture.texture = new Texture2D(PICTURE_SIZE, PICTURE_SIZE, TextureFormat.RGBA32, true);
			picture.texture.name = "Picture " + this.keys[index];
			picture.texture.wrapMode = TextureWrapMode.Clamp;
			this.pictures[this.keys[index]] = picture;
		}

		CutOut();
		picture.texture.SetPixels32(this.pixels);
		picture.texture.Apply(true);
		picture.look = this.wantedLook;
		SetImage(this.images[index], picture.texture);
	}

	// Fills this.pixels with the drawn frame at half its size, see-through where the background is
	private void CutOut(){
		NativeArray<Color32> source = this.readback.GetRawTextureData<Color32>();
		Color32 key = source[0];
		Color32 average;
		long totalRed = 0, totalGreen = 0, totalBlue = 0, total = 0;

		for(int y=0; y < PICTURE_SIZE; y++){
			for(int x=0; x < PICTURE_SIZE; x++){
				int red = 0, green = 0, blue = 0, solid = 0;

				for(int i=0; i < 4; i++){
					Color32 pixel = source[(y*2 + i/2) * RENDER_SIZE + x*2 + i%2];

					if(pixel.r == key.r && pixel.g == key.g && pixel.b == key.b)
						continue;

					red += pixel.r;
					green += pixel.g;
					blue += pixel.b;
					solid++;
				}

				if(solid == 0){
					this.pixels[y*PICTURE_SIZE + x] = new Color32(0, 0, 0, 0);
					continue;
				}

				this.pixels[y*PICTURE_SIZE + x] = new Color32((byte)(red/solid), (byte)(green/solid), (byte)(blue/solid), (byte)(solid*255/4));
				totalRed += red;
				totalGreen += green;
				totalBlue += blue;
				total += solid;
			}
		}

		if(total == 0)
			return;

		// See-through pixels still mix with their neighbors when the picture is shown smaller, so they take a color of the model
		average = new Color32((byte)(totalRed/total), (byte)(totalGreen/total), (byte)(totalBlue/total), 0);

		for(int i=0; i < this.pixels.Length; i++){
			if(this.pixels[i].a == 0)
				this.pixels[i] = average;
		}
	}

	private void BuildCamera(){
		GameObject obj = new GameObject("PictureCamera");
		HDAdditionalCameraData data;

		this.target = new RenderTexture(RENDER_SIZE, RENDER_SIZE, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
		this.target.name = "Character Pictures";
		this.readback = new Texture2D(RENDER_SIZE, RENDER_SIZE, TextureFormat.RGBA32, false);
		this.pixels = new Color32[PICTURE_SIZE*PICTURE_SIZE];

		obj.transform.SetParent(this.transform, false);

		// Disabled: it only draws when it's told to
		this.pictureCamera = obj.AddComponent<Camera>();
		this.pictureCamera.enabled = false;
		this.pictureCamera.fieldOfView = FIELD_OF_VIEW;
		this.pictureCamera.nearClipPlane = 0.1f;
		this.pictureCamera.farClipPlane = FAR_PLANE;
		this.pictureCamera.targetTexture = this.target;

		data = obj.AddComponent<HDAdditionalCameraData>();
		data.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
		data.backgroundColorHDR = BACKGROUND;
		data.volumeLayerMask = 1;
		data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
		data.customRenderingSettings = true;

		foreach(FrameSettingsField field in UNUSED_EFFECTS){
			data.renderingPathCustomFrameSettings.SetEnabled(field, false);
			data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
		}
	}
}
