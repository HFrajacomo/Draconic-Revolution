using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. The player's Health and Poise bars on the HUD, in the bottom left corner of the screen
	Built in code by Create (no scene objects), in the Canvas that holds the hotbars, so it's shown and hidden with the rest of the HUD
	It has its own nested Canvas: redrawing the bars never rebuilds the HUD's Canvas

	Values come from the Server: the sheet received at join (SetBars instant) and PLAYERBARS when they change
	Health: "current / max" written on it. When it goes down, the lost part stays light (the damage trail) for damageTrailDelaySeconds,
	then drains away over damageTrailSeconds. Heals fill at once. Under lowHealthFraction the fill pulses
	Poise: a thinner bar under health. Once it's been full for poiseHideSeconds it fades out, and fades back in when it drops
	Settings are in Resources/Combat/COMBAT.json. The component only runs while something animates (it disables itself when idle)
*/
public class PlayerBarsHUD : MonoBehaviour{
	// Sizes in reference pixels (the Canvas scales from 1920x1080)
	// The hotbar starts 480 px from the left edge: this leaves a 40 px gap with the 20 px margin
	private static readonly float BAR_WIDTH = 420f;
	private static readonly float HEALTH_HEIGHT = 24f;
	private static readonly float POISE_HEIGHT = 6f;
	private static readonly float BORDER = 2f;
	private static readonly float GAP = 4f;
	// Distance from the left and bottom edges of the screen
	private static readonly float SCREEN_MARGIN = 20f;
	private static readonly float FONT_SIZE = 18f;
	private static readonly float PULSE_PER_SECOND = 2f;
	private static readonly float POISE_FADE_SECONDS = 0.25f;

	private static readonly Color BORDER_COLOR = new Color(0.03f, 0.02f, 0.02f, 0.9f);
	private static readonly Color BACKGROUND_COLOR = new Color(0.16f, 0.11f, 0.1f, 0.85f);
	private static readonly Color TRAIL_COLOR = new Color(1f, 0.86f, 0.74f, 1f);
	private static readonly Color HEALTH_COLOR = new Color(0.76f, 0.14f, 0.12f, 1f);
	private static readonly Color PULSE_COLOR = new Color(1f, 0.38f, 0.3f, 1f);
	private static readonly Color POISE_COLOR = new Color(0.95f, 0.74f, 0.22f, 1f);
	private static readonly Color TEXT_COLOR = new Color(1f, 0.97f, 0.92f, 1f);

	private RectTransform healthFill;
	private RectTransform healthTrail;
	private Image healthFillImage;
	private RectTransform poiseFill;
	private CanvasGroup poiseGroup;
	private TextMeshProUGUI healthText;

	private ushort health;
	private ushort maxHealth;
	private ushort poise;
	private ushort maxPoise;
	private float healthFraction;
	private float trailFraction;
	private float trailHoldUntil;
	private float trailSpeed;
	private float poiseFullSince = -1f;
	private bool pulsing;


