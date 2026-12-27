using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

public class OptionsMenu : Menu
{
	// Tabs
	[Header("Options Tabs")]
	public GameObject gameTab;
	public GameObject videoTab;
	public GameObject audioTab;
	public GameObject adminTab;
	public GameObject languageTab;
	public GameObject graphicsTab;

	// Tab Buttons
	[Header("Div Buttons")]
	public Button gameButton;
	public Button videoButton;
	public Button audioButton;
	public Button adminButton;
	public Button languageButton;
	public Button graphicsButton;

	// Backgrounds
	[Header("Background")]
	public Image backgroundDiv;
	public Image backgroundConfigs;

	// Input Field
	[Header("Game Tab")]
	public InputField accountID_field;
	public Toggle subtitles_toggle;

	[Header("Video Tab")]
	public Slider renderDistance_slider;
	public Slider fov_slider;
	public Slider foliageDistance_slider;
	public Toggle particles_toggle;
	public Toggle grassShadows_toggle;

	[Header("Video Tab: Display")]
	public Dropdown windowMode_dropdown;
	public Dropdown resolution_dropdown;
	public Toggle vsync_toggle;
	public Dropdown fpsCap_dropdown;
	public Slider brightness_slider;

	[Header("Graphics Tab")]
	[Tooltip("Options and presets are in GraphicsQuality")]
	public Dropdown preset_dropdown;
	public Dropdown shadows_dropdown;
	public Dropdown ambientOcclusion_dropdown;
	public Dropdown reflections_dropdown;
	public Dropdown fogQuality_dropdown;
	public Dropdown antiAliasing_dropdown;
	public Dropdown postProcessing_dropdown;
	[Tooltip("Lists every theme of Resources/UI/Themes/THEME_LIST. Used the next time a game starts. Not part of the presets")]
	public Dropdown uiTheme_dropdown;

	[Header("Audio Tab")]
	public Slider music2D_slider;
	public Slider music3D_slider;
	public Slider sfx2D_slider;
	public Slider sfx3D_slider;
	public Slider voice2D_slider;
	public Slider voice3D_slider;
	public Slider ambience_slider;

	[Header("Admin Tab")]
	public Toggle fullbright_toggle;
	public Toggle debugMode_toggle;

	[Header("Language Tab")]
	[Tooltip("Lists every language of Resources/Localization/LANGUAGE_LIST, each in its own name. Made by Editor Tools/Localization/Build Language Tab")]
	public Dropdown language_dropdown;

	[Header("Other")]
	// Materials
	public Material pulseToggle;

	// Shader Background Settings
	private static readonly Color MENU_COLOR_BG = new Color(0.4f, 0.607f, 0.623f);
	private static readonly Color ANIMATION_COLOR_BG = new Color(0.3411f, 0.619f, 0.866f);
	private static readonly float BORDER_SIZE_BG = 0.005f;
	private static readonly float HORIZONTAL_ADJUSTMENT_BG = 0.996f;

	// Shader Input Field Settings
	private static readonly float BORDER_SIZE_IF = 0.07f;
	private static readonly float HORIZONTAL_ADJUSTMENT_IF = 0.95f;

	// Shader Toggle Settings
	private static readonly float HORIZONTAL_ADJUSTMENT_TG = 1f;

	// Window Mode dropdown texts, in the order of the GraphicsSettingsApplier.WINDOW_* values
	private static readonly string[] WINDOW_MODE_KEYS = {"options.video.window_mode.fullscreen", "options.video.window_mode.borderless", "options.video.window_mode.windowed"};

