using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

/*
Client only. The Singleplayer menu: every world on the left page of the open book, the last played ones first, and the picked one on the right page, with its
picture, what is known about it (WorldInfo) and what can be done to it. See Game Details/Journal_Menus.md
*/
public class SelectWorldMenu : WorldMenu{
	// The list
	private static readonly float LIST_Y = 72f;
	private static readonly float LIST_HEIGHT = 528f; // 6 rows
	private static readonly float ROW_HEIGHT = 88f;
	private static readonly float ROW_MARGIN = 16f;
	private static readonly float BAR_SPACE = 24f; // What the rows lose when there is a scroll bar

	// The picked world
	private static readonly float LINE_HEIGHT = 46f;
	private static readonly float LINE_NAME_WIDTH = 170f;
	private static readonly float ACTIONS_Y = 618f; // Of Create New World too
	private static readonly float ACTIONS_HEIGHT = 64f;
	private static readonly float ACTION_SPACING = 8f;

	private static readonly string UNKNOWN = "..."; // While the files of a world are in use
	private static readonly float RETRY_TIME = 0.5f;

	private List<WorldInfo> worlds = new List<WorldInfo>();
	private WorldInfo picked; // null without worlds

	private RectTransform listArea;
	private GameObject list; // Built again whenever the menu opens
	private CreationOption[] rows;
	private TextMeshProUGUI[] rowNotes;

	private GameObject details;
	private GameObject noWorlds;
	private CreationOption playButton;
	private TextMeshProUGUI nameText;
	private TextMeshProUGUI characterText;
	private TextMeshProUGUI playedText;
	private TextMeshProUGUI sizeText;
	private TextMeshProUGUI seedText;

	private bool waiting = false; // The files of a world are in use
	private float retryTime = 0f;
	private bool entering = false; // The scene is about to change


	protected override string GetTitleKey(){return "menu.select_world.title";}
	protected override bool HasOpenBook(){return true;}

	protected override void Build(RectTransform page){
		RectTransform right = this.shell.CreateRightPage();

		// The list of the pages before these ones is gone with them
		this.list = null;
		this.listArea = JournalArt.CreateRect(page, "Worlds", 0f, LIST_Y, CreationArt.PAGE_WIDTH, LIST_HEIGHT);
		CreationOption.Create(page, "CreateWorldButton", CreationOptionStyle.TAB, 0f, ACTIONS_Y, CreationArt.PAGE_WIDTH, ACTIONS_HEIGHT, OpenCreateWorldMenu)
			.AddLabel(Localization.Get("menu.select_world.create_world"), 36f, TextAlignmentOptions.Center);

		BuildDetails(right);

		this.noWorlds = CreateParagraph(right, "NoWorlds", 0f, CreationArt.PAGE_HEIGHT, 38f, JournalArt.FADED, TextAlignmentOptions.Center).gameObject;
		this.noWorlds.GetComponent<TextMeshProUGUI>().text = Localization.Get("menu.select_world.no_worlds");

		this.shell.AddLeftButton("BackButton", "common.back", OpenInitialMenu);
		this.playButton = this.shell.AddRightButton("PlayButton", "menu.select_world.play", Play);
	}

	protected override void Refresh(){
		int index;

		this.worlds = WorldInfo.GetWorlds();
		index = Mathf.Max(0, this.worlds.FindIndex(world => world.name == worldName));

		BuildList(index);
		this.details.SetActive(this.worlds.Count > 0);
		this.playButton.gameObject.SetActive(this.worlds.Count > 0);
		this.noWorlds.SetActive(this.worlds.Count == 0);

		if(this.worlds.Count > 0)
			Pick(index);
		else{
			this.picked = null;
			SetWorldName(null);
		}

		ReadWorlds();
	}

	void Update(){
		if(this.waiting && this.mainObject.activeSelf && Time.unscaledTime >= this.retryTime)
			ReadWorlds();
	}

	void OnDestroy(){
		WorldImageLoader.Free();
	}


	/*
	=========================================================================
	The worlds
	*/

	private void Pick(int index){
		this.picked = this.worlds[index];
		SetWorldName(this.picked.name);
		this.shell.HideMessage();

		for(int i=0; i < this.rows.Length; i++){
			this.rows[i].SetStyle(i == index ? CreationOptionStyle.BUTTON : CreationOptionStyle.ROW);
			this.rowNotes[i].color = i == index ? JournalArt.LIGHT_TEXT : JournalArt.LABEL;
		}

		this.nameText.text = this.picked.name;
		ShowPicture(this.picked.name);

		if(!this.picked.ReadDetails(Configurations.accountID))
			WaitForFiles();

		ShowDetails();
	}

