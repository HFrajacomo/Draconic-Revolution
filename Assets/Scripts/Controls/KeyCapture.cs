using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

/*
Client only. Waits for the next key, button of the mouse or turn of the wheel, for Options > Controls
	Meanwhile an invisible cover over the whole menu receives the clicks, and the Admin Console doesn't open (IsWaiting)
*/
public class KeyCapture : MonoBehaviour{
	private static readonly float COVER_SIZE = 8000f; // Bigger than any screen
	private static readonly float ALT_GR_TIME = 0.06f;

	private static int lastFrame = -10; // Last one in which something was waiting

	private bool canUseEscape;
	private Action<string> onDone;
	private bool waitingAltGr = false;
	private float altGrEnd;


	// overlay: over everything else of the menu. onDone is told the path of the key, or null if Escape cancelled it
	public static void Begin(RectTransform overlay, bool canUseEscape, Action<string> onDone){
		Image cover = JournalArt.CreateBlock(overlay, "KeyCapture", Color.clear, -COVER_SIZE / 2f, -COVER_SIZE / 2f, COVER_SIZE, COVER_SIZE);
		KeyCapture capture = cover.gameObject.AddComponent<KeyCapture>();

		cover.raycastTarget = true;
		capture.canUseEscape = canUseEscape;
		capture.onDone = onDone;
		KeyCapture.lastFrame = Time.frameCount;
	}

	// Also true right after it ends, so the character of the picked key doesn't reach anything else
	public static bool IsWaiting(){return Time.frameCount <= KeyCapture.lastFrame + 1;}

	void Update(){
		Keyboard keyboard = Keyboard.current;
		string path;

		KeyCapture.lastFrame = Time.frameCount;

		// Many layouts send Left Ctrl right before AltGr
		if(this.waitingAltGr){
			if(keyboard != null && keyboard.rightAltKey.isPressed)
				Finish(KeyNames.GetPath(keyboard.rightAltKey));
			else if(Time.unscaledTime >= this.altGrEnd)
				Finish(KeyNames.KEYBOARD + "leftCtrl");

			return;
		}

		if(keyboard != null && keyboard.escapeKey.wasPressedThisFrame){
			Finish(this.canUseEscape ? KeyBinds.ESCAPE : null);
			return;
		}

		path = FindKey(keyboard) ?? FindMouse(Mouse.current);

		if(path != null)
			Finish(path);
	}

	private string FindKey(Keyboard keyboard){
		if(keyboard == null)
			return null;

		if(keyboard.leftCtrlKey.wasPressedThisFrame){
			this.waitingAltGr = true;
			this.altGrEnd = Time.unscaledTime + ALT_GR_TIME;
			return null;
		}

		foreach(KeyControl key in keyboard.allKeys){
			if(key.wasPressedThisFrame && KeyNames.CanBePicked(key))
				return KeyNames.GetPath(key);
		}

		return null;
	}

	private static string FindMouse(Mouse mouse){
		float wheel;

		if(mouse == null)
			return null;

		foreach(string button in KeyNames.MOUSE_BUTTONS){
			if(mouse.GetChildControl<ButtonControl>(button).wasPressedThisFrame)
				return KeyNames.MOUSE + button;
		}

		wheel = mouse.scroll.y.ReadValue();
		return wheel > 0f ? KeyNames.WHEEL_UP : wheel < 0f ? KeyNames.WHEEL_DOWN : null;
	}

	private void Finish(string path){
		// It's only destroyed at the end of the frame, so a picked mouse button is still pressed on the cover and not on what is under it
		Destroy(this.gameObject);
		this.onDone(path);
	}
}
