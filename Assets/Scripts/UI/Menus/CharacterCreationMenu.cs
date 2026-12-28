using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

using Random = UnityEngine.Random;
using Object = System.Object;

public class CharacterCreationMenu : Menu{
    [Header("Menu")]
    public CharacterCreationStatusMenu statusMenu;
    public CharacterCreationReligionMenu religionMenu;

    [Header("Text Color")]
    public Color notSelectedColor = new Color(.87f, .87f, .87f);
    public Color selectedColor = new Color(.32f, .72f, .91f);

    [Header("UI Elements")]
    public GameObject appearanceDiv;
    public GameObject playerObject;
    public GameObject generalTab;

    [Header("Buttons")]
    public Button generalButton;
    public Button clothesButton;
    public Button legsButton;
    public Button bootsButton;
    public Button hatsButton;
    public Button hairButton;
    public Button faceButton;

    [Header("Input Field")]
    public InputField nameInput;

    [Header("ScrollView")]
    public ScrollRect itemsView;
    public Scrollbar itemsScrollBar;
    public GameObject scrollViewContent;
    public Image viewScrollbar;
    public GameObject slidingArea;

    [Header("Material")]
    public Material borderPulseMaterial;
    public float BORDER_SIZE = .01f;
    public float HORIZONTAL_ADJUSTMENT = 1f;

    [Header("Prefab")]
    public GameObject itemButtonPrefab;

    [Header("Color Picking")]
    public ColorPickerPreview primaryColorPicker;
    public ColorPickerPreview secondaryColorPicker;
    public ColorPickerLerp skinColorPicker;
    public GameObject colorPickerDiv;
    public GameObject skinColorMenu;
    private Color skinColor;
    private Color clothesColor1;
    private Color clothesColor2;
    private Color legsColor1;
    private Color legsColor2;
    private Color hatsColor1;
    private Color hatsColor2;
    private Color bootsColor1;
    private Color bootsColor2;
    private Color hairColor1;
    private Color hairColor2;
    private Color faceColor1;
    private Color faceColor2;

    [Header("Materials")]
    [Tooltip("CharacterMask: colours every model's texture (R = skin, G = primary, B = secondary)")]
    [FormerlySerializedAs("prefabPlainMat")]
    public Material characterMaskMat;
    // Kept for the Dragonling parts, which don't exist for the current character models yet
    public Material dragonSkinMat;
    public Material faceMat;
    public Material dragonlingHornMat;

    [Header("Default Options")]
    public Button defaultGender;
    public Button defaultRace;
    public Button defaultPreset;

    [Header("General Buttons")]
    public Button humanRace;
    public Button elfRace;
    public Button dwarfRace;
    public Button orcRace;
    public Button halflingRace;
    public Button dragonlingRace;
    public Button undeadRace;

    public Button maleGender;
    public Button femaleGender;

    public Button preset1;
    public Button preset2;
    public Button preset3;

    [Header("Debug")]
    // Only shown when the "Debug Mode" Admin option is enabled
    public Button debugButton;

    private CharacterBuilderMenu characterBuilder;
    private bool INIT = false;
    private bool ENABLED = false;

    // Items List
    private List<GameObject> clothesItems = new List<GameObject>();
    private List<GameObject> legsItems = new List<GameObject>();
    private List<GameObject> bootsItems = new List<GameObject>();
    private List<GameObject> hatsItems = new List<GameObject>();
    private List<GameObject> hairItems = new List<GameObject>();
    private List<GameObject> faceItems = new List<GameObject>();

    // Selected Items
    private ModelType selectedDiv;
    private string selectedClothes;
    private string selectedLeg;
    private string selectedBoot;
    private string selectedHat;
    private string selectedHair;
    private string selectedFace;
    private GameObject selectedClothesObj;
    private GameObject selectedLegObj;
    private GameObject selectedBootObj;
    private GameObject selectedHatObj;
    private GameObject selectedHairObj;
    private GameObject selectedFaceObj;
    private GameObject selectedModel;

    // Selected in General
    private Race race;
    private bool selectedGenderIsMale = true;
    private bool genderUsedToLoadingItems;
    private Button selectedRaceItem;
    private Button selectedGenderItem;
    private Button selectedPresetItem;
    private Gradient skinColorGradient;

    // Name to code Dictionary
    private Dictionary<string, int> clothesDict = new Dictionary<string, int>();
    private Dictionary<string, int> legsDict = new Dictionary<string, int>();
    private Dictionary<string, int> bootsDict = new Dictionary<string, int>();
    private Dictionary<string, int> hatsDict = new Dictionary<string, int>();
    private Dictionary<string, int> hairDict = new Dictionary<string, int>();
    private Dictionary<string, int> faceDict = new Dictionary<string, int>();

    // Default Model
    private static readonly string DEFAULT_CLOTHES = "<No Top>";
    private static readonly string DEFAULT_HAT = "<No Hat>";
    private static readonly string DEFAULT_LEGS = "<No Pants>";
    private static readonly string DEFAULT_BOOTS = "<No Boots>";
    private static readonly string DEFAULT_FACE = "Gentle Face";
    private static readonly string DEFAULT_HAIR = "<No Hair>";

    // Debug Character
    private static readonly string DEBUG_NAME = "a";
    private static readonly short DEBUG_POOLED_POINTS = 10;

    // Cache
    private GameObject cachedObject;
    private RectTransform cachedRect;
    private Text cachedText;
    private EventTrigger cachedEventTrigger;

    public override void Disable(){
        DeselectClickedButton();
        // Keeps the color being picked
        this.primaryColorPicker.ResetPreview();
        this.playerObject.SetActive(false);
        this.mainObject.SetActive(false);
    }

