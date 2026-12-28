using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. The screen shown while the player is dead (see PlayerDeathHandler)
	A large "You died" title, a countdown to the automatic respawn and a Quick Respawn button, in the middle of the screen
	Built in code by Create (no scene objects), in the root Canvas of the game UI, with its own Canvas drawn above the HUD.
	Hiding the HUD would hide it too, so PlayerDeathHandler shows the HUD first. It fades in, and the countdown text only changes once a second
*/
public class DeathScreen : MonoBehaviour{
	// Sizes in reference pixels (the Canvas scales from 1920x1080)
	private static readonly float TITLE_SIZE = 96f;
	private static readonly float COUNTDOWN_SIZE = 30f;
	private static readonly float BUTTON_TEXT_SIZE = 28f;
	private static readonly Vector2 BUTTON_SIZE = new Vector2(320f, 64f);
	private static readonly float BORDER = 3f;
	private static readonly float FADE_SECONDS = 1.5f;
	// Drawn above every other Canvas of the game UI, except the menu of Esc (GameMenu)
	private static readonly int SORTING_ORDER = 100;

	private static readonly Color TITLE_COLOR = new Color(0.78f, 0.12f, 0.1f, 1f);
	private static readonly Color TEXT_COLOR = new Color(1f, 0.97f, 0.92f, 1f);
	private static readonly Color BUTTON_BORDER_COLOR = new Color(0.03f, 0.02f, 0.02f, 0.95f);
	private static readonly Color BUTTON_COLOR = new Color(0.3f, 0.1f, 0.08f, 0.95f);
	private static readonly Color BUTTON_HOVER_COLOR = new Color(0.45f, 0.14f, 0.11f, 1f);
	private static readonly Color BUTTON_PRESSED_COLOR = new Color(0.22f, 0.07f, 0.06f, 1f);
	private static readonly Color BUTTON_DISABLED_COLOR = new Color(0.2f, 0.18f, 0.17f, 0.8f);

	private CanvasGroup group;
	private TextMeshProUGUI titleText;
	private TextMeshProUGUI countdownText;
	private Button button;
	private TextMeshProUGUI buttonText;

	private float respawnTime;
	private int shownSeconds = -1;
	private float fadeStart;
	private Action onQuickRespawn;


	/*
	Builds the hidden screen in the root Canvas of the game UI
		Called while the HUD is still inactive, so the Canvas is found through the parents (Graphic.canvas needs an active object)
	*/
	public static DeathScreen Create(PlayerHotbarHandler hotbar, Action onQuickRespawn){
		Canvas[] canvases = hotbar.hotbarImage.GetComponentsInParent<Canvas>(true);
		RectTransform container = (RectTransform)canvases[canvases.Length - 1].transform;
		TMP_FontAsset font = GameFonts.Body();
		GameObject root = new GameObject("DeathScreen", typeof(RectTransform));
		RectTransform rootRect = (RectTransform)root.transform;
		Canvas canvas;
		DeathScreen screen;

		rootRect.SetParent(container, false);
		rootRect.anchorMin = Vector2.zero;
		rootRect.anchorMax = Vector2.one;
		rootRect.offsetMin = Vector2.zero;
		rootRect.offsetMax = Vector2.zero;

		// Its own Canvas, above the HUD, with its own raycaster for the button
		canvas = root.AddComponent<Canvas>();
		canvas.overrideSorting = true;
		canvas.sortingOrder = SORTING_ORDER;
		root.AddComponent<GraphicRaycaster>();

		screen = root.AddComponent<DeathScreen>();
		screen.onQuickRespawn = onQuickRespawn;
		screen.group = root.AddComponent<CanvasGroup>();

		screen.titleText = CreateText("Title", rootRect, GameFonts.Title(), Localization.Get("death.title"), TITLE_SIZE, TITLE_COLOR, new Vector2(0f, 120f), new Vector2(1200f, 140f));
		screen.countdownText = CreateText("Countdown", rootRect, font, "", COUNTDOWN_SIZE, TEXT_COLOR, new Vector2(0f, 30f), new Vector2(800f, 50f));
		screen.CreateButton(rootRect, font);

		root.SetActive(false);
		return screen;
	}

	// Shows the screen, counting down the seconds until the automatic respawn
	public void Show(float seconds){
		this.respawnTime = Time.time + seconds;
		this.shownSeconds = -1;
		this.fadeStart = Time.time;
		this.group.alpha = 0f;
		this.group.interactable = true;
		this.group.blocksRaycasts = true;
		this.button.interactable = true;
		RefreshTexts();
		this.gameObject.SetActive(true);
		UpdateCountdown();
	}

