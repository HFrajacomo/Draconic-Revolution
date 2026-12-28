using System.IO;

// Client only. Deletes the land and the entities of a world, which are generated again. Its characters and its rules stay. See Game Details/Journal_Menus.md
public class ResetWorldMenu : ConfirmWorldMenu{
	protected override string GetTitleKey(){return "menu.reset_world.title";}
	protected override string GetQuestionKey(){return "menu.reset_world.confirm";}
	protected override string GetWarningKey(){return "menu.reset_world.warning";}

	protected override void Confirm(){
		ChangeFiles(() => {
			DeleteFiles('r'); // Regions
			DeleteFiles('e'); // Entities
		});
	}

	private static void DeleteFiles(char firstLetter){
		foreach(string file in EnvironmentVariablesCentral.ListFilesInWorldFolder(worldName, firstLetterFilter:firstLetter)){
			// Starts with the letter of the regions
			if(file != WorldRules.FILE_NAME)
				File.Delete(GetWorldFolder(worldName) + file);
		}
	}
}