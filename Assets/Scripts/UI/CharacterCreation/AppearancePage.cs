using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. The page of the Appearance step: a row with the parts of the character, and what can be changed on the open one
	It only shows what CharacterCreationMenu keeps, and tells it what was clicked
*/
public class AppearancePage{
	// The parts in the order of the row. GENERAL has the name, race, gender and skin
	private static readonly ModelType[] PARTS = new ModelType[]{ModelType.GENERAL, ModelType.FACE, ModelType.HAIR, ModelType.HEADGEAR, ModelType.CLOTHES, ModelType.LEGS, ModelType.FOOTGEAR};
	private static readonly string[] PART_KEYS = new string[]{"general", "face", "hair", "hat", "clothes", "legs", "boots"};
	private static readonly Race[] RACES = new Race[]{Race.HUMAN, Race.ELF, Race.DWARF, Race.ORC, Race.HALFLING, Race.UNDEAD, Race.DRAGONLING};
	private static readonly string[] COLOR_KEYS = new string[]{"character.appearance.primary_color", "character.appearance.secondary_color"};
	private static readonly int NAME_LIMIT = 20;

	private static readonly float LABEL_SIZE = 28f;
	private static readonly float CHOICE_SIZE = 30f;

	// Models, in 4 columns
	private static readonly int GRID_COLUMNS = 4;
	private static readonly float PICTURE_SIZE = 162f;
	private static readonly float GRID_SPACING = 12f;
	private static readonly float NAME_HEIGHT = 58f;
	// The icon of the skill that gives the clothes, in a corner of their picture. One unit per pixel
	private static readonly float SKILL_ICON_SIZE = 32f;
	private static readonly float SKILL_ICON_MARGIN = 10f;

	private static readonly Vector2 SKIN_SIZE = new Vector2(220f, 48f);
	private static readonly int SKIN_PIXELS = 104;
	private static readonly float SKIN_MARKER = 12f;
	private static readonly int MOST_BONUSES = 6;

	private readonly CharacterCreationMenu menu;
	private readonly RectTransform page;

	private CreationOption[] partOptions;
	private GameObject[] partMarks;

	private GameObject general;
	private TMP_InputField nameField;
	private CreationOption[] raceOptions;
	private CreationOption maleOption;
	private CreationOption femaleOption;
	private Image[] skinFrames;
	private RectTransform[] skinColors;
	private RectTransform[] skinMarkers;
	private Texture2D[] skinTextures;
	private Race? drawnSkin = null;
	private GameObject[] bonuses;
	private TextMeshProUGUI[] bonusNames;
	private TextMeshProUGUI[] bonusValues;

	private GameObject models;
	private RectTransform modelsContent;
	private GameObject grid;
	private ScrollRect scroll;
	private ModelType gridType;
	private bool gridIsMale;
	private string[] gridNames; // In ModelHandler
	private ModelInfo[] gridModels;
	private CreationOption[] gridOptions;
	private TextMeshProUGUI[] gridLabels;
	private RawImage[] gridImages;

	private GameObject colors;
	private CreationOption[] colorOptions = new CreationOption[2];
	private Image[] colorSwatches = new Image[2];
	private ColorPicker picker;


	public AppearancePage(CharacterCreationMenu menu, RectTransform page){
		this.menu = menu;
		this.page = page;

		BuildParts();
		BuildGeneral();
		BuildModels();
		BuildColors();
		this.picker = ColorPicker.Create(page, 0f, 56f);
	}

	public RectTransform GetNameArea(){return (RectTransform)this.nameField.transform;}
	public ColorPicker GetPicker(){return this.picker;}

	// Destroys what isn't an object of the page
	public void Dispose(){
		foreach(Texture2D texture in this.skinTextures)
			Object.Destroy(texture);
	}

