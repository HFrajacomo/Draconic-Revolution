using System;
using UnityEngine;
using TMPro;

using Random = UnityEngine.Random;

// Client only. Asks for the name and the seed of a new world. See Game Details/Journal_Menus.md
public class CreateWorldMenu : WorldMenu{
	private static readonly int SEED_LIMIT = 9; // Any number with this many digits fits in an int

	private TMP_InputField nameField;
	private TMP_InputField seedField;


	protected override string GetTitleKey(){return "menu.create_world.title";}

	protected override void Build(RectTransform page){
		BuildPicture(page);
		this.nameField = CreateNameField(page, CONTENT_Y + 12f, "menu.create_world.world_name", CreateNewWorld);
		this.seedField = CreateField(page, "SeedField", CONTENT_Y + 116f, "menu.create_world.seed", SEED_LIMIT, ValidateSeed, CreateNewWorld);
		JournalArt.AddPlaceholder(this.seedField, Localization.Get("menu.create_world.random_seed"));

		this.shell.AddLeftButton("BackButton", "common.back", OpenSelectWorldMenu);
		this.shell.AddRightButton("CreateWorldButton", "menu.create_world.create", CreateNewWorld);
	}

	protected override void Refresh(){
		ShowPicture(null);
		ResetField(this.seedField, false);
		ResetField(this.nameField, true);
	}

	private void CreateNewWorld(){
		string name = ReadNewName(this.nameField);

		if(name == null)
			return;

		if(this.seedField.text == ""){
			Random.InitState((int)DateTime.Now.Ticks);
			World.SetWorldSeed(Random.Range(0, int.MaxValue));
		}
		else
			World.SetWorldSeed(this.seedField.text);

		World.SetWorldName(name);
		ChangeFiles(() => {
			RegionFileHandler.CreateWorldFile(World.worldName, World.worldSeed);
			SetWorldName(name); // Select World shows it
		});
	}

	private static char ValidateSeed(string text, int index, char added){
		return added >= '0' && added <= '9' ? added : '\0';
	}
}