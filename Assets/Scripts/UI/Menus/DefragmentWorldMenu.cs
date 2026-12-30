using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using TMPro;

/*
Client only. Defragments the regions of a world, which makes its files smaller, a few chunks per frame. Regions without empty spaces are left alone.
See Game Details/Journal_Menus.md
*/
public class DefragmentWorldMenu : WorldMenu{
	private static readonly float SIZES_Y = CONTENT_Y + 192f;
	private static readonly float SIZES_SPACING = 32f;

	private static readonly double WORK_TIME = 0.008d; // Seconds of work per frame
	private static readonly float RETRY_TIME = 0.5f;
	private static readonly string UNKNOWN = "..."; // While the files of the world are in use

	private enum State{
		WAITING, // Its files are in use
		READY,
		RUNNING,
		FINISHED // Or there was nothing to do
	}

	private State state = State.WAITING;
	private float retryTime = 0f;

	private List<RegionDefragmenter> regions = new List<RegionDefragmenter>(); // With empty spaces
	private int current = 0; // Region being defragmented
	private long totalSize = 0; // Of these regions
	private long doneSize = 0; // Of the ones that are finished
	private long freedSize = 0;

	private TextMeshProUGUI description;
	private JournalProgressBar bar;
	private TextMeshProUGUI statusText;
	private TextMeshProUGUI sizeText;
	private TextMeshProUGUI freeLabel;
	private TextMeshProUGUI freeText;
	private CreationOption backButton;
	private CreationOption cancelButton;
	private CreationOption defragmentButton;


	protected override string GetTitleKey(){return "menu.defragment_world.title";}

	protected override void Build(RectTransform page){
		float half = (CreationArt.PAGE_WIDTH - SIZES_SPACING) / 2f;

		BuildPicture(page);
		this.description = CreateParagraph(page, "Description", CONTENT_Y + 10f, 76f, TEXT_SIZE, JournalArt.INK, TextAlignmentOptions.Center);
		this.bar = JournalProgressBar.Create(page, "Progress", 0f, CONTENT_Y + 98f, CreationArt.PAGE_WIDTH);
		this.statusText = JournalArt.CreateText(page, "Status", 0f, CONTENT_Y + 150f, CreationArt.PAGE_WIDTH, 34f, LABEL_SIZE, JournalArt.LABEL, TextAlignmentOptions.Left);
		CreationArt.CreateLine(page, 0f, SIZES_Y - 4f, CreationArt.PAGE_WIDTH);

		CreateSize(page, 0f, half, out this.sizeText).text = Localization.Get("menu.select_world.size");
		this.freeLabel = CreateSize(page, half + SIZES_SPACING, half, out this.freeText);

		this.backButton = this.shell.AddLeftButton("BackButton", "common.back", OpenSelectWorldMenu);
		this.cancelButton = this.shell.AddLeftButton("CancelButton", "common.cancel", Cancel);
		this.defragmentButton = this.shell.AddRightButton("DefragmentButton", "menu.defragment_world.defragment", StartDefragment);
	}

	protected override void Refresh(){
		ShowPicture(worldName);
		this.description.text = Localization.Format("menu.defragment_world.description", CreationArt.Colored(worldName, "#" + ColorUtility.ToHtmlStringRGB(JournalArt.VALUE)));
		ReadWorld();
	}

	void Update(){
		if(!this.mainObject.activeSelf)
			return;

		if(this.state == State.WAITING && Time.unscaledTime >= this.retryTime)
			ReadWorld();
		else if(this.state == State.RUNNING)
			Work();
	}

	// The game was closed in the middle of it
	void OnDestroy(){
		if(this.state == State.RUNNING)
			CancelRegion();
	}


	/*
	=========================================================================
	The work
	*/

