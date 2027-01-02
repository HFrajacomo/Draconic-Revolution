using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using UnityEngine.UI;

/*
Client only. The Appearance step of character creation: the character stands on the menu's stage, beside a page of the journal
	This class keeps the name and the look the player chose and dresses the character with them. AppearancePage shows them on the page
*/
public class CharacterCreationMenu : CharacterCreationStep{
	[Header("Appearance")]
	public GameObject playerObject;
	[Tooltip("CharacterMask: colours every model's texture (R = skin, G = primary, B = secondary)")]
	[FormerlySerializedAs("prefabPlainMat")]
	public Material characterMaskMat;
	public Material faceMat;
	// Kept for the Dragonling parts, which don't exist for the current character models yet
	public Material dragonSkinMat;
	public Material dragonlingHornMat;

	private static readonly string[] COLOR_KEYS = new string[]{"character.appearance.primary_color", "character.appearance.secondary_color"};
	// Dragging over this side of the screen turns the character
	private static readonly Rect TURNING_AREA = new Rect(968f, -200f, 952f, 1480f);

	// Debug Character
	private static readonly string DEBUG_NAME = "a";
	private static readonly short DEBUG_POOLED_POINTS = 10;

	// What the player chose
	private string characterName = "";
	private CharacterLook look = new CharacterLook();

	// What is open on the page
	private ModelType part = ModelType.GENERAL;
	private int openColor = -1; // 0 = Primary, 1 = Secondary, -1 = none

	private AppearancePage page;
	private GameObject debugButton;
	private CharacterPictures pictures;

	// The character, and the race and gender it was last built for
	private CharacterBuilderMenu characterBuilder;
	private Race builtRace = Race.HUMAN;
	private bool builtIsMale = true;
	private Quaternion startRotation;


	void Awake(){
		this.startRotation = this.playerObject.transform.rotation;
		this.characterBuilder = new CharacterBuilderMenu(this.playerObject, AnimationLoader.GetController("BASE_Character"), Race.HUMAN, this.characterMaskMat, this.faceMat, isMale:true);
	}

	void OnDestroy(){
		if(this.page != null)
			this.page.Dispose();
	}

	public override string GetTitleKey(){return "character.step.appearance";}
	public override MenuID GetMenuID(){return MenuID.CHARACTER_CREATION;}
	protected override bool HasOpenBook(){return false;}
	protected override RectTransform GetMissingArea(){return this.page.GetNameArea();}

	public string GetName(){return this.characterName;}
	public CharacterLook GetLook(){return this.look;}
	public ModelType GetPart(){return this.part;}
	public int GetOpenColor(){return this.openColor;}

	public override string GetMissing(){
		return this.characterName.Trim().Length == 0 ? Localization.Get("character.missing.name") : null;
	}

	public override void Enable(){
		// The character stands on the menu's stage. It must be active before its models are loaded, or its animation doesn't start
		this.playerObject.transform.position = this.manager.GetStageHandler().GetActorPosition();
		this.playerObject.SetActive(true);
		DressCharacter();

		base.Enable();
	}

	public override void Disable(){
		CloseColor();

		if(this.pictures != null)
			this.pictures.Stop();

		this.playerObject.SetActive(false);
		base.Disable();
	}

	public override void ResetStep(){
		CloseColor();
		this.characterName = "";
		this.look.Reset();
		this.part = ModelType.GENERAL;
		this.playerObject.transform.rotation = this.startRotation;

		// The next character may look different, so its pictures would be taken again anyway
		if(this.pictures != null)
			Destroy(this.pictures.gameObject);

		this.pictures = null;
	}

	protected override void Save(){
		CharacterCreationData.SetName(this.characterName.Trim());
		this.look.Save();
	}

	// Leaves character creation
	public override void Back(){
		DeselectClickedButton();

		for(int i=0; i < GetStepCount(); i++)
			GetStep(i).ResetStep();

		CharacterCreationData.Reset();

		// Cancelling a creation forced by a multiplayer server must not make the next join send a sheet that was never created
		if(PlayerAppearanceData.GetPreloadFlag()){
			PlayerAppearanceData.SetPreloadFlag(false);
			RequestMenuChange(World.isClient ? MenuID.SELECT_WORLD : MenuID.MULTIPLAYER);
			return;
		}

		RequestMenuChange(MenuID.SELECT_WORLD);
	}

	// The name is on the General part
	protected override void ShowMissing(){
		CloseColor();
		this.part = ModelType.GENERAL;
		base.ShowMissing();
	}

	protected override void Build(){
		RectTransform turning;
		RotateAvatar rotation;

		if(this.page != null)
			this.page.Dispose();

		turning = JournalArt.CreateRect(this.shell.GetDesign(), "TurningArea", TURNING_AREA.x, TURNING_AREA.y, TURNING_AREA.width, TURNING_AREA.height);
		turning.gameObject.AddComponent<Image>().color = Color.clear; // Receives the drag
		rotation = turning.gameObject.AddComponent<RotateAvatar>();
		rotation.target = this.playerObject.transform;

		this.page = new AppearancePage(this, this.shell.CreateLeftPage());

		this.debugButton = CreationOption.Create(this.shell.GetDesign(), "DebugButton", CreationOptionStyle.TAB, 496f, 908f, 148f, 72f, CreateDebugCharacter)
			.AddLabel("Debug", 32f, TMPro.TextAlignmentOptions.Center).gameObject;
	}