	public void Refresh(){
		ModelType part = this.menu.GetPart();
		bool isGeneral = part == ModelType.GENERAL;

		for(int i=0; i < PARTS.Length; i++){
			this.partOptions[i].SetRowColor(PARTS[i] == part ? JournalArt.VALUE : JournalArt.LABEL);
			this.partMarks[i].SetActive(PARTS[i] == part);
		}

		this.general.SetActive(isGeneral);
		this.models.SetActive(!isGeneral && this.menu.GetOpenColor() < 0);
		this.colors.SetActive(!isGeneral);

		if(isGeneral)
			RefreshGeneral();
		else
			RefreshPart(part);
	}

	// Shows the pictures of the models on the page, if there are any
	public void ShowPictures(CharacterPictures pictures){
		if(this.models.activeSelf)
			pictures.Show(this.gridType, this.gridNames, this.gridImages);
		else
			pictures.Stop();
	}

	private void RefreshGeneral(){
		CharacterLook look = this.menu.GetLook();
		int shown = 0;

		if(this.nameField.text != this.menu.GetName())
			this.nameField.SetTextWithoutNotify(this.menu.GetName());

		for(int i=0; i < RACES.Length; i++)
			this.raceOptions[i].SetStyle(GetChoiceStyle(RACES[i] == look.GetRace()));

		this.maleOption.SetStyle(GetChoiceStyle(look.IsMale()));
		this.femaleOption.SetStyle(GetChoiceStyle(!look.IsMale()));

		RefreshSkin(look);

		foreach(AttributeName attribute in CharacterCreationStatusMenu.ATTRIBUTES){
			int value = AttributeIncreaseTableRace.GetAttributeIncrease(look.GetRace(), attribute);

			if(value == 0 || shown == this.bonuses.Length)
				continue;

			this.bonuses[shown].SetActive(true);
			this.bonusNames[shown].text = Localization.Get(CreationArt.GetKey("attribute.", attribute) + ".name");
			this.bonusValues[shown].text = CreationArt.WithSign(value);
			this.bonusValues[shown].color = value < 0 ? JournalArt.VALUE : JournalArt.BONUS;
			shown++;
		}

		for(int i=shown; i < this.bonuses.Length; i++)
			this.bonuses[i].SetActive(false);
	}

	private void RefreshSkin(CharacterLook look){
		if(this.drawnSkin != look.GetRace()){
			this.drawnSkin = look.GetRace();

			for(int i=0; i < this.skinTextures.Length; i++)
				DrawGradient(this.skinTextures[i], look.GetSkinGradient(i));
		}

		for(int i=0; i < this.skinFrames.Length; i++){
			bool selected = i == look.GetSkinPreset();

			this.skinFrames[i].color = selected ? JournalArt.VALUE : JournalArt.BAR_FRAME;
			JournalArt.Fill(this.skinColors[i], selected ? 6f : 4f);
			this.skinMarkers[i].gameObject.SetActive(selected);

			if(selected){
				this.skinMarkers[i].anchorMin = new Vector2(look.GetSkinTone(), 0.5f);
				this.skinMarkers[i].anchorMax = this.skinMarkers[i].anchorMin;
				this.skinMarkers[i].pivot = this.skinMarkers[i].anchorMin; // Stays inside the strip
				this.skinMarkers[i].anchoredPosition = Vector2.zero;
			}
		}
	}

	private void RefreshPart(ModelType part){
		CharacterLook look = this.menu.GetLook();
		bool hasPrimary = look.UsesColor(part, 0);

		if(this.grid == null || this.gridType != part || this.gridIsMale != look.IsMale())
			BuildGrid(part);

		for(int i=0; i < this.gridOptions.Length; i++){
			bool selected = this.gridModels[i].name == look.GetModel(part);
			bool locked = this.menu.IsLocked(this.gridModels[i]);

			this.gridOptions[i].SetStyle(selected ? CreationOptionStyle.SLOT_SELECTED : CreationOptionStyle.SLOT);
			this.gridOptions[i].SetDimmed(locked);
			this.gridLabels[i].color = selected ? JournalArt.VALUE : JournalArt.INK;
			this.gridLabels[i].alpha = locked ? CreationOption.DIMMED_ALPHA : 1f;
		}

		this.colors.SetActive(hasPrimary || look.UsesColor(part, 1));

		for(int i=0; i < this.colorOptions.Length; i++){
			this.colorOptions[i].gameObject.SetActive(look.UsesColor(part, i));
			this.colorOptions[i].SetStyle(GetChoiceStyle(this.menu.GetOpenColor() == i));
			this.colorSwatches[i].color = look.GetColor(part, i);
		}

		JournalArt.Place(this.colorOptions[1].GetRect(), hasPrimary ? 348f : 0f, 14f, 336f, 64f);
	}

