using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// Client only. A setting that is on or off
public class OptionCheck : OptionRow{
	private static readonly float BORDER = 4f;

	private Func<bool> isOn;
	private Image check;


	public static OptionCheck Create(RectTransform page, string key, float y, Action<OptionRow> onHover, Func<bool> isOn, Action<bool> setOn){
		OptionCheck row = Create<OptionCheck>(page, key, y, onHover);
		Image frame = JournalArt.CreateBlock(row.GetControl(), "CheckButton", JournalArt.BAR_FRAME, CONTROL_WIDTH - CONTROL_HEIGHT, 0f, CONTROL_HEIGHT, CONTROL_HEIGHT);
		Image background = CreationArt.AddLayer(frame.transform, JournalArt.BAR_BACKGROUND, BORDER);
		Button button = frame.gameObject.AddComponent<Button>();
		Navigation navigation = new Navigation();

		row.isOn = isOn;
		row.check = CreationArt.CreateCheck(background.transform, (CONTROL_HEIGHT - 2f*BORDER - CreationArt.CHECK_SIZE.x) / 2f, (CONTROL_HEIGHT - 2f*BORDER - CreationArt.CHECK_SIZE.y) / 2f, JournalArt.PROGRESS);

		navigation.mode = Navigation.Mode.None;
		frame.raycastTarget = true;
		button.navigation = navigation;
		button.transition = Selectable.Transition.None;
		button.onClick.AddListener(() => setOn(!row.isOn()));
		UIClickSound.AddTo(frame.gameObject);
		return row;
	}

	protected override void ShowValue(){
		this.check.enabled = this.isOn();
	}
}