	protected override void Refresh(){
		string view = this.part == ModelType.GENERAL ? "" : this.part.ToString().ToLowerInvariant();

		this.debugButton.SetActive(Configurations.DEBUG_MODE);
		this.manager.GetStageHandler().SetView(view, RaceManager.GetSettings(this.look.GetRace()).scaling.y);
		this.page.Refresh();

		if(this.pictures == null){
			// Only created for a part that has pictures
			if(this.part == ModelType.GENERAL)
				return;

			this.pictures = CharacterPictures.Create(this.look, this.playerObject.transform.position, this.startRotation, this.characterMaskMat, this.faceMat);
		}

		this.page.ShowPictures(this.pictures);
	}


	/*
	=========================================================================
	What the page calls
	*/

	public void SetName(string newName){
		this.characterName = newName;
		Changed();
	}

	public void OpenPart(ModelType newPart){
		if(this.part == newPart && this.openColor < 0)
			return;

		CloseColor();
		this.part = newPart;
		Changed();
	}

	public void SetRace(Race race){
		if(this.look.GetRace() == race)
			return;

		this.look.SetRace(race);
		DressCharacter();

		// Undead can't have every religion
		FindStep<CharacterCreationReligionMenu>().OnRaceChanged(race);

		Changed();
	}

	public void SetGender(bool isMale){
		if(this.look.IsMale() == isMale)
			return;

		this.look.SetGender(isMale);
		DressCharacter();
		Changed();
	}

	public void SetSkin(int preset, float tone){
		this.look.SetSkin(preset, tone);
		this.characterBuilder.SetSkinColor(this.look.GetSkin());
		Changed();
	}

	// The clothes of a skill are only for characters who have it, as their Main or Secondary one
	public bool IsLocked(ModelInfo model){
		return model.skill != null && !FindStep<CharacterCreationStatusMenu>().HasSkill((SkillType)model.skill);
	}

	public void SetModel(ModelInfo model){
		if(IsLocked(model)){
			Changed();
			this.shell.ShowMessage(Localization.Format("character.appearance.locked", SkillUI.GetName((SkillType)model.skill)));
			return;
		}

		if(this.look.GetModel(model.type) == model.name)
			return;

		this.look.SetModel(model.type, model.name);
		PutOn(model.type);
		this.characterBuilder.StartIdleAnimation();
		Changed();
	}

	/*
	Called by the Skills step when its skills change: takes off the clothes of a skill the character doesn't have anymore, and returns that skill
		null if nothing was taken off. The character itself is dressed again when this step is opened
	*/
	public SkillType? OnSkillsChanged(){
		SkillType? lost = null;

		foreach(ModelType type in CharacterLook.PARTS){
			ModelInfo model = this.look.GetModelInfo(type);

			if(!IsLocked(model))
				continue;

			lost = model.skill;
			this.look.TakeOff(type);
		}

		// The look was given to CharacterCreationData when this step was left
		if(lost != null)
			Save();

		return lost;
	}

	// Opens the picker of a color of the open part, or closes it if it's the open one
	public void ToggleColor(int index){
		ModelType type = this.part;
		bool wasOpen = this.openColor == index;

		CloseColor();

		if(!wasOpen){
			this.page.GetPicker().Open(COLOR_KEYS[index], this.look.GetColor(type, index), color => SetColor(type, index, color), OnColorClosed);
			this.openColor = index;
		}

		Changed();
	}

	private void SetColor(ModelType type, int index, Color color){
		this.look.SetColor(type, index, color);
		ApplyColors(type);
		MarkDirty();
	}

	// Keeps the color being picked
	private void CloseColor(){
		if(this.page != null)
			this.page.GetPicker().Close();
	}

	private void OnColorClosed(){
		this.openColor = -1;
		MarkDirty();
	}


	/*
	=========================================================================
	The character
	*/

	private void DressCharacter(){
		// Colors first, as models take them when they're put on
		this.characterBuilder.SetSkinColor(this.look.GetSkin());

		foreach(ModelType type in CharacterLook.PARTS)
			ApplyColors(type);

		if(this.builtRace != this.look.GetRace() || this.builtIsMale != this.look.IsMale()){
			Quaternion rotation = this.playerObject.transform.rotation;

			// Every race uses the human parts until its own parts exist. The new armature takes the direction the character starts with
			this.builtRace = this.look.GetRace();
			this.builtIsMale = this.look.IsMale();
			this.playerObject.transform.rotation = this.startRotation;
			this.characterBuilder.ChangeRace(this.builtRace, this.builtIsMale);
			this.playerObject.transform.rotation = rotation;
		}

		foreach(ModelType type in CharacterLook.PARTS)
			PutOn(type);

		this.characterBuilder.StartIdleAnimation();
	}

	private void PutOn(ModelType type){
		this.characterBuilder.Add(type, this.look.GetHandlerName(type)).name = type.ToString();
	}

	private void ApplyColors(ModelType type){
		this.characterBuilder.SetPartColors(type, this.look.GetColor(type, 0), this.look.GetColor(type, 1));
	}

	/*
	Debug Mode only: instantly creates a default character and joins the world without going through the Character Creation menus
	Human Male named "a" with the default model, Alchemy and Artificing as skills, all pooled points in Strength, No Religion and Lawful Good
	*/
	private void CreateDebugCharacter(){
		if(!Configurations.DEBUG_MODE)
			return;

		DeselectClickedButton();
		CharacterCreationData.Reset();

		// Appearance
		CharacterCreationData.SetName(DEBUG_NAME);
		new CharacterLook().Save();

		// Attributes and Skills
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
