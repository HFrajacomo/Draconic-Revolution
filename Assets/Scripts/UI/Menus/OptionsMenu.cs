using System;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

/*
Client only. The settings of the game, on the open book of the journal: a tab for each kind, with its settings in groups on both pages, and a box that
explains the one under the cursor. See Game Details/Journal_Menus.md, and Game Details/Graphics_Options.md for what the graphics ones do
	Settings are changed at once in Configurations. Save writes them to config.cfg and applies the ones of the screen and the volumes. Cancel reads
	config.cfg again, which undoes them. The language and the UI theme are seen at once, so the menu is built again when they change
	The Account ID and Render Distance only change when saving

	It also opens inside a world, from the menu of Esc (GameMenu), which applies there what is saved. The world shows behind it, and the Account ID can't
	be changed
*/
public class OptionsMenu : JournalMenu{
	private static readonly int GAME = 0;
	private static readonly int VIDEO = 1;
	private static readonly int GRAPHICS = 2;
	private static readonly int AUDIO = 3;
	private static readonly int CONTROLS = 4;
	private static readonly int ADMIN = 5;
	private static readonly string[] TAB_KEYS = {"options.tab.game", "options.tab.video", "options.tab.graphics", "options.tab.audio", "options.tab.controls", "options.tab.admin"};

	private static readonly float GROUP_SPACING = 24f;
	private static readonly float FIRST_ROW = CreationArt.HEADER_HEIGHT + 2f; // Under the name of its group

	// The Controls tab
	private static readonly float KEYS_DESCRIPTION_HEIGHT = 176f; // Under 11 actions, the most that a group can have
	private static readonly float KEY_GROUP_HEIGHT = 64f;
	private static readonly float KEY_GROUP_MARGIN = 16f;
	private static readonly string MISSING_KEY = "!";

	private static readonly int ACCOUNT_LIMIT = 19;
	private static readonly int UNLIMITED_FPS = 1000; // What no limit counts as, for the usage bars

	// Names of the values, in the order of the values of Configurations
	private static readonly string LEVEL_OFF = "options.graphics.level.off";
	private static readonly string LEVEL_LOW = "options.graphics.level.low";
	private static readonly string LEVEL_MEDIUM = "options.graphics.level.medium";
	private static readonly string LEVEL_HIGH = "options.graphics.level.high";
	private static readonly string LEVEL_ULTRA = "options.graphics.level.ultra";
	private static readonly string[] WINDOW_MODES = {"options.video.window_mode.fullscreen", "options.video.window_mode.borderless", "options.video.window_mode.windowed"};
	private static readonly string[] PRESETS = {LEVEL_LOW, LEVEL_MEDIUM, LEVEL_HIGH, LEVEL_ULTRA, "options.graphics.preset.custom"};
	private static readonly string[] SHADOWS = {LEVEL_LOW, LEVEL_MEDIUM, LEVEL_HIGH, LEVEL_ULTRA};
	private static readonly string[] OFF_TO_HIGH = {LEVEL_OFF, LEVEL_LOW, LEVEL_MEDIUM, LEVEL_HIGH};
	private static readonly string[] FOG = {LEVEL_LOW, LEVEL_MEDIUM, LEVEL_HIGH};
	private static readonly string[] ANTI_ALIASING = {LEVEL_OFF, "options.graphics.anti_aliasing.fxaa", "options.graphics.anti_aliasing.smaa", "options.graphics.anti_aliasing.taa"};
	private static readonly string[] POST_PROCESSING = {LEVEL_LOW, LEVEL_HIGH};
	private static readonly string THEME_KEY_PREFIX = "ui_theme."; // Followed by the theme's code

	private int openTab = GAME;
	private string accountText = ""; // As it's being typed
	private int renderDistance; // As it's being picked
	private Action<bool> onClosed; // Only inside a world. Told whether the changes were saved

	private RectTransform leftPage;
	private RectTransform rightPage;
	private RectTransform leftContent; // Of the open tab
	private RectTransform rightContent;
	private RectTransform overlay; // Where lists open
	private OptionDescription description;

	// The open tab
	private List<OptionRow> rows = new List<OptionRow>();
	private OptionRow described;
	private string describedKey = ""; // Kept when the menu is built again
	private RectTransform page; // Where the next row goes
	private float nextY;
	private string group; // Text key of the last one added

	// The Controls tab
	private int openKeyGroup = 0;
	private List<TextMeshProUGUI> keyGroupMarks = new List<TextMeshProUGUI>(); // In the order of KeyBinds.GetGroups()


