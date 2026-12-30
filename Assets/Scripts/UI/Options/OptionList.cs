using System;
using UnityEngine;

// Client only. A setting with many values, picked in a list that opens over the page (JournalList). It closes with a click outside of it
public class OptionList : OptionRow{
	private string[] names;
	private Func<int> getIndex;
	private Action<int> setIndex;
	private RectTransform overlay; // Where the list opens, over everything else
	private CreationOption button;
	private JournalList list; // null until it opens


	public static OptionList Create(RectTransform page, string key, float y, Action<OptionRow> onHover, RectTransform overlay, string[] names, Func<int> getIndex, Action<int> setIndex){
		OptionList row = Create<OptionList>(page, key, y, onHover);

		row.overlay = overlay;
		row.names = names;
		row.getIndex = getIndex;
		row.setIndex = setIndex;
		row.button = JournalList.CreateButton(row.GetControl(), 0f, 0f, CONTROL_WIDTH, CONTROL_HEIGHT, TEXT_SIZE, row.Open);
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

	public bool IsOpen(){return JournalList.IsOpen(this.list);}

	private void Open(){
		if(!IsOpen() && CanChange())
			this.list = JournalList.Open(this.overlay, this.button, this.names, this.getIndex(), false, this.setIndex);
	}

	public void Close(){
		if(IsOpen())
			this.list.Close();
	}
}
