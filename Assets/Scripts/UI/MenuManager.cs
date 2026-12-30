using UnityEngine;
using UnityEngine.UIElements;

public class MenuManager : MonoBehaviour{
	// Menus
	[Header("Menu Objects")]
	[SerializeField]
	private Menu initialMenu;
	[SerializeField]
	private Menu selectWorldMenu;
	[SerializeField]
	private Menu createWorldMenu;
	[SerializeField]
	private Menu multiplayerMenu;
	[SerializeField]
	private Menu optionsMenu;
	[SerializeField]
	private Menu renameWorldMenu;
	[SerializeField]
	private Menu defragmentWorldMenu;
	[SerializeField]
	private Menu resetWorldMenu;
	[SerializeField]
	private Menu deleteWorldMenu;
	[SerializeField]
	private Menu characterCreationMenu;
	[SerializeField]
	private Menu characterCreationDataMenu;
	[SerializeField]
	private Menu characterCreationReligionMenu;

	// Shows the blocks behind menus that have a stage
	[Header("Stages")]
	[SerializeField]
	private MenuStageHandler stageHandler;

	// Pointer
	private Menu currentMenu;

	// Flags
	private static bool firstLoad = true;
	private static bool initCharacterCreation = false;

	void Start(){
		EnvironmentVariablesCentral.Start();

		DisableMenus();
		UIClickSound.AddToScene(this.gameObject.scene);

		if(!MenuManager.firstLoad)
			UnloadMemory();

		MenuManager.firstLoad = false;

		// Before the first menu opens, as it's built with the player's theme and language
		Configurations.LoadConfigFile();
		GraphicsSettingsApplier.ApplyDisplay();
		World.SetGameSceneFlag(false);

		GameObject.Find("AudioManager").GetComponent<AudioManager>().RefreshVolume();
		MenuMusic.Play();

		// A server without a character for this player sends them straight to Character Creation
		this.currentMenu = MenuManager.initCharacterCreation ? this.characterCreationMenu : this.initialMenu;
		SetInitCharacterCreationFlag(false);

		ShowStage();
		this.currentMenu.Enable();
	}

	// The scene is closing. The song fades out while the next one loads
	void OnDestroy(){
		MenuMusic.Stop();
	}

	private void DisableMenus(){
		Menu[] others = {this.createWorldMenu, this.multiplayerMenu, this.optionsMenu, this.renameWorldMenu, this.defragmentWorldMenu,
			this.resetWorldMenu, this.deleteWorldMenu, this.characterCreationMenu, this.characterCreationDataMenu, this.characterCreationReligionMenu};

		this.initialMenu.Disable();
		this.selectWorldMenu.Disable();

		// A menu saved visible in the scene would show without its Enable()
		foreach(Menu menu in others){
			if(menu != null)
				menu.Hide();
		}
	}

	public static void SetInitCharacterCreationFlag(bool b){initCharacterCreation = b;}

	public void ChangeMenu(MenuID id){
		this.currentMenu.Disable();

		switch(id){
			case MenuID.INITIAL_MENU:
				this.currentMenu = this.initialMenu;
				break;
			case MenuID.SELECT_WORLD:
				this.currentMenu = this.selectWorldMenu;
				break;
			case MenuID.CREATE_WORLD:
				this.currentMenu = this.createWorldMenu;
				break;
			case MenuID.MULTIPLAYER:
				this.currentMenu = this.multiplayerMenu;
				break;
			case MenuID.OPTIONS:
				this.currentMenu = this.optionsMenu;
				break;
			case MenuID.RENAME_WORLD:
				this.currentMenu = this.renameWorldMenu;
				break;
			case MenuID.DEFRAG_WORLD:
				this.currentMenu = this.defragmentWorldMenu;
				break;
			case MenuID.RESET_WORLD:
				this.currentMenu = this.resetWorldMenu;
				break;
			case MenuID.DELETE_WORLD:
				this.currentMenu = this.deleteWorldMenu;
				break;
			case MenuID.CHARACTER_CREATION:
				this.currentMenu = this.characterCreationMenu;
				break;
			case MenuID.CHARACTER_CREATION_DATA:
				this.currentMenu = this.characterCreationDataMenu;
				break;
			case MenuID.CHARACTER_CREATION_RELIGION:
				this.currentMenu = this.characterCreationReligionMenu;
				break;
			default:
				Debug.Log("Failed to fetch menu with MenuID: " + id);
				break;
		}

		ShowStage();
		this.currentMenu.Enable();
	}

	public MenuStageHandler GetStageHandler(){return this.stageHandler;}

	// Shows the stage of the current menu, or none. Before the menu is enabled, so it can place things on its stage
	private void ShowStage(){
		if(this.stageHandler != null)
			this.stageHandler.Show(this.currentMenu.GetStage());
	}

	private void UnloadMemory(){
		System.GC.Collect();
		Resources.UnloadUnusedAssets();		
	}
}