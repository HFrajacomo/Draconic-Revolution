using System;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

/*
Client only. The Skills step of character creation: the Main and Secondary skills on the left page, and what they give, with 10 points to spend, on the right page
	Hovering a skill or one of its buttons shows how every attribute would change
*/
public class CharacterCreationStatusMenu : CharacterCreationStep{
	// Every attribute in the order it's shown. Points are spent on the first ones, and the others are in the list of resistances
	public static readonly AttributeName[] ATTRIBUTES = new AttributeName[]{AttributeName.STRENGTH, AttributeName.PRECISION, AttributeName.VITALITY,
		AttributeName.EVASION, AttributeName.MAGIC, AttributeName.CHARISMA, AttributeName.SPEED, AttributeName.FIRE_RESISTANCE, AttributeName.ICE_RESISTANCE,
		AttributeName.LIGHTNING_RESISTANCE, AttributeName.POISON_RESISTANCE, AttributeName.CURSE_RESISTANCE};
	private static readonly int SPENDABLE = 6;
	private static readonly int POINTS = 10;

	private static readonly int SKILL_ROWS = 7;
	private static readonly int MOST_EFFECTS = 7;
	private static readonly float EFFECTS_Y = 64f;
	private static readonly float EFFECT_HEIGHT = 32f;

	// What the player chose
	private SkillType? main = null;
	private SkillType? secondary = null;
	private int[] spent = new int[SPENDABLE];

	// What is being read
	private SkillType? viewedSkill = null;
	private int viewedAttribute = -1;
	private SkillType? hoveredSkill = null;
	private int hoveredAttribute = -1;
	private bool hoveringMain = false; // The buttons of the skill being read
	private bool hoveringSecondary = false;

	// Left page
	private CreationOption mainBox;
	private CreationOption secondaryBox;
	private TextMeshProUGUI mainName;
	private TextMeshProUGUI secondaryName;
	private SkillType[] skills; // By their name in the player's language
	private CreationOption[] skillOptions;
	private TextMeshProUGUI skillName;
	private CreationOption mainButton;
	private CreationOption secondaryButton;
	private GameObject mainCheck;
	private GameObject secondaryCheck;
	private GameObject[] effects;
	private TextMeshProUGUI[] effectNames;
	private TextMeshProUGUI[] effectValues;
	private CreationDescription skillDescription;

	// Right page. Lists follow ATTRIBUTES
	private RectTransform pointsArea;
	private TextMeshProUGUI pointsText;
	private CreationOption[] attributeRows;
	private TextMeshProUGUI[] attributeChanges;
	private TextMeshProUGUI[] attributeValues;
	private TextMeshProUGUI[] spentTexts;
	private CreationOption[] minusButtons;
	private CreationOption[] plusButtons;
	private CreationDescription attributeDescription;


	public override string GetTitleKey(){return "character.step.skills";}
	public override MenuID GetMenuID(){return MenuID.CHARACTER_CREATION_DATA;}
	protected override bool HasOpenBook(){return true;}

	public override string GetMissing(){
		if(this.main == null)
			return Localization.Get("character.missing.main");
		if(this.secondary == null)
			return Localization.Get("character.missing.secondary");
		if(GetPointsLeft() > 0)
			return Localization.Format("character.missing.points", GetPointsLeft());

		return null;
	}

	protected override RectTransform GetMissingArea(){
		if(this.main == null)
			return this.mainBox.GetRect();
		if(this.secondary == null)
			return this.secondaryBox.GetRect();

		return this.pointsArea;
	}

	public override void ResetStep(){
		this.main = null;
		this.secondary = null;
		this.viewedSkill = null;
		this.viewedAttribute = -1;
		Array.Clear(this.spent, 0, this.spent.Length);
		CharacterCreationData.ResetAttributes();
	}

	protected override void Save(){
		CharacterCreationData.SetRemainingPoints(GetPointsLeft() + "/" + POINTS);

		for(int i=0; i < SPENDABLE; i++)
			CharacterCreationData.SetAttribute(ATTRIBUTES[i], 2, (short)this.spent[i]);

		if(this.main == null || this.secondary == null)
			return;

		CharacterCreationData.SetPrimarySkill((SkillType)this.main);
		CharacterCreationData.SetSecondarySkill((SkillType)this.secondary);
		CharacterCreationData.SetSkillAttributes((SkillType)this.main, (SkillType)this.secondary);
	}

	public bool HasSkill(SkillType skill){
		return this.main == skill || this.secondary == skill;
	}

