using System;
using UnityEngine;
using UnityEngine.EventSystems;

/*
Client only. A rectangle that tells where it's being pressed or dragged, from (0, 0) in its bottom left corner to (1, 1) in its top right corner
	A drag that leaves the rectangle goes on, held at its edge. Needs a Graphic that receives raycasts on the same object
*/
public class ColorPickerArea : MonoBehaviour, IPointerDownHandler, IInitializePotentialDragHandler, IDragHandler{
	public Action<Vector2> onMoved;


	public void OnPointerDown(PointerEventData eventData){
		Move(eventData);
	}

	// Follows the cursor from its first pixel
	public void OnInitializePotentialDrag(PointerEventData eventData){
		eventData.useDragThreshold = false;
	}

	public void OnDrag(PointerEventData eventData){
		Move(eventData);
	}

	private void Move(PointerEventData eventData){
		RectTransform rect = (RectTransform)this.transform;
		Vector2 point;

		if(eventData.button != PointerEventData.InputButton.Left || this.onMoved == null)
			return;

		if(RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position, eventData.pressEventCamera, out point))
			this.onMoved(Rect.PointToNormalized(rect.rect, point));
	}
}
