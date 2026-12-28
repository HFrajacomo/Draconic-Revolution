using UnityEngine;
using UnityEngine.UI;

using Object = System.Object;

// A box with the color of something, which opens the ColorPicker when clicked. While the picker is open, it takes the place of the items list
public class ColorPickerPreview : MonoBehaviour {
	public ColorPicker picker;
	public GameObject itemsViewPort;
	public GameObject itemsScrollBar;
	public Image viewScrollbar;
	public Image previewColor;
	public GameObject connectedMenu;

	[Tooltip("English title of the picker. Only used by Bind Scene Texts, to find its Picker Key")]
	public string pickerText;
	[Tooltip("Text key shown as the picker's title (e.g. character.appearance.primary_color)")]
	public string pickerKey;

	private Color selectedColor;
	private bool isPicking = false; // The picker is open for this color, and not for another one

	// Opens the picker, or closes it if it's already picking this color
	public void ClickPreview(){
		if(this.isPicking){
			this.picker.Close();
			return;
		}

		// If the picker is open for another color, this closes that one first, which shows the items again
		this.picker.Open(this.pickerKey, this.selectedColor, SetColor, OnPickerClosed);
		this.isPicking = true;
		ShowItems(false);
	}

	// Closes the picker, whichever color it's picking
	public void ResetPreview(){
		this.picker.Close();
	}

	public void SetColor(Color c){
		this.selectedColor = c;
		this.previewColor.color = c;

		Object[] arguments = new Object[2];
		arguments[0] = this.selectedColor;
		arguments[1] = this;

		this.connectedMenu.SendMessage("ChangeColor", arguments);
	}

	// No callback
	public void SetDefiniteColor(Color c){
		this.selectedColor = c;
		this.previewColor.color = c;
	}

	public Color GetColor(){return this.selectedColor;}

	private void OnPickerClosed(){
		this.isPicking = false;
		ShowItems(true);
	}

	private void ShowItems(bool show){
		this.itemsViewPort.SetActive(show);
		this.itemsScrollBar.SetActive(show);
		this.viewScrollbar.enabled = show;
	}
}