	// Texts of the Graphics tab's dropdowns, in the order of their levels (see GraphicsQuality)
	private static readonly string LEVEL_OFF = "options.graphics.level.off";
	private static readonly string LEVEL_LOW = "options.graphics.level.low";
	private static readonly string LEVEL_MEDIUM = "options.graphics.level.medium";
	private static readonly string LEVEL_HIGH = "options.graphics.level.high";
	private static readonly string LEVEL_ULTRA = "options.graphics.level.ultra";
	private static readonly string[] PRESET_KEYS = {LEVEL_LOW, LEVEL_MEDIUM, LEVEL_HIGH, LEVEL_ULTRA, "options.graphics.preset.custom"};
	private static readonly string[] SHADOW_KEYS = {LEVEL_LOW, LEVEL_MEDIUM, LEVEL_HIGH, LEVEL_ULTRA};
	private static readonly string[] OFF_TO_HIGH_KEYS = {LEVEL_OFF, LEVEL_LOW, LEVEL_MEDIUM, LEVEL_HIGH};
	private static readonly string[] FOG_KEYS = {LEVEL_LOW, LEVEL_MEDIUM, LEVEL_HIGH};
	private static readonly string[] ANTI_ALIASING_KEYS = {LEVEL_OFF, "options.graphics.anti_aliasing.fxaa", "options.graphics.anti_aliasing.smaa", "options.graphics.anti_aliasing.taa"};
	private static readonly string[] POST_PROCESSING_KEYS = {LEVEL_LOW, LEVEL_HIGH};
	// Followed by the theme's code
	private static readonly string THEME_KEY_PREFIX = "ui_theme.";

	// The scroll view the tabs are shown in: it scrolls the open tab (see ToggleDiv)
	private ScrollRect optionsScroll;
	// Resolutions listed in the Resolution dropdown, in its order
	private List<Resolution> resolutions = new List<Resolution>();

	// Flags
	private static bool INIT = false;

	void Awake(){
		// Create materials
		Material bgMat = Instantiate(this.backgroundDiv.material);
		Material ifMat = Instantiate(this.backgroundDiv.material);
		Material tgMat = Instantiate(this.pulseToggle);

		// Set Initial material info
		bgMat.SetColor("_BorderColor", MENU_COLOR_BG);
		bgMat.SetColor("_AnimationColor", ANIMATION_COLOR_BG);
		bgMat.SetFloat("_BorderSize", BORDER_SIZE_BG);
		bgMat.SetFloat("_HorizontalAdjustment", HORIZONTAL_ADJUSTMENT_BG);
		
		ifMat.SetFloat("_BorderSize", BORDER_SIZE_IF);
		ifMat.SetFloat("_HorizontalAdjustment", HORIZONTAL_ADJUSTMENT_IF);

		tgMat.SetFloat("_HorizontalAdjustment", HORIZONTAL_ADJUSTMENT_TG);

		// Add Materials
		this.backgroundDiv.material = bgMat;
		this.backgroundConfigs.material = bgMat;
		this.accountID_field.GetComponent<Image>().material = ifMat;
		this.subtitles_toggle.GetComponent<Image>().material = tgMat;
		this.fullbright_toggle.GetComponent<Image>().material = Instantiate(tgMat);
		this.debugMode_toggle.GetComponent<Image>().material = Instantiate(tgMat);
		this.particles_toggle.GetComponent<Image>().material = Instantiate(tgMat);
		this.grassShadows_toggle.GetComponent<Image>().material = Instantiate(tgMat);

		if(this.vsync_toggle != null)
			this.vsync_toggle.GetComponent<Image>().material = Instantiate(tgMat);

		// The Language dropdown is the size of the Account ID field (both fill a 300x40 grid cell), so it takes the same look
		if(this.language_dropdown != null)
			this.language_dropdown.GetComponent<Image>().material = Instantiate(ifMat);

		// The Display dropdowns look like the Language one
		foreach(Dropdown dropdown in new Dropdown[]{this.windowMode_dropdown, this.resolution_dropdown, this.fpsCap_dropdown, this.preset_dropdown, this.shadows_dropdown,
			this.ambientOcclusion_dropdown, this.reflections_dropdown, this.fogQuality_dropdown, this.antiAliasing_dropdown, this.postProcessing_dropdown, this.uiTheme_dropdown}){
			if(dropdown != null)
				dropdown.GetComponent<Image>().material = Instantiate(ifMat);
		}

		// Set validations
        this.accountID_field.onValidateInput += ValidateAccountID;

		if(this.language_dropdown != null)
			this.language_dropdown.onValueChanged.AddListener(SelectLanguage);

		// The Display rows are wired here, not in the scene
		if(this.windowMode_dropdown != null)
			this.windowMode_dropdown.onValueChanged.AddListener(SelectWindowMode);
		if(this.resolution_dropdown != null)
			this.resolution_dropdown.onValueChanged.AddListener(SelectResolution);
		if(this.fpsCap_dropdown != null)
			this.fpsCap_dropdown.onValueChanged.AddListener(SelectFPSCap);
		if(this.vsync_toggle != null)
			this.vsync_toggle.onValueChanged.AddListener(SetVSync);
		if(this.brightness_slider != null)
			this.brightness_slider.onValueChanged.AddListener(SetBrightness);

		// The Graphics tab's dropdowns
		if(this.preset_dropdown != null)
			this.preset_dropdown.onValueChanged.AddListener(SelectPreset);
		WireQuality(this.shadows_dropdown, Configurations.SetShadowQuality);
		WireQuality(this.ambientOcclusion_dropdown, Configurations.SetAmbientOcclusion);
		WireQuality(this.reflections_dropdown, Configurations.SetReflections);
		WireQuality(this.fogQuality_dropdown, Configurations.SetFogQuality);
		WireQuality(this.antiAliasing_dropdown, Configurations.SetAntiAliasing);
		WireQuality(this.postProcessing_dropdown, Configurations.SetPostProcessing);
		if(this.uiTheme_dropdown != null)
			this.uiTheme_dropdown.onValueChanged.AddListener(SelectUITheme);

		// Every tab is a child of the scroll view's Viewport
		this.optionsScroll = this.videoTab.GetComponentInParent<ScrollRect>(true);

		Localization.LanguageChanged += FillDisplayDropdowns;
	}

