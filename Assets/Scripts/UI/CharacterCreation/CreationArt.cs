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
	public static readonly float HEADER_HEIGHT = 64f;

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

	private static readonly string[] ARROW_LEFT = new string[]{
		"...X",
		"..XX",
		".XXX",
		"XXXX",
		".XXX",
		"..XX",
		"...X"
	};
	private static readonly string[] ARROW_RIGHT = new string[]{
		"X...",
		"XX..",
		"XXX.",
		"XXXX",
		"XXX.",
		"XX..",
		"X..."
	};
	private static readonly string[] ARROW_DOWN = new string[]{
		"XXXXXXX",
		".XXXXX.",
		"..XXX..",
		"...X..."
	};
	private static readonly string[] ARROW_LONG = new string[]{
		".....X...",
		".....XX..",
		"XXXXXXXX.",
		"XXXXXXXXX",
		"XXXXXXXX.",
		".....XX..",
		".....X..."
	};
	private static readonly float ARROW_PIXEL = 4f; // Units per pixel, the same as the check
	private static Dictionary<string, Sprite> marks = new Dictionary<string, Sprite>();

	private static readonly float SCROLL_BAR_WIDTH = 12f;
	private static readonly float SCROLL_SENSITIVITY = 100f;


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

	// A title as wide as the page, with a line under it. It takes HEADER_HEIGHT
	public static void CreateHeader(Transform page, float y, string key){
		CreateTitle(page, 0f, y, PAGE_WIDTH, key);
		CreateLine(page, 0f, y + 62f, PAGE_WIDTH);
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

		JournalArt.Stretch(image);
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

		image.sprite = GetMark("Check", CHECK);
		return image;
	}

	// The marks of buttons that go to the previous or the next value, and of the ones that open a list, in the middle of their parent
	public static Image CreateLeftArrow(Transform parent, Color color){return CreateArrow(parent, "Left Arrow", ARROW_LEFT, color);}
	public static Image CreateRightArrow(Transform parent, Color color){return CreateArrow(parent, "Right Arrow", ARROW_RIGHT, color);}
	public static Image CreateDownArrow(Transform parent, Color color){return CreateArrow(parent, "Down Arrow", ARROW_DOWN, color);}

	// From the materials of a recipe to what it makes
	public static Image CreateLongArrow(Transform parent, Color color){return CreateArrow(parent, "Long Arrow", ARROW_LONG, color);}

	private static Image CreateArrow(Transform parent, string name, string[] pixels, Color color){
		Image image = JournalArt.CreateBlock(parent, "Arrow", color, 0f, 0f, 0f, 0f);
		RectTransform rect = image.rectTransform;

		image.sprite = GetMark(name, pixels);
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.anchoredPosition = Vector2.zero;
		rect.sizeDelta = new Vector2(pixels[0].Length, pixels.Length) * ARROW_PIXEL;
		return image;
	}

	// Makes an area scroll with the wheel, and with a bar at its right side that can be dragged. width and height are the ones of the area
	public static ScrollRect AddScroll(RectTransform area, RectTransform content, float width, float height){
		RectTransform track = AddLayer(area, JournalArt.LINE, 0f).rectTransform;
		RectTransform handle = JournalArt.CreateBlock(track, "Handle", JournalArt.LABEL, 0f, 0f, 0f, 0f).rectTransform;
		Scrollbar bar = track.gameObject.AddComponent<Scrollbar>();
		ScrollRectNoDrag scroll = area.gameObject.AddComponent<ScrollRectNoDrag>();
		Image catcher = area.gameObject.AddComponent<Image>();
		Navigation navigation = new Navigation();

		// Receives the wheel
		catcher.color = Color.clear;
		area.gameObject.AddComponent<RectMask2D>();

		JournalArt.Place(track, width - SCROLL_BAR_WIDTH, 0f, SCROLL_BAR_WIDTH, height);
		JournalArt.Fill(handle);
		track.GetComponent<Image>().raycastTarget = true;
		handle.GetComponent<Image>().raycastTarget = true;

		navigation.mode = Navigation.Mode.None;
		bar.navigation = navigation;
		bar.transition = Selectable.Transition.None;
		bar.handleRect = handle;
		bar.direction = Scrollbar.Direction.BottomToTop;

		scroll.viewport = area;
		scroll.content = content;
		scroll.horizontal = false;
		scroll.movementType = ScrollRect.MovementType.Clamped;
		scroll.scrollSensitivity = SCROLL_SENSITIVITY;
		scroll.verticalScrollbar = bar;
		return scroll;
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

	// A white picture drawn from its rows of pixels, where X is painted. Kept for the next time
	private static Sprite GetMark(string name, string[] pixels){
		Texture2D texture;
		Sprite sprite;

		if(marks.TryGetValue(name, out sprite) && sprite != null)
			return sprite;

		texture = new Texture2D(pixels[0].Length, pixels.Length, TextureFormat.RGBA32, false);
		texture.name = "Creation " + name;
		texture.filterMode = FilterMode.Point;
		texture.wrapMode = TextureWrapMode.Clamp;

		// Textures start at the bottom
		for(int y=0; y < texture.height; y++){
			for(int x=0; x < texture.width; x++)
				texture.SetPixel(x, texture.height - 1 - y, pixels[y][x] == 'X' ? Color.white : Color.clear);
		}

		texture.Apply(false);
		sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
		marks[name] = sprite;
		return sprite;
	}
}
