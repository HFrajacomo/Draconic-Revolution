using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/*
Client only. The row of a node on the left page of a skill tree (JournalSkillTreePage): it says when the cursor enters it and when it's clicked
	It stays lit while it's the node described on the right page, even after the cursor leaves
*/
public class JournalSkillNodeRow : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler{
	private Image highlight;
	private JournalSkillTreePage.NodePicture picture;
	private TextMeshProUGUI nodeName;
	private TextMeshProUGUI level;
	private Action onEnter;
	private Action onClick;


	public static JournalSkillNodeRow Create(RectTransform rect, Image highlight, JournalSkillTreePage.NodePicture picture, TextMeshProUGUI nodeName, TextMeshProUGUI level, Action onEnter, Action onClick){
		JournalSkillNodeRow row = rect.gameObject.AddComponent<JournalSkillNodeRow>();
		Image catcher = rect.gameObject.AddComponent<Image>();

		// Receives the cursor on the whole row
		catcher.color = Color.clear;

		row.highlight = highlight;
		row.picture = picture;
		row.nodeName = nodeName;
		row.level = level;
		row.onEnter = onEnter;
		row.onClick = onClick;
		return row;
	}

	public void SetState(JournalSkillTreePage.NodeState state){
		this.picture.SetState(state);
		this.nodeName.color = state == JournalSkillTreePage.NodeState.LOCKED ? JournalArt.FADED : JournalArt.INK;
		this.level.color = state == JournalSkillTreePage.NodeState.LOCKED ? JournalArt.FADED : JournalArt.LABEL;
	}

	public void SetSelected(bool selected){
		this.highlight.color = selected ? JournalArt.HIGHLIGHT : Color.clear;
	}

	public void OnPointerEnter(PointerEventData eventData){this.onEnter();}
	public void OnPointerClick(PointerEventData eventData){this.onClick();}
}
