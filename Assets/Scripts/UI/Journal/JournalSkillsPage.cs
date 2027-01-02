using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. The journal's Skills section, on both pages: every skill with its icon, level and the EXP of its current level, from the player's CharacterSheet
	Skills are in alphabetical order in the player's language, down the left page and then down the right one. The order is only made when the page is
	built, and a new language builds the whole journal again
	A gold star marks the main skill and a silver one the secondary skill. The top of the right page says which ones they are
	Clicking a skill opens its skill tree (JournalSkillTreePage). Skills without one (SkillTreeLoader) say they're unavailable, and clicking them does nothing
*/
public class JournalSkillsPage{
	// Layout of the pages
	private static readonly float CONTENT_Y = 68f;
	private static readonly int LEFT_ROWS = 11;
	private static readonly float LEGEND_STAR_SIZE = 44f;
	private static readonly float LEGEND_TEXT_X = 56f;

	// Layout of a row
	private static readonly float ROW_HEIGHT = 56f;
	private static readonly float LINE_HEIGHT = 2f;
	private static readonly float SLOT_X = 6f;
	private static readonly float SLOT_Y = 7f;
	private static readonly float SLOT_SIZE = 40f; // Half of an item slot, so its 32x32 icon has one unit per pixel
	private static readonly float ICON_INSET = 4f;
	private static readonly float STAR_X = 36f;
	private static readonly float STAR_SIZE = 22f;
	private static readonly float NAME_X = 66f;
	private static readonly float NAME_WIDTH = 214f;
	private static readonly float LEVEL_X = 288f;
	private static readonly float LEVEL_WIDTH = 112f;
	private static readonly float BAR_X = 408f;
	private static readonly float BAR_HEIGHT = 20f;

	// Colors of the tooltip, which is dark in every theme
	private static readonly string MAIN_COLOR = "#F0C23C";
	private static readonly string SECONDARY_COLOR = "#C9CEDA";
	private static readonly string EXP_LABEL_COLOR = "#9A9A9A";
	private static readonly string EXP_COLOR = "#FFFFFF";
	private static readonly string UNAVAILABLE_COLOR = "#FF5A5A";
	private static readonly string OPEN_COLOR = "#9ED36A";

	private readonly PlayerInventoryManager manager;
	private readonly GameObject legend;
	private readonly TextMeshProUGUI mainName;
	private readonly TextMeshProUGUI secondaryName;
	private readonly Row[] rows;


	public JournalSkillsPage(PlayerInventoryManager manager, RectTransform left, RectTransform right){
		SkillType[] skills = SkillUI.GetSorted();
		RectTransform legendRect;

		this.manager = manager;

		JournalUI.CreateHeader(left, 0f, Localization.Get("journal.tab.skills"));

		// Hidden until the sheet arrives
		legendRect = JournalArt.CreateRect(right, "Legend", 0f, 0f, JournalUI.PAGE_WIDTH, 56f);
		this.legend = legendRect.gameObject;
		this.legend.SetActive(false);
		this.mainName = CreateLegend(legendRect, true, 0f);
		this.secondaryName = CreateLegend(legendRect, false, JournalUI.PAGE_WIDTH / 2f);

		this.rows = new Row[skills.Length];

		for(int i=0; i < skills.Length; i++){
			bool onLeft = i < LEFT_ROWS;

			this.rows[i] = CreateRow(onLeft ? left : right, skills[i], CONTENT_Y + (onLeft ? i : i - LEFT_ROWS) * ROW_HEIGHT);
		}
	}

	public void Refresh(){
		CharacterSheet sheet = this.manager.cl.playerSheetController.GetSheet();

		// Not received from the Server yet
		if(sheet == null)
			return;

		this.legend.SetActive(true);
		this.mainName.text = SkillUI.GetName(sheet.GetMainSkill());
		this.secondaryName.text = SkillUI.GetName(sheet.GetSecondarySkill());

		for(int i=0; i < this.rows.Length; i++)
			this.rows[i].Refresh(sheet);
	}

	private void ClickSkill(SkillType skill){
		if(SkillTreeLoader.HasTree(skill))
			this.manager.ShowSkillTree(skill);
	}

	// A star and the skill it marks
	private static TextMeshProUGUI CreateLegend(RectTransform parent, bool isMain, float x){
		float width = JournalUI.PAGE_WIDTH / 2f - LEGEND_TEXT_X - 12f;

		CreateStar(parent, isMain, x, 6f, LEGEND_STAR_SIZE);
		JournalArt.CreateText(parent, "Caption", x + LEGEND_TEXT_X, 0f, width, 24f, 24f, JournalArt.LABEL, TextAlignmentOptions.Left).text = Localization.Get(isMain ? "character.status.main" : "character.status.secondary");
		return JournalArt.CreateText(parent, "Skill", x + LEGEND_TEXT_X, 22f, width, 34f, 34f, JournalArt.INK, TextAlignmentOptions.Left);
	}

	private static Image CreateStar(Transform parent, bool isMain, float x, float y, float size){
		Image star = JournalArt.CreateBlock(parent, isMain ? "MainStar" : "SecondaryStar", Color.white, x, y, size, size);

		star.sprite = SkillUI.GetMark(isMain);
		return star;
	}

