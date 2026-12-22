#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.SceneManagement;
using TMPro;

/*
Puts the Menu scene's texts in the hands of Localization. Both tools are safe to run again: they only do what is not done yet
	Editor Tools/Localization/Build Language Tab
		Adds the Language tab to the Options menu: a LanguageTabButton cloned from the Admin tab's button (it opens the tab on hover,
		like the others) and a "Content (Language Tab)" with a label and a Dropdown that OptionsMenu fills with the languages.
		Wires OptionsMenu's languageTab, languageButton and language_dropdown. It also puts the button in MenuDIV's SingleButtonGroup
		(so its hover arrow stops when another tab is hovered), fits all the tab buttons inside MenuDIV's border (shorter buttons,
		smaller gaps) and gives the dropdown the dark look of the Account ID field (OptionsMenu gives it the field's material when it runs)
	Editor Tools/Localization/Bind Scene Texts
		Gives every fixed text of the Menu scene a LocalizedText with its key (SCENE_TEXTS below), the world dropdown its option keys
		and the colour pickers their title keys. Turns on Best Fit (legacy Text) or Auto Size (TMP) on the bound texts, from their
		size down to 70% of it, so longer translations shrink instead of overflowing
		Texts that code writes (world names, numbers, the confirm messages...) are not bound: their code asks Localization itself
	Each run ends with a report (dialog and Console). A WARNING means a path of SCENE_TEXTS was not found: the object was renamed
	or moved, so update its path here
	The Game scene has no fixed texts: everything shown there is written by code
*/
public static class LocalizationSetup{
	private static readonly string DIALOG_TITLE = "Localization";
	private static readonly string MENU_SCENE = "Assets/Scenes/Menu.unity";

	// Best Fit / Auto Size lets a text shrink down to this fraction of its size
	private static readonly float MIN_SIZE_FRACTION = 0.7f;

	// Options menu objects the Language tab is made from
	private static readonly string TAB_BUTTON_TO_CLONE = "AdminTabButton";
	private static readonly string TAB_BUTTON_BEFORE = "AudioTabButton";
	private static readonly string TAB_CONTENT_TO_CLONE = "Content (Admin Tab)";
	private static readonly string LANGUAGE_BUTTON = "LanguageTabButton";
	private static readonly string LANGUAGE_CONTENT = "Content (Language Tab)";
	private static readonly string LANGUAGE_LABEL = "Language_label";
	private static readonly string LANGUAGE_DROPDOWN = "Language_dropdown";

	// MenuDIV's height. Save & Exit hangs 110 under it, so together they end where OptionsDIV (460 high) does: a taller MenuDIV
	// pushes Save & Exit off the screen. The tab buttons are made to fit inside it instead
	private static readonly float TAB_MENU_HEIGHT = 350f;
	// When the tab buttons don't fit TAB_MENU_HEIGHT at their size, the gap between them becomes this and they get shorter
	private static readonly float TAB_BUTTON_SPACING = 5f;
	// Free space kept inside MenuDIV's border, under the tab buttons (the layout spreads it around them)
	private static readonly float TAB_BUTTONS_MARGIN = 20f;
	// Colour of the Options backgrounds, used when the border material has no _BackgroundColor (BorderPulseUI.mat has it)
	private static readonly Color DIV_BACKGROUND_FALLBACK = new Color(0.189f, 0.216f, 0.226f, 1f);

	private static readonly string WORLD_DROPDOWN = "======== PREFABS ========/WorldItem/MoreDD";
	private static readonly string[] WORLD_DROPDOWN_KEYS = {"menu.select_world.rename", "menu.select_world.reset", "menu.select_world.defragment", "menu.select_world.delete"};

	// ColorPickerPreview.pickerText -> the key of the title it shows on the colour picker
	private static readonly Dictionary<string, string> PICKER_KEYS = new Dictionary<string, string>{
		{"Primary Color", "character.appearance.primary_color"},
		{"Secondary Color", "character.appearance.secondary_color"},
		{"Skin Color", "character.appearance.skin_color"},
	};

	internal const string OPTIONS_TABS = "OptionsMenu/Content/MainLayout/HorizontalBar/MenuDIV/";
	internal const string OPTIONS_CONTENT = "OptionsMenu/Content/MainLayout/HorizontalBar/OptionsDIV/Scroll View/Viewport/";
	private const string APPEARANCE = "CharacterCreationMenu/Content/CharacterAppearanceMenu/";
	private const string APPEARANCE_UI = "CharacterCreationMenu/Content/CharacterAppearanceMenu/MenuUI/VerticalGroup/";
	private const string STATUS = "CharacterStatusMenu/Content/TopGroup/";
	private const string STATUS_SKILLS = "CharacterStatusMenu/Content/TopGroup/HorizontalGroup/SkillsGroup/";
	private const string STATUS_ATTRIBUTES = "CharacterStatusMenu/Content/TopGroup/HorizontalGroup/RightMenu/AttributesTab/";
	private const string RELIGION = "CharacterReligionMenu/Content/TopGroup/";
	private const string RELIGION_LIST = "CharacterReligionMenu/Content/TopGroup/HorizontalGroup/ReligionGroup/ReligionList/";
	private const string ALIGNMENT_GRID = "CharacterReligionMenu/Content/TopGroup/HorizontalGroup/RightMenu/AlignmentTab/Grid/";

	// Scene path of a text (root/child/..., names trimmed) -> its key in Resources/Localization/<code>/*.json
	private static readonly Dictionary<string, string> SCENE_TEXTS = BuildSceneTexts();

