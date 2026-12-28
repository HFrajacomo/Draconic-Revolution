using System;
using System.IO;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using TMPro;

/*
Client only. A journal menu about one world, with the picture of that world at the top of its page: Select, Create, Rename, Reset, Defragment and Delete
World.
See Game Details/Journal_Menus.md
*/
public abstract class WorldMenu : JournalMenu{
	// The picture, with the shape of a 16:9 screen inside its frame
	private static readonly float PICTURE_Y = 78f;
	private static readonly float PICTURE_HEIGHT = 384f;
	private static readonly float PICTURE_FRAME = 8f;
	protected static readonly float CONTENT_Y = PICTURE_Y + PICTURE_HEIGHT; // Where the picture ends

	private static readonly int NAME_LIMIT = 32;
	private static readonly string[] SIZE_UNITS = new string[]{"B", "KB", "MB", "GB", "TB"};

	// The world picked in Select World, which is also the name of its folder. null for the last played one
	protected static string worldName;

	private RawImage picture;


	public static void SetWorldName(string name){worldName = name;}

	public void OpenSelectWorldMenu(){RequestMenuChange(MenuID.SELECT_WORLD);}

	protected static string GetWorldFolder(string name){return EnvironmentVariablesCentral.saveDir + name + "/";}

	// "344 MB"
	protected static string FormatSize(long bytes){
		double size = bytes;
		int unit = 0;

		while(size >= 1024d && unit < SIZE_UNITS.Length - 1){
			size /= 1024d;
			unit++;
		}

		return size.ToString(size < 10d && unit > 0 ? "0.#" : "0", Localization.CurrentCulture()) + " " + SIZE_UNITS[unit];
	}

	protected void BuildPicture(RectTransform page){
		Image frame = JournalArt.CreatePicture(page, "WorldPicture", JournalArt.SLOT, 0f, PICTURE_Y, CreationArt.PAGE_WIDTH, PICTURE_HEIGHT);
		RectTransform inside = JournalArt.CreateRect(frame.transform, "Picture");

		frame.sprite = CreationArt.GetStretchingSlot(JournalArt.SLOT);
		frame.type = Image.Type.Sliced;
		JournalArt.Fill(inside, PICTURE_FRAME);
		this.picture = inside.gameObject.AddComponent<RawImage>();
		this.picture.raycastTarget = false;
	}

	// null for a world that doesn't exist yet
	protected void ShowPicture(string world){
		Texture2D image = WorldImageLoader.GetWorldImage(world);
		float frameAspect, aspect;

		if(image == null)
			return;

		// The middle of the picture fills the frame. Worlds are pictured with the shape of the player's screen
		frameAspect = (CreationArt.PAGE_WIDTH - 2f*PICTURE_FRAME) / (PICTURE_HEIGHT - 2f*PICTURE_FRAME);
		aspect = (float)image.width / image.height;
		this.picture.texture = image;

		if(aspect > frameAspect)
			this.picture.uvRect = new Rect((1f - frameAspect/aspect) / 2f, 0f, frameAspect/aspect, 1f);
		else
			this.picture.uvRect = new Rect(0f, (1f - aspect/frameAspect) / 2f, 1f, aspect/frameAspect);
	}

	protected TMP_InputField CreateNameField(RectTransform page, float y, string labelKey, UnityAction submit){
		return CreateField(page, "NameField", y, labelKey, NAME_LIMIT, ValidateName, submit);
	}

	// The name typed in a field, or null if a world can't have it, which is shown to the player. Windows ignores spaces at the end of a folder's name
	protected string ReadNewName(TMP_InputField field){
		string name = field.text.Trim();

		if(name == ""){
			ShowProblem("menu.world.name_missing", field);
			return null;
		}

		if(Directory.Exists(GetWorldFolder(name))){
			ShowProblem("menu.world.name_taken", field);
			return null;
		}

		return name;
	}

	// Changes the files of the world and goes back to Select World. The Server that was running it may still have them open for some seconds after leaving
	protected void ChangeFiles(Action change){
		try{
			change();
		}
		catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){
			Debug.LogWarning($"[{this.GetType().Name}] {e.Message}");
			this.shell.ShowMessage(Localization.Get("menu.world.in_use"));
			return;
		}

		OpenSelectWorldMenu();
	}

	// Letters, and spaces after the first one
	private static char ValidateName(string text, int index, char added){
		return char.IsLetter(added) || (added == ' ' && index > 0) ? added : '\0';
	}
}