	/*
	Builds the bars in the bottom left corner of the Canvas that holds the hotbars
		Called while the HUD is still inactive, so the Canvas is found through the parents (Graphic.canvas needs an active object)
	*/
	public static PlayerBarsHUD Create(PlayerHotbarHandler hotbar){
		Canvas[] canvases = hotbar.hotbarImage.GetComponentsInParent<Canvas>(true);
		RectTransform container = (RectTransform)canvases[canvases.Length - 1].transform;
		GameObject root = new GameObject("PlayerBarsHUD", typeof(RectTransform));
		RectTransform rootRect = (RectTransform)root.transform;
		float poiseOuter = POISE_HEIGHT + 2f * BORDER;
		float healthOuter = HEALTH_HEIGHT + 2f * BORDER;
		TMP_FontAsset font = (hotbar.hotbarText != null && hotbar.hotbarText.Length > 0) ? hotbar.hotbarText[0].font : null;
		PlayerBarsHUD hud;

		rootRect.SetParent(container, false);
		rootRect.anchorMin = Vector2.zero;
		rootRect.anchorMax = Vector2.zero;
		rootRect.pivot = Vector2.zero;
		rootRect.sizeDelta = new Vector2(BAR_WIDTH + 2f * BORDER, poiseOuter + GAP + healthOuter);
		rootRect.anchoredPosition = new Vector2(SCREEN_MARGIN, SCREEN_MARGIN);

		// Its own Canvas: only these bars are rebuilt when they change
		root.AddComponent<Canvas>();
		hud = root.AddComponent<PlayerBarsHUD>();

		// Poise, right above the hotbar
		RectTransform poiseRoot = CreateRect("Poise", rootRect, 0f, poiseOuter);
		hud.poiseGroup = poiseRoot.gameObject.AddComponent<CanvasGroup>();
		hud.poiseGroup.interactable = false;
		hud.poiseGroup.blocksRaycasts = false;
		CreateImage("Border", poiseRoot, BORDER_COLOR, 0f);
		RectTransform poiseInner = CreateImage("Background", poiseRoot, BACKGROUND_COLOR, BORDER).rectTransform;
		hud.poiseFill = CreateImage("Fill", poiseInner, POISE_COLOR, 0f).rectTransform;

		// Health, above poise
		RectTransform healthRoot = CreateRect("Health", rootRect, poiseOuter + GAP, healthOuter);
		CreateImage("Border", healthRoot, BORDER_COLOR, 0f);
		RectTransform healthInner = CreateImage("Background", healthRoot, BACKGROUND_COLOR, BORDER).rectTransform;
		hud.healthTrail = CreateImage("Trail", healthInner, TRAIL_COLOR, 0f).rectTransform;
		hud.healthFillImage = CreateImage("Fill", healthInner, HEALTH_COLOR, 0f);
		hud.healthFill = hud.healthFillImage.rectTransform;
		hud.healthText = CreateText(healthInner, font);

		hud.SetFill(hud.healthFill, 0f);
		hud.SetFill(hud.healthTrail, 0f);
		hud.SetFill(hud.poiseFill, 0f);
		hud.healthText.text = "";
		return hud;
	}

	/*
	New values from the Server. instant: the sheet received at join, shown without a trail
		Losing health holds the trail where it was, so the lost part shows. Gaining health moves the trail with it
	*/
	public void SetBars(ushort health, ushort maxHealth, ushort poise, ushort maxPoise, bool instant){
		float fraction = maxHealth == 0 ? 0f : (float)health / maxHealth;

		if(!instant && health < this.health && maxHealth == this.maxHealth){
			this.trailHoldUntil = Time.time + AttackLoader.GetConfig().damageTrailDelaySeconds;
			this.trailSpeed = 0f;
		}
		if(instant || fraction >= this.trailFraction){
			this.trailFraction = fraction;
			this.trailSpeed = 0f;
		}

		this.health = health;
		this.maxHealth = maxHealth;
		this.poise = poise;
		this.maxPoise = maxPoise;
		this.healthFraction = fraction;

		SetFill(this.healthFill, fraction);
		SetFill(this.healthTrail, this.trailFraction);
		SetFill(this.poiseFill, maxPoise == 0 ? 0f : (float)poise / maxPoise);
		this.healthText.text = health + " / " + maxHealth;

		if(poise < maxPoise || maxPoise == 0){
			this.poiseFullSince = -1f;
		}
		else if(this.poiseFullSince < 0f){
			// Full when the bars first arrive: hidden at once
			this.poiseFullSince = instant ? float.NegativeInfinity : Time.time;
		}

		if(instant && this.poiseFullSince == float.NegativeInfinity)
			this.poiseGroup.alpha = 0f;

		this.enabled = true;
	}

	void Update(){
		CombatConfig config = AttackLoader.GetConfig();
		float now = Time.time;
		bool animating = false;

		animating |= UpdateTrail(config, now);
		animating |= UpdatePulse(config, now);
		animating |= UpdatePoise(config, now);

		if(!animating)
			this.enabled = false;
	}

