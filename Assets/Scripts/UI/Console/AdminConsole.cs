using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using TMPro;

/*
Admin Console: an overlay with the logs of the game (see ConsoleLog) and a command line (see ConsoleCommands)
	While typing, a box above the command line suggests commands and parameter values with their syntax. Tab accepts the selected one, Up/Down change it
	Only opens in Debug Mode. Opened by typing ' (the character, so it works in any keyboard layout) and closed with ESC
	Created once at boot and kept between scenes. It has its own Canvas, built from code, so the HUD toggle (F1) never hides it

	While open, every PlayerInput is deactivated, so typing never reaches the game, and the cursor is free
	The rows are only updated while the console is open: closed, it costs nothing per frame
	See Game Details/Admin_Console.md
*/
public class AdminConsole : MonoBehaviour {
	// Raised when the console opens (true) and closes (false)
	public static Action<bool> onToggled;

	private static AdminConsole instance;
	private static bool isOpen = false;

	// Settings
	private static readonly char OPEN_CHARACTER = '\'';
	private static readonly int SORTING_ORDER = 1000;
	private static readonly int MAX_ROWS = 500;
	private static readonly int MAX_HISTORY = 50;
	private static readonly float FONT_SIZE = 18f;
	private static readonly float PADDING = 10f;
	private static readonly float ROW_SPACING = 2f;
	private static readonly float INPUT_HEIGHT = 36f;
	private static readonly float INPUT_TEXT_MARGIN = 8f;
	private static readonly float PROMPT_WIDTH = 18f;
	private static readonly float SCROLLBAR_WIDTH = 10f;
	private static readonly float SCROLL_SENSITIVITY = 30f;
	private static readonly float BOTTOM_THRESHOLD = 0.001f;
	private static readonly int MAX_SUGGESTION_ROWS = 8;
	private static readonly float SUGGESTION_ROW_HEIGHT = 26f;
	private static readonly float SUGGESTION_PADDING = 4f;
	private static readonly float SUGGESTION_GAP = 2f;
	private static readonly Vector2 SCREEN_MIN = new Vector2(0.1f, 0.1f); // The console takes 80% of the screen in both axes
	private static readonly Vector2 SCREEN_MAX = new Vector2(0.9f, 0.9f);
	private static readonly Vector2 REFERENCE_RESOLUTION = new Vector2(1920f, 1080f);
	private static readonly string PROMPT = ">";
	private static readonly string COMMAND_PREFIX = "> ";
	private static readonly string SERVER_TAG = "[Server] ";
	private static readonly string STACK_TRACE_INDENT = "    ";
	private static readonly string PLACEHOLDER = "Type a command...";
	private static readonly string DEFAULT_FONT_PATH = "Fonts & Materials/LiberationSans SDF";

	// Colors
	private static readonly Color PANEL_COLOR = new Color(0f, 0f, 0f, 0.75f);
	private static readonly Color INPUT_BACKGROUND_COLOR = new Color(1f, 1f, 1f, 0.08f);
	private static readonly Color SCROLLBAR_COLOR = new Color(1f, 1f, 1f, 0.05f);
	private static readonly Color HANDLE_COLOR = new Color(1f, 1f, 1f, 0.3f);
	private static readonly Color SELECTION_COLOR = new Color(0.55f, 0.7f, 1f, 0.35f);
	private static readonly Color PLACEHOLDER_COLOR = new Color(1f, 1f, 1f, 0.3f);
	private static readonly Color INPUT_TEXT_COLOR = Color.white;
	private static readonly Color LOG_COLOR = new Color32(0xE6, 0xE6, 0xE6, 0xFF);
	private static readonly Color WARNING_COLOR = new Color32(0xFF, 0xD2, 0x4D, 0xFF);
	private static readonly Color ERROR_COLOR = new Color32(0xFF, 0x5A, 0x5A, 0xFF);
	private static readonly Color STACK_TRACE_COLOR = new Color32(0xB8, 0x48, 0x48, 0xFF);
	private static readonly Color COMMAND_COLOR = new Color32(0x8C, 0xB4, 0xFF, 0xFF);
	private static readonly Color SUGGESTION_BACKGROUND_COLOR = new Color(0.08f, 0.08f, 0.1f, 0.95f);
	private static readonly Color SUGGESTION_SELECTED_COLOR = new Color(1f, 1f, 1f, 0.12f);