	protected override string GetTitleKey(){return null;}
	protected override bool HasOpenBook(){return true;}
	protected override string[] GetTabKeys(){return TAB_KEYS;}
	protected override bool IsSeeThrough(){return IsInWorld();}

	// The menu for the Game scene, which has no MenuManager. It starts closed, and Enable opens it
	public static OptionsMenu CreateInWorld(Transform canvas, Action<bool> onClosed){
		GameObject root = JournalArt.CreateRect(canvas, "OptionsMenu").gameObject;
		OptionsMenu menu;

		root.SetActive(false);
		menu = root.AddComponent<OptionsMenu>();
		menu.mainObject = root;
		menu.onClosed = onClosed;
		return menu;
	}

	private bool IsInWorld(){return this.onClosed != null;}

	public override void Enable(){
		this.openTab = GAME;
		this.openKeyGroup = 0;
		this.describedKey = "";
		this.accountText = Configurations.accountID.ToString();
		this.renderDistance = World.renderDistance;
		base.Enable();
	}

	// It can close while a list is open or a key is being picked, when the player dies
	public override void Disable(){
		if(this.overlay != null){
			foreach(Transform child in this.overlay)
				Destroy(child.gameObject);
		}

		base.Disable();
	}

	protected override void Build(RectTransform left){
		this.leftPage = left;
		this.rightPage = this.shell.CreateRightPage();
		this.shell.AddLeftButton("CancelButton", "common.cancel", Cancel);
		this.shell.AddRightButton("SaveButton", "options.save", Save);
		this.overlay = JournalArt.CreateRect(this.shell.GetDesign(), "Overlay");

		// They went away with the journal before this one
		this.leftContent = null;
		this.rightContent = null;
	}

	// Builds the open tab
	protected override void Refresh(){
		if(this.leftContent != null){
			// Destroyed at the end of the frame, so they're hidden until then
			this.leftContent.gameObject.SetActive(false);
			this.rightContent.gameObject.SetActive(false);
			Destroy(this.leftContent.gameObject);
			Destroy(this.rightContent.gameObject);
		}

		this.leftContent = JournalArt.CreateRect(this.leftPage, "Tab");
		this.rightContent = JournalArt.CreateRect(this.rightPage, "Tab");
		this.description = OptionDescription.Create(this.rightContent, this.openTab == CONTROLS ? KEYS_DESCRIPTION_HEIGHT : OptionDescription.HEIGHT);
		this.rows.Clear();
		this.keyGroupMarks.Clear();
		this.shell.ShowOpenTab(this.openTab);
		StartPage(this.leftContent);

		if(this.openTab == GAME)
			BuildGame();
		else if(this.openTab == VIDEO)
			BuildVideo();
		else if(this.openTab == GRAPHICS)
			BuildGraphics();
		else if(this.openTab == AUDIO)
			BuildAudio();
		else if(this.openTab == CONTROLS)
			BuildControls();
		else if(this.openTab == ADMIN)
			BuildAdmin();

		this.described = this.rows.Find(row => row.GetKey() == this.describedKey) ?? this.rows[0];
		RefreshRows();
	}

	protected override void OpenTab(int index){
		DeselectClickedButton();

		if(index == this.openTab)
			return;

		this.openTab = index;
		this.describedKey = "";
		this.shell.HideMessage();
		Refresh();
	}


	/*
	=========================================================================
	The tabs
	*/

	private void BuildGame(){
		IReadOnlyList<Language> languages = Localization.GetLanguages();
		IReadOnlyList<string> themes = UITheme.GetThemes();
		string[] names = new string[languages.Count];

		// Each language is written in itself
		for(int i=0; i < names.Length; i++)
			names[i] = languages[i].name;

		AddGroup("options.group.interface");
		AddList("options.game.language", names, () => FindLanguage(languages), index => Configurations.SetLanguage(languages[index].code));
		AddArrows("options.game.ui_theme", themes.Count, index => Localization.Get(THEME_KEY_PREFIX + themes[index]), () => FindTheme(themes), index => Configurations.SetUITheme(themes[index]));
		AddCheck("options.game.subtitles", () => Configurations.subtitlesOn, on => Configurations.subtitlesOn = on);

		StartPage(this.rightContent);
		AddGroup("options.group.player");
		OptionRow account = AddRow(OptionField.Create(this.page, "options.game.account_id", this.nextY, Describe, ValidateAccount, () => this.accountText, text => this.accountText = text));

		// The world knows the player by it
		if(IsInWorld())
			account.EnabledWhen(() => false).DescribedBy("options.game.account_id.in_world");
	}

