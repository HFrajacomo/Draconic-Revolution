using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/*
Client only. Shows a text in the inventory's tooltip (ItemTooltip) while the cursor is over it, for parts of the journal that aren't item slots
	Needs a raycast target on the same object. The text is only written when the cursor enters, or by Refresh
*/
public class JournalHoverText : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {
	private PlayerInventoryManager manager;
	private Func<string> getText;
	private Image highlight; // Lit while hovered. Can be null
	private bool hovered = false;


	public static JournalHoverText AddTo(Graphic target, PlayerInventoryManager manager, Func<string> getText, Image highlight=null){
		JournalHoverText hover = target.gameObject.AddComponent<JournalHoverText>();

		target.raycastTarget = true;
		hover.manager = manager;
		hover.getText = getText;
		hover.highlight = highlight;
		return hover;
	}

	// The text changed. Writes it again if it's being shown
	public void Refresh(){
		if(this.hovered)
			this.manager.SetHoveredText(this, this.getText());
	}

	public void OnPointerEnter(PointerEventData eventData){
		this.hovered = true;
		SetHighlight(true);
		this.manager.SetHoveredText(this, this.getText());
	}

	public void OnPointerExit(PointerEventData eventData){
		Leave();
	}

	// The journal closed or changed section under the cursor
	void OnDisable(){
		if(this.manager != null)
			Leave();
	}

	private void Leave(){
		this.hovered = false;
		SetHighlight(false);
		this.manager.ClearHoveredText(this);
	}

	private void SetHighlight(bool active){
		if(this.highlight != null)
			this.highlight.color = active ? JournalArt.HIGHLIGHT : Color.clear;
	}
}
