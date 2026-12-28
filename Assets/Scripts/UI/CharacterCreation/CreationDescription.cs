using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. A long text in a fixed space: it wraps, shrinks down to SMALLEST of its size if it doesn't fit, and only then scrolls with the wheel
	So the longest translation can always be read whole
*/
public class CreationDescription{
	private static readonly float SMALLEST = 0.75f;
	private static readonly float SHRINK_STEP = 0.05f;
	private static readonly float SCROLL_SENSITIVITY = 40f;

	private readonly RectTransform area;
	private readonly RectTransform content;
	private readonly TextMeshProUGUI text;
	private readonly float width;
	private readonly float fullSize;
	private float height;
	private bool centered = false;


	public CreationDescription(Transform parent, float x, float y, float width, float height, float size){
		ScrollRectNoDrag scroll;
		Image catcher;

		this.width = width;
		this.height = height;
		this.area = JournalArt.CreateRect(parent, "Description", x, y, width, height);
		this.area.gameObject.AddComponent<RectMask2D>();

		// Receives the scroll wheel
		catcher = this.area.gameObject.AddComponent<Image>();
		catcher.color = Color.clear;

		this.content = JournalArt.CreateRect(this.area, "Content", 0f, 0f, width, height);
		this.text = JournalArt.CreateText(this.content, "Text", size, JournalArt.LIGHT_TEXT, TextAlignmentOptions.TopLeft);
		this.text.enableAutoSizing = false;
		this.text.overflowMode = TextOverflowModes.Overflow;
		CreationArt.Wrap(this.text);
		this.fullSize = this.text.fontSize;

		scroll = this.area.gameObject.AddComponent<ScrollRectNoDrag>();
		scroll.viewport = this.area;
		scroll.content = this.content;
		scroll.horizontal = false;
		scroll.movementType = ScrollRect.MovementType.Clamped;
		scroll.scrollSensitivity = SCROLL_SENSITIVITY;
	}

	// Moves the top of the text, keeping its bottom
	public void SetTop(float y){
		float bottom = this.height - this.area.anchoredPosition.y;

		if(y == -this.area.anchoredPosition.y)
			return;

		this.height = bottom - y;
		JournalArt.Place(this.area, this.area.anchoredPosition.x, y, this.width, this.height);
		Fit();
	}

	// Hints are centered, descriptions aren't
	public void Show(string newText, bool isHint=false){
		if(this.text.text == newText && this.centered == isHint)
			return;

		this.centered = isHint;
		this.text.alignment = isHint ? TextAlignmentOptions.Center : TextAlignmentOptions.TopLeft;
		this.text.text = newText;
		Fit();
	}

	private void Fit(){
		float scale = 1f;
		float needed = Measure(scale);

		while(needed > this.height && scale > SMALLEST){
			scale = Mathf.Max(SMALLEST, scale - SHRINK_STEP);
			needed = Measure(scale);
		}

		JournalArt.Place(this.content, 0f, 0f, this.width, Mathf.Max(this.height, needed));
	}

	private float Measure(float scale){
		this.text.fontSize = this.fullSize * scale;
		return this.text.GetPreferredValues(this.text.text, this.width, Mathf.Infinity).y;
	}
}