	private static CreationOptionStyle GetChoiceStyle(bool selected){
		return selected ? CreationOptionStyle.BUTTON : CreationOptionStyle.TAB;
	}


	/*
	=========================================================================
	Building
	*/

	private RectTransform CreateGroup(string name){
		return JournalArt.CreateRect(this.page, name, 0f, 0f, CreationArt.PAGE_WIDTH, CreationArt.PAGE_HEIGHT);
	}

	private CreationOption CreateChoice(Transform parent, string name, string key, float x, float y, float width, UnityEngine.Events.UnityAction action){
		return CreationOption.Create(parent, name, CreationOptionStyle.TAB, x, y, width, 52f, action).AddLabel(Localization.Get(key), CHOICE_SIZE, TextAlignmentOptions.Center);
	}

	private void BuildParts(){
		float width = CreationArt.PAGE_WIDTH / PARTS.Length;

		this.partOptions = new CreationOption[PARTS.Length];
		this.partMarks = new GameObject[PARTS.Length];

		for(int i=0; i < PARTS.Length; i++){
			ModelType part = PARTS[i]; // Each listener keeps its own

			this.partOptions[i] = CreationOption.Create(this.page, "PartTab", CreationOptionStyle.ROW, i*width, 0f, width, 50f, () => this.menu.OpenPart(part))
				.AddLabel(Localization.Get("character.appearance.tab." + PART_KEYS[i]), CHOICE_SIZE, TextAlignmentOptions.Center, margin:4f);
			this.partMarks[i] = JournalArt.CreateBlock(this.partOptions[i].transform, "Mark", JournalArt.VALUE, 6f, 44f, width - 12f, 4f).gameObject;
		}

		CreationArt.CreateLine(this.page, 0f, 50f, CreationArt.PAGE_WIDTH);
	}

	private void BuildGeneral(){
		RectTransform group = CreateGroup("General");
		float width = CreationArt.PAGE_WIDTH;

		this.general = group.gameObject;

		CreationArt.CreateLabel(group, 0f, 64f, width, 32f, LABEL_SIZE, "character.appearance.name");
		this.nameField = JournalArt.CreateInputField(group, "NameField", 0f, 98f, width, 60f, 40f, TextAlignmentOptions.Left, 20f);
		this.nameField.characterLimit = NAME_LIMIT;
		this.nameField.onValueChanged.AddListener(this.menu.SetName);

		CreationArt.CreateLabel(group, 0f, 174f, width, 32f, LABEL_SIZE, "character.appearance.race");
		this.raceOptions = new CreationOption[RACES.Length];

		for(int i=0; i < RACES.Length; i++){
			Race race = RACES[i];

			this.raceOptions[i] = CreateChoice(group, "Race", CreationArt.GetKey("race.", race), i%4 * 174f, 208f + i/4 * 60f, 162f, () => this.menu.SetRace(race));
		}

		CreationArt.CreateLabel(group, 0f, 338f, width, 32f, LABEL_SIZE, "character.appearance.gender");
		this.maleOption = CreateChoice(group, "Male", "character.sex.male", 0f, 372f, 336f, () => this.menu.SetGender(true));
		this.femaleOption = CreateChoice(group, "Female", "character.sex.female", 348f, 372f, 336f, () => this.menu.SetGender(false));

		CreationArt.CreateLabel(group, 0f, 440f, width, 32f, LABEL_SIZE, "character.appearance.skin_color");
		BuildSkin(group);

		CreationArt.CreateLine(group, 0f, 544f, width);
		CreationArt.CreateLabel(group, 0f, 554f, width, 36f, CHOICE_SIZE, "character.appearance.race_bonus");
		BuildBonuses(group);
	}

