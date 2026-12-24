using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/*
Client only. How a slash trail looks (see SlashTrailRenderer and Game Details/Slash_Trails.md)
	Profiles are the commented JSONs of Resources/VFX/Trails listed in TRAIL_LIST.txt, named after their file
	texture: the pixel-art strip under Resources. X goes from the blade (left) to the end of the tail (right), Y from the base (bottom) to the tip (top)
		The strip's alpha is the fade: paint the tail fading out in hard alpha steps toward the right. It's drawn with Point filtering
	tint: multiplies the texture (#RRGGBB). brightness: multiplies the tint (above 1 brightens the texture)
	lifetime: seconds each sample of the blade lives, so how long the tail is
	maxSeconds: the trail stops by itself after this long, in case its stop event never comes (an interrupted swing)
	emissive: lit as if next to a light block, so it glows in the dark (fire, magic). Else it's lit like the blocks around the entity
	widthScale: how much of the blade, from the tip, the ribbon covers (1 = from the base to the tip)

	Trails are drawn with a copy of Resources/Particles/Materials/ParticleBase (the lit ParticleLit Shader Graph), so HDRP lights them like
	the terrain and the particles: by the sun and the time of day, and by the Voxel Light the trail sends in TEXCOORD0.zw
*/
[Serializable]
public class SlashTrailProfile{
	public string texture;
	public string tint;
	public float brightness;
	public float lifetime;
	public float maxSeconds;
	public bool emissive;
	public float widthScale;

	[NonSerialized] public string name;
	[NonSerialized] public Material material;
	// tint * brightness, sent as the vertex color
	[NonSerialized] public Color color;

	public static readonly string FOLDER = "VFX/Trails/";
	public static readonly string LIST_FILE = "VFX/Trails/TRAIL_LIST";
	public static readonly string TEXTURE_PROPERTY = "_ParticleTexture";


	/*
	Reads every profile of TRAIL_LIST.txt and gives each its own copy of the trail material (template: ParticleBase)
		A profile that can't be read is logged and left out, so the trails that use it draw nothing
	*/
	public static List<SlashTrailProfile> LoadAll(Material template){
		List<SlashTrailProfile> profiles = new List<SlashTrailProfile>();
		TextAsset list = Resources.Load<TextAsset>(LIST_FILE);
		HashSet<string> names = new HashSet<string>();

		if(list == null){
			Debug.LogError($"[SlashTrailProfile] Resources/{LIST_FILE}.txt is missing: no slash trails are drawn");
			return profiles;
		}

		foreach(string line in list.text.Split('\n')){
			string name = line.Trim();
			SlashTrailProfile profile;

			if(name.Length == 0 || name.StartsWith("#"))
				continue;
			if(!names.Add(name)){
				Debug.LogError($"[SlashTrailProfile] {name} is listed twice in TRAIL_LIST.txt");
				continue;
			}

			profile = Load(name, template);

			if(profile != null)
				profiles.Add(profile);
		}

		return profiles;
	}

	private static SlashTrailProfile Load(string name, Material template){
		TextAsset file = Resources.Load<TextAsset>(FOLDER + name);
		SlashTrailProfile profile;
		Texture2D texture;
		Color tintColor;

		if(file == null){
			Debug.LogError($"[SlashTrailProfile] Trail {name} is in TRAIL_LIST.txt but Resources/{FOLDER}{name}.json is missing");
			return null;
		}

		try{
			profile = JsonUtility.FromJson<SlashTrailProfile>(JsonFormatter.RemoveComments(file.text));
		}
		catch(Exception e){
			Debug.LogError($"[SlashTrailProfile] Trail {name} couldn't be read: {e.Message}");
			return null;
		}

		texture = string.IsNullOrEmpty(profile.texture) ? null : Resources.Load<Texture2D>(profile.texture);

		if(texture == null){
			Debug.LogError($"[SlashTrailProfile] Trail {name}: texture {profile.texture} wasn't found in Resources");
			return null;
		}

		if(string.IsNullOrEmpty(profile.tint) || !ColorUtility.TryParseHtmlString(profile.tint, out tintColor))
			tintColor = Color.white;

		profile.name = name;
		profile.lifetime = profile.lifetime > 0f ? profile.lifetime : 0.18f;
		profile.maxSeconds = profile.maxSeconds > 0f ? profile.maxSeconds : 1f;
		profile.widthScale = profile.widthScale > 0f ? Mathf.Min(profile.widthScale, 1f) : 1f;
		profile.brightness = profile.brightness > 0f ? profile.brightness : 1f;

		// Pixel art: every texel stays a hard square, and the strip never wraps around at its ends
		texture.filterMode = FilterMode.Point;
		texture.wrapMode = TextureWrapMode.Clamp;

		profile.color = new Color(tintColor.r * profile.brightness, tintColor.g * profile.brightness, tintColor.b * profile.brightness, 1f);
		profile.material = new Material(template);
		profile.material.name = "SlashTrail " + name;
		profile.material.SetTexture(TEXTURE_PROPERTY, texture);

		// Sets HDRP's keywords, render states and queue for the graph's transparent surface
		HDMaterial.ValidateMaterial(profile.material);

		return profile;
	}
}