	private int GetPointsLeft(){
		int left = POINTS;

		foreach(int amount in this.spent)
			left -= amount;

		return left;
	}

	// Race, skills and spent points. The Main skill counts twice, as in CharacterCreationData.SetSkillAttributes
	private int GetTotal(int index, SkillType? mainSkill, SkillType? secondarySkill){
		AttributeName attribute = ATTRIBUTES[index];
		Race race = CharacterCreationData.GetRace() ?? Race.HUMAN;
		int total = AttributeIncreaseTableRace.GetAttributeIncrease(race, attribute);

		if(mainSkill != null)
			total += AttributeIncreaseTable.GetAttributeIncrease((SkillType)mainSkill, attribute) * 2;
		if(secondarySkill != null)
			total += AttributeIncreaseTable.GetAttributeIncrease((SkillType)secondarySkill, attribute);
		if(index < SPENDABLE)
			total += this.spent[index];

		return total;
	}


	/*
	=========================================================================
	Choosing
	*/

	private void ViewSkill(SkillType? skill){
		if(skill == null)
			return;

		this.viewedSkill = skill;
		Changed();
	}

	// Gives a role to a skill, or takes it away if the skill already has it. A skill can't have both
	private static void ToggleRole(SkillType skill, bool isMain, ref SkillType? mainSkill, ref SkillType? secondarySkill){
		bool hadRole = (isMain ? mainSkill : secondarySkill) == skill;

		if(mainSkill == skill)
			mainSkill = null;
		if(secondarySkill == skill)
			secondarySkill = null;

		if(hadRole)
			return;

		if(isMain)
			mainSkill = skill;
		else
			secondarySkill = skill;
	}

	private void ClickRole(bool isMain){
		SkillType? undressed;

		if(this.viewedSkill == null)
			return;

		ToggleRole((SkillType)this.viewedSkill, isMain, ref this.main, ref this.secondary);
		Changed();

		// The character was wearing clothes of a skill it doesn't have anymore
		undressed = FindStep<CharacterCreationMenu>().OnSkillsChanged();

		if(undressed != null)
			this.shell.ShowMessage(Localization.Format("character.status.clothes_removed", SkillUI.GetName((SkillType)undressed)));
	}

	private void ViewAttribute(int index){
		this.viewedAttribute = index;
		Changed();
	}

	private void AddPoint(int index){
		Changed();

		if(GetPointsLeft() > 0)
			this.spent[index]++;
		else
			this.shell.Flash(this.pointsArea);
	}

	private void RemovePoint(int index){
		if(this.spent[index] > 0)
			this.spent[index]--;

		Changed();
	}

	private void HoverSkill(SkillType skill, bool entered){
		if(entered)
			this.hoveredSkill = skill;
		else if(this.hoveredSkill == skill)
			this.hoveredSkill = null;

		MarkDirty();
	}

	private void HoverAttribute(int index, bool entered){
		if(entered)
			this.hoveredAttribute = index;
		else if(this.hoveredAttribute == index)
			this.hoveredAttribute = -1;

		MarkDirty();
	}

	private void HoverRole(bool isMain, bool entered){
		if(isMain)
			this.hoveringMain = entered;
		else
			this.hoveringSecondary = entered;

		MarkDirty();
	}

	// The skills the character would have with what is under the cursor: a button of the skill being read, or a skill of the list while it could take a free role
	private void GetPreview(out SkillType? newMain, out SkillType? newSecondary){
		newMain = this.main;
		newSecondary = this.secondary;

		if(this.hoveredSkill != null){
			SkillType skill = (SkillType)this.hoveredSkill;

			if(skill == this.main || skill == this.secondary)
				return;

			if(this.main == null || this.secondary == null)
				ToggleRole(skill, this.main == null, ref newMain, ref newSecondary);
		}
		else if(this.viewedSkill != null && (this.hoveringMain || this.hoveringSecondary))
			ToggleRole((SkillType)this.viewedSkill, this.hoveringMain, ref newMain, ref newSecondary);
	}


	/*
	=========================================================================
	Writing on the pages
	*/

	protected override void Refresh(){
		SkillType? seen = this.hoveredSkill ?? this.viewedSkill;

		RefreshRole(this.mainName, this.main);
		RefreshRole(this.secondaryName, this.secondary);

		for(int i=0; i < this.skills.Length; i++){
			this.skillOptions[i].SetStyle(this.skills[i] == this.main ? CreationOptionStyle.BUTTON : this.skills[i] == this.secondary ? CreationOptionStyle.TAB : CreationOptionStyle.ROW);
			this.skillOptions[i].SetRowColor(this.skills[i] == this.viewedSkill ? JournalArt.VALUE : JournalArt.INK);
		}

		RefreshSkill(seen);
		RefreshAttributes();
	}

