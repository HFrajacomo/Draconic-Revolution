using System.IO;

// Client only. Deletes a world with everything in it. See Game Details/Journal_Menus.md
public class DeleteWorldMenu : ConfirmWorldMenu{
	protected override string GetTitleKey(){return "menu.delete_world.title";}
	protected override string GetQuestionKey(){return "menu.delete_world.confirm";}
	protected override string GetWarningKey(){return "menu.delete_world.warning";}

	protected override void Confirm(){
		ChangeFiles(() => {
			if(Directory.Exists(GetWorldFolder(worldName)))
				Directory.Delete(GetWorldFolder(worldName), true);
		});
	}
}