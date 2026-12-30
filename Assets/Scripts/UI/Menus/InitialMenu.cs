using UnityEngine;
using TMPro;

/*
Client only. The Main Menu: the game's name over four bookmarks at the right side, in front of the stage of the biome the player last left a world in, with
the character they played (see LastSession and Game Details/Main_Menu.md). Before the first world it's the Plains, with nobody there.
	Everything is built in code. The scene only has its empty canvas. It's built when it opens, and again if the UI theme or the language changed since
*/
public class InitialMenu : Menu{
	// Materials the character is painted with, the same as in Character Creation
	public Material characterMaskMat;
	public Material faceMat;

	// The design is as tall as a 1080p screen, and stays at its right edge. Its x goes from its left side to the edge of the screen
	private static readonly Vector2 DESIGN_SIZE = new Vector2(700f, 1080f);
	private static readonly Vector2 OPTION_SIZE = new Vector2(560f, 92f);
	private static readonly float OPTION_OVERFLOW = 90f; // Part of the bookmarks past the edge of the screen, shown when they slide out
	private static readonly float OPTIONS_TOP = 412f;
	private static readonly float OPTION_SPACING = 118f;

	// The name of the game isn't translated
	private static readonly string[] TITLE = new string[]{"Draconic", "Revolution"};
	private static readonly float TITLE_FONT_SIZE = 138f;
	private static readonly float TITLE_TOP = 150f;
	private static readonly float TITLE_LINE = 110f; // From the top of a line to the next
	private static readonly float TITLE_WIDTH = 600f;
	private static readonly float TITLE_MARGIN = 56f; // To the edge of the screen
	private static readonly float TITLE_SHADOW = 10f; // How far under the title its shadow is

	// The title is over the stage and not over the UI, so its colors are the same in every theme. They must be readable over snow and in the dark
	private static readonly Color32 TITLE_COLOR = new Color32(0xF0, 0xE6, 0xDB, 0xFF);
	private static readonly Color32 TITLE_OUTLINE = new Color32(0x0C, 0x0B, 0x10, 0xFF);
	private static readonly float TITLE_OUTLINE_WIDTH = 0.234f;

	// Direction the character faces, the same as in Character Creation
	private static readonly Quaternion FACING = Quaternion.Euler(0f, 195f, 0f);

	private RectTransform canvasRect;
	private RectTransform design; // null until it's built
	private string builtLook = ""; // Theme and language it was built with
	private float fittedHeight = 0f;
	private Material titleMaterial;
	private MainMenuBookmark firstOption;

	private bool loadedSession = false;
	private LastSession session; // null before the first world
	private GameObject actor; // null until it's shown, or without a session
	private CharacterBuilderMenu character;


	public override void Enable(){
		base.Enable();
		Build();
		FitToCanvas();
		ShowCharacter();
		this.firstOption.Select();
	}

	// Also called when the scene starts, before anything is built
	public override void Disable(){
		if(this.actor != null)
			this.actor.SetActive(false);

		base.Disable();
	}

	// The stage of the last biome. MenuManager asks for it before the menu opens
	public override string GetStage(){
		LastSession last = GetSession();

		return MenuStageLoader.GetBiomeStage(last != null ? last.biome : "");
	}

	void LateUpdate(){
		if(this.design != null)
			FitToCanvas();
	}

	void OnDestroy(){
		if(this.titleMaterial != null)
			Destroy(this.titleMaterial);
	}

	private void OpenWorldSelectMenu(){
		RequestMenuChange(MenuID.SELECT_WORLD);
	}

	private void OpenMultiplayerMenu(){
		RequestMenuChange(MenuID.MULTIPLAYER);
	}

	private void OpenOptionsMenu(){
		RequestMenuChange(MenuID.OPTIONS);
	}

	private void ExitGame(){
		#if UNITY_EDITOR
			UnityEditor.EditorApplication.isPlaying = false;
		#else
			Application.Quit();
		#endif
	}

	// Worlds are left into a new Menu scene, so it's read once
	private LastSession GetSession(){
		if(!this.loadedSession){
			this.session = LastSession.Load();
			this.loadedSession = true;
		}

		return this.session;
	}

	/*
	=========================================================================
	The UI
	*/