	// UI
	private GameObject root;
	private ScrollRect scrollRect;
	private RectTransform viewport;
	private RectTransform content;
	private TMP_InputField inputField;
	private TMP_FontAsset font;
	private Queue<TextMeshProUGUI> rows = new Queue<TextMeshProUGUI>(); // From the oldest to the newest, same order as the children of content
	private RectTransform suggestionBox;
	private RectTransform[] suggestionRows;
	private Image[] suggestionBackgrounds;
	private TextMeshProUGUI[] suggestionTexts;

	// Entries shown
	private long lastSequence = 0;
	private long lastEntryID = 0;
	private TextMeshProUGUI lastEntryRow; // Row of the newest entry, rewritten when its repeat count goes up
	private bool layoutDirty = false;
	private bool scrollToBottom = false;

	// Input
	private Keyboard keyboard;
	private bool openRequested = false;
	private int openFrame = -1;
	private List<string> history = new List<string>();
	private int historyIndex = -1; // -1 when not browsing the history
	private string recalledLine = null; // Line taken from the history, while it isn't edited. Up/Down keep browsing the history on it

	// Suggestions
	private List<ConsoleSuggestion> suggestions = new List<ConsoleSuggestion>();
	private int selectedSuggestion = -1; // -1 when no row can be selected
	private int firstVisibleSuggestion = 0;

	// State restored when closing
	private List<PlayerInput> disabledInputs = new List<PlayerInput>();
	private CursorLockMode previousLockState;
	private bool previousCursorVisible;
	private GameObject previousSelection;

	// Cache
	private List<ConsoleLogEntry> cachedEntries = new List<ConsoleLogEntry>();
	private StringBuilder builder = new StringBuilder();


	// Every client gets one console, created after the first scene loads. Servers never draw it
	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
	private static void Boot(){
		if(AdminConsole.instance != null || Application.isBatchMode || ConsoleLog.IsServerProcess())
			return;

		GameObject consoleObject = new GameObject("AdminConsole", typeof(RectTransform));
		DontDestroyOnLoad(consoleObject);
		AdminConsole.instance = consoleObject.AddComponent<AdminConsole>();
	}

	public static bool IsOpen(){return AdminConsole.isOpen;}

	void Awake(){
		this.font = GameFonts.Body();

		if(this.font == null)
			this.font = Resources.Load<TMP_FontAsset>(DEFAULT_FONT_PATH);

		Build();
		SceneManager.activeSceneChanged += OnSceneChanged;
	}

	void OnDestroy(){
		if(this.keyboard != null)
			this.keyboard.onTextInput -= OnTextInput;

		SceneManager.activeSceneChanged -= OnSceneChanged;

		if(AdminConsole.instance == this){
			AdminConsole.instance = null;
			AdminConsole.isOpen = false;
		}
	}

	void Update(){
		UpdateKeyboard();

		if(this.openRequested){
			this.openRequested = false;

			if(!AdminConsole.isOpen && CanOpen())
				Open();
		}

		if(!AdminConsole.isOpen)
			return;

		// The key press that opened the console doesn't close it
		if(!Configurations.DEBUG_MODE || (this.keyboard != null && this.keyboard.escapeKey.wasPressedThisFrame && Time.frameCount != this.openFrame)){
			Close(restoreState:true);
			return;
		}

		// PlayerInputs enabled while the console is open (like the player's, once the world loads) are deactivated too
		DeactivatePlayerInputs();
		SyncEntries();
		KeepFocus();
	}

