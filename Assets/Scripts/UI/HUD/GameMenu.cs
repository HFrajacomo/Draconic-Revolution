using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/*
Client only. What Esc opens inside a world: two bookmarks at the right edge of the screen, Settings and Quit. See Game Details/Game_Menu.md
	The game isn't paused. The player only stands still, and the cursor is free
	Built in code by Create (no scene objects), in a Canvas of its own, so hiding the HUD doesn't hide it. It's drawn over the death screen, so a dead
	player can quit too
	Settings opens the Options menu over the world. Its Save applies the changes through GameSettingsApplier

	It has its own copy of the action of the Close key, because the player's input is off in Settings and while dead. The key does the first of these
	that it can: leave Settings, close this menu, close the journal, open this menu
*/
public class GameMenu : MonoBehaviour{
	private static readonly Vector2 REFERENCE_RESOLUTION = new Vector2(1920f, 1080f);
	// Over the death screen (100), under the Admin Console (1000)
	private static readonly int SORTING_ORDER = 110;

	// The bookmarks have the design of the Main Menu's, drawn smaller
	private static readonly Vector2 OPTION_SIZE = new Vector2(560f, 92f);
	private static readonly float OPTION_OVERFLOW = 90f; // Part of the bookmarks past the edge of the screen, shown when they slide out
	private static readonly float OPTION_SPACING = 116f;
	private static readonly float SCALE = 0.7f;

	private ChunkLoader cl;
	private MainControllerManager controls;
	private GameSettingsApplier applier;
	private InputAction closeAction; // null until the world is ready

	private RectTransform bookmarks; // null until it's first opened
	private MainMenuBookmark firstOption;
	private string builtLook = ""; // Theme and language it was built with
	private OptionsMenu settings; // null until it's first opened
	private bool open = false;
	private bool inSettings = false;
	private bool inputOwed = false; // Settings turned the player's input off, and it must be given back


	public static GameMenu Create(ChunkLoader cl){
		GameObject root = new GameObject("GameMenu", typeof(RectTransform));
		Canvas canvas = root.AddComponent<Canvas>();
		CanvasScaler scaler = root.AddComponent<CanvasScaler>();
		GameMenu menu;

		canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		canvas.sortingOrder = SORTING_ORDER;
		canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

		// Like the other Canvases of the game, it's always 1920 units wide
		scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
		scaler.referenceResolution = REFERENCE_RESOLUTION;
		scaler.matchWidthOrHeight = 0f;
		root.AddComponent<GraphicRaycaster>();

		menu = root.AddComponent<GameMenu>();
		menu.cl = cl;
		menu.controls = cl.mainControllerManager.GetComponent<MainControllerManager>();
		menu.applier = new GameSettingsApplier(cl, menu.controls);
		return menu;
	}

	public bool IsOpen(){return this.open;}

	// Takes the keys of Close from the actions of the player, which have the ones picked in Options > Controls
	public void SetCloseAction(InputAction action){
		RemoveCloseAction();
		this.closeAction = action.Clone();
		this.closeAction.performed += OnClosePressed;
		this.closeAction.Enable();
	}

	// Closes everything, undoing the changes that weren't saved: the player died, or the Server opened a container
	public void Close(){
		if(!this.open)
			return;

		if(this.inSettings){
			Configurations.LoadConfigFile();
			this.settings.Disable();
			LeaveSettings();
		}

		this.open = false;
		this.bookmarks.gameObject.SetActive(false);
		Deselect();
		this.controls.SetGameMenu(false);
		MouseLook.ToggleMouseCursor(AdminConsole.IsOpen() || IsPlayerDead());
	}

	// Not even its Canvas is drawn, for the picture of the world
	public void Hide(){
		this.gameObject.SetActive(false);
	}

	void Update(){
		// The Admin Console keeps the input off by itself
		if(AdminConsole.IsOpen())
			return;

		// Respawning or closing the Admin Console turned it on again
		if(this.inSettings)
			this.controls.SetInputActive(false);
		else if(this.inputOwed && !IsPlayerDead()){
			this.inputOwed = false;
			this.controls.SetInputActive(true);
		}
	}

	void OnDestroy(){
		RemoveCloseAction();
	}