	// The light part drains to the health once the hold is over
	private bool UpdateTrail(CombatConfig config, float now){
		if(this.trailFraction <= this.healthFraction)
			return false;
		if(now < this.trailHoldUntil)
			return true;

		if(this.trailSpeed <= 0f)
			this.trailSpeed = (this.trailFraction - this.healthFraction) / Mathf.Max(config.damageTrailSeconds, 0.001f);

		this.trailFraction = Mathf.Max(this.healthFraction, this.trailFraction - this.trailSpeed * Time.deltaTime);
		SetFill(this.healthTrail, this.trailFraction);
		return this.trailFraction > this.healthFraction;
	}

	private bool UpdatePulse(CombatConfig config, float now){
		bool low = this.maxHealth > 0 && this.healthFraction < config.lowHealthFraction;

		if(!low){
			if(this.pulsing){
				this.pulsing = false;
				this.healthFillImage.color = HEALTH_COLOR;
			}
			return false;
		}

		float t = 0.5f + 0.5f * Mathf.Sin(now * PULSE_PER_SECOND * 2f * Mathf.PI);

		this.pulsing = true;
		this.healthFillImage.color = Color.Lerp(HEALTH_COLOR, PULSE_COLOR, t);
		return true;
	}

	// Fades out after poiseHideSeconds full, back in as soon as it isn't full
	private bool UpdatePoise(CombatConfig config, float now){
		bool full = this.poiseFullSince != -1f;
		float target = (full && now - this.poiseFullSince >= config.poiseHideSeconds) ? 0f : 1f;
		float alpha = Mathf.MoveTowards(this.poiseGroup.alpha, target, Time.deltaTime / POISE_FADE_SECONDS);

		this.poiseGroup.alpha = alpha;

		// Waiting to hide also keeps it running
		return alpha != target || (full && target == 1f);
	}

	// Fills from the left: the right edge is at the fraction of the bar
	private void SetFill(RectTransform fill, float fraction){
		fill.anchorMax = new Vector2(Mathf.Clamp01(fraction), 1f);
	}

	// A full-width row of the root, from y to y + height
	private static RectTransform CreateRect(string name, RectTransform parent, float y, float height){
		RectTransform rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;

		rect.SetParent(parent, false);
		rect.anchorMin = new Vector2(0f, 0f);
		rect.anchorMax = new Vector2(1f, 0f);
		rect.pivot = new Vector2(0.5f, 0f);
		rect.anchoredPosition = new Vector2(0f, y);
		rect.sizeDelta = new Vector2(0f, height);
		return rect;
	}

	// A flat colored rectangle filling its parent, inset by the given pixels
	private static Image CreateImage(string name, RectTransform parent, Color color, float inset){
		GameObject obj = new GameObject(name, typeof(RectTransform));
		RectTransform rect = (RectTransform)obj.transform;
		Image image = obj.AddComponent<Image>();

		rect.SetParent(parent, false);
		rect.anchorMin = Vector2.zero;
		rect.anchorMax = Vector2.one;
		rect.offsetMin = new Vector2(inset, inset);
		rect.offsetMax = new Vector2(-inset, -inset);
		image.color = color;
		image.raycastTarget = false;
		return image;
	}

	private static TextMeshProUGUI CreateText(RectTransform parent, TMP_FontAsset font){
		GameObject obj = new GameObject("Text", typeof(RectTransform));
		RectTransform rect = (RectTransform)obj.transform;
		TextMeshProUGUI text = obj.AddComponent<TextMeshProUGUI>();

		rect.SetParent(parent, false);
		rect.anchorMin = Vector2.zero;
		rect.anchorMax = Vector2.one;
		rect.offsetMin = Vector2.zero;
		rect.offsetMax = Vector2.zero;

		if(font != null)
			text.font = font;

		text.fontSize = FONT_SIZE;
		text.color = TEXT_COLOR;
		text.alignment = TextAlignmentOptions.Center;
		text.textWrappingMode = TextWrappingModes.NoWrap;
		text.overflowMode = TextOverflowModes.Overflow;
		text.raycastTarget = false;
		return text;
	}
}
