using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. The pieces that only character creation uses. The other ones, and the UI theme, come from JournalArt. See Game Details/Character_Creation.md
	Everything is placed from the top left corner of its parent, in the units of the 1920x1080 canvas
*/
public static class CreationArt{
	// Pages have 3 columns
	public static readonly float PAGE_WIDTH = 684f;
	public static readonly float PAGE_HEIGHT = 694f;
	public static readonly int COLUMNS = 3;
	public static readonly float COLUMN_STEP = 232f;
	public static readonly float COLUMN_WIDTH = 220f;

	public static readonly float TITLE_SIZE = 54f;
	public static readonly float TITLE_HEIGHT = 56f;

	// Texts on the dark boxes, which are dark in every theme
	public static readonly string BOX_NAME_COLOR = "#F0CD8E";
	public static readonly string BOX_BONUS_COLOR = "#97E0AA";
	public static readonly string BOX_PENALTY_COLOR = "#FF8E7A";

	// Slots are whole pictures of 40x40. Cut like the pieces that stretch, their frame keeps its thickness at any size
	private static readonly float SLOT_BORDER = 6f;
	private static Dictionary<Sprite, Sprite> stretchingSlots = new Dictionary<Sprite, Sprite>();

	// Mark of a finished step, one letter per pixel. White, so it takes the color of its Image
	private static readonly string[] CHECK = new string[]{
		".......",
		"......X",
		".....XX",
		"X...XX.",
		".X.XX..",
		"..XX..."
	};
	public static readonly Vector2 CHECK_SIZE = new Vector2(28f, 24f);
	private static Sprite checkSprite;


	// Text key of an enum value: ("skill.", ALCHEMY) is skill.alchemy
	public static string GetKey(string prefix, Enum value){
		return prefix + value.ToString().ToLowerInvariant();
	}

	// "+2" or "-2"
	public static string WithSign(int value){
		return value > 0 ? "+" + value : value.ToString();
	}

	public static string Colored(string text, string color){
		return "<color=" + color + ">" + text + "</color>";
	}

	// The title of a page
	public static TextMeshProUGUI CreateTitle(Transform parent, float x, float y, float width, string key){
		TextMeshProUGUI text = JournalArt.CreateText(parent, "Title", x, y, width, TITLE_HEIGHT, TITLE_SIZE, JournalArt.INK, TextAlignmentOptions.Left, title:true);

		text.text = Localization.Get(key);
		return text;
	}

	// The name of what comes after it
	public static TextMeshProUGUI CreateLabel(Transform parent, float x, float y, float width, float height, float size, string key){
		TextMeshProUGUI text = JournalArt.CreateText(parent, "Label", x, y, width, height, size, JournalArt.LABEL, TextAlignmentOptions.Left);

		text.text = Localization.Get(key);
		return text;
	}

	// Lets a text have more than one line. It still shrinks until it fits
	public static TextMeshProUGUI Wrap(TextMeshProUGUI text){
		text.textWrappingMode = TextWrappingModes.Normal;
		return text;
	}

	public static Image CreateLine(Transform parent, float x, float y, float width){
		return JournalArt.CreateBlock(parent, "Line", JournalArt.LINE, x, y, width, 2f);
	}

	// A dark box, for descriptions
	public static RectTransform CreateBox(Transform parent, string name, float x, float y, float width, float height){
		Image image = JournalArt.CreatePicture(parent, name, JournalArt.TOOLTIP, x, y, width, height);

		image.type = Image.Type.Sliced;
		return image.rectTransform;
	}

	// A plain color over its parent, leaving a border of it
	public static Image AddLayer(Transform parent, Color color, float border){
		RectTransform rect = JournalArt.CreateRect(parent, "Color");
		Image image = rect.gameObject.AddComponent<Image>();

		JournalArt.Fill(rect, border);
		image.color = color;
		image.raycastTarget = false;
		return image;
	}

	// The mark of a finished step or a picked role
	public static Image CreateCheck(Transform parent, float x, float y, Color color){
		Image image = JournalArt.CreateBlock(parent, "Check", color, x, y, CHECK_SIZE.x, CHECK_SIZE.y);

		image.sprite = GetCheckSprite();
		return image;
	}

	// A slot picture of the theme that can have any size
	public static Sprite GetStretchingSlot(string name){
		Sprite source = JournalArt.GetSprite(name);
		Sprite sprite;

		if(source == null)
			return null;

		if(!stretchingSlots.TryGetValue(source, out sprite) || sprite == null){
			sprite = Sprite.Create(source.texture, source.rect, new Vector2(0.5f, 0.5f), source.pixelsPerUnit, 0, SpriteMeshType.FullRect, Vector4.one * SLOT_BORDER);
			sprite.name = source.name;
			stretchingSlots[source] = sprite;
		}

		return sprite;
	}

	private static Sprite GetCheckSprite(){
		Texture2D texture;

		if(checkSprite != null)
			return checkSprite;

		texture = new Texture2D(CHECK[0].Length, CHECK.Length, TextureFormat.RGBA32, false);
		texture.name = "Creation Check";
		texture.filterMode = FilterMode.Point;
		texture.wrapMode = TextureWrapMode.Clamp;

		// Textures start at the bottom
		for(int y=0; y < texture.height; y++){
			for(int x=0; x < texture.width; x++)
				texture.SetPixel(x, texture.height - 1 - y, CHECK[y][x] == 'X' ? Color.white : Color.clear);
		}

		texture.Apply(false);
		checkSprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
		return checkSprite;
	}
}
