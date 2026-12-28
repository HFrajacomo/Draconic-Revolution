using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/*
Client only. A setting on a page of Options: its name at the left, and at the right the control that changes it, made by each kind of row:
	OptionArrows for a few values, OptionList for many, OptionSlider for a range, OptionCheck for on and off, OptionField for something typed, OptionKeys for the keys of an action
	A row keeps no value. It reads the setting when it's refreshed, which never calls the setter, so showing a setting can't change it
See Game Details/Journal_Menus.md
*/
public abstract class OptionRow : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler{
	public static readonly float HEIGHT = 54f;
	protected static readonly float CONTROL_X = 324f;
	protected static readonly float CONTROL_WIDTH = 348f;
	protected static readonly float CONTROL_HEIGHT = 44f;
	protected static readonly float CONTROL_Y = 4f;
	protected static readonly float TEXT_SIZE = 32f;
	private static readonly float SMALL_CONTROL_Y = 2f;

	private static readonly float MARGIN = 12f;
	private static readonly float DISABLED_ALPHA = 0.45f;

	private string key;
	private string descriptionKey;
	private string groupKey; // null when its name is enough
	private Action<OptionRow> onHover;
	private Func<bool> isEnabled;
	private Func<OptionRating> usage;
	private Image background;
	private CanvasGroup control;
	private TextMeshProUGUI nameText;


	// Shows the setting as it is now
	protected abstract void ShowValue();
	// The picked value as text. null if it's already seen in the control, or has no name
	public virtual string GetValueText(){return null;}

	// key: text key of its name. Its description is the same key followed by .description
	protected static T Create<T>(RectTransform page, string key, float y, Action<OptionRow> onHover) where T : OptionRow{
		return Create<T>(page, key, y, onHover, HEIGHT, TEXT_SIZE);
	}

	// For rows with another height. A lower row leaves less space over its control
	protected static T Create<T>(RectTransform page, string key, float y, Action<OptionRow> onHover, float height, float textSize) where T : OptionRow{
		RectTransform rect = JournalArt.CreateRect(page, "Option", 0f, y, CreationArt.PAGE_WIDTH, height);
		T row = rect.gameObject.AddComponent<T>();

		row.key = key;
		row.descriptionKey = key + ".description";
		row.onHover = onHover;
		row.background = rect.gameObject.AddComponent<Image>();
		row.background.color = Color.clear;
		row.nameText = CreationArt.CreateLabel(rect, MARGIN, 0f, CONTROL_X - 2f*MARGIN, height - 2f, textSize, key);
		row.nameText.color = JournalArt.INK;
		CreationArt.CreateLine(rect, 0f, height - 2f, CreationArt.PAGE_WIDTH);
		row.control = JournalArt.CreateRect(rect, "Control", CONTROL_X, height >= HEIGHT ? CONTROL_Y : SMALL_CONTROL_Y, CONTROL_WIDTH, Mathf.Min(CONTROL_HEIGHT, height)).gameObject.AddComponent<CanvasGroup>();
		return row;
	}

	// The setting can only be changed while this is true
	public OptionRow EnabledWhen(Func<bool> condition){
		this.isEnabled = condition;
		return this;
	}

	// Another text than the one of its key
	public OptionRow DescribedBy(string key){
		this.descriptionKey = key;
		return this;
	}

	// The description names the group too, for settings whose name says little without it, like 2D
	public OptionRow NamedAfter(string group){
		this.groupKey = group;
		return this;
	}

	// What the picked value uses, for the bars of its description (OptionUsage)
	public OptionRow WithUsage(Func<OptionRating> getUsage){
		this.usage = getUsage;
		return this;
	}

	public string GetKey(){return this.key;}
	public string GetFullName(){return (this.groupKey == null ? "" : Localization.Get(this.groupKey) + " - ") + Localization.Get(this.key);}
	public virtual string GetDescription(){return Localization.Get(this.descriptionKey);}
	public OptionRating GetUsage(){return this.usage == null ? null : this.usage();} // null for a setting without bars

	public void Refresh(){
		bool enabled = this.isEnabled == null || this.isEnabled();

		this.control.interactable = enabled;
		this.control.alpha = enabled ? 1f : DISABLED_ALPHA;
		ShowValue();
	}

	// Moving over its control doesn't count as leaving it
	public void OnPointerEnter(PointerEventData eventData){
		this.background.color = JournalArt.HIGHLIGHT;
		this.onHover(this);
	}

	public void OnPointerExit(PointerEventData eventData){
		this.background.color = Color.clear;
	}

	protected RectTransform GetControl(){return (RectTransform)this.control.transform;}
	protected void SetNameColor(Color color){this.nameText.color = color;}
	protected bool CanChange(){return this.control.interactable;}
}
