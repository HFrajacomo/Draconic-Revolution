using UnityEngine;
using UnityEngine.UI;

/*
Client only. The frame of the three screens of character creation: the journal (JournalShell) with a tab for each step, marked when the step is finished, and
Back and Next under it. Each CharacterCreationStep has its own, built in its Canvas. See Game Details/Character_Creation.md
*/
public class CreationShell : JournalShell{
	private CharacterCreationStep step;
	private GameObject[] tabChecks;
	private Image[] tabCheckImages;


	// openBook: two pages on a plain backdrop. Otherwise only the left page, with whatever is behind the menu at its right
	public static CreationShell Create(Transform canvas, CharacterCreationStep step, bool openBook, string nextKey){
		CreationShell shell = JournalArt.CreateRect(canvas, "CreationUI").gameObject.AddComponent<CreationShell>();

		shell.step = step;
		shell.Setup(canvas, openBook, COVER_X, openBook);

		// The tabs are behind the journal, which covers their lower edge
		shell.BuildStepTabs();
		shell.BuildCover();
		// The name of BackButton gives it the sound of going back (UI_SOUNDS.json)
		shell.AddLeftButton("BackButton", "common.back", step.Back);
		shell.AddRightButton("NextButton", nextKey, step.Next);
		shell.BuildMessage();
		shell.FitToCanvas();
		return shell;
	}

	// Marks the open step and the finished ones
	public void RefreshTabs(){
		for(int i=0; i < this.tabs.Length; i++){
			CharacterCreationStep other = this.step.GetStep(i);

			if(other == this.step)
				ShowOpenTab(i);

			this.tabCheckImages[i].color = other == this.step ? JournalArt.BONUS : JournalArt.LIGHT_TEXT;
			this.tabChecks[i].SetActive(other.GetMissing() == null);
		}
	}

	private void BuildStepTabs(){
		int amount = this.step.GetStepCount();
		string[] keys = new string[amount];

		for(int i=0; i < amount; i++)
			keys[i] = this.step.GetStep(i).GetTitleKey();

		BuildTabs(keys, this.step.GoTo);
		this.tabChecks = new GameObject[amount];
		this.tabCheckImages = new Image[amount];

		for(int i=0; i < amount; i++)
			AddCheck(i);
	}

	// At the right of the tab's word
	private void AddCheck(int index){
		RectTransform check = JournalArt.CreateRect(this.tabs[index].transform, "CheckSpace");
		LayoutElement space = check.gameObject.AddComponent<LayoutElement>();

		space.minWidth = CreationArt.CHECK_SIZE.x;
		space.preferredWidth = CreationArt.CHECK_SIZE.x;
		this.tabChecks[index] = check.gameObject;
		this.tabCheckImages[index] = CreationArt.CreateCheck(check, 0f, 16f, JournalArt.LIGHT_TEXT);
	}
}
