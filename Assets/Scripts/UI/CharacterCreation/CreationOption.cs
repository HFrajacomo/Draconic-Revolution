using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/*
Client only. Something that can be clicked in character creation: a race, a skill of the list, a picture of clothes, the Next button...
	Its look (CreationOptionStyle) changes when it's picked, and it has a hover and a pressed picture. The menus only say which style it has
	A dimmed option can still be clicked, so the menu can say why it isn't allowed
*/
public class CreationOption : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler{
	private static readonly float DIMMED_ALPHA = 0.45f;

	private CreationOptionStyle style;
	private Image background;
	private CanvasGroup group;
	private TextMeshProUGUI label;
	private Image line;
	private Color rowColor;
	private Action<bool> onHover;
	private bool hovered = false;
	private bool pressed = false;


	// onHover is told when the cursor enters (true) and leaves (false)
	public static CreationOption Create(Transform parent, string name, CreationOptionStyle style, float x, float y, float width, float height, UnityAction action, Action<bool> onHover=null){
		Image image = JournalArt.CreatePicture(parent, name, JournalArt.TAB, x, y, width, height);
		CreationOption option = image.gameObject.AddComponent<CreationOption>();
		Button button = image.gameObject.AddComponent<Button>();
		Navigation navigation = button.navigation;

		image.raycastTarget = true;
		navigation.mode = Navigation.Mode.None;
		button.navigation = navigation;
		button.targetGraphic = image;
		button.transition = Selectable.Transition.None;
		button.onClick.AddListener(action);
		UIClickSound.AddTo(image.gameObject);

		option.background = image;
		option.group = image.gameObject.AddComponent<CanvasGroup>();
		option.rowColor = JournalArt.INK;
		option.onHover = onHover;
		option.style = style;
		option.Refresh();
		return option;
	}

	// The word on the option, which takes the color of its style. margin is the space at its sides
	public CreationOption AddLabel(string text, float size, TextAlignmentOptions alignment, float margin=12f, bool wrap=false){
		this.label = JournalArt.CreateText(this.transform, "Label", size, JournalArt.LIGHT_TEXT, alignment);
		this.label.rectTransform.offsetMin = new Vector2(margin, 4f);
		this.label.rectTransform.offsetMax = new Vector2(-margin, -4f);
		this.label.text = text;

		if(wrap)
			CreationArt.Wrap(this.label);

		Refresh();
		return this;
	}

	// The line under a row, which goes away with the other styles
	public CreationOption AddLine(){
		RectTransform rect = (RectTransform)this.transform;

		this.line = CreationArt.CreateLine(rect, 0f, rect.sizeDelta.y - 2f, rect.sizeDelta.x);
		Refresh();
		return this;
	}

	public void SetStyle(CreationOptionStyle newStyle){
		if(this.style == newStyle)
			return;

		this.style = newStyle;
		Refresh();
	}

	// Color of the word while it's a ROW
	public void SetRowColor(Color color){
		this.rowColor = color;
		Refresh();
	}

	public void SetText(string text){
		this.label.text = text;
	}

	public void SetDimmed(bool dimmed){
		this.group.alpha = dimmed ? DIMMED_ALPHA : 1f;
	}

	public TextMeshProUGUI GetLabel(){return this.label;}
	public RectTransform GetRect(){return (RectTransform)this.transform;}

	public void OnPointerEnter(PointerEventData eventData){
		SetHovered(true);
	}

	public void OnPointerExit(PointerEventData eventData){
		SetHovered(false);
	}

	public void OnPointerDown(PointerEventData eventData){
		this.pressed = true;
		Refresh();
	}

	public void OnPointerUp(PointerEventData eventData){
		this.pressed = false;
		Refresh();
	}

	// Hidden under the cursor, which then never leaves it
	void OnDisable(){
		this.pressed = false;
		SetHovered(false);
	}

	private void SetHovered(bool isHovered){
		if(this.hovered == isHovered)
			return;

		this.hovered = isHovered;
		Refresh();

		if(this.onHover != null)
			this.onHover(isHovered);
	}

	private void Refresh(){
		bool isRow = this.style == CreationOptionStyle.ROW;

		this.background.color = !isRow ? Color.white : this.hovered ? JournalArt.HIGHLIGHT : Color.clear;
		this.background.sprite = GetSprite();

		// The middle of a slot has one color and can stretch. The other pictures have a grain
		if(this.style == CreationOptionStyle.SLOT || this.style == CreationOptionStyle.SLOT_SELECTED)
			this.background.type = Image.Type.Sliced;
		else
			JournalArt.Stretch(this.background);

		if(this.label != null)
			this.label.color = isRow ? this.rowColor : JournalArt.LIGHT_TEXT;
		if(this.line != null)
			this.line.enabled = isRow;
	}

	private Sprite GetSprite(){
		switch(this.style){
			case CreationOptionStyle.TAB:
				return JournalArt.GetSprite(this.hovered ? JournalArt.TAB_HOVER : JournalArt.TAB);
			case CreationOptionStyle.BUTTON:
				return JournalArt.GetSprite(this.pressed ? JournalArt.BUTTON_PRESSED : this.hovered ? JournalArt.BUTTON_HOVER : JournalArt.BUTTON);
			case CreationOptionStyle.SLOT:
				return CreationArt.GetStretchingSlot(this.hovered ? JournalArt.SLOT_HOVER : JournalArt.SLOT);
			case CreationOptionStyle.SLOT_SELECTED:
				return CreationArt.GetStretchingSlot(JournalArt.SLOT_HOVER);
			default:
				return null;
		}
	}
}