	private static Dictionary<string, string> BuildSceneTexts(){
		Dictionary<string, string> texts = new Dictionary<string, string>{
			// Main menu (the game's name is never translated)
			{"InitialMenu/Content/VerticalGroup/SingleButton/Label", "menu.main.singleplayer"},
			{"InitialMenu/Content/VerticalGroup/MultiButton/Label", "menu.main.multiplayer"},
			{"InitialMenu/Content/VerticalGroup/OptionsButton/Label", "menu.main.options"},
			{"InitialMenu/Content/VerticalGroup/ExitButton/Label", "menu.main.exit"},

			// Select World menu, and the WorldItem template its worlds are cloned from
			{"SelectWorldMenu/Content/MainLayout/Label", "menu.select_world.title"},
			{"SelectWorldMenu/Content/MainLayout/VerticalGroup/Horizontal Group/BackButton/Text (Legacy)", "common.back"},
			{"SelectWorldMenu/Content/MainLayout/VerticalGroup/Horizontal Group/CreateWorldButton/Text (Legacy)", "menu.select_world.create_world"},
			{"SelectWorldMenu/Content/MainLayout/VerticalGroup/Horizontal Group/PrevButton/Text (Legacy)", "menu.select_world.previous"},
			{"SelectWorldMenu/Content/MainLayout/VerticalGroup/Horizontal Group/NextButton/Text (Legacy)", "menu.select_world.next"},
			{"======== PREFABS ========/WorldItem/PlayButton/PlayLabel", "menu.select_world.play"},

			// Create World menu
			{"CreateWorldMenu/Content/VerticalGroup/Label", "menu.create_world.title"},
			{"CreateWorldMenu/Content/VerticalGroup/VerticalGroup/WorldField/Placeholder", "menu.create_world.world_name"},
			{"CreateWorldMenu/Content/VerticalGroup/VerticalGroup/SeedField/Placeholder", "menu.create_world.seed"},
			{"CreateWorldMenu/Content/HorizontalGroup/BackButton/Text (Legacy)", "common.back"},
			{"CreateWorldMenu/Content/HorizontalGroup/CreateWorldButton/Text (Legacy)", "menu.create_world.create"},

			// Rename World menu
			{"RenameWorldMenu/Content/Label", "menu.rename_world.title"},
			{"RenameWorldMenu/Content/VerticalGroup/CancelButton/Text (Legacy)", "common.cancel"},
			{"RenameWorldMenu/Content/VerticalGroup/RenameWorldButton/Text (Legacy)", "menu.rename_world.rename"},

			// Reset World menu (its question is written by ResetWorldMenu)
			{"ResetWorldMenu/Content/VerticalGroup/Label", "menu.reset_world.title"},
			{"ResetWorldMenu/Content/VerticalGroup/HorizontalGroup/YesButton/Text (Legacy)", "common.yes"},
			{"ResetWorldMenu/Content/VerticalGroup/HorizontalGroup/NoButton/Text (Legacy)", "common.no"},

			// Delete World menu (its question is written by DeleteWorldMenu)
			{"DeleteWorldMenu/Content/VerticalGroup/Label", "menu.delete_world.title"},
			{"DeleteWorldMenu/Content/VerticalGroup/HorizontalGroup/YesButton/Text (Legacy)", "common.yes"},
			{"DeleteWorldMenu/Content/VerticalGroup/HorizontalGroup/NoButton/Text (Legacy)", "common.no"},

			// Defragment World menu (progress and sizes are written by DefragmentWorldMenu)
			{"DefragmentWorldMenu/Content/Label", "menu.defragment_world.title"},
			{"DefragmentWorldMenu/Content/VerticalGroup/DefragmentWorldButton/Text (Legacy)", "menu.defragment_world.defragment"},
			{"DefragmentWorldMenu/Content/VerticalGroup/HorizontalGroup/BackButton/Text (Legacy)", "common.back"},
			{"DefragmentWorldMenu/Content/VerticalGroup/HorizontalGroup/CancelButton/Text (Legacy)", "common.cancel"},

			// Multiplayer menu
			{"MultiplayerMenu/Content/VerticalGroup/VerticalGroup/Label", "menu.multiplayer.title"},
			{"MultiplayerMenu/Content/VerticalGroup/VerticalGroup/IPField/Placeholder", "menu.multiplayer.ip_address"},
			{"MultiplayerMenu/Content/VerticalGroup/VerticalGroup/HorizontalButtonLayout/BackButton/Text (Legacy)", "common.back"},
			{"MultiplayerMenu/Content/VerticalGroup/VerticalGroup/HorizontalButtonLayout/LocalButton/Text (Legacy)", "menu.multiplayer.local"},
			{"MultiplayerMenu/Content/VerticalGroup/VerticalGroup/HorizontalButtonLayout/ConnectWorldButton/Text (Legacy)", "menu.multiplayer.connect"},

			// Options menu: title and tabs (the Language tab's texts are bound by Build Language Tab, the Graphics tab's new rows and the Video
			// tab's Display rows by Editor Tools/Options. Foliage Distance, Particles and Grass Shadows were moved to the Graphics tab by Build Graphics Tab)
			{"OptionsMenu/Content/MainLayout/OptionsLabel", "options.title"},
			{OPTIONS_TABS + "GameTabButton/Text (Legacy)", "options.tab.game"},
			{OPTIONS_TABS + "VideoTabButton/Text (Legacy)", "options.tab.video"},
			{OPTIONS_TABS + "AudioTabButton/Text (Legacy)", "options.tab.audio"},
			{OPTIONS_TABS + "AdminTabButton/Text (Legacy)", "options.tab.admin"},
			{OPTIONS_TABS + "BackButton/Text (Legacy)", "options.save_and_exit"},
			{OPTIONS_CONTENT + "Content (Game Tab)/AccountID_label", "options.game.account_id"},
			{OPTIONS_CONTENT + "Content (Game Tab)/Subtitles_label", "options.game.subtitles"},
			{OPTIONS_CONTENT + "Content (Video Tab)/RenderDistance_label", "options.video.render_distance"},
			{OPTIONS_CONTENT + "Content (Video Tab)/FOV_label", "options.video.field_of_view"},
			{OPTIONS_CONTENT + "Content (Graphics Tab)/FoliageRenderDistance_label", "options.video.foliage_fade_distance"},
			{OPTIONS_CONTENT + "Content (Graphics Tab)/particles_label", "options.video.particles"},
			{OPTIONS_CONTENT + "Content (Graphics Tab)/grassShadow_label", "options.video.grass_shadows"},
			{OPTIONS_CONTENT + "Content (Audio Tab)/2DMusic_label", "options.audio.music_2d"},
			{OPTIONS_CONTENT + "Content (Audio Tab)/3DMusic_label", "options.audio.music_3d"},
			{OPTIONS_CONTENT + "Content (Audio Tab)/2DSFX_label", "options.audio.sfx_2d"},
			{OPTIONS_CONTENT + "Content (Audio Tab)/3DSFX_label", "options.audio.sfx_3d"},
			{OPTIONS_CONTENT + "Content (Audio Tab)/2DVoice_label", "options.audio.voice_2d"},
			{OPTIONS_CONTENT + "Content (Audio Tab)/3DVoice_label", "options.audio.voice_3d"},
			{OPTIONS_CONTENT + "Content (Admin Tab)/Fullbright_label", "options.admin.fullbright"},
			{OPTIONS_CONTENT + "Content (Admin Tab)/debugMode_label", "options.admin.debug_mode"},

			// Character creation: Appearance screen (the Debug button and the skin presets P1-P3 stay as they are)
			{APPEARANCE + "BackButton/Text (Legacy)", "common.back"},
			{APPEARANCE + "NextButton/Text (Legacy)", "common.next"},
			{APPEARANCE_UI + "HorizontalButtonsGroup/GeneralDivButton/Text (Legacy)", "character.appearance.tab.general"},
			{APPEARANCE_UI + "HorizontalButtonsGroup/ClothesDivButton/Text (Legacy)", "character.appearance.tab.clothes"},
			{APPEARANCE_UI + "HorizontalButtonsGroup/LegsDivButton/Text (Legacy)", "character.appearance.tab.legs"},
			{APPEARANCE_UI + "HorizontalButtonsGroup/BootsDivButton/Text (Legacy)", "character.appearance.tab.boots"},
			{APPEARANCE_UI + "HorizontalButtonsGroup/HatDivButton/Text (Legacy)", "character.appearance.tab.hat"},
			{APPEARANCE_UI + "HorizontalButtonsGroup/HairDivButton/Text (Legacy)", "character.appearance.tab.hair"},
			{APPEARANCE_UI + "HorizontalButtonsGroup/FaceDivButton/Text (Legacy)", "character.appearance.tab.face"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/Race", "character.appearance.race"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/Name", "character.appearance.name"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/Gender", "character.appearance.gender"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/GenderGroup/MaleButton/Text (Legacy)", "character.sex.male"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/GenderGroup/FemaleButton/Text (Legacy)", "character.sex.female"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/RacesGroup/HumanButton/Text (Legacy)", "race.human"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/RacesGroup/ElfButton/Text (Legacy)", "race.elf"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/RacesGroup/DwarfButton/Text (Legacy)", "race.dwarf"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/RacesGroup/OrcButton/Text (Legacy)", "race.orc"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/RacesGroup/HalflingButton/Text (Legacy)", "race.halfling"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/RacesGroup/UndeadButton/Text (Legacy)", "race.undead"},
			{APPEARANCE_UI + "ItemsView/GeneralTab/RacesGroup/DragonlingButton/Text (Legacy)", "race.dragonling"},
			{APPEARANCE_UI + "DetailsBar/PrimaryColor/Text (Legacy)", "character.appearance.primary_color"},
			{APPEARANCE_UI + "DetailsBar/SecondaryColor/Text (Legacy)", "character.appearance.secondary_color"},
			{APPEARANCE_UI + "DetailsBar/SkinColorGroup/SkinColorLabel", "character.appearance.skin_color"},
			{APPEARANCE_UI + "ItemsView/ColorPickingScreen/VerticalGroup/ColorPicker/HueLabel", "character.color.hue"},
			{APPEARANCE_UI + "ItemsView/ColorPickingScreen/VerticalGroup/ColorPicker/SaturationLabel", "character.color.saturation"},
			{APPEARANCE_UI + "ItemsView/ColorPickingScreen/VerticalGroup/ColorPicker/ValueLabel", "character.color.value"},

			// Character creation: Status screen
			{STATUS + "TopDiv/Label", "character.status.title"},
			{STATUS + "TopDiv/BackButton/Text (Legacy)", "common.back"},
			{STATUS + "TopDiv/NextButton/Text (Legacy)", "common.next"},
			{STATUS_SKILLS + "Header/Label", "character.status.skill"},
			{STATUS_SKILLS + "Header/Label (1)", "character.status.main"},
			{STATUS_SKILLS + "Header/Label (2)", "character.status.secondary"},
			{STATUS_ATTRIBUTES + "LeftAtts/Points/Text (Legacy)", "character.status.points_left"},

			// Character creation: Religion and Alignment screen
			{RELIGION + "TopDiv/Label", "character.religion.title"},
			{RELIGION + "TopDiv/BackButton/Text (Legacy)", "common.back"},
			{RELIGION + "TopDiv/NextButton/Text (Legacy)", "common.next"},
			{RELIGION + "HorizontalGroup/ReligionGroup/Header/Label", "character.religion.religion"},
			{RELIGION + "HorizontalGroup/RightMenu/AlignmentTab/Header/Label", "character.religion.alignment"},
		};

		// The rows are named after what they show, and their keys come from the same name ("Chaotic Evil" -> alignment.chaotic_evil.name)
		string[] skills = {"Alchemy", "Artificing", "Bloodmancy", "Combat", "Construction", "Cooking", "Crafting", "Enchanting", "Farming", "Fishing", "Leadership",
			"Mining", "Mounting", "Musicality", "Naturalism", "Smithing", "Sorcery", "Technology", "Thievery", "Transmuting", "Witchcraft"};
		string[] leftAttributes = {"Strength", "Precision", "Vitality", "Evasion", "Magic", "Charisma"};
		string[] rightAttributes = {"Fire Resistance", "Ice Resistance", "Lightning Resistance", "Poison Resistance", "Curse Resistance", "Speed"};
		string[] religions = {"No Religion", "Tenebrocism", "Naturalism", "Eihlism", "Varnacism", "Necrocism", "Heregism", "Caolitism", "Patronism", "Libretism",
			"Monocentrism", "Inquisition", "Realism", "Satanism", "Fraternism", "Profecism", "Contigism", "Actoism", "Metalarmism"};
		string[] alignments = {"Lawful Good", "Lawful Neutral", "Lawful Evil", "Neutral Good", "True Neutral", "Neutral Evil", "Chaotic Good", "Chaotic Neutral", "Chaotic Evil"};

		foreach(string name in skills)
			texts.Add(STATUS_SKILLS + name + "/Label", "skill." + KeyName(name) + ".name");
		foreach(string name in leftAttributes)
			texts.Add(STATUS_ATTRIBUTES + "LeftAtts/" + name + "/Text (Legacy)", "attribute." + KeyName(name) + ".name");
		foreach(string name in rightAttributes)
			texts.Add(STATUS_ATTRIBUTES + "RightAtts/" + name + "/Text (Legacy)", "attribute." + KeyName(name) + ".name");
		foreach(string name in religions)
			texts.Add(RELIGION_LIST + name + "/Label", "religion." + KeyName(name) + ".name");
		foreach(string name in alignments)
			texts.Add(ALIGNMENT_GRID + name + "/Text (Legacy)", "alignment." + KeyName(name) + ".name");

		return texts;
	}


	[MenuItem("Editor Tools/Localization/Build Language Tab")]
	private static void BuildLanguageTab(){
		StringBuilder report = new StringBuilder();
		bool success = false;

		if(!OpenMenuScene(out Scene scene, out SceneSetup[] sceneSetup))
			return;

		try{
			success = BuildLanguageTab(scene, report);

			if(success){
				EditorSceneManager.MarkSceneDirty(scene);
				EditorSceneManager.SaveScene(scene);
			}
		}
		catch(Exception e){
			report.AppendLine("ERROR: " + e);
			success = false;
		}
		finally{
			if(sceneSetup.Length > 0)
				EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);
		}

		Finish("Build Language Tab", report, success);
	}

