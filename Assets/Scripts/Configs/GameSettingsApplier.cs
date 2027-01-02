/*
Client only. Applies the settings that were just saved to the world being played, when Options was opened from it (GameMenu)
	It remembers the ones the world is using, so only what changed is applied. Settings read while playing (Field of View, Grass Shadows, Subtitles)
	aren't here, and OptionsMenu.Save itself applies the display and the volumes, which the menus use too
	The Account ID can't change inside a world
See Game Details/Game_Menu.md
*/
public class GameSettingsApplier{
	private ChunkLoader cl;
	private MainControllerManager controls;

	// What the world is using
	private int renderDistance;
	private int[] quality;
	private bool particles;
	private bool debugMode;
	private string theme;
	private string language;


	// Created with the session, which starts with the saved settings
	public GameSettingsApplier(ChunkLoader cl, MainControllerManager controls){
		this.cl = cl;
		this.controls = controls;
		Remember();
	}

	public void Apply(){
		bool newDistance = World.renderDistance != this.renderDistance;

		// These cost nothing
		this.cl.InitConfigurationFunctions(); // Fullbright
		this.cl.ambientHandler.RefreshBrightness();
		this.controls.ApplyKeys();

		if(newDistance)
			this.cl.RefreshRenderDistance();

		// Foliage and shadows reach a part of Render Distance
		this.cl.foliage.RefreshDistance();

		if(newDistance || HasNewQuality())
			GraphicsSettingsApplier.ApplyQuality(this.cl);

		if(Configurations.particlesOn != this.particles)
			this.cl.RefreshParticles();

		if(Configurations.DEBUG_MODE && !this.debugMode)
			this.cl.RequestServerLogs();

		if(UITheme.GetCurrent() != this.theme || Localization.CurrentCode() != this.language)
			RebuildUI();

		Remember();
	}

	// The UIs of the world are built once, with the theme and the language of that moment. Texts of items and blocks are asked for when they're shown
	private void RebuildUI(){
		this.cl.playerInventoryManager.Rebuild();
		this.cl.hotbarHandler.RefreshTheme();
		this.cl.playerDeathHandler.RefreshTexts();

		if(this.cl.clock != null)
			this.cl.clock.RefreshTheme();
		if(this.cl.skillExpHUD != null)
			this.cl.skillExpHUD.RefreshTheme();
	}

	private void Remember(){
		this.renderDistance = World.renderDistance;
		this.quality = GetQuality();
		this.particles = Configurations.particlesOn;
		this.debugMode = Configurations.DEBUG_MODE;
		this.theme = UITheme.GetCurrent();
		this.language = Localization.CurrentCode();
	}

	private static int[] GetQuality(){
		return new int[]{Configurations.shadowQuality, Configurations.ambientOcclusion, Configurations.reflections, Configurations.fogQuality,
			Configurations.antiAliasing, Configurations.postProcessing, Configurations.renderScale};
	}

	private bool HasNewQuality(){
		int[] now = GetQuality();

		for(int i=0; i < now.Length; i++){
			if(now[i] != this.quality[i])
				return true;
		}

		return false;
	}
}
