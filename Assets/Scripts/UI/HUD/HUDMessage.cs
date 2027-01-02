using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. One short line right above the inactive hotbar that fades out by itself, like the level a block needs to drop something (EXTRACTDENIED)
	Built in code by Create (no scene objects), in the Canvas that holds the hotbars, so it's shown and hidden with the rest of the HUD
	A new message takes the place of the last one. It costs nothing while there is none: its Canvas is off and the component disables itself
*/
public class HUDMessage : MonoBehaviour{
	// Sizes in reference pixels (the Canvas scales from 1920x1080)
	private static readonly float OFFSET_Y = 188f; // From the bottom of the screen. The inactive hotbar ends at 180 in both hotbar modes
	private static readonly float HEIGHT = 44f;
	private static readonly float PADDING = 18f;
	private static readonly float FONT_SIZE = 28f;

	private static readonly float SHOW_SECONDS = 2.5f;
	private static readonly float FADE_SECONDS = 0.5f;

	private static readonly Color BACKGROUND_COLOR = new Color(0.03f, 0.02f, 0.02f, 0.7f);
	private static readonly Color TEXT_COLOR = new Color(1f, 0.97f, 0.92f, 1f);

	private RectTransform rect;
	private Canvas canvas;
	private CanvasGroup group;
	private TextMeshProUGUI text;
	private float fadeAt;


	// Called while the HUD is still inactive, so the Canvas is found through the parents (Graphic.canvas needs an active object)
	public static HUDMessage Create(PlayerHotbarHandler hotbar){
		Canvas[] canvases = hotbar.hotbarImage.GetComponentsInParent<Canvas>(true);
		GameObject root = new GameObject("HUDMessage", typeof(RectTransform));
		HUDMessage hud = root.AddComponent<HUDMessage>();
		RectTransform textRect;
		Image background;

		hud.rect = (RectTransform)root.transform;
		hud.rect.SetParent(canvases[canvases.Length - 1].transform, false);
		hud.rect.anchorMin = new Vector2(0.5f, 0f);
		hud.rect.anchorMax = new Vector2(0.5f, 0f);
		hud.rect.pivot = new Vector2(0.5f, 0f);
		hud.rect.anchoredPosition = new Vector2(0f, OFFSET_Y);

		// Its own Canvas: only the message is rebuilt when it changes
		hud.canvas = root.AddComponent<Canvas>();
		hud.group = root.AddComponent<CanvasGroup>();
		hud.group.interactable = false;
		hud.group.blocksRaycasts = false;

		background = root.AddComponent<Image>();
		background.color = BACKGROUND_COLOR;
		background.raycastTarget = false;

		textRect = (RectTransform)new GameObject("Text", typeof(RectTransform)).transform;
		textRect.SetParent(hud.rect, false);
		textRect.anchorMin = Vector2.zero;
		textRect.anchorMax = Vector2.one;
		textRect.offsetMin = Vector2.zero;
		textRect.offsetMax = Vector2.zero;

		hud.text = textRect.gameObject.AddComponent<TextMeshProUGUI>();
		hud.text.font = GameFonts.Body();
		hud.text.fontSize = FONT_SIZE;
		hud.text.color = TEXT_COLOR;
		hud.text.alignment = TextAlignmentOptions.Center;
		hud.text.textWrappingMode = TextWrappingModes.NoWrap;
		hud.text.overflowMode = TextOverflowModes.Overflow;
		hud.text.raycastTarget = false;

		hud.canvas.enabled = false;
		hud.enabled = false;
		return hud;
	}

	public void Show(string message){
		this.text.text = message;
		this.rect.sizeDelta = new Vector2(this.text.GetPreferredValues(message).x + 2f * PADDING, HEIGHT);
		this.group.alpha = 1f;
		this.fadeAt = Time.time + SHOW_SECONDS;
		this.canvas.enabled = true;
		this.enabled = true;
	}

	void Update(){
		if(Time.time < this.fadeAt)
			return;

		this.group.alpha = 1f - (Time.time - this.fadeAt) / FADE_SECONDS;

		if(this.group.alpha <= 0f){
			this.canvas.enabled = false;
			this.enabled = false;
		}
	}
}
