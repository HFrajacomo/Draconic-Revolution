using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

// Client only. A setting with many values, picked in a list that opens over the page. It closes with a click outside of it
public class OptionList : OptionRow{
	private static readonly float ROW_HEIGHT = 44f;
	private static readonly float ROW_SPACING = 2f;
	private static readonly int VISIBLE_ROWS = 7; // The list scrolls with more
	private static readonly float MARGIN_INSIDE = 8f;
	private static readonly float BAR_SPACE = 16f; // What the rows lose when there is a scroll bar
	private static readonly float ARROW_SPACE = 48f;
	private static readonly float SCREEN = 8000f; // Bigger than any screen

	private string[] names;
	private Func<int> getIndex;
	private Action<int> setIndex;
	private RectTransform overlay; // Where the list opens, over everything else
	private CreationOption button;
	private GameObject list; // null while it's closed


	public static OptionList Create(RectTransform page, string key, float y, Action<OptionRow> onHover, RectTransform overlay, string[] names, Func<int> getIndex, Action<int> setIndex){
		OptionList row = Create<OptionList>(page, key, y, onHover);
		RectTransform arrow;

		row.overlay = overlay;
		row.names = names;
		row.getIndex = getIndex;
		row.setIndex = setIndex;
		row.button = CreationOption.Create(row.GetControl(), "OpenListButton", CreationOptionStyle.TAB, 0f, 0f, CONTROL_WIDTH, CONTROL_HEIGHT, row.Open)
			.AddLabel("", TEXT_SIZE, TextAlignmentOptions.Center);
		row.button.GetLabel().rectTransform.offsetMax = new Vector2(-ARROW_SPACE, -4f);
		arrow = JournalArt.CreateRect(row.button.transform, "ArrowSpace", CONTROL_WIDTH - ARROW_SPACE, 0f, ARROW_SPACE, CONTROL_HEIGHT);
		CreationArt.CreateDownArrow(arrow, JournalArt.LIGHT_TEXT);
		return row;
	}

	public override string GetValueText(){
		int index = this.getIndex();

		return index >= 0 && index < this.names.Length ? this.names[index] : "";
	}

	protected override void ShowValue(){
		this.button.SetText(GetValueText());
	}

	void OnDisable(){
		Close();
	}

	public bool IsOpen(){return this.list != null;}

	private void Open(){
		int picked = this.getIndex();
		int visible = Mathf.Min(this.names.Length, VISIBLE_ROWS);
		bool scrolls = this.names.Length > VISIBLE_ROWS;
		float height = visible * (ROW_HEIGHT + ROW_SPACING) - ROW_SPACING;
		float contentHeight = this.names.Length * (ROW_HEIGHT + ROW_SPACING) - ROW_SPACING;
		float width = CONTROL_WIDTH - 2f*MARGIN_INSIDE;
		RectTransform root, box, area, content;
		Image outside;

		if(this.list != null || !CanChange())
			return;

		root = JournalArt.CreateRect(this.overlay, "List");
		this.list = root.gameObject;

		// Behind the list, over everything else
		outside = JournalArt.CreateBlock(root, "Outside", Color.clear, -SCREEN / 2f, -SCREEN / 2f, SCREEN, SCREEN);
		outside.raycastTarget = true;
		AddClick(outside.gameObject, Close);

		// Placed under its button, and then moved to the overlay
		box = CreationArt.CreateBox(this.button.transform, "Box", 0f, CONTROL_HEIGHT, CONTROL_WIDTH, height + 2f*MARGIN_INSIDE);
		box.SetParent(root, true);
		box.GetComponent<Image>().raycastTarget = true;

		area = JournalArt.CreateRect(box, "Area", MARGIN_INSIDE, MARGIN_INSIDE, width, height);
		content = JournalArt.CreateRect(area, "Content", 0f, 0f, width - (scrolls ? BAR_SPACE : 0f), contentHeight);

		for(int i=0; i < this.names.Length; i++)
			CreateValue(content, i, i == picked, content.sizeDelta.x);

		if(scrolls){
			// The picked value in the middle, or as close to it as the ends of the list let it
			float y = (picked + 0.5f) * (ROW_HEIGHT + ROW_SPACING) - height / 2f;

			content.anchoredPosition = new Vector2(0f, Mathf.Clamp(y, 0f, contentHeight - height));
			CreationArt.AddScroll(area, content, width, height);
		}
	}

	private void CreateValue(RectTransform content, int index, bool isPicked, float width){
		CreationOption.Create(content, "Value", isPicked ? CreationOptionStyle.BUTTON : CreationOptionStyle.TAB, 0f, index * (ROW_HEIGHT + ROW_SPACING), width, ROW_HEIGHT, () => Pick(index))
			.AddLabel(this.names[index], 30f, TextAlignmentOptions.Center);
	}

	private void Pick(int index){
		Close();
		this.setIndex(index);
	}

	public void Close(){
		if(this.list == null)
			return;

		// Destroyed at the end of the frame, so it's hidden until then
		this.list.SetActive(false);
		Destroy(this.list);
		this.list = null;
	}

	private static void AddClick(GameObject target, Action onClick){
		EventTrigger trigger = target.AddComponent<EventTrigger>();
		EventTrigger.Entry entry = new EventTrigger.Entry();

		entry.eventID = EventTriggerType.PointerClick;
		entry.callback.AddListener(_ => onClick());
		trigger.triggers.Add(entry);
	}
}
