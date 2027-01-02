using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. The left page of the journal's Inventory section: the equipment slots around the painted figure, and what the equipment gives
	Only the two hands work today (the EQUIPMENT inventory). PlayerInventoryManager puts their slots in with PlaceHandSlot
	The other ten are pictures of locked slots, until the game has items for them
	The Strength bonus is written next to the damage of the main weapon, the only one the Normal Attack counts. The game accepts it in either hand
*/
public class JournalEquipmentPage{
	// Positions in the EQUIPMENT inventory
	private static readonly int RIGHT_HAND = 0;
	private static readonly int LEFT_HAND = 1;

	// Layout of the page
	private static readonly float SLOTS_Y = 68f;
	private static readonly float SLOTS_HEIGHT = 500f;
	private static readonly float RIGHT_COLUMN_X = JournalUI.PAGE_WIDTH - JournalArt.SLOT_SIZE;
	private static readonly int HAND_ROW = 5; // The hands are the last row of both columns
	private static readonly float FOOTER_Y = 592f;
	private static readonly float FOOTER_GAP = 26f;

	private static readonly string LOCKED_KEY = "journal.slot.unavailable";

	// Text key and picture of the locked slots of each column, from the top
	private static readonly string[,] LEFT_SLOTS = new string[,]{
		{"journal.slot.helmet", "equip_helmet"},
		{"journal.slot.cape", "equip_cape"},
		{"journal.slot.armor", "equip_armor"},
		{"journal.slot.legs", "equip_legs"},
		{"journal.slot.boots", "equip_boots"}
	};
	private static readonly string[,] RIGHT_SLOTS = new string[,]{
		{"journal.slot.amulet", "equip_amulet"},
		{"journal.slot.ring", "equip_ring"},
		{"journal.slot.ring", "equip_ring"},
		{"journal.slot.ring", "equip_ring"},
		{"journal.slot.ring", "equip_ring"}
	};

	private readonly PlayerInventoryManager manager;
	private readonly RectTransform page;
	private readonly FooterColumn[] hands = new FooterColumn[2];
	private readonly FooterColumn armor;


	public JournalEquipmentPage(PlayerInventoryManager manager, RectTransform page){
		float figureX = JournalArt.SLOT_SIZE + 24f;
		float columnWidth = (JournalUI.PAGE_WIDTH - 2f * FOOTER_GAP) / 3f;

		this.manager = manager;
		this.page = page;

		JournalUI.CreateHeader(page, 0f, Localization.Get("journal.equipment"));

		JournalArt.CreatePicture(page, "FigureRing", JournalArt.FIGURE_RING, figureX, SLOTS_Y, 476f, SLOTS_HEIGHT);
		JournalArt.CreatePicture(page, "Figure", JournalArt.FIGURE, figureX + 142f, SLOTS_Y + 16f, 192f, 440f);
		JournalArt.CreatePicture(page, "FigureGuides", JournalArt.FIGURE_GUIDES, figureX, SLOTS_Y, 476f, SLOTS_HEIGHT);

		CreateLockedSlots(LEFT_SLOTS, 0f);
		CreateLockedSlots(RIGHT_SLOTS, RIGHT_COLUMN_X);

		this.hands[RIGHT_HAND] = new FooterColumn(page, "RightHand", 0f, FOOTER_Y, columnWidth);
		this.armor = new FooterColumn(page, "Armor", columnWidth + FOOTER_GAP, FOOTER_Y, columnWidth);
		this.hands[LEFT_HAND] = new FooterColumn(page, "LeftHand", 2f * (columnWidth + FOOTER_GAP), FOOTER_Y, columnWidth);
	}

	// Puts the slot of a hand (its position in the EQUIPMENT inventory) in its place
	public void PlaceHandSlot(RectTransform slot, int hand){
		JournalArt.Place(slot, hand == RIGHT_HAND ? 0f : RIGHT_COLUMN_X, GetRowY(HAND_ROW), JournalArt.SLOT_SIZE, JournalArt.SLOT_SIZE);
	}

	public void Refresh(){
		CharacterSheet sheet = this.manager.cl.playerSheetController.GetSheet();
		BaseWeapon[] weapons = new BaseWeapon[]{GetWeapon(RIGHT_HAND), GetWeapon(LEFT_HAND)};
		AttachmentItems items;
		string bonus = "";
		int damage;
		int attackingHand = -1;

		if(EA_EquipmentBehaviour.EstimateNormalAttack(this.manager.cl, out items, out damage)){
			attackingHand = GetAttackingHand(items, weapons);

			if(attackingHand >= 0 && weapons[attackingHand] != null)
				damage -= GetDamage(weapons[attackingHand]);

			if(damage > 0)
				bonus = "<color=#" + ColorUtility.ToHtmlStringRGB(JournalArt.BONUS) + ">+" + damage + "</color>";
		}

		for(int i=0; i < this.hands.Length; i++)
			RefreshHand(this.hands[i], weapons[i], i == attackingHand, bonus);

		this.armor.Set(Localization.Get("journal.armor"), JournalArt.INK,
			Localization.Get("journal.armor.physical"), sheet == null ? "" : sheet.GetPhysicalDefense().ToString(),
			Localization.Get("journal.armor.magical"), sheet == null ? "" : sheet.GetMagicalDefense().ToString());
	}