	// Runs after the input field handled the keys of the frame, so its caret doesn't overwrite the history's or the completion's
	void LateUpdate(){
		if(!AdminConsole.isOpen)
			return;

		UpdateKeys();

		if(this.layoutDirty || this.scrollToBottom){
			LayoutRebuilder.ForceRebuildLayoutImmediate(this.content);

			if(this.scrollToBottom){
				this.scrollRect.verticalNormalizedPosition = 0f;
				this.scrollRect.velocity = Vector2.zero;
			}

			this.layoutDirty = false;
			this.scrollToBottom = false;
		}
	}

	/*
	=========================================================================
	Opening and closing
	*/

	// The Keyboard can change (devices plugged in or out), so the text listener follows Keyboard.current
	private void UpdateKeyboard(){
		Keyboard current = Keyboard.current;

		if(current == this.keyboard)
			return;

		if(this.keyboard != null)
			this.keyboard.onTextInput -= OnTextInput;

		this.keyboard = current;

		if(this.keyboard != null)
			this.keyboard.onTextInput += OnTextInput;
	}

	// Called by the Input System while it processes events, so opening waits for Update
	private void OnTextInput(char character){
		if(character == OPEN_CHARACTER && !AdminConsole.isOpen)
			this.openRequested = true;
	}

	// Needs Debug Mode and an EventSystem (Menu and Game), and the ' must not have been typed in another input field or picked in Options > Controls
	private bool CanOpen(){
		if(!Configurations.DEBUG_MODE || KeyCapture.IsWaiting())
			return false;

		EventSystem eventSystem = EventSystem.current;

		if(eventSystem == null)
			return false;

		GameObject selected = eventSystem.currentSelectedGameObject;

		if(selected != null){
			InputField legacyField = selected.GetComponent<InputField>();
			TMP_InputField tmpField = selected.GetComponent<TMP_InputField>();

			if(legacyField != null && legacyField.isFocused)
				return false;
			if(tmpField != null && tmpField.isFocused)
				return false;
		}

		return true;
	}

	private void Open(){
		AdminConsole.isOpen = true;
		this.openFrame = Time.frameCount;

		this.previousLockState = Cursor.lockState;
		this.previousCursorVisible = Cursor.visible;
		this.previousSelection = EventSystem.current.currentSelectedGameObject;
		Cursor.lockState = CursorLockMode.None;
		Cursor.visible = true;

		this.disabledInputs.Clear();
		DeactivatePlayerInputs();

		this.root.SetActive(true);
		this.inputField.text = "";
		this.historyIndex = -1;
		this.recalledLine = null;
		this.scrollToBottom = true;

		RefreshSuggestions("");
		SyncEntries();
		KeepFocus();

		if(AdminConsole.onToggled != null)
			AdminConsole.onToggled(true);
	}

	// restoreState is false when the scene changed: the new scene sets its own cursor, and the old PlayerInputs are gone
	private void Close(bool restoreState){
		AdminConsole.isOpen = false;
		this.openRequested = false;

		this.inputField.DeactivateInputField();
		this.root.SetActive(false);

		if(restoreState){
			for(int i=0; i < this.disabledInputs.Count; i++){
				if(this.disabledInputs[i] != null && this.disabledInputs[i].isActiveAndEnabled)
					this.disabledInputs[i].ActivateInput();
			}

			Cursor.lockState = this.previousLockState;
			Cursor.visible = this.previousCursorVisible;

			if(EventSystem.current != null && this.previousSelection != null)
				EventSystem.current.SetSelectedGameObject(this.previousSelection);
		}

		this.disabledInputs.Clear();
		this.previousSelection = null;

		if(AdminConsole.onToggled != null)
			AdminConsole.onToggled(false);
	}

	private void OnSceneChanged(Scene previous, Scene next){
		if(AdminConsole.isOpen)
			Close(restoreState:false);
	}

	private void DeactivatePlayerInputs(){
		foreach(PlayerInput playerInput in PlayerInput.all){
			if(!playerInput.inputIsActive)
				continue;

			playerInput.DeactivateInput();
			this.disabledInputs.Add(playerInput);
		}
	}

