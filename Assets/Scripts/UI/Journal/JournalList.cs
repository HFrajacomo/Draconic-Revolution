using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/*
Client only. The list of values that opens over the journal from a button, like a language or a starting biome. Used by OptionList and CreateWorldMenu
	Picking a value or clicking outside closes it. It scrolls when it has more values than VISIBLE_ROWS. See Game Details/Journal_Menus.md
*/
public class JournalList : MonoBehaviour{
	private static readonly float ROW_HEIGHT = 44f;
	private static readonly float ROW_SPACING = 2f;
	private static readonly int VISIBLE_ROWS = 7;
	private static readonly float MARGIN = 8f;
	private static readonly float BAR_SPACE = 16f; // What the rows lose when there is a scroll bar
	private static readonly float ARROW_SPACE = 48f;
	private static readonly float SCREEN = 8000f; // Bigger than any screen

	private Action<int> onPick;


	// The button that shows the picked value and opens the list, with an arrow at its right side
	public static CreationOption CreateButton(Transform parent, float x, float y, float width, float height, float textSize, UnityAction open){
		CreationOption button = CreationOption.Create(parent, "OpenListButton", CreationOptionStyle.TAB, x, y, width, height, open).AddLabel("", textSize, TextAlignmentOptions.Center);
		RectTransform arrow = JournalArt.CreateRect(button.transform, "ArrowSpace", width - ARROW_SPACE, 0f, ARROW_SPACE, height);

		button.GetLabel().rectTransform.offsetMax = new Vector2(-ARROW_SPACE, -4f);
		CreationArt.CreateDownArrow(arrow, JournalArt.LIGHT_TEXT);
		return button;
	}

	// Opens under the button, as wide as it, or over it with upwards. overlay: where it's placed, over everything else
	public static JournalList Open(RectTransform overlay, CreationOption button, string[] names, int picked, bool upwards, Action<int> onPick){
		Vector2 buttonSize = button.GetRect().sizeDelta;
		int visible = Mathf.Min(names.Length, VISIBLE_ROWS);
		bool scrolls = names.Length > VISIBLE_ROWS;
		float height = visible * (ROW_HEIGHT + ROW_SPACING) - ROW_SPACING;
		float contentHeight = names.Length * (ROW_HEIGHT + ROW_SPACING) - ROW_SPACING;
		float width = buttonSize.x - 2f*MARGIN;
		float boxHeight = height + 2f*MARGIN;
		RectTransform root = JournalArt.CreateRect(overlay, "List");
		JournalList list = root.gameObject.AddComponent<JournalList>();
		RectTransform box, area, content;
		Image outside;

		list.onPick = onPick;

		// Behind the list, over everything else
		outside = JournalArt.CreateBlock(root, "Outside", Color.clear, -SCREEN / 2f, -SCREEN / 2f, SCREEN, SCREEN);
		outside.raycastTarget = true;
		AddClick(outside.gameObject, list.Close);

		// Placed next to its button, and then moved to the overlay
		box = CreationArt.CreateBox(button.transform, "Box", 0f, upwards ? -boxHeight : buttonSize.y, buttonSize.x, boxHeight);
		box.SetParent(root, true);
		box.GetComponent<Image>().raycastTarget = true;

		area = JournalArt.CreateRect(box, "Area", MARGIN, MARGIN, width, height);
		content = JournalArt.CreateRect(area, "Content", 0f, 0f, width - (scrolls ? BAR_SPACE : 0f), contentHeight);

		for(int i=0; i < names.Length; i++)
			list.CreateValue(content, names[i], i, i == picked);

		if(scrolls){
			// The picked value in the middle, or as close to it as the ends of the list let it
			float y = (picked + 0.5f) * (ROW_HEIGHT + ROW_SPACING) - height / 2f;

			content.anchoredPosition = new Vector2(0f, Mathf.Clamp(y, 0f, contentHeight - height));
			CreationArt.AddScroll(area, content, width, height);
		}

		return list;
	}

	// False as soon as it closes, even though it's only destroyed at the end of the frame
	public static bool IsOpen(JournalList list){return list != null && list.gameObject.activeSelf;}

	public void Close(){
		// Destroyed at the end of the frame, so it's hidden until then
		this.gameObject.SetActive(false);
		Destroy(this.gameObject);
	}

	private void CreateValue(RectTransform content, string text, int index, bool isPicked){
		CreationOption.Create(content, "Value", isPicked ? CreationOptionStyle.BUTTON : CreationOptionStyle.TAB, 0f, index * (ROW_HEIGHT + ROW_SPACING), content.sizeDelta.x, ROW_HEIGHT, () => Pick(index))
			.AddLabel(text, 30f, TextAlignmentOptions.Center);
	}

	private void Pick(int index){
		Close();
		this.onPick(index);
	}

	private static void AddClick(GameObject target, Action onClick){
		EventTrigger trigger = target.AddComponent<EventTrigger>();
		EventTrigger.Entry entry = new EventTrigger.Entry();

		entry.eventID = EventTriggerType.PointerClick;
		entry.callback.AddListener(_ => onClick());
		trigger.triggers.Add(entry);
	}
}
