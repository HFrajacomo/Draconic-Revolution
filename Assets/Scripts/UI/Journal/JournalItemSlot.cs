using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. A slot that only shows an item, like a material of a recipe. It isn't part of any inventory, so nothing can be taken from it
	Hovering it shows the item's tooltip. Clicks go to what is behind it, like the row of the recipe
	Icons are RawImages without a material of their own, so slots with the same item are drawn together
*/
public class JournalItemSlot : MonoBehaviour{
	private static readonly float FRAME = 8f; // Between the edge of the slot and its icon
	private static readonly float DIMMED_ALPHA = 0.5f;

	private Image frame;
	private RawImage icon;
	private TextMeshProUGUI amountText;
	private JournalHoverText hover;
	private Item item;
	private RecipeItem material; // Set when it shows a material of a recipe
	private int needed = 0; // Written under the item in the tooltip, with owned. Nothing is written when it's 0
	private int owned = 0;
	private bool stretches;


	/*
	scale: how much bigger than a slot of the inventory it is, with all of its pixels, like 2
		Smaller ones (fits) keep the thickness of the frame, and the 32x32 icons are sharp when size is 48 (1x) or 80 (2x)
	*/
	public static JournalItemSlot Create(Transform parent, PlayerInventoryManager manager, float x, float y, float size, float scale=1f){
		Image frame = JournalArt.CreatePicture(parent, "ItemSlot", JournalArt.SLOT, x, y, size, size);
		JournalItemSlot slot = frame.gameObject.AddComponent<JournalItemSlot>();

		slot.frame = frame;
		slot.stretches = size < JournalArt.SLOT_SIZE;

		slot.icon = JournalArt.CreateRect(frame.transform, "Icon").gameObject.AddComponent<RawImage>();
		slot.icon.raycastTarget = false;
		JournalArt.Fill(slot.icon.rectTransform, FRAME * scale);

		slot.amountText = JournalArt.CreateAmountText(frame.transform, "Amount");
		slot.amountText.fontSize *= scale;
		JournalArt.Fill(slot.amountText.rectTransform, FRAME * scale);

		slot.hover = JournalHoverText.AddTo(frame, manager, slot.GetTooltip);
		slot.SetFrame(JournalArt.SLOT);
		return slot;
	}

	// An amount of 0 isn't written
	public void SetItem(Item newItem, int amount){
		this.item = newItem;
		this.material = null;
		ShowItem(amount);
	}

	// A material of a recipe. If it accepts several items, shown is the one in the slot and the tooltip lists them all
	public void SetMaterial(RecipeItem newMaterial, Item shown, int amount){
		if(this.material == newMaterial && this.item == shown)
			return;

		this.item = shown;
		this.material = newMaterial;
		ShowItem(amount);
	}

	private void ShowItem(int amount){
		this.icon.texture = ItemLoader.GetSprite(this.item.GetID());
		SetAmount(amount);
		this.hover.Refresh();
	}

	// 0 isn't written
	public void SetAmount(int amount){
		this.amountText.text = amount > 0 ? amount.ToString() : "";
	}

	// How many the tooltip says that are needed, and how many the player has
	public void SetCounts(int newNeeded, int newOwned){
		if(this.needed == newNeeded && this.owned == newOwned)
			return;

		this.needed = newNeeded;
		this.owned = newOwned;
		this.hover.Refresh();
	}

	// There isn't enough of the item: a red frame and a red amount, so it's also seen in themes whose slots are red
	public void SetMissing(bool missing){
		Color color = Color.white;

		if(missing)
			ColorUtility.TryParseHtmlString(CreationArt.BOX_PENALTY_COLOR, out color);

		SetFrame(missing ? JournalArt.SLOT_REFUSED : JournalArt.SLOT);
		this.amountText.color = color;
		SetDimmed(missing);
	}

	public void SetDimmed(bool dimmed){
		this.icon.color = new Color(1f, 1f, 1f, dimmed ? DIMMED_ALPHA : 1f);
	}

	private void SetFrame(string sprite){
		this.frame.sprite = this.stretches ? CreationArt.GetStretchingSlot(sprite) : JournalArt.GetSprite(sprite);
		this.frame.type = this.stretches ? Image.Type.Sliced : Image.Type.Simple;
	}

	private string GetTooltip(){
		string counts = this.needed > 0 ? Localization.Format("crafting.tooltip", this.needed, this.owned) : null;
		string text;

		if(this.material == null || !this.material.IsMixed())
			return ItemTooltip.BuildText(this.item, counts);

		text = counts;

		foreach(ushort id in this.material.GetIDs())
			text = (text == null ? "" : text + "\n") + ItemLoader.GetItem(id).GetDisplayName();

		return ItemTooltip.BuildText(this.material.GetDisplayName(), text);
	}
}
