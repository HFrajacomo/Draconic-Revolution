using UnityEngine;
using UnityEngine.InputSystem;

public class MouseFollowerUI : MonoBehaviour{
	private RectTransform rectTransform;
	private Canvas canvas;

	void Awake(){
		this.rectTransform = GetComponent<RectTransform>();
		this.canvas = GetComponentInParent<Canvas>();
	}

	void OnEnable(){
		FollowMouse();
	}

	void Update(){
		FollowMouse();
	}

	private void FollowMouse(){
		if(Mouse.current == null)
			return;

		Vector2 localPoint;
		RectTransformUtility.ScreenPointToLocalPointInRectangle(
			this.canvas.transform as RectTransform,
			Mouse.current.position.ReadValue(),
			this.canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera,
			out localPoint
		);

		this.rectTransform.localPosition = localPoint;
	}
}
	