using System;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. The journal's Character section, on both pages. Everything comes from the player's CharacterSheet
	Left: the portrait, who the character is and its bars. Right: attributes and resistances
	Hovering an attribute or a resistance explains it and shows where its value comes from (base, equipment and effects)
*/
public class JournalCharacterPage{
	// Layout of the pages
	private static readonly float CONTENT_Y = 68f;
	private static readonly float INFO_X = 256f;
	private static readonly float INFO_ROW_HEIGHT = 114f;
	private static readonly float BARS_Y = 538f;
	private static readonly float BAR_ROW_HEIGHT = 32f;
	private static readonly float BAR_X = 156f;
	private static readonly float BAR_VALUE_WIDTH = 110f;
	private static readonly float BAR_BORDER = 4f;
	private static readonly float STAT_COLUMN_GAP = 40f;
	private static readonly float STAT_ROW_HEIGHT = 68f;
	private static readonly float RESISTANCES_Y = 370f;

	private static readonly string RESISTANCE_DESCRIPTION_KEY = "attribute.resistance.description";
	private static readonly string STAT_LABEL_COLOR = "#9A9A9A";
	private static readonly string STAT_VALUE_COLOR = "#FFFFFF";

	// Text key of each line of information, in the order Refresh fills them
	private static readonly string[] INFO_KEYS = new string[]{"character.appearance.race", "character.appearance.gender", "character.religion.religion", "character.religion.alignment"};

	private readonly PlayerInventoryManager manager;
	private readonly TextMeshProUGUI name;
	private readonly TextMeshProUGUI[] info = new TextMeshProUGUI[INFO_KEYS.Length];
	private readonly Bar[] bars;
	private readonly Stat[] stats;


	public JournalCharacterPage(PlayerInventoryManager manager, RectTransform left, RectTransform right){
		this.manager = manager;

		// Left page
		this.name = JournalUI.CreateHeader(left, 0f, "");
		JournalArt.CreatePicture(left, "PortraitFrame", JournalArt.PORTRAIT_FRAME, 0f, CONTENT_Y, 224f, 456f);
		JournalArt.CreatePicture(left, "Portrait", JournalArt.FIGURE, 16f, CONTENT_Y + 8f, 192f, 440f);

		for(int i=0; i < INFO_KEYS.Length; i++)
			this.info[i] = CreateInfo(left, INFO_KEYS[i], CONTENT_Y + i * INFO_ROW_HEIGHT);

		this.bars = new Bar[]{
			new Bar(left, 0, "journal.bar.health", new Color32(0xa5, 0x35, 0x37, 0xff), new Color32(0xc7, 0x45, 0x3a, 0xff), s => s.GetHealth()),
			new Bar(left, 1, "journal.bar.mana", new Color32(0x3d, 0x8e, 0xcb, 0xff), new Color32(0x78, 0xb8, 0xd6, 0xff), s => s.GetMana()),
			new Bar(left, 2, "journal.bar.power", new Color32(0x94, 0x5c, 0xac, 0xff), new Color32(0xab, 0x6b, 0xbd, 0xff), s => s.GetPower()),
			new Bar(left, 3, "journal.bar.sanity", new Color32(0x35, 0x68, 0x54, 0xff), new Color32(0x53, 0xb5, 0x63, 0xff), s => s.GetSanity()),
			new Bar(left, 4, "journal.bar.poise", new Color32(0xcc, 0xa5, 0x3c, 0xff), new Color32(0xff, 0xe9, 0x87, 0xff), s => s.GetPoise())
		};

		// Right page. Rows are filled down the first column, then down the second
		JournalUI.CreateHeader(right, 0f, Localization.Get("journal.attributes"));
		JournalUI.CreateHeader(right, RESISTANCES_Y, Localization.Get("journal.resistances"));

		this.stats = new Stat[]{
			CreateStat(right, "strength", null, 0, 0, CONTENT_Y, s => s.GetStrength()),
			CreateStat(right, "precision", null, 0, 1, CONTENT_Y, s => s.GetPrecision()),
			CreateStat(right, "vitality", null, 0, 2, CONTENT_Y, s => s.GetVitality()),
			CreateStat(right, "speed", null, 0, 3, CONTENT_Y, s => s.GetSpeed()),
			CreateStat(right, "evasion", null, 1, 0, CONTENT_Y, s => s.GetEvasion()),
			CreateStat(right, "magic", null, 1, 1, CONTENT_Y, s => s.GetMagic()),
			CreateStat(right, "charisma", null, 1, 2, CONTENT_Y, s => s.GetCharisma()),
			CreateStat(right, "fire_resistance", RESISTANCE_DESCRIPTION_KEY, 0, 0, RESISTANCES_Y + CONTENT_Y, s => s.GetFireResistance()),
			CreateStat(right, "ice_resistance", RESISTANCE_DESCRIPTION_KEY, 0, 1, RESISTANCES_Y + CONTENT_Y, s => s.GetColdResistance()),
			CreateStat(right, "lightning_resistance", RESISTANCE_DESCRIPTION_KEY, 0, 2, RESISTANCES_Y + CONTENT_Y, s => s.GetLightningResistance()),
			CreateStat(right, "poison_resistance", RESISTANCE_DESCRIPTION_KEY, 1, 0, RESISTANCES_Y + CONTENT_Y, s => s.GetPoisonResistance()),
			CreateStat(right, "curse_resistance", RESISTANCE_DESCRIPTION_KEY, 1, 1, RESISTANCES_Y + CONTENT_Y, s => s.GetCurseResistance())
		};
	}