	// Writes every text again, in the language of the game
	public void RefreshTexts(){
		this.titleText.text = Localization.Get("death.title");
		this.buttonText.text = Localization.Get(this.button.interactable ? "death.quick_respawn" : "death.respawning");

		if(float.IsPositiveInfinity(this.respawnTime))
			this.countdownText.text = Localization.Get("death.respawning");
		else
			this.shownSeconds = -1; // Update writes the countdown
	}

	// The Server respawned the player: the countdown stops while the ground at the spawn loads
	public void ShowRespawning(){
		this.respawnTime = float.PositiveInfinity;
		this.shownSeconds = int.MaxValue;
		this.countdownText.text = Localization.Get("death.respawning");
		this.button.interactable = false;
		this.buttonText.text = Localization.Get("death.respawning");
	}

	public void Hide(){
		this.gameObject.SetActive(false);
	}

	void Update(){
		this.group.alpha = Mathf.Clamp01((Time.time - this.fadeStart) / FADE_SECONDS);
		UpdateCountdown();
	}

	private void UpdateCountdown(){
		if(float.IsPositiveInfinity(this.respawnTime))
			return;

		int seconds = Mathf.Max(0, Mathf.CeilToInt(this.respawnTime - Time.time));

		if(seconds == this.shownSeconds)
			return;

		this.shownSeconds = seconds;
		this.countdownText.text = Localization.Format("death.respawn_in", seconds);
	}

	// Clicked once: it can't be clicked again until the Server answers (the screen hides on respawn)
	private void OnClick(){
		this.button.interactable = false;
		this.buttonText.text = Localization.Get("death.respawning");

		if(this.onQuickRespawn != null)
			this.onQuickRespawn();
	}

	private void CreateButton(RectTransform parent, TMP_FontAsset font){
		GameObject border = new GameObject("QuickRespawn", typeof(RectTransform));
		RectTransform borderRect = (RectTransform)border.transform;
		Image borderImage;
		GameObject face = new GameObject("Face", typeof(RectTransform));
		RectTransform faceRect = (RectTransform)face.transform;
		Image faceImage;
		ColorBlock colors;

		borderRect.SetParent(parent, false);
		borderRect.anchorMin = new Vector2(0.5f, 0.5f);
		borderRect.anchorMax = new Vector2(0.5f, 0.5f);
		borderRect.pivot = new Vector2(0.5f, 0.5f);
		borderRect.sizeDelta = BUTTON_SIZE;
		borderRect.anchoredPosition = new Vector2(0f, -70f);
		borderImage = border.AddComponent<Image>();
		borderImage.color = BUTTON_BORDER_COLOR;
		borderImage.raycastTarget = false;

		faceRect.SetParent(borderRect, false);
		faceRect.anchorMin = Vector2.zero;
		faceRect.anchorMax = Vector2.one;
		faceRect.offsetMin = new Vector2(BORDER, BORDER);
		faceRect.offsetMax = new Vector2(-BORDER, -BORDER);
		faceImage = face.AddComponent<Image>();
		faceImage.color = Color.white;

		this.button = face.AddComponent<Button>();
		this.button.targetGraphic = faceImage;
		colors = this.button.colors;
		colors.normalColor = BUTTON_COLOR;
		colors.highlightedColor = BUTTON_HOVER_COLOR;
		colors.selectedColor = BUTTON_COLOR;
		colors.pressedColor = BUTTON_PRESSED_COLOR;
		colors.disabledColor = BUTTON_DISABLED_COLOR;
		colors.colorMultiplier = 1f;
		this.button.colors = colors;
		this.button.onClick.AddListener(OnClick);

		this.buttonText = CreateText("Label", faceRect, font, Localization.Get("death.quick_respawn"), BUTTON_TEXT_SIZE, TEXT_COLOR, Vector2.zero, Vector2.zero);
		this.buttonText.rectTransform.anchorMin = Vector2.zero;
		this.buttonText.rectTransform.anchorMax = Vector2.one;
		this.buttonText.rectTransform.sizeDelta = Vector2.zero;
	}

	private static TextMeshProUGUI CreateText(string name, RectTransform parent, TMP_FontAsset font, string text, float size, Color color, Vector2 position, Vector2 dimensions){
		GameObject go = new GameObject(name, typeof(RectTransform));
		RectTransform rect = (RectTransform)go.transform;
		TextMeshProUGUI tmp;

		rect.SetParent(parent, false);
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.sizeDelta = dimensions;
		rect.anchoredPosition = position;

		tmp = go.AddComponent<TextMeshProUGUI>();

		if(font != null)
			tmp.font = font;

		tmp.text = text;
		tmp.fontSize = size;
		tmp.color = color;
		tmp.alignment = TextAlignmentOptions.Center;
		tmp.raycastTarget = false;
		return tmp;
	}
}