    public override void Enable(){
        this.mainObject.SetActive(true);
        this.debugButton.gameObject.SetActive(Configurations.DEBUG_MODE);

        // The character stands on the menu's stage. It must be active before its models are loaded, or its animation doesn't start
        this.playerObject.transform.position = this.manager.GetStageHandler().GetActorPosition();
        this.playerObject.SetActive(true);

        if(ENABLED){
            GameObject loadedModel;

            // Load General info
            this.nameInput.text = CharacterCreationData.GetName();
            SelectRace(IdentifyRace((Race)CharacterCreationData.GetRace()));
            SelectGender(IdentifyGender(CharacterCreationData.GetMale()));

            // Load Color Pallete
            this.clothesColor1 = CharacterCreationData.GetClothesColor1();
            this.clothesColor2 = CharacterCreationData.GetClothesColor2();
            this.legsColor1 = CharacterCreationData.GetLegsColor1();
            this.legsColor2 = CharacterCreationData.GetLegsColor2();
            this.hatsColor1 = CharacterCreationData.GetHatsColor1();
            this.hatsColor2 = CharacterCreationData.GetHatsColor2();
            this.bootsColor1 = CharacterCreationData.GetBootsColor1();
            this.bootsColor2 = CharacterCreationData.GetBootsColor2();
            this.faceColor1 = CharacterCreationData.GetFaceColor1();
            this.faceColor2 = CharacterCreationData.GetFaceColor2();
            this.hairColor1 = CharacterCreationData.GetHairColor1();
            this.hairColor2 = CharacterCreationData.GetHairColor2();


            // Load Models
            this.selectedDiv = ModelType.HEADGEAR;
            ToggleDiv(GetButton(this.selectedDiv));
            loadedModel = LoadModelByCode(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv));
            SelectItem(ModelHandler.GetModelName(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv)), loadedModel);