	// Clicks on the output take the focus away from the command line, so it's given back
	private void KeepFocus(){
		EventSystem eventSystem = EventSystem.current;

		if(this.inputField.isFocused || eventSystem == null)
			return;

		if(eventSystem.currentSelectedGameObject != this.inputField.gameObject)
			eventSystem.SetSelectedGameObject(this.inputField.gameObject);

		this.inputField.ActivateInputField();
	}

	/*
	=========================================================================
	Command line
	*/

	// The ' that opened the console is not typed in it. Tab completes instead of typing
	private char ValidateInput(string text, int charIndex, char addedChar){
		if(addedChar == OPEN_CHARACTER && Time.frameCount <= this.openFrame + 1)
			return '\0';
		if(addedChar == '\t')
			return '\0';

		return addedChar;
	}

	private void Submit(string text){
		if(!AdminConsole.isOpen)
			return;

		string line = text.Trim();

		this.inputField.text = "";
		this.historyIndex = -1;
		this.recalledLine = null;

		if(line.Length == 0)
			return;

		AddToHistory(line);
		ConsoleLog.AddConsole(ConsoleEntryType.COMMAND, line);

		// Server commands answer later, through CONSOLERESULT
		ConsoleCommands.ShowResult(ConsoleCommands.Execute(line));

		this.scrollToBottom = true;
		SyncEntries();
	}

	private void AddToHistory(string line){
		if(this.history.Count > 0 && this.history[this.history.Count-1] == line)
			return;

		this.history.Add(line);

		if(this.history.Count > MAX_HISTORY)
			this.history.RemoveAt(0);
	}

	/*
	Tab accepts the selected suggestion
	Up/Down change the selected suggestion while there is one. On an empty line, or a line taken from the history, they browse the history
	*/
	private void UpdateKeys(){
		if(this.keyboard == null)
			return;

		if(this.keyboard.tabKey.wasPressedThisFrame){
			AcceptSuggestion();
			return;
		}

		bool up = this.keyboard.upArrowKey.wasPressedThisFrame;
		bool down = this.keyboard.downArrowKey.wasPressedThisFrame;

		if(!up && !down)
			return;

		if(this.selectedSuggestion >= 0 && this.recalledLine == null){
			MoveSuggestion(up ? -1 : 1);
			this.inputField.MoveTextEnd(false); // The input field moved its caret with the arrow
		}
		else{
			UpdateHistory(up);
		}
	}

	// Up goes to older commands, Down to newer ones and then back to an empty line
	private void UpdateHistory(bool up){
		if(this.history.Count == 0)
			return;

		if(up){
			if(this.historyIndex < 0)
				this.historyIndex = this.history.Count - 1;
			else if(this.historyIndex > 0)
				this.historyIndex--;

			RecallLine(this.history[this.historyIndex]);
		}
		else if(this.historyIndex >= 0){
			this.historyIndex++;

			if(this.historyIndex >= this.history.Count){
				this.historyIndex = -1;
				RecallLine("");
			}
			else{
				RecallLine(this.history[this.historyIndex]);
			}
		}
	}

	private void RecallLine(string line){
		this.recalledLine = line;
		SetInputText(line);
	}

	private void SetInputText(string text){
		this.inputField.text = text;
		this.inputField.MoveTextEnd(false);
	}

	/*
	=========================================================================
	Suggestions
	*/

	// Recomputed only when the text changes
	private void RefreshSuggestions(string text){
		if(text != this.recalledLine)
			this.recalledLine = null;

		ConsoleCommands.GetSuggestions(text, this.suggestions);
		this.selectedSuggestion = FindSelectableSuggestion(-1, 1);
		this.firstVisibleSuggestion = 0;

		DrawSuggestions();
	}

	private void AcceptSuggestion(){
		if(this.selectedSuggestion < 0)
			return;

		SetInputText(ConsoleCommands.Complete(this.inputField.text, this.suggestions[this.selectedSuggestion]));
	}

	private void MoveSuggestion(int step){
		this.selectedSuggestion = FindSelectableSuggestion(this.selectedSuggestion, step);
		DrawSuggestions();
	}

