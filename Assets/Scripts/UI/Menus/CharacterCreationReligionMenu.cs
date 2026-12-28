using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;

/*
Client only. The Religion step of character creation, the last one: the religion on the left page and the alignment on the right page
	Undead can only be Lawful with Inquisition and Chaotic with Necrocism. What they can't choose stays on the page, dimmed, with a line that says why
*/
public class CharacterCreationReligionMenu : CharacterCreationStep{
	// In the order they're shown
	private static readonly Religion[] RELIGIONS = new Religion[]{Religion.NONE, Religion.TENEBROCISM, Religion.NATURALISM, Religion.EIHLISM, Religion.VARNACISM,
		Religion.NECROCISM, Religion.HEREGISM, Religion.CAOLITISM, Religion.PATRONISM, Religion.LIBRETISM, Religion.MONOCENTRISM, Religion.INQUISITION,
		Religion.REALISM, Religion.SATANISM, Religion.FRATERNISM, Religion.PROFECISM, Religion.CONTIGISM, Religion.ACTOISM, Religion.METALARMISM};
	private static readonly Alignment[] ALIGNMENTS = new Alignment[]{Alignment.LAWFUL_GOOD, Alignment.NEUTRAL_GOOD, Alignment.CHAOTIC_GOOD, Alignment.LAWFUL_NEUTRAL,
		Alignment.TRUE_NEUTRAL, Alignment.CHAOTIC_NEUTRAL, Alignment.LAWFUL_EVIL, Alignment.NEUTRAL_EVIL, Alignment.CHAOTIC_EVIL};
	private static readonly int RELIGION_ROWS = 7;

	// What the player chose
	private Religion? religion = null;
	private Alignment? alignment = null;
	private bool isUndead = false;

	private Religion? hoveredReligion = null;
	private Alignment? hoveredAlignment = null;

	private CreationOption[] religionOptions;
	private CreationOption[] alignmentOptions;
	private RectTransform religionArea;
	private RectTransform alignmentArea;
	private TextMeshProUGUI undeadNote;
	private TextMeshProUGUI religionName;
	private TextMeshProUGUI alignmentName;
	private CreationDescription religionDescription;
	private CreationDescription alignmentDescription;


	public override string GetTitleKey(){return "character.religion.religion";}
	public override MenuID GetMenuID(){return MenuID.CHARACTER_CREATION_RELIGION;}
	protected override bool HasOpenBook(){return true;}
	protected override string GetNextKey(){return "menu.create_world.create";}
	protected override RectTransform GetMissingArea(){return this.religion == null ? this.religionArea : this.alignmentArea;}

	public override string GetMissing(){
		if(this.religion == null)
			return Localization.Get("character.missing.religion");
		if(this.alignment == null)
			return Localization.Get("character.missing.alignment");

		return null;
	}

	public override void ResetStep(){
		this.religion = null;
		this.alignment = null;
		this.isUndead = false;
	}

	protected override void Save(){
		if(this.religion != null)
			CharacterCreationData.SetReligion((Religion)this.religion);
		if(this.alignment != null)
			CharacterCreationData.SetAlignment((Alignment)this.alignment);
	}

	// Creates the character
	protected override void Finish(){
		Save();
		CharacterCreationData.CommitCharacter();

		for(int i=0; i < GetStepCount(); i++)
			GetStep(i).ResetStep();

		// Keeps the created CharacterSheet, which InfoClient sends when preloading into a Multiplayer server
		CharacterCreationData.Reset();

		if(PlayerAppearanceData.GetPreloadFlag())
			SceneManager.LoadScene("Blank");
		else
			RequestMenuChange(MenuID.SELECT_WORLD);
	}

	// Called by the Appearance step
	public void OnRaceChanged(Race race){
		this.isUndead = race == Race.UNDEAD;

		if(IsMatch())
			return;

		// Undead with one of the two religions keep it, and choose the alignment again
		if(this.religion == Religion.INQUISITION || this.religion == Religion.NECROCISM)
			this.alignment = null;
		else
			this.religion = null;
	}