            this.selectedDiv = ModelType.FOOTGEAR;
            ToggleDiv(GetButton(this.selectedDiv));
            loadedModel = LoadModelByCode(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv));
            SelectItem(ModelHandler.GetModelName(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv)), loadedModel);

            this.selectedDiv = ModelType.LEGS;
            ToggleDiv(GetButton(this.selectedDiv));
            loadedModel = LoadModelByCode(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv));
            SelectItem(ModelHandler.GetModelName(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv)), loadedModel);

            this.selectedDiv = ModelType.CLOTHES;
            ToggleDiv(GetButton(this.selectedDiv));
            loadedModel = LoadModelByCode(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv));
            SelectItem(ModelHandler.GetModelName(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv)), loadedModel);

            this.selectedDiv = ModelType.FACE;
            ToggleDiv(GetButton(this.selectedDiv));
            loadedModel = LoadModelByCode(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv));
            SelectItem(ModelHandler.GetModelName(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv)), loadedModel);

            this.selectedDiv = ModelType.HAIR;
            ToggleDiv(GetButton(this.selectedDiv));
            loadedModel = LoadModelByCode(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv));
            SelectItem(ModelHandler.GetModelName(this.selectedDiv, CharacterCreationData.GetBodyPart(this.selectedDiv)), loadedModel);            


            ToggleDiv(this.generalButton);
        }
        else{
            ResetColors(this.selectedGenderIsMale);
            LoadDefaultModel(isMale:this.selectedGenderIsMale);
            this.characterBuilder.StartIdleAnimation();
        }

        ENABLED = true;
    }

    void Awake(){
        Material mat = Instantiate(this.borderPulseMaterial);
        Material matField = Instantiate(this.borderPulseMaterial);

        mat.SetFloat("_BorderSize", this.BORDER_SIZE);
        mat.SetFloat("_HorizontalAdjustment", this.HORIZONTAL_ADJUSTMENT);

        appearanceDiv.GetComponentInChildren<Image>().material = mat;
        this.nameInput.GetComponent<Image>().material = matField;

        if(!INIT){
            this.characterBuilder = new CharacterBuilderMenu(this.playerObject, AnimationLoader.GetController("BASE_Character"), Race.HUMAN, this.characterMaskMat, this.faceMat, isMale:true);

            this.selectedGenderItem = this.defaultGender;
            this.selectedGenderItem.GetComponentInChildren<Text>().color = this.selectedColor;

            this.selectedRaceItem = this.defaultRace;
            this.selectedRaceItem.GetComponentInChildren<Text>().color = this.selectedColor;

            this.selectedPresetItem = this.defaultPreset;
            this.selectedPresetItem.GetComponentInChildren<Text>().color = this.selectedColor;

            this.skinColorGradient = RaceManager.GetSettings(Race.HUMAN).gradient1;
            this.skinColor = this.skinColorGradient.color2;
        }
        else{
            this.nameInput.text = CharacterCreationData.GetName();

            this.selectedGenderItem = IdentifyGender(CharacterCreationData.GetMale());
            this.selectedGenderItem.GetComponentInChildren<Text>().color = this.selectedColor;

            this.selectedRaceItem = IdentifyRace((Race)CharacterCreationData.GetRace());
            this.selectedRaceItem.GetComponentInChildren<Text>().color = this.selectedColor;

            this.selectedPresetItem = IdentifySkinPreset(CharacterCreationData.GetSkinPreset());
            this.selectedPresetItem.GetComponentInChildren<Text>().color = this.selectedColor;
        }

        ToggleDiv(this.generalButton);
    }

    public void Reset(){
        this.ENABLED = false;
        this.INIT = false;

        this.nameInput.text = "";
        this.selectedGenderIsMale = true;
        SetRace("Human");

        this.selectedGenderItem.GetComponentInChildren<Text>().color = this.notSelectedColor;
        this.selectedGenderItem = this.defaultGender;
        this.selectedGenderItem.GetComponentInChildren<Text>().color = this.selectedColor;

        this.selectedRaceItem.GetComponentInChildren<Text>().color = this.notSelectedColor;
        this.selectedRaceItem = this.defaultRace;
        this.selectedRaceItem.GetComponentInChildren<Text>().color = this.selectedColor;

        this.selectedPresetItem.GetComponentInChildren<Text>().color = this.notSelectedColor;
        this.selectedPresetItem = this.defaultPreset;
        this.selectedPresetItem.GetComponentInChildren<Text>().color = this.selectedColor;

        this.skinColorGradient = RaceManager.GetSettings(Race.HUMAN).gradient1;
        this.skinColor = this.skinColorGradient.color2;
        this.skinColorPicker.SetValue(1f);
        SelectSkinPreset(this.defaultPreset);

        LoadDefaultModel(isReload:true);
        this.characterBuilder.ChangeRace(Race.HUMAN, true);
        UpdateColorInAllModel();
    }

    public void ToggleDiv(Button bt){
        if(bt.GetComponentInChildren<Text>().color == this.selectedColor)
            return;

        // Closes Color Picking menu if open
        this.primaryColorPicker.ResetPreview();

        ModelType selectedType = IdentifyType(bt);
        this.selectedDiv = selectedType;

        this.generalButton.GetComponentInChildren<Text>().color = this.notSelectedColor;
        this.clothesButton.GetComponentInChildren<Text>().color = this.notSelectedColor;
        this.legsButton.GetComponentInChildren<Text>().color = this.notSelectedColor;
        this.bootsButton.GetComponentInChildren<Text>().color = this.notSelectedColor;
        this.hatsButton.GetComponentInChildren<Text>().color = this.notSelectedColor;
        this.hairButton.GetComponentInChildren<Text>().color = this.notSelectedColor;
        this.faceButton.GetComponentInChildren<Text>().color = this.notSelectedColor;

        bt.GetComponentInChildren<Text>().color = this.selectedColor;

        // Deletes previous items
        foreach(Transform children in scrollViewContent.transform){
            children.gameObject.SetActive(false);
        }

        // Adds new items
        if(bt != this.generalButton){
            this.generalTab.SetActive(false);
            this.scrollViewContent.SetActive(true);
            this.slidingArea.SetActive(true);
            this.viewScrollbar.enabled = true;
            this.itemsScrollBar.value = 1;
            this.skinColorMenu.SetActive(false);

            // If it's a first load
            if(IdentifyListOfItems(bt).Count == 0){
                PopulateItemList(bt);
            }
            // If Gender has been changed -> Reload items list
            else if(this.genderUsedToLoadingItems != this.selectedGenderItem){
                for(int i = this.clothesItems.Count-1; i >= 0; i--){
                    GameObject.DestroyImmediate(this.clothesItems[i]);
                }
            }
            // If it's a div change on the same gender -> reactivate relevant items
            else{
                foreach(GameObject go in IdentifyListOfItems(bt)){
                    go.SetActive(true);
                }
            }

            this.colorPickerDiv.SetActive(false);

            // If the models are still null - a.k.a was run on Start()
            if(this.selectedFace != null){ // This should be the last Div loaded in LoadDefaultModel
                ShowColorPickers();
            }
        }
        else{
            this.scrollViewContent.SetActive(false);
            this.viewScrollbar.enabled = false;
            this.generalTab.SetActive(true);
            this.slidingArea.SetActive(false);
            this.skinColorMenu.SetActive(true);

            this.primaryColorPicker.gameObject.SetActive(false);
            this.secondaryColorPicker.gameObject.SetActive(false);
        }
    }

    public void ClickItem(GameObject go, string handlerReferenceName){
        SelectItem(go);
        LoadModel(handlerReferenceName);
    }

    private void PopulateItemList(Button bt){
        List<GameObject> referenceList = IdentifyListOfItems(bt);
        Dictionary<string, int> referenceDict = IdentifyDict(bt);
        ModelType selectedType = IdentifyType(bt);
        int counter = 0;

        this.genderUsedToLoadingItems = this.selectedGenderItem;

        foreach(ModelInfo mi in ModelHandler.GetAllModelInfoList(selectedType, filterByGender:true, gender:IdentifyGender())){
            this.cachedObject = GameObject.Instantiate(this.itemButtonPrefab);
            this.cachedObject.transform.SetParent(this.scrollViewContent.transform);
            this.cachedObject.transform.localScale = Vector3.one;
            this.cachedObject.transform.position = Vector3.zero;
            this.cachedObject.name = mi.name;

            this.cachedRect = this.cachedObject.transform as RectTransform;
            this.cachedRect.anchoredPosition3D = Vector3.zero;

            // The button's GameObject keeps the model's name (its ID); its label shows the name in the player's language
            SetItemLabel(this.cachedObject.GetComponentInChildren<Text>(), mi);
            referenceDict.Add(mi.GetHandlerName(), counter);
            referenceList.Add(this.cachedObject);

            this.cachedObject.GetComponent<Button>().onClick.AddListener(() => ClickItem(referenceList[referenceDict[mi.GetHandlerName()]], mi.GetHandlerName()));
            UIClickSound.AddTo(this.cachedObject);
            counter++;
        }
    }

    private void LoadDefaultModel(bool isMale=true, bool isReload=false){
        string suffix;
        GameObject loadedModel;

        if(isReload){
            this.characterBuilder.ChangeArmature();
        }

        if(isMale)
            suffix = "/M";
        else
            suffix = "/F";

        this.selectedDiv = ModelType.HEADGEAR;
        ToggleDiv(GetButton(this.selectedDiv));
        loadedModel = LoadModel(DEFAULT_HAT + suffix);
        SelectItem(DEFAULT_HAT, loadedModel);

        this.selectedDiv = ModelType.LEGS;
        ToggleDiv(GetButton(this.selectedDiv));
        loadedModel = LoadModel(DEFAULT_LEGS + suffix);
        SelectItem(DEFAULT_LEGS, loadedModel);

        this.selectedDiv = ModelType.FOOTGEAR;
        ToggleDiv(GetButton(this.selectedDiv));
        loadedModel = LoadModel(DEFAULT_BOOTS + suffix);
        SelectItem(DEFAULT_BOOTS, loadedModel);

        this.selectedDiv = ModelType.CLOTHES;
        ToggleDiv(GetButton(this.selectedDiv));
        loadedModel = LoadModel(DEFAULT_CLOTHES + suffix);
        SelectItem(DEFAULT_CLOTHES, loadedModel);

        this.selectedDiv = ModelType.HAIR;
        ToggleDiv(GetButton(this.selectedDiv));
        loadedModel = LoadModel(DEFAULT_HAIR + suffix);
        SelectItem(DEFAULT_HAIR, loadedModel);

        this.selectedDiv = ModelType.FACE;
        ToggleDiv(GetButton(this.selectedDiv));
        loadedModel = LoadModel(DEFAULT_FACE + suffix);
        SelectItem(DEFAULT_FACE, loadedModel);

        this.selectedDiv = ModelType.GENERAL;
        ToggleDiv(GetButton(this.selectedDiv));
    }

    private GameObject LoadModel(string name){
        ApplyColorToPart(this.selectedDiv);

        GameObject go = this.characterBuilder.Add(this.selectedDiv, name);
        go.name = GenerateGoName();

        ShowColorPickers();

        return go;
    }

    // A code saved earlier that no longer exists falls back to the slot's default
    private GameObject LoadModelByCode(ModelType type, ushort code){
        code = ModelHandler.ValidateCode(type, code, this.selectedGenderIsMale);
        ApplyColorToPart(type);

        GameObject go = this.characterBuilder.Add(type, AddGenderString(ModelHandler.GetModelName(type, code)));
        go.name = GenerateGoName();

        ShowColorPickers();

        return go;
    }

    private void DestroyAllItems(){
        this.selectedClothesObj = null;
        this.selectedLegObj = null;
        this.selectedHatObj = null;
        this.selectedBootObj = null;
        this.selectedFaceObj = null;
        this.selectedHairObj = null;

        this.selectedClothes = null;
        this.selectedLeg = null;
        this.selectedBoot = null;
        this.selectedHat = null;
        this.selectedFace = null;
        this.selectedHair = null;


        for(int i = this.clothesItems.Count-1; i >= 0; i--){
            GameObject.DestroyImmediate(this.clothesItems[i]);
            this.clothesItems.RemoveAt(i);
        }
        for(int i = this.legsItems.Count-1; i >= 0; i--){
            GameObject.DestroyImmediate(this.legsItems[i]);
            this.legsItems.RemoveAt(i);
        }
        for(int i = this.hatsItems.Count-1; i >= 0; i--){
            GameObject.DestroyImmediate(this.hatsItems[i]);
            this.hatsItems.RemoveAt(i);
        }
        for(int i = this.bootsItems.Count-1; i >= 0; i--){
            GameObject.DestroyImmediate(this.bootsItems[i]);
            this.bootsItems.RemoveAt(i);
        }
        for(int i = this.faceItems.Count-1; i >= 0; i--){
            GameObject.DestroyImmediate(this.faceItems[i]);
            this.faceItems.RemoveAt(i);
        }
        for(int i = this.hairItems.Count-1; i >= 0; i--){
            GameObject.DestroyImmediate(this.hairItems[i]);
            this.hairItems.RemoveAt(i);
        }

        this.clothesDict.Clear();
        this.legsDict.Clear();
        this.hatsDict.Clear();
        this.bootsDict.Clear();
        this.faceDict.Clear();
        this.hairDict.Clear();
    }

    private Button GetButton(ModelType type){
        switch(type){
            case ModelType.CLOTHES:
                return clothesButton;
            case ModelType.LEGS:
                return legsButton;
            case ModelType.HEADGEAR:
                return hatsButton;
            case ModelType.FOOTGEAR:
                return bootsButton;
            case ModelType.HAIR:
                return hairButton;
            case ModelType.GENERAL:
                return generalButton;
            case ModelType.FACE:
                return faceButton;
            default:
                return generalButton;
        }
    }

    private GameObject FetchItemByName(string name){
        foreach(Transform t in this.scrollViewContent.GetComponentsInChildren<Transform>()){
            if(t.name == name){
                return t.gameObject;
            }
        }

        return null;
    }

    private void SelectItem(string name, GameObject go){
        if(this.selectedDiv == ModelType.CLOTHES){
            if(this.selectedClothes != null){
                this.cachedText = this.selectedClothesObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = FetchItemByName(name).GetComponentInChildren<Text>();
            this.selectedClothes = name;
            this.cachedText.color = this.selectedColor;
            this.selectedClothesObj = IdentifyItemGO(name);
            this.selectedModel = go;
        }
        else if(this.selectedDiv == ModelType.LEGS){
            if(this.selectedLeg != null){
                this.cachedText = this.selectedLegObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = FetchItemByName(name).GetComponentInChildren<Text>();
            this.selectedLeg = name;
            this.cachedText.color = this.selectedColor;
            this.selectedLegObj = IdentifyItemGO(name);
            this.selectedModel = go;
        }
        else if(this.selectedDiv == ModelType.FOOTGEAR){
            if(this.selectedBoot != null){
                this.cachedText = this.selectedBootObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = FetchItemByName(name).GetComponentInChildren<Text>();
            this.selectedBoot = name;
            this.cachedText.color = this.selectedColor;
            this.selectedBootObj = IdentifyItemGO(name);
            this.selectedModel = go;
        }
        else if(this.selectedDiv == ModelType.HEADGEAR){
            if(this.selectedHat != null){
                this.cachedText = this.selectedHatObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = FetchItemByName(name).GetComponentInChildren<Text>();
            this.selectedHat = name;
            this.cachedText.color = this.selectedColor;
            this.selectedHatObj = IdentifyItemGO(name);
            this.selectedModel = go;
        }
        else if(this.selectedDiv == ModelType.HAIR){
            if(this.selectedHair != null){
                this.cachedText = this.selectedHairObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = FetchItemByName(name).GetComponentInChildren<Text>();
            this.selectedHair = name;
            this.cachedText.color = this.selectedColor;
            this.selectedHairObj = IdentifyItemGO(name);
            this.selectedModel = go;
        }
        else if(this.selectedDiv == ModelType.FACE){
            if(this.selectedFace != null){
                this.cachedText = this.selectedFaceObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = FetchItemByName(name).GetComponentInChildren<Text>();
            this.selectedFace = name;
            this.cachedText.color = this.selectedColor;
            this.selectedFaceObj = IdentifyItemGO(name);
            this.selectedModel = go;
        }
    }

    private void SelectItem(GameObject go){
        if(this.selectedDiv == ModelType.CLOTHES){
            if(this.selectedClothes != null){
                this.cachedText = this.selectedClothesObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = go.GetComponentInChildren<Text>();
            this.selectedClothes = go.name;
            this.cachedText.color = this.selectedColor;
            this.selectedClothesObj = go;
            this.selectedModel = go;
        }
        else if(this.selectedDiv == ModelType.LEGS){
            if(this.selectedLeg != null){
                this.cachedText = this.selectedLegObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = go.GetComponentInChildren<Text>();
            this.selectedLeg = go.name;
            this.cachedText.color = this.selectedColor;
            this.selectedLegObj = go;
            this.selectedModel = go;
        }
        else if(this.selectedDiv == ModelType.FOOTGEAR){
            if(this.selectedBoot != null){
                this.cachedText = this.selectedBootObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = go.GetComponentInChildren<Text>();
            this.selectedBoot = go.name;
            this.cachedText.color = this.selectedColor;
            this.selectedBootObj = go;
            this.selectedModel = go;
        }
        else if(this.selectedDiv == ModelType.HEADGEAR){
            if(this.selectedHat != null){
                this.cachedText = this.selectedHatObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = go.GetComponentInChildren<Text>();
            this.selectedHat = go.name;
            this.cachedText.color = this.selectedColor;
            this.selectedHatObj = go;
            this.selectedModel = go;
        }
        else if(this.selectedDiv == ModelType.HAIR){
            if(this.selectedHair != null){
                this.cachedText = this.selectedHairObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = go.GetComponentInChildren<Text>();
            this.selectedHair = go.name;
            this.cachedText.color = this.selectedColor;
            this.selectedHairObj = go;
            this.selectedModel = go;
        }
        else if(this.selectedDiv == ModelType.FACE){
            if(this.selectedFace != null){
                this.cachedText = this.selectedFaceObj.GetComponentInChildren<Text>();
                this.cachedText.color = this.notSelectedColor;
            }

            this.cachedText = go.GetComponentInChildren<Text>();
            this.selectedFace = go.name;
            this.cachedText.color = this.selectedColor;
            this.selectedFaceObj = go;
            this.selectedModel = go;
        }
    }

    public void SelectGender(Button bt){
        if(this.selectedGenderItem == bt){
            return;
        }

        if(this.selectedGenderItem != null && bt != this.selectedGenderItem){
            this.selectedGenderItem.GetComponentInChildren<Text>().color = this.notSelectedColor;
        }

        this.selectedGenderItem = bt;

        this.cachedText = bt.GetComponentInChildren<Text>();

        this.cachedText.color = this.selectedColor;

        SetGender(ButtonId(bt));
        DestroyAllItems();
        
        PopulateItemList(this.clothesButton);
        PopulateItemList(this.legsButton);
        PopulateItemList(this.hatsButton);
        PopulateItemList(this.bootsButton);
        PopulateItemList(this.faceButton);
        PopulateItemList(this.hairButton);

        LoadDefaultModel(isMale:this.selectedGenderIsMale, isReload:true);
        this.characterBuilder.ChangeGender(this.race, this.selectedGenderIsMale);
        this.characterBuilder.SetSkinColor(this.skinColor);

        this.selectedDiv = ModelType.GENERAL;
        ToggleDiv(this.generalButton);
    }

    public void SelectRace(Button bt){
        if(this.selectedRaceItem == bt){
            return;
        }

        if(this.selectedRaceItem != null){
            this.selectedRaceItem.GetComponentInChildren<Text>().color = this.notSelectedColor;
        }
        
        this.selectedRaceItem = bt;
        this.cachedText = bt.GetComponentInChildren<Text>();

        this.cachedText.color = this.selectedColor;

        SetRace(ButtonId(bt));
        // Every race uses the human parts and plain skin until its own parts exist
        this.characterBuilder.ChangeRace(this.race, this.selectedGenderIsMale);
        
        SelectSkinPreset(this.defaultPreset);


        UpdateColorInAllModel();
    }

    public void SelectSkinPreset(Button bt){
        if(this.selectedPresetItem == bt && this.selectedPresetItem != this.defaultPreset)
            return;

        if(this.selectedPresetItem != null){
            this.selectedPresetItem.GetComponentInChildren<Text>().color = this.notSelectedColor;
        }

        this.selectedPresetItem = bt;
        this.cachedText = bt.GetComponentInChildren<Text>();

        this.cachedText.color = this.selectedColor;

        if(this.cachedText.text == "P1"){
            this.skinColorGradient = RaceManager.GetSettings(this.race).gradient1;
        }
        else if(this.cachedText.text == "P2"){
            this.skinColorGradient = RaceManager.GetSettings(this.race).gradient2;
        }
        else if(this.cachedText.text == "P3"){
            this.skinColorGradient = RaceManager.GetSettings(this.race).gradient3;
        }
        else{
            this.skinColorGradient = RaceManager.GetSettings(this.race).gradient1;            
        }

        this.skinColorPicker.ChangeGradient(this.skinColorGradient);
    }

    public void ChangeColor(Object[] arguments){
        Color c = (Color)arguments[0];
        ColorPickerPreview picker = (ColorPickerPreview)arguments[1];

        if(this.selectedDiv == ModelType.CLOTHES){
            if(picker == primaryColorPicker){
                this.clothesColor1 = c;
            }
            else if(picker == secondaryColorPicker){
                this.clothesColor2 = c;
            }
        }
        else if(this.selectedDiv == ModelType.LEGS){
            if(picker == primaryColorPicker){
                this.legsColor1 = c;
            }
            else if(picker == secondaryColorPicker){
                this.legsColor2 = c;
            }
        }
        else if(this.selectedDiv == ModelType.FOOTGEAR){
            if(picker == primaryColorPicker){
                this.bootsColor1 = c;
            }
            else if(picker == secondaryColorPicker){
                this.bootsColor2 = c;
            }
        }
        else if(this.selectedDiv == ModelType.HEADGEAR){
            if(picker == primaryColorPicker){
                this.hatsColor1 = c;
            }
            else if(picker == secondaryColorPicker){
                this.hatsColor2 = c;
            }
        }
        else if(this.selectedDiv == ModelType.FACE){
            if(picker == primaryColorPicker){
                this.faceColor1 = c;
            }
            else if(picker == secondaryColorPicker){
                this.faceColor2 = c;
            }
        }
        else if(this.selectedDiv == ModelType.HAIR){
            if(picker == primaryColorPicker){
                this.hairColor1 = c;
            }
            else if(picker == secondaryColorPicker){
                this.hairColor2 = c;
            }
        }
        else{
            return;
        }

        ApplyColorToPart(this.selectedDiv);
    }

    public void ChangeMainColor(object obj){
        Color color = (Color)obj;
        this.skinColor = color;

        UpdateColorInAllModel();
    }

    public Gradient GetSkinColorGradient(){return this.skinColorGradient;}

    public void OpenCharacterCreationDataMenu(){
        if(this.nameInput.text == "")
            return;

        CharacterCreationData.SetName(this.nameInput.text);
        CharacterCreationData.SetRace(this.race);
        CharacterCreationData.SetMale(this.selectedGenderIsMale);

        CharacterCreationData.SetBodyPart(ModelType.CLOTHES, ModelHandler.GetCode(ModelType.CLOTHES, IdentifySelectedName(ModelType.CLOTHES)));
        CharacterCreationData.SetBodyPart(ModelType.LEGS, ModelHandler.GetCode(ModelType.LEGS, IdentifySelectedName(ModelType.LEGS)));
        CharacterCreationData.SetBodyPart(ModelType.FOOTGEAR, ModelHandler.GetCode(ModelType.FOOTGEAR, IdentifySelectedName(ModelType.FOOTGEAR)));
        CharacterCreationData.SetBodyPart(ModelType.HEADGEAR, ModelHandler.GetCode(ModelType.HEADGEAR, IdentifySelectedName(ModelType.HEADGEAR)));
        CharacterCreationData.SetBodyPart(ModelType.FACE, ModelHandler.GetCode(ModelType.FACE, IdentifySelectedName(ModelType.FACE)));
        CharacterCreationData.SetBodyPart(ModelType.HAIR, ModelHandler.GetCode(ModelType.HAIR, IdentifySelectedName(ModelType.HAIR)));

        CharacterCreationData.SetRaceAttributes(this.race);

        SaveColorsToData();

        CharacterCreationData.SetSkinPreset(IdentifySkinPreset(this.selectedPresetItem));
        CharacterCreationData.SetSkin(this.skinColor);

        this.INIT = true;

        this.RequestMenuChange(MenuID.CHARACTER_CREATION_DATA);
    }

    public void LeaveCharacterCreation(){
        CharacterCreationData.Reset();
        Reset();
        this.statusMenu.Reset();
        this.religionMenu.Reset();

        // Cancelling a creation forced by a multiplayer server must not make the next join send a sheet that was never created
        if(PlayerAppearanceData.GetPreloadFlag()){
            PlayerAppearanceData.SetPreloadFlag(false);
            this.RequestMenuChange(World.isClient ? MenuID.SELECT_WORLD : MenuID.MULTIPLAYER);
            return;
        }

        this.RequestMenuChange(MenuID.SELECT_WORLD);
    }

    private void UpdateColorInAllModel(){
        this.characterBuilder.SetSkinColor(this.skinColor);

        ApplyColorToPart(ModelType.CLOTHES);
        ApplyColorToPart(ModelType.LEGS);
        ApplyColorToPart(ModelType.FOOTGEAR);
        ApplyColorToPart(ModelType.HEADGEAR);
        ApplyColorToPart(ModelType.FACE);
        ApplyColorToPart(ModelType.HAIR);
    }

    private ModelType IdentifyType(Button button){
        if(button == this.clothesButton)
            return ModelType.CLOTHES;
        if(button == this.legsButton)
            return ModelType.LEGS;
        if(button == this.bootsButton)
            return ModelType.FOOTGEAR;
        if(button == this.hatsButton)
            return ModelType.HEADGEAR;
        if(button == this.hairButton)
            return ModelType.HAIR;
        if(button == this.faceButton)
            return ModelType.FACE;
        return ModelType.CLOTHES;
    }

    private List<GameObject> IdentifyListOfItems(Button button){
        if(button == this.clothesButton)
            return this.clothesItems;
        if(button == this.legsButton)
            return this.legsItems;
        if(button == this.bootsButton)
            return this.bootsItems;
        if(button == this.hatsButton)
            return this.hatsItems;
        if(button == this.hairButton)
            return this.hairItems;
        if(button == this.faceButton)
            return this.faceItems;
        return this.clothesItems;        
    }

    private Dictionary<string, int> IdentifyDict(Button button){
        if(button == this.clothesButton)
            return this.clothesDict;
        if(button == this.legsButton)
            return this.legsDict;
        if(button == this.bootsButton)
            return this.bootsDict;
        if(button == this.hatsButton)
            return this.hatsDict;
        if(button == this.hairButton)
            return this.hairDict;
        if(button == this.faceButton)
            return this.faceDict;
        return this.clothesDict;          
    }

    private string IdentifySelectedName(ModelType type){
        string fullname = "";

        if(type == ModelType.CLOTHES)
            fullname = this.selectedClothes;
        else if(type == ModelType.LEGS)
            fullname = this.selectedLeg;
        else if(type == ModelType.FOOTGEAR)
            fullname = this.selectedBoot;
        else if(type == ModelType.HEADGEAR)
            fullname = this.selectedHat;
        else if(type == ModelType.FACE)
            fullname = this.selectedFace;
        else if(type == ModelType.HAIR)
            fullname = this.selectedHair;

        if(this.selectedGenderIsMale)
            return fullname + "/M";
        else
            return fullname + "/F";
    }

    private string AddGenderString(string name){
        if(this.selectedGenderIsMale)
            return name + "/M";
        return name + "/F";
    }

    // The item button of a model: it's named after the model, while its label is translated
    private GameObject IdentifyItemGO(string name){
        return FetchItemByName(name);
    }

    // The label follows the language, falling back to the model's English name when it has no translation
    private void SetItemLabel(Text label, ModelInfo mi){
        LocalizedText localized;

        label.text = mi.GetDisplayName();
        localized = label.GetComponent<LocalizedText>();

        if(localized == null)
            localized = label.gameObject.AddComponent<LocalizedText>();

        localized.SetKey(mi.GetLocalizationKey(), mi.name);
    }

    private char IdentifyGender(){
        if(this.selectedGenderIsMale)
            return 'M';
        return 'F';
    }

    private Button IdentifyGender(bool isMale){
        if(isMale)
            return this.maleGender;
        return this.femaleGender;
    }

    private Button IdentifyRace(Race r){
        switch(r){
            case Race.HUMAN:
                return this.humanRace;
            case Race.ELF:
                return this.elfRace;
            case Race.DWARF:
                return this.dwarfRace;
            case Race.ORC:
                return this.orcRace;
            case Race.HALFLING:
                return this.halflingRace;
            case Race.DRAGONLING:
                return this.dragonlingRace;
            case Race.UNDEAD:
                return this.undeadRace;
            default:
                return this.humanRace;
        }
    }

    private Button IdentifySkinPreset(byte b){
        if(b == 1)
            return this.preset1;
        if(b == 2)
            return this.preset2;
        return this.preset3;
    }

    private byte IdentifySkinPreset(Button b){
        if(b == this.preset1)
            return 1;
        if(b == this.preset2)
            return 2;
        return 3;
    }

    /*
    The race or gender a button stands for, from its GameObject name ("HumanButton" -> "Human", "MaleButton" -> "Male").
    Never from its label, which changes with the language
    */
    private string ButtonId(Button bt){
        string name = bt.gameObject.name.Trim();

        if(name.EndsWith("Button"))
            return name.Substring(0, name.Length - "Button".Length);

        return name;
    }

    private void SetGender(string text){
        if(text == "Male")
            this.selectedGenderIsMale = true;
        else
            this.selectedGenderIsMale = false;
    }

    private void SetRace(string text){
        switch(text){
            case "Human":
                this.race = Race.HUMAN;
                return;
            case "Elf":
                this.race = Race.ELF;
                return;
            case "Dwarf":
                this.race = Race.DWARF;
                return;
            case "Orc":
                this.race = Race.ORC;
                return;
            case "Halfling":
                this.race = Race.HALFLING;
                return;
            case "Dragonling":
                this.race = Race.DRAGONLING;
                return;
            case "Undead":
                this.race = Race.UNDEAD;
                return;
            default:
                this.race = Race.HUMAN;
                return;
        }
    }

    private Race IdentifyRace(string text){
        switch(text){
            case "Human":
                return Race.HUMAN;
            case "Elf":
                return Race.ELF;
            case "Dwarf":
                return Race.DWARF;
            case "Orc":
                return Race.ORC;
            case "Halfling":
                return Race.HALFLING;
            case "Dragonling":
                return Race.DRAGONLING;
            case "Undead":
                return Race.UNDEAD;
            default:
                return Race.HUMAN;
        }
    }

    private string GenerateGoName(){
        return Enum.GetName(typeof(ModelType), (byte)this.selectedDiv);
    }

    private Color GetPrimaryColor(ModelType type){
        switch(type){
            case ModelType.CLOTHES:
                return this.clothesColor1;
            case ModelType.LEGS:
                return this.legsColor1;
            case ModelType.FOOTGEAR:
                return this.bootsColor1;
            case ModelType.HEADGEAR:
                return this.hatsColor1;
            case ModelType.FACE:
                return this.faceColor1;
            case ModelType.HAIR:
                return this.hairColor1;
            default:
                return Color.black;
        }
    }

    private Color GetSecondaryColor(ModelType type){
        switch(type){
            case ModelType.CLOTHES:
                return this.clothesColor2;
            case ModelType.LEGS:
                return this.legsColor2;
            case ModelType.FOOTGEAR:
                return this.bootsColor2;
            case ModelType.HEADGEAR:
                return this.hatsColor2;
            case ModelType.FACE:
                return this.faceColor2;
            case ModelType.HAIR:
                return this.hairColor2;
            default:
                return Color.black;
        }
    }

    // Shows only the pickers the selected model's texture uses: G = primary, B = secondary (a face's primary is its eye colour)
    private void ShowColorPickers(){
        ModelInfo info;
        bool showPrimary = false;
        bool showSecondary = false;

        if(this.selectedDiv != ModelType.GENERAL && this.characterBuilder.TryGetPartInfo(this.selectedDiv, out info)){
            showPrimary = info.usesPrimary;
            showSecondary = info.usesSecondary;
        }

        this.primaryColorPicker.gameObject.SetActive(showPrimary);
        this.secondaryColorPicker.gameObject.SetActive(showSecondary);

        if(showPrimary)
            this.primaryColorPicker.SetDefiniteColor(GetPrimaryColor(this.selectedDiv));
        if(showSecondary)
            this.secondaryColorPicker.SetDefiniteColor(GetSecondaryColor(this.selectedDiv));
    }

    private void ApplyColorToPart(ModelType type){
        this.characterBuilder.SetPartColors(type, GetPrimaryColor(type), GetSecondaryColor(type));
    }

    private void ResetColors(bool isMale){
        this.skinColor = this.skinColorGradient.color2;
        SetDefaultColors();
        UpdateColorInAllModel();
    }

    private void SetDefaultColors(){
        this.clothesColor1 = new Color(.57f, .55f, .275f);
        this.clothesColor2 = new Color(.761f, .54f, .286f);
        this.legsColor1 = new Color(.447f, .49f, .37f);
        this.legsColor2 = new Color(.588f, .43f, .2f);
        this.bootsColor1 = new Color(.478f, .26f, .14f);
        this.bootsColor2 = new Color(.388f, .353f, .333f);
        this.hatsColor1 = new Color(.51f, .396f, .27f);
        this.hatsColor2 = new Color(.64f, .8f, .44f);
        this.hairColor1 = new Color(.54f, .37f, .2f);
        this.hairColor2 = new Color(.7f, .6f, .5f);
        this.faceColor1 = new Color(.7f, .42f, .114f);
        this.faceColor2 = new Color(.62f, .34f, .28f);
    }

    private void SaveColorsToData(){
        CharacterCreationData.SetClothesColor1(this.clothesColor1);
        CharacterCreationData.SetClothesColor2(this.clothesColor2);
        CharacterCreationData.SetLegsColor1(this.legsColor1);
        CharacterCreationData.SetLegsColor2(this.legsColor2);
        CharacterCreationData.SetHatsColor1(this.hatsColor1);
        CharacterCreationData.SetHatsColor2(this.hatsColor2);
        CharacterCreationData.SetBootsColor1(this.bootsColor1);
        CharacterCreationData.SetBootsColor2(this.bootsColor2);
        CharacterCreationData.SetFaceColor1(this.faceColor1);
        CharacterCreationData.SetFaceColor2(this.faceColor2);
        CharacterCreationData.SetHairColor1(this.hairColor1);
        CharacterCreationData.SetHairColor2(this.hairColor2);
    }

    /*
    Debug Mode only: instantly creates a default character and joins the world without going through the Character Creation menus
    Human Male named "a" with the default model, Alchemy and Artificing as skills, all pooled points in Strength, No Religion and Lawful Good
    */
    public void CreateDebugCharacter(){
        if(!Configurations.DEBUG_MODE)
            return;

        DeselectClickedButton();
        CharacterCreationData.Reset();

        // General
        CharacterCreationData.SetName(DEBUG_NAME);
        CharacterCreationData.SetRace(Race.HUMAN);
        CharacterCreationData.SetMale(true);

        // Appearance
        CharacterCreationData.SetBodyPart(ModelType.CLOTHES, ModelHandler.GetCode(ModelType.CLOTHES, DEFAULT_CLOTHES + "/M"));
        CharacterCreationData.SetBodyPart(ModelType.LEGS, ModelHandler.GetCode(ModelType.LEGS, DEFAULT_LEGS + "/M"));
        CharacterCreationData.SetBodyPart(ModelType.FOOTGEAR, ModelHandler.GetCode(ModelType.FOOTGEAR, DEFAULT_BOOTS + "/M"));
        CharacterCreationData.SetBodyPart(ModelType.HEADGEAR, ModelHandler.GetCode(ModelType.HEADGEAR, DEFAULT_HAT + "/M"));
        CharacterCreationData.SetBodyPart(ModelType.FACE, ModelHandler.GetCode(ModelType.FACE, DEFAULT_FACE + "/M"));
        CharacterCreationData.SetBodyPart(ModelType.HAIR, ModelHandler.GetCode(ModelType.HAIR, DEFAULT_HAIR + "/M"));

        SetDefaultColors();
        SaveColorsToData();
        CharacterCreationData.SetSkinPreset(IdentifySkinPreset(this.defaultPreset));
        CharacterCreationData.SetSkin(RaceManager.GetSettings(Race.HUMAN).gradient1.color2);

        // Attributes and Skills
        CharacterCreationData.SetRaceAttributes(Race.HUMAN);
        CharacterCreationData.SetPrimarySkill(SkillType.ALCHEMY);
        CharacterCreationData.SetSecondarySkill(SkillType.ARTIFICING);
        CharacterCreationData.SetSkillAttributes(SkillType.ALCHEMY, SkillType.ARTIFICING);
        CharacterCreationData.SetAttribute(AttributeName.STRENGTH, 2, DEBUG_POOLED_POINTS);
        CharacterCreationData.SetRemainingPoints("0/10");

        // Religion
        CharacterCreationData.SetReligion(Religion.NONE);
        CharacterCreationData.SetAlignment(Alignment.LAWFUL_GOOD);

        CharacterCreationData.CommitCharacter();

        // Keeps the created CharacterSheet, which InfoClient sends when preloading into a Multiplayer server
        CharacterCreationData.Reset();

        // World info was already set by SelectWorldMenu (Singleplayer) or by the server connection (Multiplayer)
        SceneManager.LoadScene("Blank");
    }
}