	// The next row that can be selected after start, going around the list. -1 when there is none
	private int FindSelectableSuggestion(int start, int step){
		int count = this.suggestions.Count;
		int index;

		for(int i=1; i <= count; i++){
			index = ((start + step*i) % count + count) % count;

			if(this.suggestions[index].IsSelectable())
				return index;
		}

		return -1;
	}

	// Shows at most MAX_SUGGESTION_ROWS rows, scrolled so the selected one is visible
	private void DrawSuggestions(){
		int count = this.suggestions.Count;
		int visible = Mathf.Min(count, MAX_SUGGESTION_ROWS);
		int index;

		if(visible == 0){
			this.suggestionBox.gameObject.SetActive(false);
			return;
		}

		if(this.selectedSuggestion >= 0){
			if(this.selectedSuggestion < this.firstVisibleSuggestion)
				this.firstVisibleSuggestion = this.selectedSuggestion;
			else if(this.selectedSuggestion >= this.firstVisibleSuggestion + MAX_SUGGESTION_ROWS)
				this.firstVisibleSuggestion = this.selectedSuggestion - MAX_SUGGESTION_ROWS + 1;
		}

		this.firstVisibleSuggestion = Mathf.Clamp(this.firstVisibleSuggestion, 0, count - visible);

		for(int i=0; i < MAX_SUGGESTION_ROWS; i++){
			if(i >= visible){
				this.suggestionRows[i].gameObject.SetActive(false);
				continue;
			}

			index = this.firstVisibleSuggestion + i;
			this.suggestionRows[i].gameObject.SetActive(true);
			this.suggestionTexts[i].text = this.suggestions[index].display;
			this.suggestionBackgrounds[i].color = (index == this.selectedSuggestion) ? SUGGESTION_SELECTED_COLOR : Color.clear;
		}

		Vector2 offsetMax = this.suggestionBox.offsetMax;
		offsetMax.y = this.suggestionBox.offsetMin.y + visible*SUGGESTION_ROW_HEIGHT + 2f*SUGGESTION_PADDING;
		this.suggestionBox.offsetMax = offsetMax;
		this.suggestionBox.gameObject.SetActive(true);
	}

	/*
	=========================================================================
	Output
	*/

	// Shows the entries that changed since the last sync
	private void SyncEntries(){
		this.cachedEntries.Clear();
		this.lastSequence = ConsoleLog.Read(this.lastSequence, this.cachedEntries);

		if(this.cachedEntries.Count == 0)
			return;

		if(IsAtBottom())
			this.scrollToBottom = true;

		// Only the newest entries fit in the rows
		for(int i=Mathf.Max(0, this.cachedEntries.Count - MAX_ROWS); i < this.cachedEntries.Count; i++)
			ShowEntry(this.cachedEntries[i]);

		this.layoutDirty = true;
	}

	private void ShowEntry(ConsoleLogEntry entry){
		// Repeated log: only its count changed
		if(entry.id == this.lastEntryID){
			if(this.lastEntryRow != null)
				this.lastEntryRow.text = FormatEntry(entry);
			return;
		}

		if(entry.id < this.lastEntryID)
			return;

		this.lastEntryID = entry.id;
		this.lastEntryRow = AddRow(FormatEntry(entry), GetColor(entry.type));

		if(entry.stackTrace != null)
			AddRow(FormatStackTrace(entry.stackTrace), STACK_TRACE_COLOR);
	}

	// [HH:mm:ss] [Server] message  (xN)
	private string FormatEntry(ConsoleLogEntry entry){
		uint seconds = entry.msOfDay / 1000;

		this.builder.Clear();
		this.builder.Append('[');
		AppendTwoDigits(seconds / 3600);
		this.builder.Append(':');
		AppendTwoDigits((seconds / 60) % 60);
		this.builder.Append(':');
		AppendTwoDigits(seconds % 60);
		this.builder.Append("] ");

		if(entry.fromServer)
			this.builder.Append(SERVER_TAG);
		if(entry.type == ConsoleEntryType.COMMAND)
			this.builder.Append(COMMAND_PREFIX);

		this.builder.Append(entry.message);

		if(entry.repeat > 1)
			this.builder.Append("  (x").Append(entry.repeat).Append(')');

		return this.builder.ToString();
	}

