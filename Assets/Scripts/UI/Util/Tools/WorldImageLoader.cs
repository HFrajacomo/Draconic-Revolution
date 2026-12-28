using System;
using System.IO;
using UnityEngine;

/*
Client only. The pictures of the worlds in the menus: the screenshot taken when the player last left the world (see PlayerRaycast.SaveWorldScreenshot),
or the default one. Only the last one asked for is kept
*/
public static class WorldImageLoader{
	private static readonly string WORLD_IMAGE_NAME = "/world_screenshot.png";
	private static readonly string PATH_TO_DEFAULT_IMAGE = "UI/default_world_image";

	private static Texture2D defaultImage;

	// The kept picture, and what it was loaded from
	private static Texture2D picture;
	private static string pictureWorld;
	private static DateTime pictureTime;


	// The default picture for a world without one, or null for a world that doesn't exist yet
	public static Texture2D GetWorldImage(string world){
		string path = EnvironmentVariablesCentral.saveDir + world + WORLD_IMAGE_NAME;
		DateTime time;

		if(world == null || !File.Exists(path))
			return GetDefaultImage();

		time = File.GetLastWriteTimeUtc(path);

		if(picture == null || pictureWorld != world || pictureTime != time){
			Free();
			picture = LoadTexture(path);
			pictureWorld = world;
			pictureTime = time;
		}

		return picture != null ? picture : GetDefaultImage();
	}

	// Called when the menus close
	public static void Free(){
		if(picture != null)
			UnityEngine.Object.Destroy(picture);

		picture = null;
	}

	private static Texture2D GetDefaultImage(){
		if(defaultImage == null){
			Sprite sprite = Resources.Load<Sprite>(PATH_TO_DEFAULT_IMAGE);

			defaultImage = sprite != null ? sprite.texture : null;
		}

		return defaultImage;
	}

	// null if the file can't be read
	private static Texture2D LoadTexture(string path){
		Texture2D texture = new Texture2D(2, 2);

		texture.wrapMode = TextureWrapMode.Clamp;

		try{
			if(texture.LoadImage(File.ReadAllBytes(path), true))
				return texture;
		}
		catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){
			Debug.LogWarning($"[WorldImageLoader] {e.Message}");
		}

		UnityEngine.Object.Destroy(texture);
		return null;
	}
}