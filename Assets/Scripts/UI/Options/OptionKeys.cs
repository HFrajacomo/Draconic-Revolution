using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

// Client only. The keys of an action: a click on one waits for the new key (KeyCapture), and a right click removes it
public class OptionKeys : OptionRow{
	public static readonly float KEYS_HEIGHT = 40f;

	private static readonly float SLOT_HEIGHT = 34f;
	private static readonly float SLOT_SPACING = 8f;
	private static readonly float KEYS_TEXT_SIZE = 28f;
	private static readonly int NOT_WAITING = -1;
	private static readonly string NO_KEY = "-";
	private static readonly string WAITING = "...";

	private KeyBind bind;
	private RectTransform overlay; // What KeyCapture covers
	private Action<OptionRow> onHover;
	private Action<KeyBind, int, string> setKey; // The action, the slot, and the path of the key. Empty to remove it
	private CreationOption[] slots = new CreationOption[KeyBind.SLOTS];
	private int waitingSlot = NOT_WAITING;


	public static OptionKeys Create(RectTransform page, KeyBind bind, float y, Action<OptionRow> onHover, RectTransform overlay, Action<KeyBind, int, string> setKey){
		OptionKeys row = Create<OptionKeys>(page, bind.GetTextKey(), y, onHover, KEYS_HEIGHT, KEYS_TEXT_SIZE);
		float width = (CONTROL_WIDTH - (KeyBind.SLOTS - 1) * SLOT_SPACING) / KeyBind.SLOTS;

		row.bind = bind;
		row.overlay = overlay;
		row.onHover = onHover;
		row.setKey = setKey;

		for(int i=0; i < KeyBind.SLOTS; i++){
			int slot = i;

			row.slots[i] = KeySlot.Create(row.GetControl(), i * (width + SLOT_SPACING), width, SLOT_HEIGHT, KEYS_TEXT_SIZE, () => row.Wait(slot), () => row.setKey(bind, slot, ""));
		}

		return row;
	}

	public KeyBind GetBind(){return this.bind;}

	public override string GetDescription(){
		if(this.waitingSlot != NOT_WAITING)
			return Localization.Get(this.bind.CanUseEscape() ? "options.controls.waiting_escape" : "options.controls.waiting");

		return Localization.Get(this.bind.GetDescriptionKey()) + "\n" + Localization.Get("options.controls.hint");
	}

	protected override void ShowValue(){
		for(int i=0; i < KeyBind.SLOTS; i++){
			bool waiting = i == this.waitingSlot;
			string path = this.bind.keys[i];

			this.slots[i].SetText(waiting ? WAITING : path == "" ? NO_KEY : KeyNames.Get(path));
			this.slots[i].SetStyle(waiting ? CreationOptionStyle.BUTTON : CreationOptionStyle.TAB);
		}

		SetNameColor(this.bind.HasKey() ? JournalArt.INK : JournalArt.ALERT);
	}

	void OnEnable(){
		InputSystem.onDeviceChange += OnDeviceChange;
	}

	void OnDisable(){
		InputSystem.onDeviceChange -= OnDeviceChange;
	}

	// The player switched the keyboard layout, or plugged another keyboard in
	private void OnDeviceChange(InputDevice device, InputDeviceChange change){
		if(device is Keyboard && this.bind != null)
			Refresh();
	}

	private void Wait(int slot){
		// The slot was selected by the click, and picking Enter or Space would click it again
		EventSystem.current.SetSelectedGameObject(null);

		this.waitingSlot = slot;
		Refresh();
		this.onHover(this);
		KeyCapture.Begin(this.overlay, this.bind.CanUseEscape(), path => OnPicked(slot, path));
	}

	private void OnPicked(int slot, string path){
		this.waitingSlot = NOT_WAITING;

		if(path != null){
			this.setKey(this.bind, slot, path);
			return;
		}

		Refresh();
		this.onHover(this);
	}
}