	private void RefreshRole(TextMeshProUGUI text, SkillType? skill){
		text.text = skill != null ? SkillUI.GetName((SkillType)skill) : Localization.Get("character.status.none");
		text.alpha = skill != null ? 1f : 0.55f;
	}

	private void RefreshSkill(SkillType? seen){
		int shown = 0;

		this.skillName.gameObject.SetActive(seen != null);
		this.mainButton.gameObject.SetActive(seen != null);
		this.secondaryButton.gameObject.SetActive(seen != null);

		if(seen != null){
			SkillType skill = (SkillType)seen;

			this.skillName.text = SkillUI.GetName(skill);
			SetRoleButton(this.mainButton, this.mainCheck, skill == this.main);
			SetRoleButton(this.secondaryButton, this.secondaryCheck, skill == this.secondary);

			foreach(AttributeName attribute in ATTRIBUTES){
				int value = AttributeIncreaseTable.GetAttributeIncrease(skill, attribute);

				if(value == 0 || shown == this.effects.Length)
					continue;

				// As Main and as Secondary
				this.effects[shown].SetActive(true);
				this.effectNames[shown].text = GetAttributeName(attribute);
				this.effectValues[shown].text = CreationArt.Colored(CreationArt.WithSign(value*2), value < 0 ? CreationArt.BOX_PENALTY_COLOR : CreationArt.BOX_BONUS_COLOR) + " / " + CreationArt.WithSign(value);
				shown++;
			}
		}

		for(int i=shown; i < this.effects.Length; i++)
			this.effects[i].SetActive(false);

		if(seen == null){
			this.skillDescription.SetTop(20f);
			this.skillDescription.Show(Localization.Get("character.status.pick_skill"), isHint:true);
			return;
		}

		this.skillDescription.SetTop(EFFECTS_Y + 8f + (shown + CreationArt.COLUMNS - 1) / CreationArt.COLUMNS * EFFECT_HEIGHT);
		this.skillDescription.Show(SkillUI.GetDescription((SkillType)seen));
	}

	private static void SetRoleButton(CreationOption button, GameObject check, bool active){
		check.SetActive(active);
		button.GetLabel().rectTransform.offsetMin = new Vector2(active ? 46f : 12f, 4f);
	}

	private void RefreshAttributes(){
		int left = GetPointsLeft();
		int read = this.hoveredAttribute >= 0 ? this.hoveredAttribute : this.viewedAttribute;
		SkillType? newMain, newSecondary;

		GetPreview(out newMain, out newSecondary);

		this.pointsText.text = left.ToString();
		this.pointsText.color = left > 0 ? JournalArt.VALUE : JournalArt.FADED;

		for(int i=0; i < ATTRIBUTES.Length; i++){
			int total = GetTotal(i, this.main, this.secondary);
			int change = GetTotal(i, newMain, newSecondary) - total;

			this.attributeRows[i].SetRowColor(i == this.viewedAttribute ? JournalArt.VALUE : JournalArt.LABEL);
			this.attributeValues[i].text = total.ToString();
			this.attributeChanges[i].text = change != 0 ? CreationArt.WithSign(change) : "";
			this.attributeChanges[i].color = change < 0 ? JournalArt.VALUE : JournalArt.BONUS;
		}

		for(int i=0; i < SPENDABLE; i++){
			this.spentTexts[i].text = this.spent[i] > 0 ? "(+" + this.spent[i] + ")" : "";
			this.minusButtons[i].SetDimmed(this.spent[i] == 0);
			this.plusButtons[i].SetDimmed(left == 0);
		}

		if(read < 0)
			this.attributeDescription.Show(Localization.Get("character.status.pick_attribute"), isHint:true);
		else
			this.attributeDescription.Show(CreationArt.Colored(GetAttributeName(ATTRIBUTES[read]), CreationArt.BOX_NAME_COLOR) + " - " + GetAttributeDescription(ATTRIBUTES[read]));
	}

	private static string GetAttributeName(AttributeName attribute){
		return Localization.Get(CreationArt.GetKey("attribute.", attribute) + ".name");
	}

	// Every resistance has the same one
	private static string GetAttributeDescription(AttributeName attribute){
		if(attribute.ToString().EndsWith("_RESISTANCE"))
			return Localization.Get("attribute.resistance.description");

		return Localization.Get(CreationArt.GetKey("attribute.", attribute) + ".description");
	}