	void OnDestroy(){
		Localization.LanguageChanged -= FillDisplayDropdowns;
	}

	public override void Enable(){
		this.mainObject.SetActive(true);

		// Set default values
		this.accountID_field.text = Configurations.accountID.ToString();
		this.renderDistance_slider.value = World.renderDistance;
		this.music2D_slider.value = Configurations.music2DVolume;
		this.music3D_slider.value = Configurations.music3DVolume;
		this.sfx2D_slider.value = Configurations.sfx2DVolume;
		this.sfx3D_slider.value = Configurations.sfx3DVolume;
		this.voice2D_slider.value = Configurations.voice2DVolume;
		this.voice3D_slider.value = Configurations.voice3DVolume;
		if(this.ambience_slider != null)
			this.ambience_slider.value = Configurations.ambienceVolume;
		this.fov_slider.value = Configurations.fieldOfView;
		this.foliageDistance_slider.value = Configurations.foliageRenderDistance;

		// Refresh Shader
		this.subtitles_toggle.GetComponent<ShaderBorderFillToggle>().RefreshToggle(Configurations.subtitlesOn);
		this.fullbright_toggle.GetComponent<ShaderBorderFillToggle>().RefreshToggle(Configurations.FULLBRIGHT);
		this.debugMode_toggle.GetComponent<ShaderBorderFillToggle>().RefreshToggle(Configurations.DEBUG_MODE);
		this.particles_toggle.GetComponent<ShaderBorderFillToggle>().RefreshToggle(Configurations.particlesOn);
		this.grassShadows_toggle.GetComponent<ShaderBorderFillToggle>().RefreshToggle(Configurations.grassShadowsOn);

		/*
		Without notifying: each toggle's onValueChanged flips its setting (ToggleParticles...), and INIT stays true after the first
		visit to the menu. Setting isOn here made every return from a game flip the settings that were on, turning them off
		*/
		this.fullbright_toggle.SetIsOnWithoutNotify(Configurations.FULLBRIGHT);
		this.debugMode_toggle.SetIsOnWithoutNotify(Configurations.DEBUG_MODE);
		this.particles_toggle.SetIsOnWithoutNotify(Configurations.particlesOn);
		this.grassShadows_toggle.SetIsOnWithoutNotify(Configurations.grassShadowsOn);
		this.subtitles_toggle.SetIsOnWithoutNotify(Configurations.subtitlesOn);

		FillLanguageDropdown();
		FillDisplayOptions();

		INIT = true;


		ToggleDiv(this.gameTab);
	}

