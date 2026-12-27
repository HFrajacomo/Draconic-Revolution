using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/*
Client only. Plays the sound of clicking the button or toggle it's on (Resources/Audio/UI_SOUNDS.json, see Game Details/UI_Sounds.md)
	It isn't added by hand: AddToScene puts one on the buttons and toggles of the Menu scene when it starts. The options of a dropdown
	are created later, but they're copies of an object of the scene, so they already come with it
	A button that does nothing when clicked is silent, like the tabs of Options, which open on hover. Unity can't tell if a button got its
	action from code (onClick.AddListener), so code that does that must also call AddTo
	Opening a dropdown, text fields and sliders are silent on purpose. The options of a dropdown are toggles, so they do sound
	It listens to the click itself and not to onValueChanged, because the menus also change toggles from code
*/
public class UIClickSound : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IUpdateSelectedHandler, ISubmitHandler{
	// Serialized, so copies of the object keep it. Copies can have another name
	[SerializeField]
	private bool goesBack;

	private Selectable selectable;
	// Taken before each click: the click runs the button's action first, which may disable the button
	private bool wasInteractable = true;


	void Awake(){
		this.selectable = GetComponent<Selectable>();
	}

	// Adds the sound to every toggle of the scene and every button with a click event, including the ones of hidden menus
	public static void AddToScene(Scene scene){
		UISoundSettings settings = AudioLoader.GetUISoundSettings();
		AudioManager audioManager = AudioManager.Get();

		if(audioManager != null){
			if(settings.confirmSound != "")
				audioManager.PreloadSFX(settings.confirmSound);
			if(settings.backSound != "")
				audioManager.PreloadSFX(settings.backSound);
		}

		foreach(GameObject root in scene.GetRootGameObjects()){
			foreach(Selectable selectable in root.GetComponentsInChildren<Selectable>(true)){
				if(selectable is Toggle || (selectable is Button button && HasClickEvent(button)))
					AddTo(selectable.gameObject);
			}

			// Images that work as buttons, like the color previews of the character creation
			foreach(EventTrigger trigger in root.GetComponentsInChildren<EventTrigger>(true)){
				if(trigger.triggers.Exists(entry => entry.eventID == EventTriggerType.PointerClick))
					AddTo(trigger.gameObject);
			}
		}
	}

	// Adds the sound to one object. For buttons that get their action from code
	public static void AddTo(GameObject go){
		if(go.GetComponent<UIClickSound>() == null)
			go.AddComponent<UIClickSound>().goesBack = AudioLoader.GetUISoundSettings().IsBackButton(go.name);
	}

	// Whether the button's On Click () of the Inspector calls something. An entry without an object or a function does nothing
	private static bool HasClickEvent(Button button){
		for(int i=0; i < button.onClick.GetPersistentEventCount(); i++){
			if(button.onClick.GetPersistentTarget(i) != null && !string.IsNullOrEmpty(button.onClick.GetPersistentMethodName(i)) &&
				button.onClick.GetPersistentListenerState(i) != UnityEventCallState.Off)
				return true;
		}

		return false;
	}

	public void OnPointerDown(PointerEventData eventData){
		RememberState();
	}

	// Runs every frame while this is the selected object, right before OnSubmit
	public void OnUpdateSelected(BaseEventData eventData){
		RememberState();
	}

	public void OnPointerClick(PointerEventData eventData){
		if(eventData.button == PointerEventData.InputButton.Left)
			Play();
	}

	// Enter or a gamepad button
	public void OnSubmit(BaseEventData eventData){
		Play();
	}

	private void RememberState(){
		this.wasInteractable = this.selectable == null || this.selectable.IsInteractable();
	}

	private void Play(){
		UISoundSettings settings = AudioLoader.GetUISoundSettings();
		AudioManager audioManager = AudioManager.Get();
		string sound = this.goesBack ? settings.backSound : settings.confirmSound;
		AudioClip clip;

		if(!this.wasInteractable || audioManager == null || sound == "")
			return;

		if(audioManager.TryGetClip(sound, out clip))
			audioManager.audioTrackSFX2D.Play(clip, this.goesBack ? settings.backVolume : settings.confirmVolume);
	}
}