	/*
	=========================================================================
	Building
	*/

	protected override void Build(){
		RectTransform left = this.shell.CreateLeftPage();
		RectTransform right = this.shell.CreateRightPage();

		// The options of the pages before this one are gone, and never told that the cursor left them
		this.hoveredSkill = null;
		this.hoveredAttribute = -1;
		this.hoveringMain = false;
		this.hoveringSecondary = false;

		this.mainBox = CreateRoleBox(left, "Main", CreationOptionStyle.BUTTON, 0f, "character.status.main", () => ViewSkill(this.main), out this.mainName);
		this.secondaryBox = CreateRoleBox(left, "Secondary", CreationOptionStyle.TAB, 348f, "character.status.secondary", () => ViewSkill(this.secondary), out this.secondaryName);
		BuildSkills(left);
		BuildSkillBox(CreationArt.CreateBox(left, "SkillBox", 0f, 400f, CreationArt.PAGE_WIDTH, 294f));

		BuildAttributes(right);
		BuildResistances(right);
		this.attributeDescription = new CreationDescription(CreationArt.CreateBox(right, "AttributeBox", 0f, 584f, CreationArt.PAGE_WIDTH, 110f), 20f, 8f, 644f, 94f, 27f);
	}

	// A chosen skill. Clicking it reads about it
	private static CreationOption CreateRoleBox(Transform page, string name, CreationOptionStyle style, float x, string key, UnityEngine.Events.UnityAction action, out TextMeshProUGUI skillText){
		CreationOption box = CreationOption.Create(page, name, style, x, 0f, 336f, 66f, action);

		JournalArt.CreateText(box.transform, "Caption", 16f, 6f, 304f, 24f, 24f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Left).text = Localization.Get(key);
		skillText = JournalArt.CreateText(box.transform, "Skill", 16f, 28f, 304f, 34f, 34f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Left);
		return box;
	}

	private void BuildSkills(RectTransform page){
		this.skills = SkillUI.GetSorted();
		this.skillOptions = new CreationOption[this.skills.Length];

		for(int i=0; i < this.skills.Length; i++){
			SkillType skill = this.skills[i]; // Each listener keeps its own

			this.skillOptions[i] = CreationOption.Create(page, "SkillOption", CreationOptionStyle.ROW, i/SKILL_ROWS * CreationArt.COLUMN_STEP, 80f + i%SKILL_ROWS * 44f,
				CreationArt.COLUMN_WIDTH, 42f, () => ViewSkill(skill), entered => HoverSkill(skill, entered)).AddLabel(SkillUI.GetName(skill), 30f, TextAlignmentOptions.Left).AddLine();
		}
	}

	private void BuildSkillBox(RectTransform box){
		this.skillName = JournalArt.CreateText(box, "Name", 20f, 10f, 250f, 48f, 40f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Left);
		this.mainButton = CreateRoleButton(box, "MakeMain", CreationOptionStyle.BUTTON, 280f, "character.status.main", true, out this.mainCheck);
		this.secondaryButton = CreateRoleButton(box, "MakeSecondary", CreationOptionStyle.TAB, 476f, "character.status.secondary", false, out this.secondaryCheck);

		this.effects = new GameObject[MOST_EFFECTS];
		this.effectNames = new TextMeshProUGUI[MOST_EFFECTS];
		this.effectValues = new TextMeshProUGUI[MOST_EFFECTS];

		for(int i=0; i < MOST_EFFECTS; i++){
			RectTransform effect = JournalArt.CreateRect(box, "Effect", 20f + i%CreationArt.COLUMNS * 222f, EFFECTS_Y + i/CreationArt.COLUMNS * EFFECT_HEIGHT, 200f, 30f);

			this.effects[i] = effect.gameObject;
			this.effectNames[i] = JournalArt.CreateText(effect, "Name", 0f, 0f, 124f, 30f, 26f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Left);
			this.effectValues[i] = JournalArt.CreateText(effect, "Value", 124f, 0f, 76f, 30f, 26f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Right);
		}

		this.skillDescription = new CreationDescription(box, 20f, 20f, 644f, 258f, 27f);
	}

	private CreationOption CreateRoleButton(RectTransform box, string name, CreationOptionStyle style, float x, string key, bool isMain, out GameObject check){
		CreationOption button = CreationOption.Create(box, name, style, x, 12f, 188f, 44f, () => ClickRole(isMain), entered => HoverRole(isMain, entered));

		button.AddLabel(Localization.Get(key), 28f, TextAlignmentOptions.Center);
		check = CreationArt.CreateCheck(button.transform, 14f, 10f, JournalArt.LIGHT_TEXT).gameObject;
		return button;
	}