	public void ToggleDiv(GameObject go){
		this.gameTab.SetActive(false);
		this.videoTab.SetActive(false);
		this.audioTab.SetActive(false);
		this.adminTab.SetActive(false);

		if(this.languageTab != null)
			this.languageTab.SetActive(false);
		if(this.graphicsTab != null)
			this.graphicsTab.SetActive(false);

		this.gameButton.Select();
		go.SetActive(true);

		// The scroll view scrolls the tab just opened, from its top (a tab taller than the view, like Video, can then be scrolled)
		if(this.optionsScroll != null){
			this.optionsScroll.StopMovement();
			this.optionsScroll.content = go.GetComponent<RectTransform>();
			Canvas.ForceUpdateCanvases();
			this.optionsScroll.verticalNormalizedPosition = 1f;
		}
	}

	public void ToggleSubtitles(){
		if(INIT){
			Configurations.subtitlesOn = !Configurations.subtitlesOn;
			this.subtitles_toggle.GetComponent<ShaderBorderFillToggle>().RefreshToggle(Configurations.subtitlesOn);
		}
	}
	public void ToggleFullbright(){
		if(INIT){
			Configurations.FULLBRIGHT = !Configurations.FULLBRIGHT;
			this.fullbright_toggle.GetComponent<ShaderBorderFillToggle>().RefreshToggle(Configurations.FULLBRIGHT);
		}
	}
	public void ToggleParticles(){
		if(INIT){
			Configurations.particlesOn = !Configurations.particlesOn;
			this.particles_toggle.GetComponent<ShaderBorderFillToggle>().RefreshToggle(Configurations.particlesOn);
		}
	}
	public void ToggleGrassShadows(){
		if(INIT){
			Configurations.grassShadowsOn = !Configurations.grassShadowsOn;
			this.grassShadows_toggle.GetComponent<ShaderBorderFillToggle>().RefreshToggle(Configurations.grassShadowsOn);
		}
	}
	public void ToggleDebugMode(){
		if(INIT){
			Configurations.DEBUG_MODE = !Configurations.DEBUG_MODE;
			this.debugMode_toggle.GetComponent<ShaderBorderFillToggle>().RefreshToggle(Configurations.DEBUG_MODE);
		}
	}

	// Every language, each written in its own language, with the current one selected
	private void FillLanguageDropdown(){
		List<string> names = new List<string>();
		IReadOnlyList<Language> languages = Localization.GetLanguages();
		int selected = 0;

		if(this.language_dropdown == null)
			return;

		for(int i = 0; i < languages.Count; i++){
			names.Add(languages[i].name);

			if(languages[i].code == Configurations.language)
				selected = i;
		}

		this.language_dropdown.ClearOptions();
		this.language_dropdown.AddOptions(names);
		this.language_dropdown.SetValueWithoutNotify(selected);
		this.language_dropdown.RefreshShownValue();
	}

	// Picked in the dropdown: the menus change language at once, and Save & Exit writes it to config.cfg
	public void SelectLanguage(int index){
		IReadOnlyList<Language> languages = Localization.GetLanguages();

		if(!INIT || index < 0 || index >= languages.Count)
			return;

		Configurations.SetLanguage(languages[index].code);
	}

	/////////////////////////////////////////////////////// Display (Video tab)

