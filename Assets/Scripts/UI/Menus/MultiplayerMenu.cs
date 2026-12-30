using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;

// Client only. Joins a server by its address, or the one running on this computer. See Game Details/Journal_Menus.md
public class MultiplayerMenu : JournalMenu{
	private static readonly string LOCALHOST = "127.0.0.1";
	private static readonly string ADDRESS_EXAMPLE = "192.168.0.10";
	private static readonly int ADDRESS_LIMIT = 15;

	private TMP_InputField addressField;
	private bool joining = false; // The scene is about to change


	protected override string GetTitleKey(){return "menu.multiplayer.title";}

	protected override void Build(RectTransform page){
		CreateParagraph(page, "JoinText", 90f, 84f, TEXT_SIZE, JournalArt.INK, TextAlignmentOptions.TopLeft).text = Localization.Get("menu.multiplayer.join_text");
		this.addressField = CreateField(page, "AddressField", 190f, "menu.multiplayer.ip_address", ADDRESS_LIMIT, ValidateAddress, Connect);
		JournalArt.AddPlaceholder(this.addressField, ADDRESS_EXAMPLE);

		CreationArt.CreateLine(page, 0f, 346f, CreationArt.PAGE_WIDTH);
		CreateParagraph(page, "LocalText", 378f, 84f, TEXT_SIZE, JournalArt.INK, TextAlignmentOptions.TopLeft).text = Localization.Get("menu.multiplayer.local_text");
		CreationOption.Create(page, "LocalButton", CreationOptionStyle.TAB, 0f, 482f, CreationArt.PAGE_WIDTH, 72f, ConnectLocal)
			.AddLabel(Localization.Get("menu.multiplayer.local"), 38f, TextAlignmentOptions.Center, margin:16f);

		this.shell.AddLeftButton("BackButton", "common.back", OpenInitialMenu);
		this.shell.AddRightButton("ConnectWorldButton", "menu.multiplayer.connect", Connect);
	}

	protected override void Refresh(){
		ResetField(this.addressField, true);
	}

	private void OpenInitialMenu(){RequestMenuChange(MenuID.INITIAL_MENU);}

	private void Connect(){
		if(this.addressField.text == "")
			ShowProblem("menu.multiplayer.address_missing", this.addressField);
		else if(!IsAddress(this.addressField.text))
			ShowProblem("menu.multiplayer.address_invalid", this.addressField);
		else
			Join(this.addressField.text);
	}

	private void ConnectLocal(){Join(LOCALHOST);}

	private void Join(string address){
		if(this.joining)
			return;

		this.joining = true;
		World.SetAccountID(Configurations.accountID);
		World.SetIP(address);
		World.SetToServer();
		SceneManager.LoadScene("Blank");
	}

	// Four numbers from 0 to 255, the only addresses Redirector connects to
	private static bool IsAddress(string address){
		string[] numbers = address.Split('.');

		if(numbers.Length != 4)
			return false;

		foreach(string number in numbers){
			if(!byte.TryParse(number, out _))
				return false;
		}

		return true;
	}

	private static char ValidateAddress(string text, int index, char added){
		return (added >= '0' && added <= '9') || added == '.' ? added : '\0';
	}
}