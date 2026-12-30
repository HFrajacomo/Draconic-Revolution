using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/*
Client only. An option of the Main Menu: a bookmark that comes in from the right edge of the screen, and slides further out under the cursor.
	It's a normal Button, so the arrow keys, Enter and gamepads work too. Going to it with them also slides it out, but being selected in any other way
	doesn't, so the menu opens with every bookmark in its place
*/
public class MainMenuBookmark : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, ISelectHandler, IDeselectHandler{
	private static readonly float SLIDE = 66f; // Units it comes out
	private static readonly float PRESSED_SLIDE = 54f;
	private static readonly float SLIDE_SPEED = SLIDE / 0.12f; // Units per second
	private static readonly float LABEL_X = 62f;
	private static readonly float LABEL_SIZE = 60f;

	private RectTransform rect;
	private Image background;
	private Button button;
	private float restX;
	private bool hovered = false;
	private bool navigated = false; // Selected with the arrow keys or a gamepad
	private bool pressed = false;


	// x and y are the top left corner of its place in parent. name also decides its click sound (see UIClickSound)
	public static MainMenuBookmark Create(Transform parent, string name, string text, float x, float y, float width, float height, UnityAction action){
		Image image = JournalArt.CreatePicture(parent, name, JournalArt.BOOKMARK, x, y, width, height);
		MainMenuBookmark bookmark = image.gameObject.AddComponent<MainMenuBookmark>();
		TextMeshProUGUI label = JournalArt.CreateText(image.transform, "Label", LABEL_SIZE, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Left);

		// The part of the bookmark that is past the edge of the screen has no text
		label.rectTransform.offsetMin = new Vector2(LABEL_X, 0f);
		label.rectTransform.offsetMax = new Vector2(-(MainMenuBookmark.SLIDE + 34f), 0f);
		label.text = text;
		image.raycastTarget = true;

		bookmark.rect = image.rectTransform;
		bookmark.background = image;
		bookmark.restX = x;
		bookmark.button = image.gameObject.AddComponent<Button>();
		bookmark.button.targetGraphic = image;
		bookmark.button.transition = Selectable.Transition.None;
		bookmark.button.onClick.AddListener(action);
		UIClickSound.AddTo(image.gameObject);
		return bookmark;
	}

	// The options over and under this one, for the arrow keys. null for none
	public void SetNeighbors(MainMenuBookmark up, MainMenuBookmark down){
		Navigation navigation = new Navigation();

		navigation.mode = Navigation.Mode.Explicit;
		navigation.selectOnUp = up != null ? up.button : null;
		navigation.selectOnDown = down != null ? down.button : null;
		this.button.navigation = navigation;
	}

	public void Select(){this.button.Select();}

	public void OnPointerEnter(PointerEventData eventData){
		this.hovered = true;

		// Any other bookmark that is out goes back
		this.button.Select();
		Refresh();
	}

	public void OnPointerExit(PointerEventData eventData){
		this.hovered = false;
		this.pressed = false;
		Refresh();
	}

	public void OnPointerDown(PointerEventData eventData){
		this.pressed = eventData.button == PointerEventData.InputButton.Left;
	}

	public void OnPointerUp(PointerEventData eventData){
		this.pressed = false;
	}

	public void OnSelect(BaseEventData eventData){
		this.navigated = eventData is AxisEventData;
		Refresh();
	}

	public void OnDeselect(BaseEventData eventData){
		this.hovered = false;
		this.navigated = false;
		this.pressed = false;
		Refresh();
	}

	// The menu was closed, so it opens with the bookmark in its place
	void OnDisable(){
		this.hovered = false;
		this.navigated = false;
		this.pressed = false;
		Refresh();
		SetX(this.restX);
	}

	void Update(){
		float goal = this.restX;

		if(IsOut())
			goal -= this.pressed ? PRESSED_SLIDE : SLIDE;

		if(this.rect.anchoredPosition.x != goal)
			SetX(Mathf.MoveTowards(this.rect.anchoredPosition.x, goal, SLIDE_SPEED * Time.unscaledDeltaTime));
	}

	private bool IsOut(){return this.hovered || this.navigated;}

	private void Refresh(){
		this.background.sprite = JournalArt.GetSprite(IsOut() ? JournalArt.BOOKMARK_HOVER : JournalArt.BOOKMARK);
	}

	private void SetX(float x){
		this.rect.anchoredPosition = new Vector2(x, this.rect.anchoredPosition.y);
	}
}
