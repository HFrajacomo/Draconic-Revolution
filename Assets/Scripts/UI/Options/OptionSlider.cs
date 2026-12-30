using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Client only. A setting that is a whole number between two others
public class OptionSlider : OptionRow{
	private static readonly float VALUE_WIDTH = 78f;
	private static readonly float TRACK_HEIGHT = 20f;
	private static readonly float HANDLE_WIDTH = 16f;
	private static readonly float BORDER = 4f;

	private Func<int> getNumber;
	private Func<int, string> getName;
	private Slider slider;
	private TextMeshProUGUI value;


	public static OptionSlider Create(RectTransform page, string key, float y, Action<OptionRow> onHover, int min, int max, Func<int, string> getName, Func<int> getNumber, Action<int> setNumber){
		OptionSlider row = Create<OptionSlider>(page, key, y, onHover);
		RectTransform control = row.GetControl();

		row.getName = getName;
		row.getNumber = getNumber;
		row.value = JournalArt.CreateText(control, "Value", CONTROL_WIDTH - VALUE_WIDTH, 0f, VALUE_WIDTH, CONTROL_HEIGHT, TEXT_SIZE, JournalArt.VALUE, TextAlignmentOptions.Right);
		row.slider = CreateSlider(control, CONTROL_WIDTH - VALUE_WIDTH);
		row.slider.wholeNumbers = true;
		row.slider.minValue = min;
		row.slider.maxValue = max;
		row.slider.onValueChanged.AddListener(number => setNumber(Mathf.RoundToInt(number)));
		return row;
	}

	public override string GetValueText(){return this.getName(this.getNumber());}

	protected override void ShowValue(){
		this.slider.SetValueWithoutNotify(this.getNumber());
		this.value.text = GetValueText();
	}

	private static Slider CreateSlider(RectTransform parent, float width){
		RectTransform rect = JournalArt.CreateRect(parent, "Slider", 0f, 0f, width, CONTROL_HEIGHT);
		Image frame = JournalArt.CreateBlock(rect, "Track", JournalArt.BAR_FRAME, 0f, (CONTROL_HEIGHT - TRACK_HEIGHT) / 2f, width, TRACK_HEIGHT);
		Image background = CreationArt.AddLayer(frame.transform, JournalArt.BAR_BACKGROUND, BORDER);
		RectTransform fill = CreationArt.AddLayer(background.transform, JournalArt.PROGRESS, 0f).rectTransform;
		RectTransform handleArea = JournalArt.CreateRect(rect, "HandleArea");
		Image handle = JournalArt.CreateBlock(handleArea, "Handle", JournalArt.BAR_FRAME, 0f, 0f, 0f, 0f);
		Navigation navigation = new Navigation();
		Image catcher = rect.gameObject.AddComponent<Image>();
		Slider slider;

		// Can be pressed anywhere on its height, not only on the track
		catcher.color = Color.clear;

		// The middle of the handle goes from one end of the track to the other. The slider moves its anchors
		handleArea.offsetMin = new Vector2(HANDLE_WIDTH / 2f, 0f);
		handleArea.offsetMax = new Vector2(-HANDLE_WIDTH / 2f, 0f);
		handle.rectTransform.pivot = new Vector2(0.5f, 0.5f);
		handle.rectTransform.anchoredPosition = Vector2.zero;
		handle.rectTransform.sizeDelta = new Vector2(HANDLE_WIDTH, -4f);
		CreationArt.AddLayer(handle.transform, JournalArt.LIGHT_TEXT, BORDER);

		navigation.mode = Navigation.Mode.None;
		slider = rect.gameObject.AddComponent<Slider>();
		slider.transition = Selectable.Transition.None;
		slider.navigation = navigation;
		slider.fillRect = fill;
		slider.handleRect = handle.rectTransform;
		return slider;
	}
}
