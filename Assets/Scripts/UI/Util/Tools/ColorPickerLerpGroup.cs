using UnityEngine;

// Tells a menu when the color of a gradient slider changes. Used by the skin color, which only goes between the tones of a race
public class ColorPickerLerpGroup : MonoBehaviour{
	public ColorPickerLerp colorGradient;
	public Menu connectedMenu;

	private Color finalColor;

	void Update(){
		if(this.finalColor != this.colorGradient.GetColor()){
			this.finalColor = this.colorGradient.GetColor();
			this.connectedMenu.SendMessage("ChangeMainColor", (object)this.finalColor);
		}
	}
}