	// One strip per preset, from its first tone to its second. Clicking or dragging on one picks the preset and the tone
	private void BuildSkin(RectTransform group){
		int amount = CharacterLook.SKIN_PRESETS;

		this.skinFrames = new Image[amount];
		this.skinColors = new RectTransform[amount];
		this.skinMarkers = new RectTransform[amount];
		this.skinTextures = new Texture2D[amount];

		for(int i=0; i < amount; i++){
			int preset = i;
			RawImage strip;

			this.skinFrames[i] = JournalArt.CreateBlock(group, "Skin", JournalArt.BAR_FRAME, i*CreationArt.COLUMN_STEP, 474f, SKIN_SIZE.x, SKIN_SIZE.y);
			this.skinFrames[i].raycastTarget = true;
			this.skinFrames[i].gameObject.AddComponent<ColorPickerArea>().onMoved = point => this.menu.SetSkin(preset, GetTone(point.x));

			this.skinTextures[i] = new Texture2D(SKIN_PIXELS, 1, TextureFormat.RGBA32, false);
			this.skinTextures[i].name = "Skin Tones";
			this.skinTextures[i].filterMode = FilterMode.Point;
			this.skinTextures[i].wrapMode = TextureWrapMode.Clamp;

			this.skinColors[i] = JournalArt.CreateRect(this.skinFrames[i].transform, "Tones");
			strip = this.skinColors[i].gameObject.AddComponent<RawImage>();
			strip.texture = this.skinTextures[i];
			strip.raycastTarget = false;

			this.skinMarkers[i] = JournalArt.CreateBlock(this.skinColors[i], "Marker", JournalArt.BAR_BACKGROUND, 0f, 0f, SKIN_MARKER, SKIN_SIZE.y).rectTransform;
			CreationArt.AddLayer(this.skinMarkers[i], Color.white, 3f);
		}
	}

	// The marker's center goes from one side of the strip to the other without leaving it
	private static float GetTone(float point){
		float border = (6f + SKIN_MARKER * 0.5f) / SKIN_SIZE.x;

		return Mathf.InverseLerp(border, 1f - border, point);
	}

	private static void DrawGradient(Texture2D texture, Gradient gradient){
		for(int i=0; i < SKIN_PIXELS; i++)
			texture.SetPixel(i, 0, Color.Lerp(gradient.color1, gradient.color2, i / (SKIN_PIXELS - 1f)));

		texture.Apply(false);
	}

	private void BuildBonuses(RectTransform group){
		float width = CreationArt.COLUMN_WIDTH;

		this.bonuses = new GameObject[MOST_BONUSES];
		this.bonusNames = new TextMeshProUGUI[MOST_BONUSES];
		this.bonusValues = new TextMeshProUGUI[MOST_BONUSES];

		for(int i=0; i < MOST_BONUSES; i++){
			RectTransform bonus = JournalArt.CreateRect(group, "Bonus", i%CreationArt.COLUMNS * CreationArt.COLUMN_STEP, 594f + i/CreationArt.COLUMNS * 46f, width, 42f);

			this.bonuses[i] = bonus.gameObject;
			this.bonusNames[i] = JournalArt.CreateText(bonus, "Name", 0f, 0f, width - 76f, 40f, LABEL_SIZE, JournalArt.LABEL, TextAlignmentOptions.Left);
			this.bonusValues[i] = JournalArt.CreateText(bonus, "Value", width - 72f, 0f, 72f, 40f, 32f, JournalArt.BONUS, TextAlignmentOptions.Right);
			CreationArt.CreateLine(bonus, 0f, 40f, width);
		}
	}

	private void BuildModels(){
		this.scroll = JournalArt.CreateSlotScroll(this.page, "Models", 0f, 64f, CreationArt.PAGE_WIDTH, 544f);
		this.models = this.scroll.gameObject;
		this.modelsContent = this.scroll.content;
	}