	// Reads what is still unknown and shows it
	private void ReadWorlds(){
		this.waiting = false;

		for(int i=0; i < this.worlds.Count; i++){
			if(!this.worlds[i].ReadClock())
				WaitForFiles();

			this.rowNotes[i].text = GetNote(this.worlds[i]);
		}

		if(this.picked == null)
			return;

		if(!this.picked.ReadDetails(Configurations.accountID))
			WaitForFiles();

		ShowDetails();
	}

	private void WaitForFiles(){
		this.waiting = true;
		this.retryTime = Time.unscaledTime + RETRY_TIME;
	}

	private void Play(){
		CharacterSheet character;

		if(this.picked == null || this.entering)
			return;

		// The Server can't open a world that another one is still closing
		if(!this.picked.ReadClock() || !this.picked.ReadDetails(Configurations.accountID)){
			this.shell.ShowMessage(Localization.Get("menu.world.in_use"));
			return;
		}

		character = this.picked.character;
		World.SetWorldName(this.picked.name);
		World.SetWorldSeed(0);
		World.SetToClient();

		if(character == null){
			RequestMenuChange(MenuID.CHARACTER_CREATION);
			return;
		}

		PlayerAppearanceData.SetAppearance(character.GetCharacterAppearance());
		PlayerAppearanceData.SetGender(character.GetGender());

		this.entering = true;
		SetWorldName(null);
		SceneManager.LoadScene("Blank");
	}

	private void OpenInitialMenu(){
		SetWorldName(null);
		RequestMenuChange(MenuID.INITIAL_MENU);
	}

	private void OpenCreateWorldMenu(){RequestMenuChange(MenuID.CREATE_WORLD);}
	private void OpenRenameMenu(){RequestMenuChange(MenuID.RENAME_WORLD);}
	private void OpenResetMenu(){RequestMenuChange(MenuID.RESET_WORLD);}
	private void OpenDefragmentMenu(){RequestMenuChange(MenuID.DEFRAG_WORLD);}
	private void OpenDeleteMenu(){RequestMenuChange(MenuID.DELETE_WORLD);}


	/*
	=========================================================================
	The texts
	*/

	private void ShowDetails(){
		CharacterSheet character = this.picked.character;
		bool known = this.picked.AreDetailsRead();

		if(character != null){
			this.characterText.text = character.GetName() + ", " + Localization.Get(CreationArt.GetKey("race.", character.GetRace())) + ", "
				+ Localization.Get(CreationArt.GetKey("skill.", character.GetMainSkill()) + ".name");
		}
		else
			this.characterText.text = known ? Localization.Get("menu.select_world.no_character") : UNKNOWN;

		this.playedText.text = GetPlayed(this.picked, true);
		this.sizeText.text = FormatSize(this.picked.size);
		this.seedText.text = this.picked.hasClock ? this.picked.seed.ToString() : this.picked.IsClockRead() ? "-" : UNKNOWN;
	}

	// The second line of a row
	private static string GetNote(WorldInfo world){return GetPlayed(world, false);}

	// "Today, 15:00 - Day 12", and the hour in the world if there is space for it
	private static string GetPlayed(WorldInfo world, bool withHour){
		string text;

		if(!world.wasPlayed)
			return Localization.Get("menu.select_world.never_played");

		text = GetDate(world.lastPlayed) + " - ";

		if(!world.hasClock)
			return text + UNKNOWN;

		// The first day of a world is 0
		text += Localization.Format("menu.select_world.day", world.day + 1L);
		return withHour ? text + ", " + world.hour.ToString("00") + ":" + world.minute.ToString("00") : text;
	}

	private static string GetDate(DateTime date){
		CultureInfo culture = Localization.CurrentCulture();
		string text;

		if(date.Date == DateTime.Today)
			text = Localization.Format("menu.select_world.today", date.ToString("t", culture));
		else if(date.Date == DateTime.Today.AddDays(-1))
			text = Localization.Format("menu.select_world.yesterday", date.ToString("t", culture));
		else
			text = date.ToString("g", culture);

		// Some languages write the hour with special spaces, which the font doesn't have
		return text.Replace('\u202f', ' ').Replace('\u00a0', ' ');
	}


	/*
	=========================================================================
	Building
	*/

