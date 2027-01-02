using UnityEngine;
using UnityEngine.UI;

/*
Client only. The vertical bar on the left side of a weapon's icon: what is left of its durability, emptying from the top
	Below 20% (BaseWeapon.IsLow) it turns to the alert color of the UI theme and blinks. A broken weapon has a full bar, blinking
	Show is called whenever a slot is drawn: the bar is made the first time the slot holds a weapon, as a child of the icon, and hidden when it doesn't
	It only runs (Update) while it blinks, and only changes its color twice per cycle, since every change rebuilds its Canvas
*/
public class DurabilityBar : MonoBehaviour{
	// Units of the 1920x1080 canvas
	private static readonly float WIDTH = 6f;
	private static readonly float BORDER = 1f;

	private static readonly float BLINK_SECONDS = 0.5f; // Each half of the cycle
	private static readonly float DIMMED_ALPHA = 0.25f;

	private Image background;
	private Image fill;
	private Color color;
	private bool dimmed;


	// Draws the durability of a weapon over its icon. Without a weapon, or with one that never wears out, there is no bar
	public static void Show(Image icon, BaseWeapon weapon){
		DurabilityBar bar = icon.GetComponentInChildren<DurabilityBar>(true);

		if(weapon == null || !weapon.WearsOut()){
			if(bar != null)
				bar.gameObject.SetActive(false);
			return;
		}

		if(bar == null)
			bar = Create(icon.transform);

		bar.gameObject.SetActive(true);
		bar.Set(weapon);
	}

	private static DurabilityBar Create(Transform icon){
		RectTransform rect = JournalArt.CreateRect(icon, "Durability");
		DurabilityBar bar = rect.gameObject.AddComponent<DurabilityBar>();

		rect.anchorMin = Vector2.zero;
		rect.anchorMax = new Vector2(0f, 1f);
		rect.pivot = new Vector2(0f, 0.5f);
		rect.anchoredPosition = Vector2.zero;
		rect.sizeDelta = new Vector2(WIDTH, 0f);

		bar.background = rect.gameObject.AddComponent<Image>();
		bar.background.raycastTarget = false;

		// Its parent leaves the border around it, so its anchors are the part that is full
		rect = JournalArt.CreateRect(rect, "Inside");
		JournalArt.Fill(rect, BORDER);
		bar.fill = JournalArt.CreateRect(rect, "Fill").gameObject.AddComponent<Image>();
		bar.fill.raycastTarget = false;
		return bar;
	}

	private void Set(BaseWeapon weapon){
		bool low = weapon.IsLow();
		float left = weapon.IsBroken() ? 1f : (float)weapon.GetDurability() / weapon.maxDurability;

		this.background.color = JournalArt.BAR_FRAME;
		this.fill.rectTransform.anchorMax = new Vector2(1f, left);
		this.color = low ? JournalArt.ALERT : JournalArt.PROGRESS;
		this.enabled = low;
		SetDimmed(low && IsDimmedNow());
	}

	void Update(){
		if(IsDimmedNow() != this.dimmed)
			SetDimmed(!this.dimmed);
	}

	// From the clock of the game, so every bar blinks together
	private static bool IsDimmedNow(){
		return Mathf.Repeat(Time.unscaledTime, 2f * BLINK_SECONDS) >= BLINK_SECONDS;
	}

	private void SetDimmed(bool value){
		Color shown = this.color;

		if(value)
			shown.a *= DIMMED_ALPHA;

		this.dimmed = value;
		this.fill.color = shown;
	}
}