	private void RefreshHand(FooterColumn column, BaseWeapon weapon, bool attacking, string bonus){
		string damageLabel = Localization.Get("tooltip.damage");

		if(weapon != null){
			column.Set(weapon.GetDisplayName(), JournalArt.INK,
				damageLabel, attacking && bonus != "" ? GetDamage(weapon) + " " + bonus : GetDamage(weapon).ToString(),
				Localization.Get("tooltip.impact"), weapon.impact.ToString());
		}
		else if(attacking){
			column.Set(Localization.Get("tooltip.action.unarmed"), JournalArt.FADED, bonus == "" ? "" : damageLabel, bonus, "", "");
		}
		else{
			column.Set(Localization.Get("journal.hand.empty"), JournalArt.FADED, "", "", "", "");
		}
	}

	/*
	The hand whose weapon the Normal Attack counts: the one holding the main weapon, or the first empty one when attacking unarmed
		-1 when unarmed with both hands busy, which no valid equipment does
	*/
	private int GetAttackingHand(AttachmentItems items, BaseWeapon[] weapons){
		for(int i=0; i < weapons.Length; i++){
			if(items.rightHand == 0 ? weapons[i] == null : weapons[i] != null && weapons[i].GetID() == items.rightHand)
				return i;
		}

		return -1;
	}

	// A broken weapon adds no damage
	private static int GetDamage(BaseWeapon weapon){
		return weapon.IsBroken() ? 0 : weapon.damage;
	}

	private BaseWeapon GetWeapon(int hand){
		ItemStack its = this.manager.GetItemStack(PlayerInventoryManager.EQUIPMENT_CODE, (ushort)hand);

		return its == null ? null : its.GetItem() as BaseWeapon;
	}

	private void CreateLockedSlots(string[,] slots, float x){
		for(int i=0; i < slots.GetLength(0); i++){
			string key = slots[i, 0];
			Image frame = JournalArt.CreatePicture(this.page, "LockedSlot", JournalArt.SLOT_LOCKED, x, GetRowY(i), JournalArt.SLOT_SIZE, JournalArt.SLOT_SIZE);

			JournalArt.CreatePicture(frame.transform, "Icon", slots[i, 1], 8f, 8f, JournalArt.ICON_SIZE, JournalArt.ICON_SIZE);
			JournalHoverText.AddTo(frame, this.manager, () => ItemTooltip.BuildText(Localization.Get(key), Localization.Get(LOCKED_KEY)));
		}
	}

	private static float GetRowY(int row){
		return SLOTS_Y + row * (JournalArt.SLOT_SIZE + JournalArt.SLOT_SPACING);
	}


	// A column of the footer: a title over two lines of label and value
	private class FooterColumn{
		private readonly TextMeshProUGUI title;
		private readonly TextMeshProUGUI[] labels = new TextMeshProUGUI[2];
		private readonly TextMeshProUGUI[] values = new TextMeshProUGUI[2];

		public FooterColumn(RectTransform page, string name, float x, float y, float width){
			RectTransform rect = JournalArt.CreateRect(page, name, x, y, width, 102f);
			float valueWidth = width * 0.5f;

			this.title = JournalArt.CreateText(rect, "Title", 0f, 0f, width, 36f, 32f, JournalArt.INK, TextAlignmentOptions.Left);
			JournalArt.CreateBlock(rect, "Line", JournalArt.LINE, 0f, 36f, width, 2f);

			for(int i=0; i < this.labels.Length; i++){
				this.labels[i] = JournalArt.CreateText(rect, "Label", 0f, 38f + i * 32f, width - valueWidth, 32f, 28f, JournalArt.LABEL, TextAlignmentOptions.Left);
				this.values[i] = JournalArt.CreateText(rect, "Value", width - valueWidth, 38f + i * 32f, valueWidth, 32f, 28f, JournalArt.VALUE, TextAlignmentOptions.Right);
			}
		}

		public void Set(string title, Color titleColor, string firstLabel, string firstValue, string secondLabel, string secondValue){
			this.title.text = title;
			this.title.color = titleColor;
			this.labels[0].text = firstLabel;
			this.values[0].text = firstValue;
			this.labels[1].text = secondLabel;
			this.values[1].text = secondValue;
		}
	}
}