	public void Refresh(){
		CharacterSheet sheet = this.manager.cl.playerSheetController.GetSheet();

		// Not received from the Server yet
		if(sheet == null)
			return;

		this.name.text = sheet.GetName();
		this.info[0].text = GetEnumName("race.", sheet.GetRace().ToString(), "");
		this.info[1].text = Localization.Get(sheet.GetGender() ? "character.sex.male" : "character.sex.female");
		this.info[2].text = sheet.GetReligion() == Religion.NONE ? Localization.Get("religion.no_religion.name") : GetEnumName("religion.", sheet.GetReligion().ToString(), ".name");
		this.info[3].text = GetEnumName("alignment.", sheet.GetAlignment().ToString(), ".name");

		for(int i=0; i < this.bars.Length; i++)
			this.bars[i].Refresh(sheet);

		for(int i=0; i < this.stats.Length; i++)
			this.stats[i].Refresh(sheet);
	}

	// The translated name of an enum value (LAWFUL_GOOD: alignment.lawful_good.name). Values without a text show the value itself
	private static string GetEnumName(string prefix, string value, string suffix){
		return Localization.GetOr(prefix + value.ToLowerInvariant() + suffix, value);
	}

	private static TextMeshProUGUI CreateInfo(RectTransform page, string labelKey, float y){
		float width = JournalUI.PAGE_WIDTH - INFO_X;
		TextMeshProUGUI label = JournalArt.CreateText(page, "InfoLabel", INFO_X, y + 18f, width, 34f, 28f, JournalArt.LABEL, TextAlignmentOptions.Left);

		label.text = Localization.Get(labelKey);
		JournalArt.CreateBlock(page, "Line", JournalArt.LINE, INFO_X, y + INFO_ROW_HEIGHT - 2f, width, 2f);
		return JournalArt.CreateText(page, "Info", INFO_X, y + 52f, width, 46f, 40f, JournalArt.INK, TextAlignmentOptions.Left);
	}

	// A row of the right page. descriptionKey is null for attributes, which have their own description
	private Stat CreateStat(RectTransform page, string attribute, string descriptionKey, int column, int row, float y, Func<CharacterSheet, Attribute> getAttribute){
		float width = (JournalUI.PAGE_WIDTH - STAT_COLUMN_GAP) / 2f;
		string nameKey = "attribute." + attribute + ".name";
		Image background = JournalArt.CreateBlock(page, attribute, Color.clear, column * (width + STAT_COLUMN_GAP), y + row * STAT_ROW_HEIGHT, width, STAT_ROW_HEIGHT);
		TextMeshProUGUI label = JournalArt.CreateText(background.transform, "Label", 8f, 0f, width - 96f, STAT_ROW_HEIGHT - 2f, 32f, JournalArt.LABEL, TextAlignmentOptions.Left);
		TextMeshProUGUI value = JournalArt.CreateText(background.transform, "Value", width - 88f, 0f, 80f, STAT_ROW_HEIGHT - 2f, 40f, JournalArt.VALUE, TextAlignmentOptions.Right);

		label.text = Localization.Get(nameKey);
		JournalArt.CreateBlock(background.transform, "Line", JournalArt.LINE, 0f, STAT_ROW_HEIGHT - 2f, width, 2f);

		if(descriptionKey == null)
			descriptionKey = "attribute." + attribute + ".description";

		JournalHoverText.AddTo(background, this.manager, () => BuildStatText(nameKey, descriptionKey, getAttribute), highlight:background);
		return new Stat(value, getAttribute);
	}

