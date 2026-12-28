using System;
using UnityEngine;
using TMPro;

// Client only. A setting that is typed
public class OptionField : OptionRow{
	private Func<string> getText;
	private TMP_InputField field;


	public static OptionField Create(RectTransform page, string key, float y, Action<OptionRow> onHover, TMP_InputField.OnValidateInput validate, Func<string> getText, Action<string> setText){
		OptionField row = Create<OptionField>(page, key, y, onHover);

		row.getText = getText;
		row.field = JournalArt.CreateInputField(row.GetControl(), "Field", 0f, 0f, CONTROL_WIDTH, CONTROL_HEIGHT, 28f, TextAlignmentOptions.Center, 12f);
		row.field.onValidateInput = validate;
		row.field.onValueChanged.AddListener(text => setText(text));
		return row;
	}

	protected override void ShowValue(){
		// Written again only if it's different, which would move the cursor while typing
		if(this.field.text != this.getText())
			this.field.SetTextWithoutNotify(this.getText());
	}
}