	private void AppendTwoDigits(uint value){
		if(value < 10)
			this.builder.Append('0');

		this.builder.Append(value);
	}

	private string FormatStackTrace(string stackTrace){
		this.builder.Clear();
		this.builder.Append(STACK_TRACE_INDENT);
		this.builder.Append(stackTrace.TrimEnd());
		this.builder.Replace("\n", "\n" + STACK_TRACE_INDENT);

		return this.builder.ToString();
	}

	private Color GetColor(ConsoleEntryType type){
		switch(type){
			case ConsoleEntryType.WARNING:
				return WARNING_COLOR;
			case ConsoleEntryType.ERROR:
			case ConsoleEntryType.COMMAND_ERROR:
				return ERROR_COLOR;
			case ConsoleEntryType.COMMAND:
				return COMMAND_COLOR;
			default:
				return LOG_COLOR;
		}
	}

	// Once MAX_ROWS exist, the oldest row is reused as the newest
	private TextMeshProUGUI AddRow(string text, Color color){
		TextMeshProUGUI row;

		if(this.rows.Count < MAX_ROWS){
			row = CreateText("Row", this.content, LOG_COLOR);
			row.textWrappingMode = TextWrappingModes.Normal;
		}
		else{
			row = this.rows.Dequeue();
			row.transform.SetAsLastSibling();
		}

		this.rows.Enqueue(row);
		row.text = text;
		row.color = color;

		return row;
	}

	private bool IsAtBottom(){
		return this.scrollRect.verticalNormalizedPosition <= BOTTOM_THRESHOLD || this.content.rect.height <= this.viewport.rect.height;
	}

	/*
	=========================================================================
	UI construction
	*/

