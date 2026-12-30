using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/*
A slot of an inventory UI: tells PlayerInventoryManager about its clicks and when the cursor is over it
	Its frame lights up while hovered, and turns red if the stack held by the cursor can't be put in it. Slots of actions have their own frames
*/
public class InventoryButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler {
	[SerializeField]
	public byte inventoryCode;
	[SerializeField]
	public ushort slot;
	[SerializeField]
	public PlayerInventoryManager invController;
	private Image frame;
	private bool isActionSlot;
	private bool isHovered;

    public void OnPointerClick(PointerEventData ped){
    	if(ped.button == PointerEventData.InputButton.Right){
    		invController.RightClick(inventoryCode, slot);
    	}
    	else if(ped.button == PointerEventData.InputButton.Left){
    		invController.LeftClick(inventoryCode, slot);
    	}

    	// The click may have changed what the cursor holds
    	RefreshFrame();
    }

    // The Drop key drops from the hovered slot (MainControllerManager.OnDrop). Hovering also shows the item's tooltip (ItemTooltip, through PlayerInventoryManager)
    public void OnPointerEnter(PointerEventData eventData){
        this.isHovered = true;
        this.invController.SetHoveredSlot(this.inventoryCode, this.slot);
        RefreshFrame();
    }

    public void OnPointerExit(PointerEventData eventData){
        this.isHovered = false;
        this.invController.ClearHoveredSlot(this.inventoryCode, this.slot);
        RefreshFrame();
    }

    // The slot was hidden under the cursor (journal closed or section changed), which sends no exit event
    void OnDisable(){
        if(!this.isHovered)
            return;

        this.isHovered = false;
        this.invController.ClearHoveredSlot(this.inventoryCode, this.slot);
        RefreshFrame();
    }

    private void RefreshFrame(){
        string sprite = this.isActionSlot ? JournalArt.ACTION_SLOT : JournalArt.SLOT;

        if(this.frame == null)
            return;

        if(this.isHovered){
            if(this.invController.CanReceiveHeld(this.inventoryCode, this.slot))
                sprite = this.isActionSlot ? JournalArt.ACTION_SLOT_HOVER : JournalArt.SLOT_HOVER;
            else
                sprite = this.isActionSlot ? JournalArt.ACTION_SLOT_REFUSED : JournalArt.SLOT_REFUSED;
        }

        this.frame.sprite = JournalArt.GetSprite(sprite);
    }

    public void SetController(PlayerInventoryManager manager){this.invController = manager;}
    public void SetFrame(Image image, bool isActionSlot){
        this.frame = image;
        this.isActionSlot = isActionSlot;
    }
}
