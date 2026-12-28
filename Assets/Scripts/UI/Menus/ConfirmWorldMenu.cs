using UnityEngine;
using TMPro;

// Client only. Asks before doing something to a world that can't be undone: Reset and Delete World. See Game Details/Journal_Menus.md
public abstract class ConfirmWorldMenu : WorldMenu{
	private TextMeshProUGUI question;


	// Text key of the question. {0} is the world's name
	protected abstract string GetQuestionKey();
	// Text key of what will be lost
	protected abstract string GetWarningKey();
	protected abstract void Confirm();


	protected override void Build(RectTransform page){
		BuildPicture(page);
		this.question = CreateParagraph(page, "Question", CONTENT_Y + 16f, 96f, 38f, JournalArt.INK, TextAlignmentOptions.Center);
		CreationArt.CreateLine(page, 0f, CONTENT_Y + 122f, CreationArt.PAGE_WIDTH);
		CreateParagraph(page, "Warning", CONTENT_Y + 134f, 84f, TEXT_SIZE, JournalArt.LABEL, TextAlignmentOptions.Center).text = Localization.Get(GetWarningKey());

		this.shell.AddLeftButton("NoButton", "common.no", OpenSelectWorldMenu);
		this.shell.AddRightButton("YesButton", "common.yes", Confirm);
	}

	protected override void Refresh(){
		ShowPicture(worldName);
		this.question.text = Localization.Format(GetQuestionKey(), CreationArt.Colored(worldName, "#" + ColorUtility.ToHtmlStringRGB(JournalArt.ALERT)));
	}
}