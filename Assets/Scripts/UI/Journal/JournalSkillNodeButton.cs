using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/*
Client only. A node on the left page of a skill tree (JournalSkillTreePage): it says when the cursor enters it and when it's clicked
	It stays lit while it's the node described on the right page, even after the cursor leaves
*/
public class JournalSkillNodeButton : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler{
	private Image highlight;
	private JournalSkillTreePage.NodePicture picture;
	private Action onEnter;
	private Action onClick;


	public static JournalSkillNodeButton Create(RectTransform rect, Image highlight, JournalSkillTreePage.NodePicture picture, Action onEnter, Action onClick){
		JournalSkillNodeButton button = rect.gameObject.AddComponent<JournalSkillNodeButton>();
		Image catcher = rect.gameObject.AddComponent<Image>();

		// Receives the cursor on the whole node
		catcher.color = Color.clear;

		button.highlight = highlight;
		button.picture = picture;
		button.onEnter = onEnter;
		button.onClick = onClick;
		return button;
	}

	public void SetState(JournalSkillTreePage.NodeState state){
		this.picture.SetState(state);
	}

	public void SetSelected(bool selected){
		this.highlight.color = selected ? JournalArt.HIGHLIGHT : Color.clear;
	}

	public void OnPointerEnter(PointerEventData eventData){this.onEnter();}
	public void OnPointerClick(PointerEventData eventData){this.onClick();}
}
