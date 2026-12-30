using UnityEngine;
using TMPro;

// Client only. Gives another name to a world, which is the name of its folder. See Game Details/Journal_Menus.md
public class RenameWorldMenu : WorldMenu{
	private TextMeshProUGUI currentName;
	private TMP_InputField nameField;


	protected override string GetTitleKey(){return "menu.rename_world.title";}

	protected override void Build(RectTransform page){
		BuildPicture(page);
		this.currentName = JournalArt.CreateText(page, "CurrentName", 0f, CONTENT_Y + 12f, CreationArt.PAGE_WIDTH, 52f, 44f, JournalArt.VALUE, TextAlignmentOptions.Center);
		this.currentName.richText = false;
		CreationArt.CreateLine(page, 0f, CONTENT_Y + 72f, CreationArt.PAGE_WIDTH);
		this.nameField = CreateNameField(page, CONTENT_Y + 86f, "menu.rename_world.new_name", RenameWorld);

		this.shell.AddLeftButton("CancelButton", "common.cancel", OpenSelectWorldMenu);
		this.shell.AddRightButton("RenameWorldButton", "menu.rename_world.rename", RenameWorld);
	}

	protected override void Refresh(){
		ShowPicture(worldName);
		this.currentName.text = worldName;
		ResetField(this.nameField, true);
	}

	private void RenameWorld(){
		string name = ReadNewName(this.nameField);

		if(name == null)
			return;

		ChangeFiles(() => {
			EnvironmentVariablesCentral.MoveDirectory(GetWorldFolder(worldName), GetWorldFolder(name));
			SetWorldName(name); // Select World shows it
		});
	}
}