	// Name and value, description, and the parts the value is made of
	private string BuildStatText(string nameKey, string descriptionKey, Func<CharacterSheet, Attribute> getAttribute){
		CharacterSheet sheet = this.manager.cl.playerSheetController.GetSheet();
		Attribute attribute = sheet == null ? null : getAttribute(sheet);
		StringBuilder sb = new StringBuilder();

		if(attribute == null)
			return ItemTooltip.BuildText(Localization.Get(nameKey), Localization.Get(descriptionKey));

		sb.Append(ItemTooltip.BuildText(Localization.Get(nameKey) + " " + attribute.GetFinal(), Localization.Get(descriptionKey)));
		sb.Append('\n');
		AppendPart(sb, "journal.source.base", attribute.GetBase().ToString());
		AppendPart(sb, "journal.source.equipment", attribute.GetEquipped().ToString("+0;-0;0"));
		AppendPart(sb, "journal.source.effects", attribute.GetEffect().ToString("+0;-0;0"));

		if(attribute.GetMultiplier() != 1f)
			AppendPart(sb, "journal.source.multiplier", "x" + attribute.GetMultiplier().ToString("0.##", Localization.CurrentCulture()));

		return sb.ToString();
	}

	private static void AppendPart(StringBuilder sb, string labelKey, string value){
		sb.Append("\n<color=").Append(STAT_LABEL_COLOR).Append(">").Append(Localization.Get(labelKey)).Append("</color>  <color=").Append(STAT_VALUE_COLOR).Append(">").Append(value).Append("</color>");
	}


	private class Stat{
		private readonly TextMeshProUGUI value;
		private readonly Func<CharacterSheet, Attribute> getAttribute;

		public Stat(TextMeshProUGUI value, Func<CharacterSheet, Attribute> getAttribute){
			this.value = value;
			this.getAttribute = getAttribute;
		}

		public void Refresh(CharacterSheet sheet){
			Attribute attribute = this.getAttribute(sheet);

			this.value.text = attribute == null ? "" : attribute.GetFinal().ToString();
		}
	}

	// A bar with its name on the left and "current/maximum" on the right
	private class Bar{
		private readonly RectTransform fill;
		private readonly TextMeshProUGUI value;
		private readonly Func<CharacterSheet, DepletableAttribute> getAttribute;

		public Bar(RectTransform page, int row, string labelKey, Color color, Color lightColor, Func<CharacterSheet, DepletableAttribute> getAttribute){
			float y = BARS_Y + row * BAR_ROW_HEIGHT;
			float valueX = JournalUI.PAGE_WIDTH - BAR_VALUE_WIDTH;
			TextMeshProUGUI label = JournalArt.CreateText(page, "BarLabel", 0f, y, BAR_X - 16f, 28f, 28f, JournalArt.LABEL, TextAlignmentOptions.Left);
			Image frame = JournalArt.CreateBlock(page, "Bar", JournalArt.BAR_FRAME, BAR_X, y + 2f, valueX - 16f - BAR_X, 24f);
			Image background = JournalArt.CreateBlock(frame.transform, "Background", JournalArt.BAR_BACKGROUND, 0f, 0f, 0f, 0f);
			Image fillImage = JournalArt.CreateBlock(background.transform, "Fill", color, 0f, 0f, 0f, 0f);
			Image light = JournalArt.CreateBlock(fillImage.transform, "Light", lightColor, 0f, 0f, 0f, 0f);

			label.text = Localization.Get(labelKey);
			JournalArt.Fill(background.rectTransform, BAR_BORDER);
			JournalArt.Fill(fillImage.rectTransform);

			// The lighter top edge of the fill
			light.rectTransform.anchorMin = new Vector2(0f, 1f);
			light.rectTransform.anchorMax = new Vector2(1f, 1f);
			light.rectTransform.sizeDelta = new Vector2(0f, BAR_BORDER);

			this.fill = fillImage.rectTransform;
			this.value = JournalArt.CreateText(page, "BarValue", valueX, y, BAR_VALUE_WIDTH, 28f, 28f, JournalArt.INK, TextAlignmentOptions.Right);
			this.getAttribute = getAttribute;
		}

		public void Refresh(CharacterSheet sheet){
			DepletableAttribute attribute = this.getAttribute(sheet);

			if(attribute == null)
				return;

			this.fill.anchorMax = new Vector2(Mathf.Clamp01(attribute.GetFloat()), 1f);
			this.value.text = attribute.GetCurrentValue() + "/" + attribute.GetMaximumValue();
		}
	}
}