	private void BuildAttributes(RectTransform page){
		CreationArt.CreateTitle(page, 0f, 0f, 410f, "journal.attributes");

		this.pointsArea = JournalArt.CreateRect(page, "Points", 420f, 6f, 264f, 46f);
		JournalArt.CreateText(this.pointsArea, "Label", 0f, 0f, 200f, 46f, 28f, JournalArt.LABEL, TextAlignmentOptions.Right).text = Localization.Get("character.status.points_left");
		this.pointsText = JournalArt.CreateText(this.pointsArea, "Amount", 204f, 0f, 60f, 46f, 40f, JournalArt.VALUE, TextAlignmentOptions.Right);

		this.attributeRows = new CreationOption[ATTRIBUTES.Length];
		this.attributeChanges = new TextMeshProUGUI[ATTRIBUTES.Length];
		this.attributeValues = new TextMeshProUGUI[ATTRIBUTES.Length];
		this.spentTexts = new TextMeshProUGUI[SPENDABLE];
		this.minusButtons = new CreationOption[SPENDABLE];
		this.plusButtons = new CreationOption[SPENDABLE];

		for(int i=0; i < SPENDABLE; i++){
			int index = i;
			float y = 64f + i*54f;

			CreateAttribute(page, i, 0f, y, CreationArt.PAGE_WIDTH, 54f, 280f, 32f);
			this.attributeChanges[i] = JournalArt.CreateText(page, "Change", 296f, y, 84f, 52f, 32f, JournalArt.BONUS, TextAlignmentOptions.Right);
			this.minusButtons[i] = CreatePointButton(page, "Minus", "-", i, 404f, y, () => RemovePoint(index));
			this.attributeValues[i] = JournalArt.CreateText(page, "Value", 468f, y, 68f, 52f, 40f, JournalArt.VALUE, TextAlignmentOptions.Right);
			this.spentTexts[i] = JournalArt.CreateText(page, "Spent", 544f, y, 68f, 52f, 32f, JournalArt.POINTS, TextAlignmentOptions.Left);
			this.plusButtons[i] = CreatePointButton(page, "Plus", "+", i, 616f, y, () => AddPoint(index));
		}
	}

	private void BuildResistances(RectTransform page){
		TextMeshProUGUI title = JournalArt.CreateText(page, "Title", 0f, 392f, CreationArt.PAGE_WIDTH, 50f, 44f, JournalArt.INK, TextAlignmentOptions.Left, title:true);

		title.text = Localization.Get("journal.resistances");

		for(int i=SPENDABLE; i < ATTRIBUTES.Length; i++){
			float x = (i - SPENDABLE)%2 * 352f;
			float y = 444f + (i - SPENDABLE)/2 * 42f;

			CreateAttribute(page, i, x, y, 332f, 42f, 172f, 28f);
			this.attributeChanges[i] = JournalArt.CreateText(page, "Change", x + 180f, y, 70f, 40f, 30f, JournalArt.BONUS, TextAlignmentOptions.Right);
			this.attributeValues[i] = JournalArt.CreateText(page, "Value", x + 252f, y, 72f, 40f, 32f, JournalArt.VALUE, TextAlignmentOptions.Right);
		}
	}

	// The row of an attribute, with its name. Clicking it keeps its description on the page
	private void CreateAttribute(RectTransform page, int index, float x, float y, float width, float height, float nameWidth, float size){
		CreationOption row = CreationOption.Create(page, "Attribute", CreationOptionStyle.ROW, x, y, width, height, () => ViewAttribute(index), entered => HoverAttribute(index, entered));

		row.AddLabel(GetAttributeName(ATTRIBUTES[index]), size, TextAlignmentOptions.Left, margin:8f).AddLine();
		row.GetLabel().rectTransform.offsetMax = new Vector2(nameWidth + 8f - width, -4f);
		this.attributeRows[index] = row;
	}

	private CreationOption CreatePointButton(RectTransform page, string name, string sign, int index, float x, float y, UnityEngine.Events.UnityAction action){
		return CreationOption.Create(page, name, CreationOptionStyle.BUTTON, x, y + 4f, 56f, 44f, action, entered => HoverAttribute(index, entered))
			.AddLabel(sign, 40f, TextAlignmentOptions.Center, margin:4f);
	}
}