	private Row CreateRow(RectTransform page, SkillType skill, float y){
		float height = ROW_HEIGHT - LINE_HEIGHT;
		Image background = JournalArt.CreateBlock(page, skill.ToString(), Color.clear, 0f, y, JournalUI.PAGE_WIDTH, ROW_HEIGHT);
		Image slot = JournalArt.CreatePicture(background.transform, "Slot", JournalArt.SLOT, SLOT_X, SLOT_Y, SLOT_SIZE, SLOT_SIZE);
		Image icon = JournalArt.CreateBlock(slot.transform, "Icon", Color.white, 0f, 0f, 0f, 0f);
		bool available = SkillTreeLoader.HasTree(skill);
		Row row = new Row(skill);

		icon.sprite = SkillUI.GetIcon(skill);
		JournalArt.Fill(icon.rectTransform, ICON_INSET);

		// Without the warning, the name has the whole height of the row
		JournalArt.CreateText(background.transform, "Name", NAME_X, available ? 0f : 2f, NAME_WIDTH, available ? height : 32f, 30f, JournalArt.INK, TextAlignmentOptions.Left).text = SkillUI.GetName(skill);

		if(!available)
			JournalArt.CreateText(background.transform, "Unavailable", NAME_X, 32f, NAME_WIDTH, 20f, 20f, JournalArt.VALUE, TextAlignmentOptions.Left).text = Localization.Get("journal.skills.unavailable");

		row.level = JournalArt.CreateText(background.transform, "Level", LEVEL_X, 0f, LEVEL_WIDTH, height, 28f, JournalArt.LABEL, TextAlignmentOptions.Left);
		row.fill = JournalArt.CreateBar(background.transform, BAR_X, (height - BAR_HEIGHT) / 2f, JournalUI.PAGE_WIDTH - BAR_X - 8f, BAR_HEIGHT, JournalArt.PROGRESS, Color.Lerp(JournalArt.PROGRESS, Color.white, 0.4f));
		row.mainStar = CreateStar(background.transform, true, STAR_X, 1f, STAR_SIZE).gameObject;
		row.secondaryStar = CreateStar(background.transform, false, STAR_X, 1f, STAR_SIZE).gameObject;
		row.mainStar.SetActive(false);
		row.secondaryStar.SetActive(false);
		JournalArt.CreateBlock(background.transform, "Line", JournalArt.LINE, 0f, height, JournalUI.PAGE_WIDTH, LINE_HEIGHT);

		row.hover = JournalHoverText.AddTo(background, this.manager, () => BuildSkillText(skill), highlight:background);
		AddClick(background, skill);
		return row;
	}

	// The row lights up by itself (JournalHoverText), so the button has no look of its own
	private void AddClick(Image background, SkillType skill){
		Button button = background.gameObject.AddComponent<Button>();
		Navigation navigation = button.navigation;

		navigation.mode = Navigation.Mode.None;
		button.navigation = navigation;
		button.transition = Selectable.Transition.None;
		button.onClick.AddListener(() => ClickSkill(skill));
	}

	// Name, whether it's the main or the secondary skill, description, EXP and the warning
	private string BuildSkillText(SkillType skill){
		CharacterSheet sheet = this.manager.cl.playerSheetController.GetSheet();
		SkillExp exp = sheet == null ? null : sheet.GetSkill(skill);
		StringBuilder sb = new StringBuilder(ItemTooltip.BuildText(SkillUI.GetName(skill)));

		if(sheet != null && sheet.GetMainSkill() == skill)
			AppendLine(sb, Localization.Get("journal.skills.main"), MAIN_COLOR);
		else if(sheet != null && sheet.GetSecondarySkill() == skill)
			AppendLine(sb, Localization.Get("journal.skills.secondary"), SECONDARY_COLOR);

		AppendLine(sb, SkillUI.GetDescription(skill), ItemTooltip.DESCRIPTION_COLOR);

		if(exp != null){
			sb.Append('\n');

			if(exp.IsMaxLevel())
				AppendLine(sb, Localization.Get("journal.skills.max_level"), EXP_COLOR);
			else{
				AppendLine(sb, Localization.Get("journal.skills.exp"), EXP_LABEL_COLOR);
				sb.Append("  <color=").Append(EXP_COLOR).Append(">").Append(exp.GetCurrentExp()).Append(" / ").Append(exp.GetFinalExp()).Append("</color>");
			}

			AppendLine(sb, Localization.Get("journal.skills.total_exp"), EXP_LABEL_COLOR);
			sb.Append("  <color=").Append(EXP_COLOR).Append(">").Append(exp.GetTotalExp()).Append("</color>");
		}

		sb.Append('\n');

		if(SkillTreeLoader.HasTree(skill))
			AppendLine(sb, Localization.Get("journal.skills.open"), OPEN_COLOR);
		else
			AppendLine(sb, Localization.Get("journal.skills.unavailable.description"), UNAVAILABLE_COLOR);

		return sb.ToString();
	}

	private static void AppendLine(StringBuilder sb, string text, string color){
		sb.Append("\n<color=").Append(color).Append(">").Append(text).Append("</color>");
	}


	private class Row{
		public TextMeshProUGUI level;
		public RectTransform fill;
		public GameObject mainStar;
		public GameObject secondaryStar;
		public JournalHoverText hover;

		private readonly SkillType skill;
		private int shownLevel = -1;
		private int shownExp = -1;


		public Row(SkillType skill){
			this.skill = skill;
		}

		public void Refresh(CharacterSheet sheet){
			SkillExp exp = sheet.GetSkill(this.skill);
			bool isMain = sheet.GetMainSkill() == this.skill;

			this.mainStar.SetActive(isMain);
			this.secondaryStar.SetActive(!isMain && sheet.GetSecondarySkill() == this.skill);

			if(exp == null || (exp.GetLevel() == this.shownLevel && exp.GetCurrentExp() == this.shownExp))
				return;

			this.shownLevel = exp.GetLevel();
			this.shownExp = exp.GetCurrentExp();
			this.level.text = Localization.Format("journal.skills.level", this.shownLevel);
			this.fill.anchorMax = new Vector2(exp.GetProgress(), 1f);
			this.hover.Refresh();
		}
	}
}
