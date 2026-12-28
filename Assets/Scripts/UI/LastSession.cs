using System;
using System.IO;
using UnityEngine;

/*
Client only. The biome the player last left a world in and how their character looked, shown by the Main Menu (see InitialMenu and Game Details/Main_Menu.md).
	Written to last_session.json in the game's folder of AppData when a world is left, in any way (see ChunkLoader.SaveLastSession), and read by the menu.
	Everything is saved by name, so a list that changes order (biomes, races, models) doesn't change what it means
*/
[Serializable]
public class LastSession{
	private static readonly string FILE_NAME = "last_session.json";

	public string biome; // Codename in BIOME_LIST
	public string race;
	public bool isMale;
	public string skin; // Colors are RRGGBB
	public LastSessionPart[] parts;


	public static void Save(byte biomeCode, CharacterAppearance appearance, bool isMale){
		LastSession session;

		try{
			session = new LastSession();
			session.biome = BiomeLoader.GetBiome(biomeCode).codename;
			session.race = appearance.race.ToString();
			session.isMale = isMale;
			session.skin = ColorUtility.ToHtmlStringRGB(appearance.skinColor);
			session.parts = new LastSessionPart[CharacterLook.PARTS.Length];

			for(int i=0; i < session.parts.Length; i++)
				session.parts[i] = new LastSessionPart(CharacterLook.PARTS[i], appearance.GetInfo(CharacterLook.PARTS[i]));

			File.WriteAllText(GetPath(), JsonUtility.ToJson(session, true));
		}
		// The menu only loses its picture, so nothing here may stop the player from leaving
		catch(Exception e){
			Debug.LogWarning($"[LastSession] Couldn't save {FILE_NAME}: {e.Message}");
		}
	}

	// null if no world was left yet, or if the file can't be read
	public static LastSession Load(){
		LastSession session;

		try{
			if(!File.Exists(GetPath()))
				return null;

			session = JsonUtility.FromJson<LastSession>(File.ReadAllText(GetPath()));
		}
		catch(Exception e){
			Debug.LogWarning($"[LastSession] Couldn't read {FILE_NAME}: {e.Message}");
			return null;
		}

		return session != null && session.parts != null && session.parts.Length > 0 ? session : null;
	}

	// The look of the character, without its skin (see GetSkin). Models that don't exist anymore become the default ones
	public CharacterLook GetLook(){
		CharacterLook look = new CharacterLook();
		Race savedRace;
		ModelType type;
		Color color;

		if(Enum.TryParse(this.race, out savedRace))
			look.SetRace(savedRace);

		foreach(LastSessionPart part in this.parts){
			if(!Enum.TryParse(part.slot, out type) || Array.IndexOf(CharacterLook.PARTS, type) < 0)
				continue;

			look.SetModel(type, part.model);

			if(TryGetColor(part.primary, out color))
				look.SetColor(type, 0, color);
			if(TryGetColor(part.secondary, out color))
				look.SetColor(type, 1, color);
		}

		// Checks the models too, so it goes last
		look.SetGender(this.isMale);
		return look;
	}

	public Color GetSkin(CharacterLook look){
		Color color;

		return TryGetColor(this.skin, out color) ? color : look.GetSkin();
	}

	private static bool TryGetColor(string text, out Color color){return ColorUtility.TryParseHtmlString("#" + text, out color);}
	private static string GetPath(){return EnvironmentVariablesCentral.gameDir + FILE_NAME;}
}

// A part of the character's look
[Serializable]
public class LastSessionPart{
	public string slot; // Name in ModelType
	public string model; // Name in the part's *_db file, without the gender
	public string primary;
	public string secondary;

	public LastSessionPart(){}

	public LastSessionPart(ModelType type, ClothingInfo info){
		this.slot = type.ToString();
		this.model = ModelHandler.GetModelName(type, info.code);
		this.primary = ColorUtility.ToHtmlStringRGB(info.primary);
		this.secondary = ColorUtility.ToHtmlStringRGB(info.secondary);
	}
}