	private void BuildGrid(ModelType part){
		List<ModelInfo> available = this.menu.GetLook().GetAvailableModels(part);
		GridLayoutGroup layout;

		if(this.grid != null){
			this.grid.SetActive(false);
			Object.Destroy(this.grid);
		}

		this.gridType = part;
		this.gridIsMale = this.menu.GetLook().IsMale();
		this.gridNames = new string[available.Count];
		this.gridModels = new ModelInfo[available.Count];
		this.gridOptions = new CreationOption[available.Count];
		this.gridLabels = new TextMeshProUGUI[available.Count];
		this.gridImages = new RawImage[available.Count];

		layout = JournalArt.CreateSlotGrid(this.modelsContent, "Grid", GRID_COLUMNS);
		layout.cellSize = new Vector2(PICTURE_SIZE, PICTURE_SIZE + NAME_HEIGHT);
		layout.spacing = new Vector2(GRID_SPACING, 6f);
		layout.childAlignment = TextAnchor.UpperLeft;
		this.grid = layout.gameObject;

		for(int i=0; i < available.Count; i++)
			CreateModel(available[i], i);

		this.modelsContent.anchoredPosition = Vector2.zero;
	}

	private void CreateModel(ModelInfo info, int index){
		RectTransform cell = JournalArt.CreateRect(this.grid.transform, "Model");
		RectTransform picture;

		this.gridNames[index] = info.GetHandlerName();
		this.gridModels[index] = info;
		this.gridOptions[index] = CreationOption.Create(cell, "Picture", CreationOptionStyle.SLOT, 0f, 0f, PICTURE_SIZE, PICTURE_SIZE, () => this.menu.SetModel(info));

		picture = JournalArt.CreateRect(this.gridOptions[index].transform, "Image");
		JournalArt.Fill(picture, 12f);
		this.gridImages[index] = picture.gameObject.AddComponent<RawImage>();
		this.gridImages[index].raycastTarget = false;
		this.gridImages[index].enabled = false;

		// Beside the picture and not in it, so it isn't dimmed with it
		if(info.skill != null)
			JournalArt.CreateBlock(cell, "SkillIcon", Color.white, PICTURE_SIZE - SKILL_ICON_SIZE - SKILL_ICON_MARGIN, SKILL_ICON_MARGIN, SKILL_ICON_SIZE, SKILL_ICON_SIZE).sprite = SkillUI.GetIcon((SkillType)info.skill);

		// Names like "<No Top>" lose their brackets, which TMP could read as a tag
		this.gridLabels[index] = CreationArt.Wrap(JournalArt.CreateText(cell, "Name", 0f, PICTURE_SIZE + 4f, PICTURE_SIZE, NAME_HEIGHT - 4f, 26f, JournalArt.INK, TextAlignmentOptions.Top));
		this.gridLabels[index].text = info.GetDisplayName().Replace("<", "").Replace(">", "");
	}

	private void BuildColors(){
		RectTransform group = JournalArt.CreateRect(this.page, "Colors", 0f, 614f, CreationArt.PAGE_WIDTH, 80f);

		this.colors = group.gameObject;
		CreationArt.CreateLine(group, 0f, 0f, CreationArt.PAGE_WIDTH);

		for(int i=0; i < this.colorOptions.Length; i++){
			int index = i;
			Image frame;

			this.colorOptions[i] = CreationOption.Create(group, "ColorButton", CreationOptionStyle.TAB, i*348f, 14f, 336f, 64f, () => this.menu.ToggleColor(index))
				.AddLabel(Localization.Get(COLOR_KEYS[i]), CHOICE_SIZE, TextAlignmentOptions.Left);
			this.colorOptions[i].GetLabel().rectTransform.offsetMin = new Vector2(64f, 4f);

			frame = JournalArt.CreateBlock(this.colorOptions[i].transform, "Swatch", JournalArt.BAR_BACKGROUND, 12f, 12f, 40f, 40f);
			this.colorSwatches[i] = CreationArt.AddLayer(frame.transform, Color.white, 4f);
		}
	}
}