	private void Build(){
		string look = UITheme.GetCurrent() + "/" + Localization.CurrentCode();
		MainMenuBookmark[] options;

		if(this.design != null && this.builtLook == look)
			return;

		if(this.design != null){
			// Destroyed at the end of the frame, so it's hidden until then
			this.design.gameObject.SetActive(false);
			Destroy(this.design.gameObject);
		}

		this.builtLook = look;
		this.fittedHeight = 0f;
		this.canvasRect = (RectTransform)this.mainObject.transform;
		this.design = JournalArt.CreateRect(this.canvasRect, "MainMenu");
		this.design.anchorMin = new Vector2(1f, 0.5f);
		this.design.anchorMax = new Vector2(1f, 0.5f);
		this.design.pivot = new Vector2(1f, 0.5f);
		this.design.anchoredPosition = Vector2.zero;
		this.design.sizeDelta = DESIGN_SIZE;

		BuildTitle();

		// The names of the objects also choose their click sounds (UI_SOUNDS.json)
		options = new MainMenuBookmark[]{
			MainMenuBookmark.Create(this.design, "SingleButton", Localization.Get("menu.main.singleplayer"), GetOptionX(), GetOptionY(0), OPTION_SIZE.x, OPTION_SIZE.y, OpenWorldSelectMenu),
			MainMenuBookmark.Create(this.design, "MultiButton", Localization.Get("menu.main.multiplayer"), GetOptionX(), GetOptionY(1), OPTION_SIZE.x, OPTION_SIZE.y, OpenMultiplayerMenu),
			MainMenuBookmark.Create(this.design, "OptionsButton", Localization.Get("menu.main.options"), GetOptionX(), GetOptionY(2), OPTION_SIZE.x, OPTION_SIZE.y, OpenOptionsMenu),
			MainMenuBookmark.Create(this.design, "ExitButton", Localization.Get("menu.main.exit"), GetOptionX(), GetOptionY(3), OPTION_SIZE.x, OPTION_SIZE.y, ExitGame)
		};

		for(int i=0; i < options.Length; i++)
			options[i].SetNeighbors(i > 0 ? options[i-1] : null, i < options.Length-1 ? options[i+1] : null);

		this.firstOption = options[0];
	}

	private static float GetOptionX(){return DESIGN_SIZE.x + OPTION_OVERFLOW - OPTION_SIZE.x;}
	private static float GetOptionY(int index){return OPTIONS_TOP + index * OPTION_SPACING;}

	private void BuildTitle(){
		if(this.titleMaterial == null){
			this.titleMaterial = new Material(GameFonts.Title().material);
			this.titleMaterial.name = "Main Menu Title";
			this.titleMaterial.SetFloat("_FaceDilate", TITLE_OUTLINE_WIDTH);
			this.titleMaterial.SetFloat("_OutlineWidth", TITLE_OUTLINE_WIDTH);
			this.titleMaterial.SetColor("_OutlineColor", TITLE_OUTLINE);
		}

		// Both shadows first, so they're under both lines
		for(int i=0; i < TITLE.Length; i++)
			CreateTitleLine("TitleShadow", i, TITLE_SHADOW, TITLE_OUTLINE);
		for(int i=0; i < TITLE.Length; i++)
			CreateTitleLine("Title", i, 0f, TITLE_COLOR);
	}

	private void CreateTitleLine(string objectName, int line, float offset, Color color){
		TextMeshProUGUI text = JournalArt.CreateText(this.design, objectName + line, DESIGN_SIZE.x - TITLE_MARGIN - TITLE_WIDTH, TITLE_TOP + line * TITLE_LINE + offset,
			TITLE_WIDTH, TITLE_FONT_SIZE, TITLE_FONT_SIZE, color, TextAlignmentOptions.Right, title:true);

		text.enableAutoSizing = false;
		text.overflowMode = TextOverflowModes.Overflow;
		text.fontSharedMaterial = this.titleMaterial;
		text.text = TITLE[line];
	}

	// Canvases are always 1920 units wide, so wide screens are less than 1080 units tall
	private void FitToCanvas(){
		float height = this.canvasRect.rect.height;
		float scale;

		if(height == this.fittedHeight)
			return;

		this.fittedHeight = height;
		scale = Mathf.Min(1f, height / DESIGN_SIZE.y);
		this.design.localScale = new Vector3(scale, scale, 1f);
	}

	/*
	=========================================================================
	The character
	*/

	private void ShowCharacter(){
		float natural, extra;

		if(GetSession() == null)
			return;

		if(this.actor == null){
			this.actor = new GameObject("LastCharacter");
			this.actor.transform.rotation = FACING;
			this.actor.AddComponent<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
			this.actor.transform.position = this.manager.GetStageHandler().GetActorPosition();
			BuildCharacter();

			// In a cave it's as dark as the blocks around it
			this.manager.GetStageHandler().GetActorLight(out natural, out extra);
			this.actor.AddComponent<EntityVoxelLight>().SetFixedLight(natural, extra);
			return;
		}

		this.actor.transform.position = this.manager.GetStageHandler().GetActorPosition();
		this.actor.SetActive(true);
		this.character.StartIdleAnimation();
	}

	private void BuildCharacter(){
		CharacterLook look = GetSession().GetLook();

		this.character = new CharacterBuilderMenu(this.actor, AnimationLoader.GetController("BASE_Character"), Race.HUMAN, this.characterMaskMat, this.faceMat, isMale:true);

		// Colors first, as models take them when they're put on
		this.character.SetSkinColor(GetSession().GetSkin(look));

		foreach(ModelType type in CharacterLook.PARTS)
			this.character.SetPartColors(type, look.GetColor(type, 0), look.GetColor(type, 1));

		// The builder starts with the size of a human
		if(look.GetRace() != Race.HUMAN || !look.IsMale())
			this.character.ChangeRace(look.GetRace(), look.IsMale());

		foreach(ModelType type in CharacterLook.PARTS)
			this.character.Add(type, look.GetHandlerName(type));

		this.character.StartIdleAnimation();
	}
}