	// Finds what there is to do
	private void ReadWorld(){
		string folder = GetWorldFolder(worldName);
		long free = 0;

		this.regions.Clear();
		this.current = 0;
		this.totalSize = 0;
		this.doneSize = 0;
		this.freedSize = 0;
		this.bar.Clear();
		this.statusText.text = "";
		this.freeLabel.text = Localization.Get("menu.defragment_world.free");

		try{
			this.sizeText.text = FormatSize(WorldInfo.GetSize(worldName));

			foreach(string name in RegionDefragmenter.GetRegions(folder)){
				RegionDefragmenter region = new RegionDefragmenter(folder, name);
				long regionFree = region.GetFreeSize();

				if(regionFree == 0)
					continue;

				this.regions.Add(region);
				this.totalSize += region.GetSize();
				free += regionFree;
			}
		}
		catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){
			// The Server that was running it keeps its files for a moment after the player leaves
			this.freeText.text = UNKNOWN;
			this.retryTime = Time.unscaledTime + RETRY_TIME;
			SetState(State.WAITING);
			return;
		}

		this.freeText.text = FormatSize(free);

		if(this.regions.Count == 0){
			this.statusText.text = Localization.Get("menu.defragment_world.nothing");
			SetState(State.FINISHED);
		}
		else
			SetState(State.READY);

		this.shell.HideMessage();
	}

	private void StartDefragment(){
		if(this.state == State.WAITING)
			this.shell.ShowMessage(Localization.Get("menu.world.in_use"));

		if(this.state != State.READY)
			return;

		this.shell.HideMessage();
		SetState(State.RUNNING);
		ShowRegion();
	}

	private void Work(){
		double end = Time.realtimeSinceStartupAsDouble + WORK_TIME;

		try{
			while(this.current < this.regions.Count && Time.realtimeSinceStartupAsDouble < end){
				RegionDefragmenter region = this.regions[this.current];

				if(!region.Step())
					continue;

				this.doneSize += region.GetSize();
				this.freedSize += region.GetFreedSize();
				this.current++;
				ShowRegion();
			}
		}
		catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){
			Debug.LogWarning($"[DefragmentWorldMenu] {e.Message}");
			CancelRegion();
			ReadWorld();
			this.shell.ShowMessage(Localization.Get("menu.defragment_world.failed"));
			return;
		}

		if(this.current < this.regions.Count)
			this.bar.SetProgress((float)((double)(this.doneSize + this.regions[this.current].GetReadSize()) / this.totalSize));
		else if(this.bar.IsFull())
			Finish();
		else
			this.bar.SetProgress(1f);
	}

	// The regions that were already finished stay that way, and the others weren't touched
	private void Cancel(){
		if(this.state != State.RUNNING)
			return;

		CancelRegion();
		ReadWorld();
	}

	private void CancelRegion(){
		if(this.current < this.regions.Count)
			this.regions[this.current].Cancel();
	}

	private void Finish(){
		this.statusText.text = Localization.Get("menu.defragment_world.finished");
		this.sizeText.text = FormatSize(WorldInfo.GetSize(worldName));
		this.freeLabel.text = Localization.Get("menu.defragment_world.freed");
		this.freeText.text = FormatSize(this.freedSize);
		SetState(State.FINISHED);
	}


	/*
	=========================================================================
	The page
	*/

	private void SetState(State newState){
		this.state = newState;
		this.backButton.gameObject.SetActive(newState != State.RUNNING);
		this.cancelButton.gameObject.SetActive(newState == State.RUNNING);
		this.defragmentButton.gameObject.SetActive(newState == State.WAITING || newState == State.READY);
	}

	private void ShowRegion(){
		if(this.current < this.regions.Count)
			this.statusText.text = Localization.Format("menu.defragment_world.region", this.current + 1, this.regions.Count);
	}

	// A size and its name, side by side. Returns the name
	private static TextMeshProUGUI CreateSize(RectTransform page, float x, float width, out TextMeshProUGUI value){
		float nameWidth = width * 0.6f;

		value = JournalArt.CreateText(page, "Value", x + nameWidth, SIZES_Y, width - nameWidth, 38f, TEXT_SIZE, JournalArt.VALUE, TextAlignmentOptions.Right);
		return JournalArt.CreateText(page, "Label", x, SIZES_Y, nameWidth, 38f, LABEL_SIZE, JournalArt.LABEL, TextAlignmentOptions.Left);
	}
}
