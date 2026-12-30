using System;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

using Random = UnityEngine.Random;

/*
Client only. Asks for the name, the seed and the starting biome of a new world. See Game Details/Journal_Menus.md
	The biome is kept in the startingBiome rule of the world (WorldRules), and the Server looks for it when the first player joins (SpawnFinder)
*/
public class CreateWorldMenu : WorldMenu{
	private static readonly int SEED_LIMIT = 9; // Any number with this many digits fits in an int
	private static readonly float COLUMN_SPACING = 12f; // Between the seed and the biome

	private TMP_InputField nameField;
	private TMP_InputField seedField;

	private List<Biome> biomes; // Of the list, after its first value (none)
	private string[] biomeNames;
	private int pickedBiome = 0; // In biomeNames
	private CreationOption biomeButton;
	private JournalList biomeList; // null until it opens
	private RectTransform overlay; // Where the list opens


	protected override string GetTitleKey(){return "menu.create_world.title";}

	protected override void Build(RectTransform page){
		float secondRow = CONTENT_Y + 116f;
		float halfWidth = (CreationArt.PAGE_WIDTH - COLUMN_SPACING) / 2f;
		float biomeX = halfWidth + COLUMN_SPACING;

		BuildPicture(page);
		this.nameField = CreateNameField(page, CONTENT_Y + 12f, "menu.create_world.world_name", CreateNewWorld);
		this.seedField = CreateField(page, "SeedField", 0f, secondRow, halfWidth, "menu.create_world.seed", SEED_LIMIT, ValidateSeed, CreateNewWorld);
		JournalArt.AddPlaceholder(this.seedField, Localization.Get("menu.create_world.random_seed"));

		LoadBiomes();
		CreationArt.CreateLabel(page, biomeX, secondRow, halfWidth, 32f, LABEL_SIZE, "menu.create_world.starting_biome");
		this.biomeButton = JournalList.CreateButton(page, biomeX, secondRow + LABEL_SPACE, halfWidth, FIELD_HEIGHT, FIELD_SIZE, OpenBiomes);

		this.shell.AddLeftButton("BackButton", "common.back", OpenSelectWorldMenu);
		this.shell.AddRightButton("CreateWorldButton", "menu.create_world.create", CreateNewWorld);
		this.overlay = JournalArt.CreateRect(this.shell.GetDesign(), "Overlay");
	}

	protected override void Refresh(){
		ShowPicture(null);
		PickBiome(0);
		ResetField(this.seedField, false);
		ResetField(this.nameField, true);
	}

	public override void Disable(){
		if(JournalList.IsOpen(this.biomeList))
			this.biomeList.Close();

		base.Disable();
	}

	private void LoadBiomes(){
		this.biomes = BiomeLoader.GetStartingBiomes();
		this.biomeNames = new string[this.biomes.Count + 1];
		this.biomeNames[0] = Localization.Get("menu.create_world.no_biome");

		for(int i=0; i < this.biomes.Count; i++)
			this.biomeNames[i+1] = BiomeLoader.GetDisplayName(this.biomes[i]);
	}

	// The button is at the bottom of the page, so the list opens over it
	private void OpenBiomes(){
		if(!JournalList.IsOpen(this.biomeList))
			this.biomeList = JournalList.Open(this.overlay, this.biomeButton, this.biomeNames, this.pickedBiome, true, PickBiome);
	}

	private void PickBiome(int index){
		this.pickedBiome = index;
		this.biomeButton.SetText(this.biomeNames[index]);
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

			if(this.pickedBiome > 0)
				SaveStartingBiome(name, this.biomes[this.pickedBiome - 1]);

			SetWorldName(name); // Select World shows it
		});
	}

	private static void SaveStartingBiome(string world, Biome biome){
		WorldRules rules = new WorldRules(GetWorldFolder(world));

		rules.startingBiome = biome.codename;
		rules.Save();
	}

	private static char ValidateSeed(string text, int index, char added){
		return added >= '0' && added <= '9' ? added : '\0';
	}
}