	[MenuItem("Editor Tools/Localization/Bind Scene Texts")]
	private static void BindSceneTexts(){
		StringBuilder report = new StringBuilder();
		bool success = false;

		if(!OpenMenuScene(out Scene scene, out SceneSetup[] sceneSetup))
			return;

		try{
			BindTexts(scene, report);
			BindWorldDropdown(scene, report);
			BindColorPickers(scene, report);

			EditorSceneManager.MarkSceneDirty(scene);
			EditorSceneManager.SaveScene(scene);
			success = true;
		}
		catch(Exception e){
			report.AppendLine("ERROR: " + e);
		}
		finally{
			if(sceneSetup.Length > 0)
				EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);
		}

		Finish("Bind Scene Texts", report, success);
	}


	/////////////////////////////////////////////////////// Build Language Tab

	private static bool BuildLanguageTab(Scene scene, StringBuilder report){
		OptionsMenu menu = FindInScene<OptionsMenu>(scene);
		Transform tabButtons, adminButton, adminContent, languageButton, languageContent;
		Text label;
		Dropdown dropdown;

		if(menu == null){
			report.AppendLine("ERROR: no OptionsMenu in the Menu scene");
			return false;
		}

		adminButton = FindByPath(scene, OPTIONS_TABS + TAB_BUTTON_TO_CLONE);
		adminContent = FindByPath(scene, OPTIONS_CONTENT + TAB_CONTENT_TO_CLONE);

		if(adminButton == null || adminContent == null){
			report.AppendLine($"ERROR: {OPTIONS_TABS}{TAB_BUTTON_TO_CLONE} or {OPTIONS_CONTENT}{TAB_CONTENT_TO_CLONE} was not found: they were renamed or moved, so update LocalizationSetup");
			return false;
		}

		tabButtons = adminButton.parent;

		// The tab: a copy of the Admin tab with only its first label, plus a dropdown
		languageContent = adminContent.parent.Find(LANGUAGE_CONTENT);

		if(languageContent == null){
			languageContent = UnityEngine.Object.Instantiate(adminContent.gameObject, adminContent.parent).transform;
			languageContent.name = LANGUAGE_CONTENT;
			languageContent.SetSiblingIndex(adminContent.GetSiblingIndex() + 1);

			// Keeps the first label (a child with its own Text), removes the toggles and the other labels
			Transform keptLabel = null;

			foreach(Transform child in languageContent){
				if(child.GetComponent<Text>() != null){
					keptLabel = child;
					break;
				}
			}

			for(int i = languageContent.childCount - 1; i >= 0; i--){
				if(languageContent.GetChild(i) != keptLabel)
					UnityEngine.Object.DestroyImmediate(languageContent.GetChild(i).gameObject);
			}

			if(keptLabel != null)
				keptLabel.name = LANGUAGE_LABEL;
			report.AppendLine($"Made {LANGUAGE_CONTENT} from {TAB_CONTENT_TO_CLONE}");
		}
		else{
			report.AppendLine($"{LANGUAGE_CONTENT} exists already, kept");
		}

		languageContent.gameObject.SetActive(false);

		label = languageContent.Find(LANGUAGE_LABEL)?.GetComponent<Text>();

		if(label == null){
			report.AppendLine($"ERROR: {LANGUAGE_CONTENT} has no {LANGUAGE_LABEL} with a Text. Delete {LANGUAGE_CONTENT} and run again");
			return false;
		}

		label.text = "Language";
		Bind(label, "options.language.language");

		dropdown = languageContent.Find(LANGUAGE_DROPDOWN)?.GetComponent<Dropdown>();

		if(dropdown == null){
			dropdown = CreateDropdown(languageContent, LANGUAGE_DROPDOWN);
			report.AppendLine($"Made {LANGUAGE_DROPDOWN}");
		}
		else{
			report.AppendLine($"{LANGUAGE_DROPDOWN} exists already, kept");
		}

		StyleDropdown(dropdown, label, menu);
		report.AppendLine($"{LANGUAGE_DROPDOWN}: styled like the Account ID field (dark background, {LANGUAGE_LABEL}'s font and colour)");

		// The button: a copy of the Admin tab's button, after the Audio one, whose hover opens the Language tab
		languageButton = tabButtons.Find(LANGUAGE_BUTTON);

		if(languageButton == null){
			Transform before = tabButtons.Find(TAB_BUTTON_BEFORE);

			languageButton = UnityEngine.Object.Instantiate(adminButton.gameObject, tabButtons).transform;
			languageButton.name = LANGUAGE_BUTTON;
			languageButton.SetSiblingIndex(before != null ? before.GetSiblingIndex() + 1 : adminButton.GetSiblingIndex() + 1);
			report.AppendLine($"Made {LANGUAGE_BUTTON} from {TAB_BUTTON_TO_CLONE}");
		}
		else{
			report.AppendLine($"{LANGUAGE_BUTTON} exists already, kept");
		}

		int retargeted = RetargetToggleDiv(languageButton.gameObject, languageContent.gameObject);
		report.AppendLine($"{LANGUAGE_BUTTON}: {retargeted} ToggleDiv call(s) now open {LANGUAGE_CONTENT}");

		if(retargeted == 0)
			report.AppendLine($"WARNING: {LANGUAGE_BUTTON} has no ToggleDiv call: add one to its Event Trigger (Pointer Enter -> OptionsMenu.ToggleDiv, {LANGUAGE_CONTENT})");

		Text buttonText = languageButton.GetComponentInChildren<Text>(true);

		if(buttonText != null){
			buttonText.text = "Language";
			Bind(buttonText, "options.tab.language");
		}

		AddToButtonGroup(tabButtons, languageButton.GetComponent<Button>(), report);
		FitTabButtons(tabButtons, report);

		menu.languageTab = languageContent.gameObject;
		menu.languageButton = languageButton.GetComponent<Button>();
		menu.language_dropdown = dropdown;
		MarkChanged(menu);
		report.AppendLine("OptionsMenu: languageTab, languageButton and language_dropdown wired");

		return true;
	}

	/*
	A legacy Dropdown made like GameObject > UI > Legacy > Dropdown. StyleDropdown gives it its look.
	Its options are filled by OptionsMenu when the menu opens, so it starts with one placeholder
	*/
	internal static Dropdown CreateDropdown(Transform parent, string name){
		DefaultControls.Resources resources = new DefaultControls.Resources();
		GameObject go;
		Dropdown dropdown;

		resources.standard = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
		resources.background = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd");
		resources.inputField = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/InputFieldBackground.psd");
		resources.knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
		resources.checkmark = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Checkmark.psd");
		resources.dropdown = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/DropdownArrow.psd");
		resources.mask = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UIMask.psd");

		go = DefaultControls.CreateDropdown(resources);
		go.name = name;
		go.transform.SetParent(parent, false);
		SetLayer(go, parent.gameObject.layer);

		dropdown = go.GetComponent<Dropdown>();
		dropdown.ClearOptions();
		dropdown.AddOptions(new List<string>{"English"});

		return dropdown;
	}

	/*
	The dropdown looks like the Account ID field of the Game tab: the field's border material on a white Image draws the dark
	background of the Options menu with a thin border (OptionsMenu.Awake gives both their tuned copy of it when the game runs).
	The open list gets that dark colour too, with its rows lit in the label's colour when hovered. Texts use the label's font,
	size and colour. Safe to run again on a dropdown made before
	*/
	internal static void StyleDropdown(Dropdown dropdown, Text label, OptionsMenu menu){
		Image field = menu.accountID_field != null ? menu.accountID_field.GetComponent<Image>() : null;
		Image background = dropdown.GetComponent<Image>();
		Material divMaterial = menu.backgroundDiv != null ? menu.backgroundDiv.material : null;
		Color divColor = DIV_BACKGROUND_FALLBACK;
		Color light = label.color;
		float itemHeight = Mathf.Max(20f, label.fontSize * 1.4f);

		if(divMaterial != null && divMaterial.HasProperty("_BackgroundColor"))
			divColor = divMaterial.GetColor("_BackgroundColor");
		divColor.a = 1f;

		// The closed dropdown: the same Image as the Account ID field
		if(field != null){
			background.sprite = field.sprite;
			background.type = field.type;
			background.color = field.color;
			background.material = field.material;
			MarkChanged(background);
		}

		foreach(Text text in dropdown.GetComponentsInChildren<Text>(true)){
			text.font = label.font;
			text.fontSize = label.fontSize;
			text.color = light;
			text.alignment = TextAnchor.MiddleLeft;
			text.horizontalOverflow = HorizontalWrapMode.Overflow;
			text.verticalOverflow = VerticalWrapMode.Overflow;
			MarkChanged(text);
		}

		Transform arrow = dropdown.transform.Find("Arrow");

		if(arrow != null && arrow.GetComponent<Image>() != null){
			arrow.GetComponent<Image>().color = light;
			MarkChanged(arrow.GetComponent<Image>());
		}

		// The open list: dark like the Options backgrounds
		RectTransform template = dropdown.template;
		Toggle itemToggle = template.GetComponentInChildren<Toggle>(true);
		RectTransform item = itemToggle.GetComponent<RectTransform>();
		RectTransform content = item.parent.GetComponent<RectTransform>();
		Image templateImage = template.GetComponent<Image>();

		if(templateImage != null){
			templateImage.color = divColor;
			MarkChanged(templateImage);
		}

		// Each row: its background Image stays white and the Toggle's colours tint it (dark, lit when hovered or picked)
		if(itemToggle.targetGraphic != null){
			itemToggle.targetGraphic.color = Color.white;
			MarkChanged(itemToggle.targetGraphic);
		}

		ColorBlock colors = itemToggle.colors;
		colors.normalColor = divColor;
		colors.highlightedColor = Color.Lerp(divColor, light, 0.35f);
		colors.selectedColor = Color.Lerp(divColor, light, 0.2f);
		colors.pressedColor = Color.Lerp(divColor, light, 0.5f);
		colors.colorMultiplier = 1f;
		itemToggle.colors = colors;
		MarkChanged(itemToggle);

		if(itemToggle.graphic != null){
			itemToggle.graphic.color = light;
			MarkChanged(itemToggle.graphic);
		}

		Scrollbar scrollbar = template.GetComponentInChildren<Scrollbar>(true);

		if(scrollbar != null){
			Image track = scrollbar.GetComponent<Image>();

			if(track != null){
				track.color = Color.Lerp(divColor, Color.black, 0.3f);
				MarkChanged(track);
			}
			if(scrollbar.targetGraphic != null){
				scrollbar.targetGraphic.color = Color.Lerp(divColor, light, 0.5f);
				MarkChanged(scrollbar.targetGraphic);
			}
		}

		// Rows tall enough for the label's font, and a list that shows 4 of them before scrolling
		item.sizeDelta = new Vector2(item.sizeDelta.x, itemHeight);
		content.sizeDelta = new Vector2(content.sizeDelta.x, itemHeight + 8f);
		template.sizeDelta = new Vector2(template.sizeDelta.x, itemHeight * 4f + 10f);
		MarkChanged(item);
		MarkChanged(content);
		MarkChanged(template);
	}

	/*
	SingleButtonGroup stops the hover arrow of every button in its list but the hovered one. A button left out of the list keeps
	its arrow on when another tab is hovered, so two arrows show. The list is kept in the buttons' order
	*/
	internal static void AddToButtonGroup(Transform tabButtons, Button button, StringBuilder report){
		SingleButtonGroup group = tabButtons.GetComponent<SingleButtonGroup>();
		List<Button> buttons = new List<Button>();
		HashSet<Button> listed = new HashSet<Button>();

		if(group == null){
			report.AppendLine($"WARNING: {tabButtons.name} has no SingleButtonGroup, so {(button != null ? button.name : "the new tab button")}'s arrow is not stopped by the other tabs");
			return;
		}
		if(button == null){
			report.AppendLine($"WARNING: the new tab button has no Button, so it was not put in {tabButtons.name}'s SingleButtonGroup");
			return;
		}

		if(group.buttons != null){
			foreach(Button b in group.buttons){
				if(b != null)
					listed.Add(b);
			}
		}

		bool wasListed = listed.Contains(button);
		listed.Add(button);

		// The listed buttons in the order they are shown, then any listed one that is not a child (kept as it was)
		foreach(Transform child in tabButtons){
			Button b = child.GetComponent<Button>();

			if(b != null && listed.Contains(b))
				buttons.Add(b);
		}
		foreach(Button b in listed){
			if(!buttons.Contains(b))
				buttons.Add(b);
		}

		group.buttons = buttons.ToArray();
		MarkChanged(group);
		report.AppendLine(wasListed ? $"{button.name} is in {tabButtons.name}'s SingleButtonGroup already" : $"{button.name} added to {tabButtons.name}'s SingleButtonGroup ({buttons.Count} buttons)");
	}

	/*
	MenuDIV has a fixed size and its VerticalLayoutGroup does not resize its buttons, so a new tab button would hang under its border.
	MenuDIV can't grow either (Save & Exit, hanging under it, would leave the screen), so it is set to TAB_MENU_HEIGHT and, when
	the buttons don't fit it at their size, the gap between them becomes TAB_BUTTON_SPACING and they all get the same shorter height.
	Buttons that fit already are left as they are. Save & Exit ignores the layout, so it is not counted nor resized
	*/
	internal static void FitTabButtons(Transform tabButtons, StringBuilder report){
		RectTransform rect = tabButtons as RectTransform;
		VerticalLayoutGroup layout = tabButtons.GetComponent<VerticalLayoutGroup>();
		List<RectTransform> buttons = new List<RectTransform>();
		float buttonsHeight = 0f;

		if(rect == null || layout == null){
			report.AppendLine($"WARNING: {tabButtons.name} has no VerticalLayoutGroup, so its tab buttons were not fitted inside it");
			return;
		}

		foreach(Transform child in tabButtons){
			LayoutElement element = child.GetComponent<LayoutElement>();

			if(!child.gameObject.activeSelf || (element != null && element.ignoreLayout) || !(child is RectTransform))
				continue;

			buttons.Add((RectTransform)child);
			buttonsHeight += ((RectTransform)child).sizeDelta.y;
		}

		if(buttons.Count == 0)
			return;

		if(rect.sizeDelta.y != TAB_MENU_HEIGHT){
			report.AppendLine($"{tabButtons.name}: {rect.sizeDelta.y} -> {TAB_MENU_HEIGHT} high, so Save & Exit under it stays on screen");
			rect.sizeDelta = new Vector2(rect.sizeDelta.x, TAB_MENU_HEIGHT);
			MarkChanged(rect);
		}

		float room = TAB_MENU_HEIGHT - layout.padding.vertical - TAB_BUTTONS_MARGIN;

		if(buttonsHeight + layout.spacing * (buttons.Count - 1) <= room){
			report.AppendLine($"{tabButtons.name} holds its {buttons.Count} tab buttons already");
		}
		else{
			float height = Mathf.Floor((room - TAB_BUTTON_SPACING * (buttons.Count - 1)) / buttons.Count);

			layout.spacing = TAB_BUTTON_SPACING;
			MarkChanged(layout);

			foreach(RectTransform button in buttons){
				button.sizeDelta = new Vector2(button.sizeDelta.x, height);
				MarkChanged(button);
			}

			report.AppendLine($"{tabButtons.name}: its {buttons.Count} tab buttons are now {height} high, {TAB_BUTTON_SPACING} apart, so its border holds them all");
		}

		if(rect.parent is RectTransform parent)
			LayoutRebuilder.ForceRebuildLayoutImmediate(parent);
		LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
	}

	// Every ToggleDiv call of the object's events (Button and Event Trigger) gets the tab as its argument. Returns how many
	internal static int RetargetToggleDiv(GameObject go, GameObject tab){
		int count = 0;

		foreach(Component component in go.GetComponents<Component>()){
			if(component == null)
				continue;

			SerializedObject serialized = new SerializedObject(component);
			SerializedProperty property = serialized.GetIterator();

			while(property.Next(true)){
				if(property.propertyType != SerializedPropertyType.String || property.name != "m_MethodName" || property.stringValue != "ToggleDiv")
					continue;

				string callPath = property.propertyPath.Substring(0, property.propertyPath.Length - "m_MethodName".Length);
				SerializedProperty argument = serialized.FindProperty(callPath + "m_Arguments.m_ObjectArgument");

				if(argument != null){
					argument.objectReferenceValue = tab;
					count++;
				}
			}

			serialized.ApplyModifiedPropertiesWithoutUndo();
		}

		return count;
	}


	/////////////////////////////////////////////////////// Bind Scene Texts

	private static void BindTexts(Scene scene, StringBuilder report){
		HashSet<string> found = new HashSet<string>();
		int added = 0, fitted = 0;
		List<string> tooShort = new List<string>();

		foreach(GameObject root in scene.GetRootGameObjects()){
			foreach(Text text in root.GetComponentsInChildren<Text>(true)){
				string key;
				string path = GetPath(text.transform);

				if(!SCENE_TEXTS.TryGetValue(path, out key))
					continue;

				found.Add(path);

				if(Bind(text, key))
					added++;

				if(FitLegacy(text, out bool fits))
					fitted++;
				if(!fits)
					tooShort.Add(path);
			}

			foreach(TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true)){
				string key;
				string path = GetPath(text.transform);

				if(!SCENE_TEXTS.TryGetValue(path, out key))
					continue;

				found.Add(path);

				if(Bind(text, key))
					added++;

				if(FitTMP(text))
					fitted++;
			}
		}

		report.AppendLine($"Texts: {found.Count} of {SCENE_TEXTS.Count} found, {added} got a LocalizedText, {fitted} got Best Fit / Auto Size");

		foreach(string path in tooShort)
			report.AppendLine($"NOTE: {path} is shorter than its font, so it keeps overflowing instead of shrinking: give it a taller rect if a translation is too long");

		foreach(string path in SCENE_TEXTS.Keys){
			if(!found.Contains(path))
				report.AppendLine($"WARNING: {path} was not found: it was renamed or moved, so update SCENE_TEXTS");
		}
	}

	private static void BindWorldDropdown(Scene scene, StringBuilder report){
		Transform transform = FindByPath(scene, WORLD_DROPDOWN);
		Dropdown dropdown = transform != null ? transform.GetComponent<Dropdown>() : null;
		LocalizedDropdown localized;

		if(dropdown == null){
			report.AppendLine($"WARNING: the world dropdown {WORLD_DROPDOWN} was not found: update WORLD_DROPDOWN");
			return;
		}

		if(dropdown.options.Count != WORLD_DROPDOWN_KEYS.Length)
			report.AppendLine($"WARNING: {WORLD_DROPDOWN} has {dropdown.options.Count} options but WORLD_DROPDOWN_KEYS has {WORLD_DROPDOWN_KEYS.Length}: SelectWorldMenu's DROPDOWN_ constants must match its options");

		localized = dropdown.GetComponent<LocalizedDropdown>();

		if(localized == null)
			localized = dropdown.gameObject.AddComponent<LocalizedDropdown>();

		localized.keys = (string[])WORLD_DROPDOWN_KEYS.Clone();
		MarkChanged(localized);
		report.AppendLine($"World dropdown: keys {string.Join(", ", WORLD_DROPDOWN_KEYS)}");
	}

	private static void BindColorPickers(Scene scene, StringBuilder report){
		int count = 0;

		foreach(GameObject root in scene.GetRootGameObjects()){
			foreach(ColorPickerPreview preview in root.GetComponentsInChildren<ColorPickerPreview>(true)){
				string key;

				if(preview.pickerText == null || !PICKER_KEYS.TryGetValue(preview.pickerText.Trim(), out key)){
					report.AppendLine($"WARNING: colour picker {GetPath(preview.transform)} shows \"{preview.pickerText}\", which has no key in PICKER_KEYS");
					continue;
				}

				preview.pickerKey = key;
				MarkChanged(preview);
				count++;
			}
		}

		report.AppendLine($"Colour pickers: {count} got a title key");
	}

	// Adds or updates the LocalizedText of a text. True if it was added
	internal static bool Bind(Component text, string key){
		LocalizedText localized = text.GetComponent<LocalizedText>();
		bool added = localized == null;

		if(added)
			localized = text.gameObject.AddComponent<LocalizedText>();

		localized.key = key;
		MarkChanged(localized);
		return added;
	}

	/*
	Best Fit from the text's size down to MIN_SIZE_FRACTION of it. Best Fit needs Wrap and Truncate, so it's only turned on when one
	line of the smallest size fits the rect's height: otherwise a long translation would vanish instead of shrinking. True if changed
	*/
	private static bool FitLegacy(Text text, out bool fits){
		int minSize = Mathf.Max(1, Mathf.FloorToInt(text.fontSize * MIN_SIZE_FRACTION));
		float lineHeight = minSize * LineHeightRatio(text.font) * text.lineSpacing;

		fits = text.rectTransform.rect.height >= lineHeight;

		if(text.resizeTextForBestFit || !fits)
			return false;

		text.resizeTextForBestFit = true;
		text.resizeTextMaxSize = text.fontSize;
		text.resizeTextMinSize = minSize;
		text.horizontalOverflow = HorizontalWrapMode.Wrap;
		text.verticalOverflow = VerticalWrapMode.Truncate;
		MarkChanged(text);
		return true;
	}

	private static bool FitTMP(TMP_Text text){
		if(text.enableAutoSizing)
			return false;

		text.fontSizeMax = text.fontSize;
		text.fontSizeMin = text.fontSize * MIN_SIZE_FRACTION;
		text.enableAutoSizing = true;
		MarkChanged(text);
		return true;
	}

	// A line's height as a multiple of the font size
	private static float LineHeightRatio(Font font){
		if(font == null || font.fontSize <= 0 || font.lineHeight <= 0)
			return 1.2f;

		return (float)font.lineHeight / font.fontSize;
	}


	/////////////////////////////////////////////////////// Helpers

	// "Chaotic Evil" -> "chaotic_evil", the same as the menus that read these keys
	private static string KeyName(string name){
		return Localization.KeyName(name);
	}

	internal static bool OpenMenuScene(out Scene scene, out SceneSetup[] sceneSetup){
		scene = default;
		sceneSetup = new SceneSetup[0];

		if(EditorApplication.isPlayingOrWillChangePlaymode){
			EditorUtility.DisplayDialog(DIALOG_TITLE, "Leave Play Mode first.", "OK");
			return false;
		}

		// The Menu scene is opened alone, so unsaved changes in the open scenes are saved or dropped first
		if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
			return false;

		sceneSetup = EditorSceneManager.GetSceneManagerSetup();
		scene = EditorSceneManager.OpenScene(MENU_SCENE, OpenSceneMode.Single);
		return true;
	}

	private static void Finish(string tool, StringBuilder report, bool success){
		if(success)
			Debug.Log($"[LocalizationSetup] {tool}: done\n" + report);
		else
			Debug.LogError($"[LocalizationSetup] {tool}: stopped\n" + report);

		EditorUtility.DisplayDialog(DIALOG_TITLE + ": " + tool, (success ? "Done." : "Stopped, the scene was not saved.") + " The Console has the details.\n\n" + report, "OK");
	}

	internal static T FindInScene<T>(Scene scene) where T : Component{
		foreach(GameObject root in scene.GetRootGameObjects()){
			T found = root.GetComponentInChildren<T>(true);

			if(found != null)
				return found;
		}

		return null;
	}

	// Finds root/child/... comparing trimmed names, inactive objects included
	internal static Transform FindByPath(Scene scene, string path){
		string[] names = path.Split('/');

		foreach(GameObject root in scene.GetRootGameObjects()){
			if(root.name.Trim() != names[0])
				continue;

			Transform current = root.transform;

			for(int i = 1; i < names.Length && current != null; i++){
				Transform next = null;

				foreach(Transform child in current){
					if(child.name.Trim() == names[i]){
						next = child;
						break;
					}
				}

				current = next;
			}

			if(current != null)
				return current;
		}

		return null;
	}

	// root/child/... with every name trimmed (one object is named "grassShadow_label ")
	private static string GetPath(Transform transform){
		string path = transform.name.Trim();

		while(transform.parent != null){
			transform = transform.parent;
			path = transform.name.Trim() + "/" + path;
		}

		return path;
	}

	internal static void SetLayer(GameObject go, int layer){
		go.layer = layer;

		foreach(Transform child in go.transform)
			SetLayer(child.gameObject, layer);
	}

	internal static void MarkChanged(UnityEngine.Object obj){
		EditorUtility.SetDirty(obj);

		if(obj is Component component && PrefabUtility.IsPartOfPrefabInstance(component))
			PrefabUtility.RecordPrefabInstancePropertyModifications(component);
	}
}

#endif