	private void BuildList(int index){
		float height = this.worlds.Count * ROW_HEIGHT;
		bool scrolls = height > LIST_HEIGHT;
		float width = CreationArt.PAGE_WIDTH - (scrolls ? BAR_SPACE : 0f);
		RectTransform area, content;

		if(this.list != null){
			// Destroyed at the end of the frame, so it's hidden until then
			this.list.SetActive(false);
			Destroy(this.list);
		}

		area = JournalArt.CreateRect(this.listArea, "List");
		content = JournalArt.CreateRect(area, "Content", 0f, 0f, width, Mathf.Max(height, LIST_HEIGHT));
		this.list = area.gameObject;
		this.rows = new CreationOption[this.worlds.Count];
		this.rowNotes = new TextMeshProUGUI[this.worlds.Count];

		for(int i=0; i < this.worlds.Count; i++)
			CreateRow(content, i, width);

		if(scrolls){
			// The picked world in the middle, or as close to it as the ends of the list let it
			float y = Mathf.Clamp((index + 0.5f) * ROW_HEIGHT - LIST_HEIGHT / 2f, 0f, height - LIST_HEIGHT);

			content.anchoredPosition = new Vector2(0f, y);
			CreationArt.AddScroll(area, content, CreationArt.PAGE_WIDTH, LIST_HEIGHT);
		}
	}

	private void CreateRow(RectTransform content, int index, float width){
		CreationOption row = CreationOption.Create(content, "World", CreationOptionStyle.ROW, 0f, index * ROW_HEIGHT, width, ROW_HEIGHT, () => Pick(index))
			.AddLabel(this.worlds[index].name, 38f, TextAlignmentOptions.Left).AddLine();
		RectTransform label = row.GetLabel().rectTransform;

		row.GetLabel().richText = false;
		JournalArt.Place(label, ROW_MARGIN, 6f, width - 2f*ROW_MARGIN, 44f);
		this.rowNotes[index] = JournalArt.CreateText(row.transform, "Note", ROW_MARGIN, 48f, width - 2f*ROW_MARGIN, 32f, 27f, JournalArt.LABEL, TextAlignmentOptions.Left);
		this.rows[index] = row;
	}

	private void BuildDetails(RectTransform right){
		RectTransform page = JournalArt.CreateRect(right, "World");
		float half = CreationArt.PAGE_WIDTH / 2f;
		float y = CONTENT_Y + 10f;

		this.details = page.gameObject;
		this.nameText = JournalArt.CreateText(page, "Name", 0f, 0f, CreationArt.PAGE_WIDTH, CreationArt.TITLE_HEIGHT, CreationArt.TITLE_SIZE, JournalArt.INK, TextAlignmentOptions.Left, title:true);
		this.nameText.richText = false;
		CreationArt.CreateLine(page, 0f, 62f, CreationArt.PAGE_WIDTH);
		BuildPicture(page);

		this.characterText = CreateLine(page, "menu.select_world.character", 0f, y, CreationArt.PAGE_WIDTH);
		this.characterText.richText = false;
		this.playedText = CreateLine(page, "menu.select_world.last_played", 0f, y + LINE_HEIGHT, CreationArt.PAGE_WIDTH);
		this.sizeText = CreateLine(page, "menu.select_world.size", 0f, y + 2f*LINE_HEIGHT, half - 16f);
		this.seedText = CreateLine(page, "menu.create_world.seed", half + 16f, y + 2f*LINE_HEIGHT, half - 16f);

		BuildActions(page);
	}

	// A line of the description, with its name at the left and its value at the right
	private static TextMeshProUGUI CreateLine(RectTransform page, string key, float x, float y, float width){
		CreationArt.CreateLabel(page, x, y, LINE_NAME_WIDTH, LINE_HEIGHT - 4f, LABEL_SIZE, key);
		CreationArt.CreateLine(page, x, y + LINE_HEIGHT - 3f, width);
		return JournalArt.CreateText(page, "Value", x + LINE_NAME_WIDTH, y, width - LINE_NAME_WIDTH, LINE_HEIGHT - 4f, TEXT_SIZE, JournalArt.VALUE, TextAlignmentOptions.Right);
	}

	private void BuildActions(RectTransform page){
		string[] names = new string[]{"RenameButton", "ResetButton", "DefragmentButton", "DeleteButton"};
		string[] keys = new string[]{"rename", "reset", "defragment", "delete"};
		UnityEngine.Events.UnityAction[] actions = new UnityEngine.Events.UnityAction[]{OpenRenameMenu, OpenResetMenu, OpenDefragmentMenu, OpenDeleteMenu};
		float width = (CreationArt.PAGE_WIDTH - (names.Length - 1) * ACTION_SPACING) / names.Length;

		for(int i=0; i < names.Length; i++){
			CreationOption.Create(page, names[i], CreationOptionStyle.TAB, i * (width + ACTION_SPACING), ACTIONS_Y, width, ACTIONS_HEIGHT, actions[i])
				.AddLabel(Localization.Get("menu.select_world." + keys[i]), 30f, TextAlignmentOptions.Center, margin:8f);
		}
	}
}