	// Puts the saved Display options in their rows, without calling their events
	private void FillDisplayOptions(){
		FillDisplayDropdowns();

		if(this.vsync_toggle != null){
			this.vsync_toggle.SetIsOnWithoutNotify(Configurations.vsyncOn);
			RefreshToggleLook(this.vsync_toggle, Configurations.vsyncOn);
		}

		if(this.brightness_slider != null)
			this.brightness_slider.value = Configurations.brightness;

		RefreshFPSCapState();
	}

	// The dropdowns' texts, in the current language. Also called when the language changes
	private void FillDisplayDropdowns(){
		List<string> names = new List<string>();
		Resolution current;
		int selected;

		FillQualityDropdowns();

		if(this.windowMode_dropdown != null){
			foreach(string key in WINDOW_MODE_KEYS)
				names.Add(Localization.Get(key));

			SetOptions(this.windowMode_dropdown, names, Configurations.windowMode);
		}

		if(this.resolution_dropdown != null){
			this.resolutions = GraphicsSettingsApplier.GetResolutions();
			current = GraphicsSettingsApplier.GetConfiguredResolution();
			selected = 0;
			names.Clear();

			for(int i = 0; i < this.resolutions.Count; i++){
				Resolution r = this.resolutions[i];
				int hz = GraphicsSettingsApplier.GetHz(r);

				names.Add(Localization.Format("options.video.resolution.entry", r.width, r.height, hz));

				if(r.width == current.width && r.height == current.height && hz == GraphicsSettingsApplier.GetHz(current))
					selected = i;
			}

			SetOptions(this.resolution_dropdown, names, selected);
		}

		if(this.fpsCap_dropdown != null){
			selected = 0;
			names.Clear();

			for(int i = 0; i < GraphicsSettingsApplier.FPS_CAPS.Length; i++){
				int cap = GraphicsSettingsApplier.FPS_CAPS[i];

				names.Add(cap == 0 ? Localization.Get("options.video.fps_cap.unlimited") : cap.ToString());

				if(cap == Configurations.fpsCap)
					selected = i;
			}

			SetOptions(this.fpsCap_dropdown, names, selected);
		}
	}

	private static void SetOptions(Dropdown dropdown, List<string> names, int selected){
		dropdown.ClearOptions();
		dropdown.AddOptions(names);
		dropdown.SetValueWithoutNotify(Mathf.Clamp(selected, 0, Mathf.Max(0, names.Count - 1)));
		dropdown.RefreshShownValue();
	}

	private static void RefreshToggleLook(Toggle toggle, bool on){
		ShaderBorderFillToggle look = toggle.GetComponent<ShaderBorderFillToggle>();

		if(look != null)
			look.RefreshToggle(on);
	}

	// The FPS Limit only works with VSync off (VSync paces the frames itself), so it is greyed out while VSync is on
	private void RefreshFPSCapState(){
		if(this.fpsCap_dropdown != null)
			this.fpsCap_dropdown.interactable = !Configurations.vsyncOn;
	}

	// The choices below are kept in Configurations and applied by Save & Exit (GraphicsSettingsApplier.ApplyDisplay)
	public void SelectWindowMode(int index){
		if(INIT)
			Configurations.SetWindowMode(index);
	}

	public void SelectResolution(int index){
		if(!INIT || index < 0 || index >= this.resolutions.Count)
			return;

		Configurations.resolutionWidth = this.resolutions[index].width;
		Configurations.resolutionHeight = this.resolutions[index].height;
		Configurations.refreshRate = GraphicsSettingsApplier.GetHz(this.resolutions[index]);
	}

	public void SelectFPSCap(int index){
		if(INIT && index >= 0 && index < GraphicsSettingsApplier.FPS_CAPS.Length)
			Configurations.SetFPSCap(GraphicsSettingsApplier.FPS_CAPS[index]);
	}