	private void BuildVideo(){
		List<Resolution> resolutions = GraphicsSettingsApplier.GetResolutions();
		string[] names = new string[resolutions.Count];

		for(int i=0; i < names.Length; i++)
			names[i] = Localization.Format("options.video.resolution.entry", resolutions[i].width, resolutions[i].height, GraphicsSettingsApplier.GetHz(resolutions[i]));

		AddGroup("options.group.screen");
		AddLevels("options.video.window_mode", WINDOW_MODES, () => Configurations.windowMode, Configurations.SetWindowMode);
		AddList("options.video.resolution", names, () => FindResolution(resolutions), index => SetResolution(resolutions[index]))
			.WithUsage(() => OptionUsage.Get("resolution", GetPixels()));
		AddSlider("options.video.brightness", -100, 100, CreationArt.WithSign, () => Configurations.brightness, Configurations.SetBrightness);

		AddGroup("options.group.frame_rate");
		AddCheck("options.video.vsync", () => Configurations.vsyncOn, on => Configurations.vsyncOn = on)
			.WithUsage(() => OptionUsage.Get("frame_rate", GetFrameRate()));
		// VSync paces the frames itself, so the limit does nothing while it's on
		AddArrows("options.video.fps_cap", GraphicsSettingsApplier.FPS_CAPS.Length, GetFPSCapName, FindFPSCap, index => Configurations.SetFPSCap(GraphicsSettingsApplier.FPS_CAPS[index]))
			.WithUsage(() => OptionUsage.Get("frame_rate", GetFrameRate()))
			.EnabledWhen(() => !Configurations.vsyncOn);

		StartPage(this.rightContent);
		AddGroup("options.group.camera");
		AddSlider("options.video.field_of_view", 60, 120, number => number.ToString(), () => Configurations.fieldOfView, number => Configurations.fieldOfView = number)
			.WithUsage(() => OptionUsage.Get("field_of_view", Configurations.fieldOfView));
	}

	private void BuildGraphics(){
		AddGroup("options.group.quality");
		// Custom, the last name, can't be picked: it only says that the settings under it match no preset
		AddArrows("options.graphics.preset", GraphicsQuality.PRESET_COUNT, index => Localization.Get(PRESETS[index]), () => Configurations.graphicsPreset, GraphicsQuality.ApplyPreset)
			.WithUsage(GetPresetUsage);
		AddQuality("options.graphics.shadows", SHADOWS, () => Configurations.shadowQuality, Configurations.SetShadowQuality, "shadows");
		AddQuality("options.graphics.ambient_occlusion", OFF_TO_HIGH, () => Configurations.ambientOcclusion, Configurations.SetAmbientOcclusion, "ambient_occlusion");
		AddQuality("options.graphics.reflections", OFF_TO_HIGH, () => Configurations.reflections, Configurations.SetReflections, "reflections");
		AddQuality("options.graphics.fog_quality", FOG, () => Configurations.fogQuality, Configurations.SetFogQuality, "fog_quality");
		AddQuality("options.graphics.anti_aliasing", ANTI_ALIASING, () => Configurations.antiAliasing, Configurations.SetAntiAliasing, "anti_aliasing");
		AddQuality("options.graphics.post_processing", POST_PROCESSING, () => Configurations.postProcessing, Configurations.SetPostProcessing, "post_processing");

		AddGroup("options.group.resolution");
		AddSlider("options.graphics.render_scale", GraphicsSettingsApplier.MIN_RENDER_SCALE, GraphicsSettingsApplier.FULL_RENDER_SCALE, GetPercentage, () => Configurations.renderScale, Configurations.SetRenderScale)
			.WithUsage(() => OptionUsage.Get("render_scale", Configurations.renderScale));

		StartPage(this.rightContent);
		AddGroup("options.group.world");
		AddSlider("options.graphics.render_distance", 5, 32, number => number.ToString(), () => this.renderDistance, number => this.renderDistance = number)
			.WithUsage(() => OptionUsage.Get("render_distance", this.renderDistance));
		AddSlider("options.graphics.foliage_fade_distance", 0, 100, GetPercentage, () => Configurations.foliageRenderDistance, Configurations.SetFoliageRenderDistance)
			.WithUsage(() => OptionUsage.Get("foliage_fade_distance", Configurations.foliageRenderDistance));
		AddCheck("options.graphics.grass_shadows", () => Configurations.grassShadowsOn, on => Configurations.grassShadowsOn = on)
			.WithUsage(() => OptionUsage.Get("grass_shadows", Configurations.grassShadowsOn ? 1 : 0));
		AddCheck("options.graphics.particles", () => Configurations.particlesOn, on => Configurations.particlesOn = on)
			.WithUsage(() => OptionUsage.Get("particles", Configurations.particlesOn ? 1 : 0));
	}

