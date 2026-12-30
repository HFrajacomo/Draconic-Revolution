using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Client only. A setting with a few values, which are gone through with an arrow at each side
public class OptionArrows : OptionRow{
	private static readonly float SPACING = 6f;

	private Func<int> getIndex;
	private Action<int> setIndex;
	private Func<int, string> getName;
	private int amount;
	private TextMeshProUGUI value;
	private CreationOption previous;
	private CreationOption next;


	// Values go from 0 to amount - 1. The setting can also have a value past them, which is shown but can't be picked (Custom, in Preset)
	public static OptionArrows Create(RectTransform page, string key, float y, Action<OptionRow> onHover, int amount, Func<int, string> getName, Func<int> getIndex, Action<int> setIndex){
		OptionArrows row = Create<OptionArrows>(page, key, y, onHover);
		RectTransform control = row.GetControl();
		float textX = CONTROL_HEIGHT + SPACING;

		row.amount = amount;
		row.getName = getName;
		row.getIndex = getIndex;
		row.setIndex = setIndex;
		row.previous = CreationOption.Create(control, "PreviousValueButton", CreationOptionStyle.TAB, 0f, 0f, CONTROL_HEIGHT, CONTROL_HEIGHT, () => row.Step(-1));
		row.next = CreationOption.Create(control, "NextValueButton", CreationOptionStyle.TAB, CONTROL_WIDTH - CONTROL_HEIGHT, 0f, CONTROL_HEIGHT, CONTROL_HEIGHT, () => row.Step(1));
		CreationArt.CreateLeftArrow(row.previous.transform, JournalArt.LIGHT_TEXT);
		CreationArt.CreateRightArrow(row.next.transform, JournalArt.LIGHT_TEXT);
		row.value = JournalArt.CreateText(control, "Value", textX, 0f, CONTROL_WIDTH - 2f*textX, CONTROL_HEIGHT, TEXT_SIZE, JournalArt.VALUE, TextAlignmentOptions.Center);
		return row;
	}

	public override string GetValueText(){return this.getName(this.getIndex());}

	protected override void ShowValue(){
		int index = this.getIndex();

		this.value.text = this.getName(index);
		SetArrow(this.previous, index > 0);
		SetArrow(this.next, index < this.amount - 1 || index >= this.amount);
	}

	private void Step(int direction){
		int index = this.getIndex();

		// Past the values that can be picked, the arrows go to the closest one or back to the first
		if(index >= this.amount)
			index = direction < 0 ? this.amount - 1 : 0;
		else
			index += direction;

		if(CanChange() && index >= 0 && index < this.amount)
			this.setIndex(index);
	}

	private static void SetArrow(CreationOption arrow, bool enabled){
		arrow.GetComponent<Button>().interactable = enabled;
		arrow.SetDimmed(!enabled);
	}
}