	private void Build(){
		Canvas canvas = this.gameObject.AddComponent<Canvas>();
		canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		canvas.sortingOrder = SORTING_ORDER;

		CanvasScaler scaler = this.gameObject.AddComponent<CanvasScaler>();
		scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
		scaler.referenceResolution = REFERENCE_RESOLUTION;
		scaler.matchWidthOrHeight = 0.5f;

		this.gameObject.AddComponent<GraphicRaycaster>();

		// Built inactive, so components that set themselves up in OnEnable (TMP_InputField) already have their references when first shown
		RectTransform rootRect = CreateRect("Root", this.transform);
		this.root = rootRect.gameObject;
		this.root.SetActive(false);
		SetRect(rootRect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

		// Invisible, blocks clicks on the UI behind the console
		CreateImage(rootRect, Color.clear);

		RectTransform panel = CreateRect("Panel", rootRect);
		SetRect(panel, SCREEN_MIN, SCREEN_MAX, Vector2.zero, Vector2.zero);
		CreateImage(panel, PANEL_COLOR);

		BuildOutput(panel);
		BuildInput(panel);
		BuildSuggestions(panel); // Drawn over the output
	}

	private void BuildOutput(RectTransform panel){
		RectTransform scrollView = CreateRect("Output", panel);
		SetRect(scrollView, Vector2.zero, Vector2.one, new Vector2(PADDING, INPUT_HEIGHT + 2f*PADDING), new Vector2(-PADDING, -PADDING));

		// Its invisible Image receives the mouse wheel
		this.viewport = CreateRect("Viewport", scrollView);
		SetRect(this.viewport, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-(SCROLLBAR_WIDTH + PADDING), 0f));
		this.viewport.gameObject.AddComponent<RectMask2D>();
		CreateImage(this.viewport, Color.clear);

		this.content = CreateRect("Content", this.viewport);
		SetRect(this.content, new Vector2(0f, 1f), Vector2.one, Vector2.zero, Vector2.zero);
		this.content.pivot = new Vector2(0.5f, 1f);

		VerticalLayoutGroup layout = this.content.gameObject.AddComponent<VerticalLayoutGroup>();
		layout.childControlWidth = true;
		layout.childControlHeight = true;
		layout.childForceExpandWidth = true;
		layout.childForceExpandHeight = false;
		layout.spacing = ROW_SPACING;

		ContentSizeFitter fitter = this.content.gameObject.AddComponent<ContentSizeFitter>();
		fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		RectTransform scrollbarRect = CreateRect("Scrollbar", scrollView);
		SetRect(scrollbarRect, new Vector2(1f, 0f), Vector2.one, new Vector2(-SCROLLBAR_WIDTH, 0f), Vector2.zero);
		CreateImage(scrollbarRect, SCROLLBAR_COLOR);

		RectTransform slidingArea = CreateRect("Sliding Area", scrollbarRect);
		SetRect(slidingArea, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

		RectTransform handle = CreateRect("Handle", slidingArea);
		SetRect(handle, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

		Scrollbar scrollbar = scrollbarRect.gameObject.AddComponent<Scrollbar>();
		scrollbar.direction = Scrollbar.Direction.BottomToTop;
		scrollbar.handleRect = handle;
		scrollbar.targetGraphic = CreateImage(handle, HANDLE_COLOR);
		scrollbar.navigation = GetNoNavigation();

		this.scrollRect = scrollView.gameObject.AddComponent<ScrollRect>();
		this.scrollRect.content = this.content;
		this.scrollRect.viewport = this.viewport;
		this.scrollRect.horizontal = false;
		this.scrollRect.vertical = true;
		this.scrollRect.movementType = ScrollRect.MovementType.Clamped;
		this.scrollRect.inertia = false;
		this.scrollRect.scrollSensitivity = SCROLL_SENSITIVITY;
		this.scrollRect.verticalScrollbar = scrollbar;
		this.scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
	}

	private void BuildInput(RectTransform panel){
		RectTransform inputRect = CreateRect("Input", panel);
		SetRect(inputRect, Vector2.zero, new Vector2(1f, 0f), new Vector2(PADDING, PADDING), new Vector2(-PADDING, PADDING + INPUT_HEIGHT));
		Image background = CreateImage(inputRect, INPUT_BACKGROUND_COLOR);

		TextMeshProUGUI prompt = CreateText("Prompt", inputRect, COMMAND_COLOR);
		SetRect(prompt.rectTransform, Vector2.zero, new Vector2(0f, 1f), new Vector2(INPUT_TEXT_MARGIN, 0f), new Vector2(INPUT_TEXT_MARGIN + PROMPT_WIDTH, 0f));
		prompt.alignment = TextAlignmentOptions.MidlineLeft;
		prompt.text = PROMPT;

		RectTransform textArea = CreateRect("Text Area", inputRect);
		SetRect(textArea, Vector2.zero, Vector2.one, new Vector2(INPUT_TEXT_MARGIN + PROMPT_WIDTH, 0f), new Vector2(-INPUT_TEXT_MARGIN, 0f));
		textArea.gameObject.AddComponent<RectMask2D>();

		TextMeshProUGUI placeholder = CreateText("Placeholder", textArea, PLACEHOLDER_COLOR);
		SetRect(placeholder.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
		placeholder.alignment = TextAlignmentOptions.MidlineLeft;
		placeholder.fontStyle = FontStyles.Italic;
		placeholder.text = PLACEHOLDER;

		TextMeshProUGUI text = CreateText("Text", textArea, INPUT_TEXT_COLOR);
		SetRect(text.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
		text.alignment = TextAlignmentOptions.MidlineLeft;

		this.inputField = inputRect.gameObject.AddComponent<TMP_InputField>();
		this.inputField.textViewport = textArea;
		this.inputField.textComponent = text;
		this.inputField.placeholder = placeholder;
		this.inputField.fontAsset = this.font;
		this.inputField.pointSize = FONT_SIZE;
		this.inputField.targetGraphic = background;
		this.inputField.lineType = TMP_InputField.LineType.SingleLine;
		this.inputField.richText = false;
		this.inputField.onFocusSelectAll = false;
		this.inputField.restoreOriginalTextOnEscape = false;
		this.inputField.customCaretColor = true;
		this.inputField.caretColor = INPUT_TEXT_COLOR;
		this.inputField.selectionColor = SELECTION_COLOR;
		this.inputField.navigation = GetNoNavigation();
		this.inputField.onValidateInput = ValidateInput;
		this.inputField.onSubmit.AddListener(Submit);
		this.inputField.onValueChanged.AddListener(RefreshSuggestions);
	}

	// A box over the bottom of the output, right above the command line. Its height follows the number of rows. It never blocks the mouse
	private void BuildSuggestions(RectTransform panel){
		float bottom = PADDING + INPUT_HEIGHT + SUGGESTION_GAP;

		this.suggestionBox = CreateRect("Suggestions", panel);
		SetRect(this.suggestionBox, Vector2.zero, new Vector2(1f, 0f), new Vector2(PADDING, bottom), new Vector2(-PADDING, bottom));
		CreateImage(this.suggestionBox, SUGGESTION_BACKGROUND_COLOR).raycastTarget = false;

		this.suggestionRows = new RectTransform[MAX_SUGGESTION_ROWS];
		this.suggestionBackgrounds = new Image[MAX_SUGGESTION_ROWS];
		this.suggestionTexts = new TextMeshProUGUI[MAX_SUGGESTION_ROWS];

		for(int i=0; i < MAX_SUGGESTION_ROWS; i++){
			RectTransform row = CreateRect("Suggestion", this.suggestionBox);
			SetRect(row, new Vector2(0f, 1f), Vector2.one, new Vector2(SUGGESTION_PADDING, -(SUGGESTION_PADDING + (i+1)*SUGGESTION_ROW_HEIGHT)), new Vector2(-SUGGESTION_PADDING, -(SUGGESTION_PADDING + i*SUGGESTION_ROW_HEIGHT)));

			this.suggestionRows[i] = row;
			this.suggestionBackgrounds[i] = CreateImage(row, Color.clear);
			this.suggestionBackgrounds[i].raycastTarget = false;

			// Rich text is safe here: rows only show command definitions, never typed text or logs
			TextMeshProUGUI text = CreateText("Text", row, INPUT_TEXT_COLOR);
			SetRect(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(INPUT_TEXT_MARGIN, 0f), new Vector2(-INPUT_TEXT_MARGIN, 0f));
			text.alignment = TextAlignmentOptions.MidlineLeft;
			text.richText = true;
			text.overflowMode = TextOverflowModes.Ellipsis;
			this.suggestionTexts[i] = text;
		}

		this.suggestionBox.gameObject.SetActive(false);
	}

	private RectTransform CreateRect(string name, Transform parent){
		GameObject newObject = new GameObject(name, typeof(RectTransform));
		newObject.transform.SetParent(parent, false);

		return (RectTransform)newObject.transform;
	}

	private void SetRect(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax){
		rect.anchorMin = anchorMin;
		rect.anchorMax = anchorMax;
		rect.offsetMin = offsetMin;
		rect.offsetMax = offsetMax;
	}

	// Invisible Images must still be hit by raycasts
	private Image CreateImage(RectTransform rect, Color color){
		Image image = rect.gameObject.AddComponent<Image>();
		image.color = color;
		image.canvasRenderer.cullTransparentMesh = false;

		return image;
	}

	// Messages are shown exactly as they were logged: no rich text tags and no escape sequences
	private TextMeshProUGUI CreateText(string name, Transform parent, Color color){
		TextMeshProUGUI text = CreateRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
		text.font = this.font;
		text.fontSize = FONT_SIZE;
		text.color = color;
		text.richText = false;
		text.parseCtrlCharacters = false;
		text.raycastTarget = false;
		text.textWrappingMode = TextWrappingModes.NoWrap;
		text.overflowMode = TextOverflowModes.Overflow;

		return text;
	}

	private Navigation GetNoNavigation(){
		Navigation navigation = new Navigation();
		navigation.mode = Navigation.Mode.None;

		return navigation;
	}
}