	private void BuildAudio(){
		AddGroup("options.group.music");
		AddVolume("options.audio.music_2d", () => Configurations.music2DVolume, volume => Configurations.music2DVolume = volume);
		AddVolume("options.audio.music_3d", () => Configurations.music3DVolume, volume => Configurations.music3DVolume = volume);
		AddGroup("options.group.effects");
		AddVolume("options.audio.sfx_2d", () => Configurations.sfx2DVolume, volume => Configurations.sfx2DVolume = volume);
		AddVolume("options.audio.sfx_3d", () => Configurations.sfx3DVolume, volume => Configurations.sfx3DVolume = volume);

		StartPage(this.rightContent);
		AddGroup("options.group.voices");
		AddVolume("options.audio.voice_2d", () => Configurations.voice2DVolume, volume => Configurations.voice2DVolume = volume);
		AddVolume("options.audio.voice_3d", () => Configurations.voice3DVolume, volume => Configurations.voice3DVolume = volume);
		AddGroup("options.group.ambience");
		AddVolume("options.audio.ambience", () => Configurations.ambienceVolume, volume => Configurations.ambienceVolume = volume);
	}

	// The groups of actions, and the keys of the picked one
	private void BuildControls(){
		IReadOnlyList<KeyBindGroup> groups = KeyBinds.GetGroups();

		// Debug Mode was turned off
		if(!groups[this.openKeyGroup].IsVisible())
			this.openKeyGroup = 0;

		CreationArt.CreateHeader(this.page, 0f, "options.tab.controls");
		this.nextY = CreationArt.HEADER_HEIGHT;

		for(int i=0; i < groups.Count; i++)
			AddKeyGroup(i, groups[i]);

		CreationOption.Create(this.page, "RestoreButton", CreationOptionStyle.TAB, 0f, CreationArt.PAGE_HEIGHT - KEY_GROUP_HEIGHT, CreationArt.PAGE_WIDTH, KEY_GROUP_HEIGHT, RestoreKeys)
			.AddLabel(Localization.Get("options.controls.restore"), 34f, TextAlignmentOptions.Center);

		StartPage(this.rightContent);
		AddGroup(groups[this.openKeyGroup].GetTextKey());

		foreach(KeyBind bind in groups[this.openKeyGroup].binds){
			this.rows.Add(OptionKeys.Create(this.page, bind, this.nextY, Describe, this.overlay, SetKey));
			this.nextY += OptionKeys.KEYS_HEIGHT;
		}
	}

	private void BuildAdmin(){
		AddGroup("options.group.tools");
		AddCheck("options.admin.fullbright", () => Configurations.FULLBRIGHT, on => Configurations.FULLBRIGHT = on);
		AddCheck("options.admin.debug_mode", () => Configurations.DEBUG_MODE, on => Configurations.DEBUG_MODE = on);
	}


	/*
	=========================================================================
	Their rows
	*/

	private void StartPage(RectTransform content){
		this.page = content;
		this.nextY = 0f;
	}

	private void AddGroup(string key){
		if(this.nextY > 0f)
			this.nextY += GROUP_SPACING;

		CreationArt.CreateHeader(this.page, this.nextY, key);
		this.group = key;
		this.nextY += FIRST_ROW;
	}

	private OptionRow AddRow(OptionRow row){
		this.rows.Add(row);
		this.nextY += OptionRow.HEIGHT;
		return row;
	}

	private OptionRow AddArrows(string key, int amount, Func<int, string> getName, Func<int> getIndex, Action<int> setIndex){
		return AddRow(OptionArrows.Create(this.page, key, this.nextY, Describe, amount, getName, getIndex, index => Change(() => setIndex(index))));
	}

	// Arrows whose values are texts
	private OptionRow AddLevels(string key, string[] names, Func<int> getLevel, Action<int> setLevel){
		return AddArrows(key, names.Length, level => Localization.Get(names[level]), getLevel, setLevel);
	}