	/*
	Called by the Input System before any Update of the frame, so the Admin Console is still open when it's closed with the same key
	*/
	private void OnClosePressed(InputAction.CallbackContext context){
		// The session is over, or ending
		if(this.cl == null || !this.cl.WORLD_GENERATED || this.controls == null || this.controls.IsLeaving())
			return;

		if(AdminConsole.IsOpen() || KeyCapture.IsWaiting())
			return;

		// The player can pick a letter for Close, which must not close the journal while it's typed in one of its fields
		if(this.controls.IsTyping() && context.control != Keyboard.current?.escapeKey)
			return;

		if(this.inSettings)
			this.settings.GoBack();
		else if(this.open)
			Close();
		else if(MainControllerManager.InUI)
			this.controls.CloseUI();
		else
			Open();
	}

	private void Open(){
		this.open = true;
		this.controls.SetGameMenu(true);
		MouseLook.ToggleMouseCursor(true);
		ShowBookmarks();
	}

	private void ShowBookmarks(){
		BuildIfNeeded();
		this.bookmarks.gameObject.SetActive(true);
		this.firstOption.Select();
	}

	private void OpenSettings(){
		if(this.settings == null)
			this.settings = OptionsMenu.CreateInWorld(this.transform, OnSettingsClosed);

		this.inSettings = true;
		this.bookmarks.gameObject.SetActive(false);
		this.controls.SetInputActive(false);
		this.controls.SetHUDHidden(true);
		this.settings.Enable();
	}

	// saved: the player kept the changes, instead of cancelling them
	private void OnSettingsClosed(bool saved){
		LeaveSettings();

		if(saved)
			this.applier.Apply();

		ShowBookmarks();
	}

	private void LeaveSettings(){
		this.inSettings = false;
		this.inputOwed = true;
		this.controls.SetHUDHidden(false);
	}

	private void Quit(){
		this.controls.Leave();
	}

	private bool IsPlayerDead(){return this.cl.playerDeathHandler != null && this.cl.playerDeathHandler.IsDead();}

	private void RemoveCloseAction(){
		if(this.closeAction == null)
			return;

		this.closeAction.performed -= OnClosePressed;
		this.closeAction.Disable();
		this.closeAction.Dispose();
		this.closeAction = null;
	}

	// The bookmarks can't be clicked while they're hidden, but Enter would still reach a selected one
	private static void Deselect(){
		if(EventSystem.current != null)
			EventSystem.current.SetSelectedGameObject(null);
	}

	// Builds the bookmarks, if they weren't yet or if the theme or the language changed since
	private void BuildIfNeeded(){
		string look = UITheme.GetCurrent() + "/" + Localization.CurrentCode();
		float x = OPTION_OVERFLOW;
		MainMenuBookmark settingsOption, quitOption;

		if(this.bookmarks != null && this.builtLook == look)
			return;

		if(this.bookmarks != null){
			// Destroyed at the end of the frame, so it's hidden until then
			this.bookmarks.gameObject.SetActive(false);
			Destroy(this.bookmarks.gameObject);
		}

		this.builtLook = look;

		// In the middle of the right edge
		this.bookmarks = JournalArt.CreateRect(this.transform, "Bookmarks");
		this.bookmarks.anchorMin = new Vector2(1f, 0.5f);
		this.bookmarks.anchorMax = new Vector2(1f, 0.5f);
		this.bookmarks.pivot = new Vector2(1f, 0.5f);
		this.bookmarks.sizeDelta = new Vector2(OPTION_SIZE.x, OPTION_SPACING + OPTION_SIZE.y);
		this.bookmarks.anchoredPosition = Vector2.zero;
		this.bookmarks.localScale = new Vector3(SCALE, SCALE, 1f);

		// The names of the objects also choose their click sounds (UI_SOUNDS.json)
		settingsOption = MainMenuBookmark.Create(this.bookmarks, "SettingsButton", Localization.Get("menu.game.settings"), x, 0f, OPTION_SIZE.x, OPTION_SIZE.y, OpenSettings);
		quitOption = MainMenuBookmark.Create(this.bookmarks, "ExitButton", Localization.Get("menu.game.quit"), x, OPTION_SPACING, OPTION_SIZE.x, OPTION_SIZE.y, Quit);
		settingsOption.SetNeighbors(null, quitOption);
		quitOption.SetNeighbors(settingsOption, null);
		this.firstOption = settingsOption;
	}
}