	/*
	=========================================================================
	Choosing
	*/

	private void ClickReligion(Religion clicked){
		Changed();

		if(this.religion == clicked){
			this.religion = null;
			return;
		}

		if(!IsAllowed(clicked)){
			this.shell.Flash(this.undeadNote.rectTransform);
			return;
		}

		this.religion = clicked;

		if(!IsMatch())
			this.alignment = null;
	}

	private void ClickAlignment(Alignment clicked){
		Changed();

		if(this.alignment == clicked){
			this.alignment = null;
			return;
		}

		if(!IsAllowed(clicked)){
			this.shell.Flash(this.undeadNote.rectTransform);
			return;
		}

		this.alignment = clicked;

		if(!IsMatch())
			this.religion = null;
	}

	// If the chosen religion and alignment can be together
	private bool IsMatch(){
		if(!this.isUndead || this.religion == null || this.alignment == null)
			return true;

		return AlignmentTools.IsLawful((Alignment)this.alignment) == (this.religion == Religion.INQUISITION) &&
			AlignmentTools.IsChaotic((Alignment)this.alignment) == (this.religion == Religion.NECROCISM);
	}

	// Lawful and Chaotic Undead have a single religion
	private bool IsAllowed(Religion other){
		if(!this.isUndead || this.alignment == null)
			return true;
		if(AlignmentTools.IsLawful((Alignment)this.alignment))
			return other == Religion.INQUISITION;
		if(AlignmentTools.IsChaotic((Alignment)this.alignment))
			return other == Religion.NECROCISM;

		return true;
	}

	// And those religions have no other alignment for them
	private bool IsAllowed(Alignment other){
		if(!this.isUndead)
			return true;
		if(this.religion == Religion.INQUISITION)
			return AlignmentTools.IsLawful(other);
		if(this.religion == Religion.NECROCISM)
			return AlignmentTools.IsChaotic(other);

		return true;
	}

	private void HoverReligion(Religion other, bool entered){
		if(entered)
			this.hoveredReligion = other;
		else if(this.hoveredReligion == other)
			this.hoveredReligion = null;

		MarkDirty();
	}

	private void HoverAlignment(Alignment other, bool entered){
		if(entered)
			this.hoveredAlignment = other;
		else if(this.hoveredAlignment == other)
			this.hoveredAlignment = null;

		MarkDirty();
	}


	/*
	=========================================================================
	Writing on the pages
	*/

	protected override void Refresh(){
		Religion? readReligion = this.hoveredReligion ?? this.religion;
		Alignment? readAlignment = this.hoveredAlignment ?? this.alignment;

		for(int i=0; i < RELIGIONS.Length; i++){
			this.religionOptions[i].SetStyle(RELIGIONS[i] == this.religion ? CreationOptionStyle.BUTTON : CreationOptionStyle.ROW);
			this.religionOptions[i].SetDimmed(!IsAllowed(RELIGIONS[i]));
		}

		for(int i=0; i < ALIGNMENTS.Length; i++){
			this.alignmentOptions[i].SetStyle(ALIGNMENTS[i] == this.alignment ? CreationOptionStyle.BUTTON : CreationOptionStyle.TAB);
			this.alignmentOptions[i].SetDimmed(!IsAllowed(ALIGNMENTS[i]));
		}

		this.undeadNote.gameObject.SetActive(this.isUndead);

		ShowDescription(this.religionName, this.religionDescription, readReligion != null ? GetKey((Religion)readReligion) : null, "character.religion.pick_religion");
		ShowDescription(this.alignmentName, this.alignmentDescription, readAlignment != null ? CreationArt.GetKey("alignment.", readAlignment) : null, "character.religion.pick_alignment");
	}

	private static void ShowDescription(TextMeshProUGUI nameText, CreationDescription description, string key, string hintKey){
		nameText.text = key != null ? Localization.Get(key + ".name") : "";
		description.SetTop(key != null ? 60f : 20f);

		if(key != null)
			description.Show(Localization.Get(key + ".description"));
		else
			description.Show(Localization.Get(hintKey), isHint:true);
	}