	// One of the six settings of the presets. The Preset shows the one they match now
	private void AddQuality(string key, string[] names, Func<int> getLevel, Action<int> setLevel, string usage){
		AddLevels(key, names, getLevel, level => {
			setLevel(level);
			Configurations.graphicsPreset = GraphicsQuality.PresetOf();
		}).WithUsage(() => OptionUsage.Get(usage, getLevel()));
	}

	private OptionRow AddList(string key, string[] names, Func<int> getIndex, Action<int> setIndex){
		return AddRow(OptionList.Create(this.page, key, this.nextY, Describe, this.overlay, names, getIndex, index => Change(() => setIndex(index))));
	}

	private OptionRow AddSlider(string key, int min, int max, Func<int, string> getName, Func<int> getNumber, Action<int> setNumber){
		return AddRow(OptionSlider.Create(this.page, key, this.nextY, Describe, min, max, getName, getNumber, number => Change(() => setNumber(number))));
	}

	private void AddVolume(string key, Func<int> getVolume, Action<int> setVolume){
		AddSlider(key, 0, 100, GetPercentage, getVolume, setVolume).NamedAfter(this.group);
	}

	private OptionRow AddCheck(string key, Func<bool> isOn, Action<bool> setOn){
		return AddRow(OptionCheck.Create(this.page, key, this.nextY, Describe, isOn, on => Change(() => setOn(on))));
	}

	// A group of actions in the list. One that Debug Mode hides takes no space
	private void AddKeyGroup(int index, KeyBindGroup keyGroup){
		bool picked = index == this.openKeyGroup;
		CreationOption option;
		TextMeshProUGUI mark;

		if(!keyGroup.IsVisible()){
			this.keyGroupMarks.Add(null);
			return;
		}

		option = CreationOption.Create(this.page, "KeyGroup", picked ? CreationOptionStyle.BUTTON : CreationOptionStyle.ROW, 0f, this.nextY, CreationArt.PAGE_WIDTH, KEY_GROUP_HEIGHT, () => PickKeyGroup(index))
			.AddLabel(Localization.Get(keyGroup.GetTextKey()), 38f, TextAlignmentOptions.Left, margin:KEY_GROUP_MARGIN).AddLine();
		mark = JournalArt.CreateText(option.transform, "MissingKey", CreationArt.PAGE_WIDTH - 60f, 0f, 60f - KEY_GROUP_MARGIN, KEY_GROUP_HEIGHT, 38f,
			picked ? JournalArt.LIGHT_TEXT : JournalArt.ALERT, TextAlignmentOptions.Right);
		mark.text = MISSING_KEY;
		this.keyGroupMarks.Add(mark);
		this.nextY += KEY_GROUP_HEIGHT;
	}

	private void PickKeyGroup(int index){
		DeselectClickedButton();

		if(index == this.openKeyGroup)
			return;

		this.openKeyGroup = index;
		this.describedKey = "";
		this.shell.HideMessage();
		Refresh();
	}

	// The player picked a key for an action, or removed one (path is empty). The action that had the key loses it
	private void SetKey(KeyBind bind, int slot, string path){
		KeyBind loser = KeyBinds.SetKey(bind, slot, path);

		this.shell.HideMessage();

		if(loser != null){
			OptionRow row = this.rows.Find(other => ((OptionKeys)other).GetBind() == loser);

			this.shell.ShowMessage(Localization.Format("options.controls.taken", KeyNames.Get(path), Localization.Get(loser.GetTextKey())));

			if(row != null)
				this.shell.Flash((RectTransform)row.transform);
		}

		RefreshRows();
	}

	private void RestoreKeys(){
		DeselectClickedButton();
		KeyBinds.RestoreDefaults();
		this.shell.HideMessage();
		RefreshRows();
	}

	// The player changed a setting. Others may show something else because of it, like the Preset
	private void Change(Action set){
		set();

		if(BuildIfNeeded())
			Refresh();
		else
			RefreshRows();
	}

	private void RefreshRows(){
		foreach(OptionRow row in this.rows)
			row.Refresh();

		// Groups with an action that has no key
		for(int i=0; i < this.keyGroupMarks.Count; i++){
			if(this.keyGroupMarks[i] != null)
				this.keyGroupMarks[i].enabled = KeyBinds.GetGroups()[i].HasMissingKey();
		}

		this.description.Show(this.described);
	}