	public void SetVSync(bool on){
		if(!INIT)
			return;

		Configurations.vsyncOn = on;
		RefreshToggleLook(this.vsync_toggle, on);
		RefreshFPSCapState();
	}

	public void SetBrightness(float value){
		if(INIT)
			Configurations.SetBrightness(Mathf.RoundToInt(value));
	}

	/////////////////////////////////////////////////////// Quality (Graphics tab)

	// The Graphics tab's dropdowns: their texts in the current language and the saved levels, without calling their events
	private void FillQualityDropdowns(){
		FillLevels(this.preset_dropdown, PRESET_KEYS, Configurations.graphicsPreset);
		FillLevels(this.shadows_dropdown, SHADOW_KEYS, Configurations.shadowQuality);
		FillLevels(this.ambientOcclusion_dropdown, OFF_TO_HIGH_KEYS, Configurations.ambientOcclusion);
		FillLevels(this.reflections_dropdown, OFF_TO_HIGH_KEYS, Configurations.reflections);
		FillLevels(this.fogQuality_dropdown, FOG_KEYS, Configurations.fogQuality);
		FillLevels(this.antiAliasing_dropdown, ANTI_ALIASING_KEYS, Configurations.antiAliasing);
		FillLevels(this.postProcessing_dropdown, POST_PROCESSING_KEYS, Configurations.postProcessing);
		FillThemes();
	}

	private static void FillLevels(Dropdown dropdown, string[] keys, int selected){
		List<string> names = new List<string>();

		if(dropdown == null)
			return;

		foreach(string key in keys)
			names.Add(Localization.Get(key));

		SetOptions(dropdown, names, selected);
	}

	// Every UI theme, with the saved one selected
	private void FillThemes(){
		List<string> names = new List<string>();
		int selected = 0;

		if(this.uiTheme_dropdown == null)
			return;

		foreach(string theme in UITheme.GetThemes()){
			if(theme == Configurations.uiTheme)
				selected = names.Count;

			names.Add(Localization.Get(THEME_KEY_PREFIX + theme));
		}

		SetOptions(this.uiTheme_dropdown, names, selected);
	}

	// Picked in the dropdown. It isn't a quality option, so the Preset stays as it is
	public void SelectUITheme(int index){
		IReadOnlyList<string> themes = UITheme.GetThemes();

		if(!INIT || index < 0 || index >= themes.Count)
			return;

		Configurations.SetUITheme(themes[index]);
	}

	// An option's dropdown writes its level, then the Preset shows the preset the options now match (or Custom)
	private void WireQuality(Dropdown dropdown, Action<int> setter){
		if(dropdown == null)
			return;

		dropdown.onValueChanged.AddListener(index => {
			if(!INIT)
				return;

			setter(index);
			RefreshPreset();
		});
	}

	// Picking a preset writes its six options and shows them. Picking Custom changes nothing: it only names options that match no preset
	public void SelectPreset(int index){
		if(!INIT)
			return;

		GraphicsQuality.ApplyPreset(index);
		FillQualityDropdowns();
		RefreshPreset();
	}

	private void RefreshPreset(){
		Configurations.graphicsPreset = GraphicsQuality.PresetOf();

		if(this.preset_dropdown != null)
			this.preset_dropdown.SetValueWithoutNotify(Configurations.graphicsPreset);
	}

	public void SaveAndLeaveMenu(){
		Configurations.SaveConfigFile();
		GraphicsSettingsApplier.ApplyDisplay();
		GameObject.Find("AudioManager").GetComponent<AudioManager>().RefreshVolume();

		this.RequestMenuChange(MenuID.INITIAL_MENU);
	}

    private char ValidateAccountID(string text, int charIndex, char addedChar){
        if(char.IsDigit(addedChar)){
        	if(text.Length > 18){
        		string newStr = text + addedChar;

        		if(ulong.TryParse(newStr, out _)){
        			return addedChar;
        		}
        		else{
        			return '\0';
        		}
        	}

        	return addedChar;
        }
        return '\0';
    }
}