	private static string GetKey(Religion other){
		return other == Religion.NONE ? "religion.no_religion" : CreationArt.GetKey("religion.", other);
	}


	/*
	=========================================================================
	Building
	*/

	protected override void Build(){
		RectTransform left = this.shell.CreateLeftPage();
		RectTransform right = this.shell.CreateRightPage();

		// The options of the pages before this one are gone, and never told that the cursor left them
		this.hoveredReligion = null;
		this.hoveredAlignment = null;

		BuildReligions(left);
		BuildAlignments(right);
		CreateDescriptionBox(left, out this.religionName, out this.religionDescription);
		CreateDescriptionBox(right, out this.alignmentName, out this.alignmentDescription);
	}

	private void BuildReligions(RectTransform page){
		CreationArt.CreateTitle(page, 0f, 0f, CreationArt.PAGE_WIDTH, "character.religion.religion");
		this.religionOptions = new CreationOption[RELIGIONS.Length];

		for(int i=0; i < RELIGIONS.Length; i++){
			Religion other = RELIGIONS[i]; // Each listener keeps its own

			this.religionOptions[i] = CreationOption.Create(page, "ReligionOption", CreationOptionStyle.ROW, i/RELIGION_ROWS * CreationArt.COLUMN_STEP, 62f + i%RELIGION_ROWS * 44f,
				CreationArt.COLUMN_WIDTH, 42f, () => ClickReligion(other), entered => HoverReligion(other, entered)).AddLabel(Localization.Get(GetKey(other) + ".name"), 30f, TextAlignmentOptions.Left).AddLine();
		}

		this.religionArea = JournalArt.CreateRect(page, "ReligionArea", 0f, 64f, CreationArt.PAGE_WIDTH, 304f);
	}

	private void BuildAlignments(RectTransform page){
		CreationArt.CreateTitle(page, 0f, 0f, CreationArt.PAGE_WIDTH, "character.religion.alignment");
		this.alignmentOptions = new CreationOption[ALIGNMENTS.Length];

		for(int i=0; i < ALIGNMENTS.Length; i++){
			Alignment other = ALIGNMENTS[i];

			this.alignmentOptions[i] = CreationOption.Create(page, "AlignmentOption", CreationOptionStyle.TAB, i%CreationArt.COLUMNS * CreationArt.COLUMN_STEP, 64f + i/CreationArt.COLUMNS * 90f,
				CreationArt.COLUMN_WIDTH, 82f, () => ClickAlignment(other), entered => HoverAlignment(other, entered))
				.AddLabel(Localization.Get(CreationArt.GetKey("alignment.", other) + ".name"), 30f, TextAlignmentOptions.Center, margin:14f, wrap:true);
		}

		this.alignmentArea = JournalArt.CreateRect(page, "AlignmentArea", 0f, 64f, CreationArt.PAGE_WIDTH, 262f);

		this.undeadNote = CreationArt.Wrap(JournalArt.CreateText(page, "UndeadNote", 0f, 336f, CreationArt.PAGE_WIDTH, 46f, 26f, JournalArt.VALUE, TextAlignmentOptions.Center));
		this.undeadNote.text = Localization.Format("character.religion.undead_rule", Localization.Get(CreationArt.GetKey("race.", Race.UNDEAD)),
			Localization.Get(GetKey(Religion.INQUISITION) + ".name"), Localization.Get(GetKey(Religion.NECROCISM) + ".name"));
	}

	private static void CreateDescriptionBox(RectTransform page, out TextMeshProUGUI nameText, out CreationDescription description){
		RectTransform box = CreationArt.CreateBox(page, "DescriptionBox", 0f, 388f, CreationArt.PAGE_WIDTH, 306f);

		nameText = JournalArt.CreateText(box, "Name", 20f, 10f, 644f, 46f, 40f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Left);
		description = new CreationDescription(box, 20f, 60f, 644f, 236f, 27f);
	}
}