	private void Describe(OptionRow row){
		this.described = row;
		this.describedKey = row.GetKey();
		this.description.Show(row);
	}


	/*
	=========================================================================
	Their values
	*/

	private static int FindLanguage(IReadOnlyList<Language> languages){
		for(int i=0; i < languages.Count; i++){
			if(languages[i].code == Configurations.language)
				return i;
		}

		return 0;
	}

	private static int FindTheme(IReadOnlyList<string> themes){
		for(int i=0; i < themes.Count; i++){
			if(themes[i] == Configurations.uiTheme)
				return i;
		}

		return 0;
	}

	private static int FindResolution(List<Resolution> resolutions){
		Resolution current = GraphicsSettingsApplier.GetConfiguredResolution();

		return Mathf.Max(0, resolutions.FindIndex(resolution => resolution.width == current.width && resolution.height == current.height &&
			GraphicsSettingsApplier.GetHz(resolution) == GraphicsSettingsApplier.GetHz(current)));
	}

	private static void SetResolution(Resolution resolution){
		Configurations.resolutionWidth = resolution.width;
		Configurations.resolutionHeight = resolution.height;
		Configurations.refreshRate = GraphicsSettingsApplier.GetHz(resolution);
	}

	private static int FindFPSCap(){return Mathf.Max(0, Array.IndexOf(GraphicsSettingsApplier.FPS_CAPS, Configurations.fpsCap));}

	private static string GetFPSCapName(int index){
		int cap = GraphicsSettingsApplier.FPS_CAPS[index];

		return cap == 0 ? Localization.Get("options.video.fps_cap.unlimited") : cap.ToString();
	}

	private static string GetPercentage(int number){return Localization.Format("common.percentage", number);}

	// Of the picked resolution, in thousands
	private static int GetPixels(){
		Resolution resolution = GraphicsSettingsApplier.GetConfiguredResolution();

		return resolution.width * resolution.height / 1000;
	}

	// The most frames per second the game can draw with the picked settings
	private static int GetFrameRate(){
		if(Configurations.vsyncOn)
			return GraphicsSettingsApplier.GetHz(GraphicsSettingsApplier.GetConfiguredResolution());

		return Configurations.fpsCap == 0 ? UNLIMITED_FPS : Configurations.fpsCap;
	}

	// The highest of the six settings of the preset
	private static OptionRating GetPresetUsage(){
		OptionRating usage = OptionUsage.Get("shadows", Configurations.shadowQuality);

		usage = OptionRating.Highest(usage, OptionUsage.Get("ambient_occlusion", Configurations.ambientOcclusion));
		usage = OptionRating.Highest(usage, OptionUsage.Get("reflections", Configurations.reflections));
		usage = OptionRating.Highest(usage, OptionUsage.Get("fog_quality", Configurations.fogQuality));
		usage = OptionRating.Highest(usage, OptionUsage.Get("anti_aliasing", Configurations.antiAliasing));
		return OptionRating.Highest(usage, OptionUsage.Get("post_processing", Configurations.postProcessing));
	}

	// Only numbers that config.cfg can read back
	private static char ValidateAccount(string text, int index, char added){
		if(!char.IsDigit(added) || text.Length >= ACCOUNT_LIMIT)
			return '\0';

		return long.TryParse(text.Insert(index, added.ToString()), out _) ? added : '\0';
	}


	/*
	=========================================================================
	Leaving
	*/

	private void Save(){
		long account;
		AudioManager audioManager = AudioManager.Get();

		World.SetRenderDistance(this.renderDistance);

		// Nothing typed keeps the one the player had
		if(!IsInWorld() && long.TryParse(this.accountText, out account)){
			Configurations.accountID = (ulong)account;
			World.SetAccountID(Configurations.accountID);
		}

		Configurations.SaveConfigFile();
		GraphicsSettingsApplier.ApplyDisplay();

		if(audioManager != null)
			audioManager.RefreshVolume();

		Leave(true);
	}

	private void Cancel(){
		Configurations.LoadConfigFile();
		Leave(false);
	}

	// Closes the open list, or else cancels. For the Close key
	public void GoBack(){
		foreach(OptionRow row in this.rows){
			OptionList list = row as OptionList;

			if(list != null && list.IsOpen()){
				list.Close();
				return;
			}
		}

		Cancel();
	}

	private void Leave(bool saved){
		if(IsInWorld()){
			Disable();
			this.onClosed(saved);
			return;
		}

		RequestMenuChange(MenuID.INITIAL_MENU);
	}
}
