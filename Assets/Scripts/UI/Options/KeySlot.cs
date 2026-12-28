using System;
using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

// Client only. One of the keys of an action in Options > Controls. Its CreationOption receives the left click, and this one the right click
public class KeySlot : MonoBehaviour, IPointerClickHandler{
	private static readonly Vector2 LABEL_MARGIN = new Vector2(8f, 2f);

	private Action onRightClick;


	public static CreationOption Create(Transform parent, float x, float width, float height, float textSize, Action onClick, Action onRightClick){
		CreationOption option = CreationOption.Create(parent, "KeySlot", CreationOptionStyle.TAB, x, 0f, width, height, () => onClick())
			.AddLabel("", textSize, TextAlignmentOptions.Center);

		// The slot is low, so its text has less space over and under it than other options
		option.GetLabel().rectTransform.offsetMin = LABEL_MARGIN;
		option.GetLabel().rectTransform.offsetMax = -LABEL_MARGIN;
		option.gameObject.AddComponent<KeySlot>().onRightClick = onRightClick;
		return option;
	}

	public void OnPointerClick(PointerEventData eventData){
		if(eventData.button == PointerEventData.InputButton.Right)
			this.onRightClick();
	}
}
