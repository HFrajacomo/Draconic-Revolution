using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

public class SelectWorldMenu : Menu
{
    // Prefab
    [Header("Prefabs")]
    public GameObject worldItem;
    public GameObject scrollContent;

    // World
    private string[] worldNames;
    private string worldsDir;

    // Buttons
    [Header("UI Elements")]
    public Button carouselNextButton;
    public Button carouselPrevButton;
    
    // Dropdown selection

    // Carousel
    [Header("Carousel Controllers")]
    public RectTransform scrollView;
    public RectTransform viewport;
    private CarouselController carousel;
    private bool isEnabled = false;
    private bool setButtons = false;

    // Cache
    private Button cacheButton;
    private Text cacheText;
    private Dropdown cacheDD;

    // Order of the options of a world's "more" dropdown (MoreDD in the WorldItem prefab)
    private const int DROPDOWN_RENAME = 0;
    private const int DROPDOWN_RESET = 1;
    private const int DROPDOWN_DEFRAGMENT = 2;
    private const int DROPDOWN_DELETE = 3;


    public void OpenInitialMenu(){
        this.RequestMenuChange(MenuID.INITIAL_MENU);
    }

    public void OpenCreateWorldMenu(){
        this.RequestMenuChange(MenuID.CREATE_WORLD);
    }

    public void OpenDropDownSelection(GameObject worldItem){
        this.cacheDD = worldItem.GetComponentInChildren<Dropdown>();
        this.cacheText = worldItem.GetComponentInChildren<Text>();

        // The option is found by its position, never by its text, which changes with the language
        switch(this.cacheDD.value){
            case DROPDOWN_RENAME:
                OpenRenameWorld(this.cacheText);
                break;
            case DROPDOWN_RESET:
                OpenResetWorld(this.cacheText);
                break;
            case DROPDOWN_DEFRAGMENT:
                OpenDefragmentWorld(this.cacheText);
                break;
            case DROPDOWN_DELETE:
                OpenDeleteWorld(this.cacheText);
                break;
            default:
                return;
        }
    }

    public void OpenRenameWorld(Text worldNameText){
        RenameWorldMenu.SetWorldName(worldNameText.text);
        this.RequestMenuChange(MenuID.RENAME_WORLD);
    }

    public void OpenDefragmentWorld(Text worldNameText){
        DefragmentWorldMenu.SetWorldName(worldNameText.text);
        this.RequestMenuChange(MenuID.DEFRAG_WORLD);
    }

    public void OpenResetWorld(Text worldNameText){
        ResetWorldMenu.SetWorldName(worldNameText.text);
        this.RequestMenuChange(MenuID.RESET_WORLD);
    }

    public void OpenDeleteWorld(Text worldNameText){
        DeleteWorldMenu.SetWorldName(worldNameText.text);
        this.RequestMenuChange(MenuID.DELETE_WORLD);
    }

    public override void Disable(){
        DeselectClickedButton();
        if(this.carousel != null)
            this.carousel.ClearCarousel();

        this.isEnabled = false;
        this.mainObject.SetActive(false);
    }

    public override void Enable(){
        this.mainObject.SetActive(true);

        this.carousel = new CarouselController(this.scrollView, this.scrollContent, (int)this.worldItem.GetComponent<RectTransform>().rect.width, (int)this.viewport.rect.width, 0.5f);

        WorldImageLoader.LoadSprites();
        ListWorldFolders();

        this.isEnabled = true;

        if(!this.setButtons){
            InitClickEvents();
            this.setButtons = true;
        }
    }


    void Update(){
        if(this.isEnabled){
            this.carousel.HandleMouseMovement();

            if(!this.carousel.initialPositionSet)
                this.carousel.InitialMovementOfView();

            this.carousel.Scroll();
            RefreshCarouselButtons();
        }
    }

    public void InitClickEvents(){
        this.carouselNextButton.onClick.AddListener(this.carousel.MoveOneAhead);
        this.carouselPrevButton.onClick.AddListener(this.carousel.MoveOneBack);
        UIClickSound.AddTo(this.carouselNextButton.gameObject);
        UIClickSound.AddTo(this.carouselPrevButton.gameObject);
    }

    private bool ListWorldFolders(){
        string worldName;

        if(!Directory.Exists(EnvironmentVariablesCentral.saveDir))
            return false;

        this.worldNames = Directory.GetDirectories(EnvironmentVariablesCentral.saveDir);

        
        foreach(string world in this.worldNames){
            worldName = GetDirectoryName(world);

            this.carousel.AddWorld(this.worldItem, worldName, Localization.Get("menu.select_world.description"));
        }

        SetPlayButtonFunctionality();

        if(this.worldNames.Length > 0)
            return true;
        return false;
    }

    private void SetPlayButtonFunctionality(){
        foreach(GameObject world in this.carousel.elements){
            string worldName = world.GetComponentInChildren<Text>().text;
            this.cacheButton = world.GetComponentInChildren<Button>();

            this.cacheButton.onClick.AddListener(() => StartGameSingleplayer(worldName));
            UIClickSound.AddTo(this.cacheButton.gameObject);
        }
    }
    
    private void StartGameSingleplayer(string world){
        CharacterFileHandler characterHandler = new CharacterFileHandler(world);

        World.SetWorldName(world);
        World.SetWorldSeed(0);
        World.SetToClient();

        if(!characterHandler.CharacterExists(Configurations.accountID)){
            characterHandler.Close();

            this.RequestMenuChange(MenuID.CHARACTER_CREATION);
            return;
        }

        CharacterSheet cs = characterHandler.LoadCharacterSheet(Configurations.accountID);
        PlayerAppearanceData.SetAppearance(cs.GetCharacterAppearance());
        PlayerAppearanceData.SetGender(cs.GetGender());

        characterHandler.Close();

        SceneManager.LoadScene("Blank");
    }

    private string GetDirectoryName(string path){
        string[] pathList = path.Split("\\");
        return pathList[pathList.Length-1];
    }

    private void RefreshCarouselButtons(){
        if(this.carousel.refreshControllers){
            this.carouselNextButton.interactable = !this.carousel.isNextDisabled;
            this.carouselPrevButton.interactable = !this.carousel.isPrevDisabled;
            
            this.carousel.ResetRefresh();          
        }
    }
}