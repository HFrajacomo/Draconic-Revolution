using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. A progress bar for the pages of the journal: a row of blocks that fill up one after the other, and the percentage at its right.
The one being filled glows. The bar moves smoothly to its progress, so it's also seen filling up when the work is over in an instant
	With SetExact it shows its progress as it is, for work with a known duration like crafting, and SetText writes something else at its right
*/
public class JournalProgressBar : MonoBehaviour{
	public static readonly float HEIGHT = 48f;

	private static readonly int BLOCKS = 20;
	private static readonly float BLOCK_WIDTH = 24f;
	private static readonly float BLOCK_SPACING = 4f;
	private static readonly float BORDER = 4f; // Also between the border and the blocks
	private static readonly float EDGE = 4f; // Lighter top and darker bottom of a block
	private static readonly float TEXT_SPACING = 12f;
	private static readonly float TEXT_SIZE = 38f;

	private static readonly float SPEED = 1.5f; // Fastest it fills up, in bars per second
	private static readonly float GLOW_SPEED = 1.6f; // Glows per second
	private static readonly float GLOW = 0.45f; // Strongest glow of the block being filled

	private RectTransform[] fills = new RectTransform[BLOCKS];
	private Image[] backgrounds = new Image[BLOCKS];
	private Color emptyColor;
	private Color fullColor;
	private TextMeshProUGUI text;

	private float progress = 0f;
	private float shown = 0f;
	private int shownPercentage = -1;
	private bool working = false;
	private bool exact = false; // Filled by SetExact, which also draws it


	public static JournalProgressBar Create(Transform parent, string name, float x, float y, float width){
		JournalProgressBar bar = JournalArt.CreateRect(parent, name, x, y, width, HEIGHT).gameObject.AddComponent<JournalProgressBar>();

		bar.Build(width);
		return bar;
	}

	// Empties it at once
	public void Clear(){
		this.progress = 0f;
		this.shown = 0f;
		this.working = false;
		this.exact = false;
		Show();
	}

	// From 0 to 1
	public void SetProgress(float value){
		this.progress = Mathf.Clamp01(value);
		this.working = true;
		this.exact = false;
	}

	// From 0 to 1, shown at once and without the percentage. Call it every frame, so the block being filled glows
	public void SetExact(float value){
		this.progress = Mathf.Clamp01(value);
		this.shown = this.progress;
		this.working = this.progress > 0f && !IsFull();
		this.exact = true;
		ShowBlocks();
	}

	// What is at the right of a bar filled by SetExact
	public void SetText(string newText){
		this.text.text = newText;
		this.shownPercentage = -1;
	}

	// Whether it's seen as full, which takes longer than its progress
	public bool IsFull(){return this.shown >= 1f;}

	void Update(){
		if(!this.working || this.exact)
			return;

		this.shown = Mathf.MoveTowards(this.shown, this.progress, SPEED * Time.unscaledDeltaTime);
		this.working = !IsFull();
		Show();
	}

	private void Show(){
		int percentage = Mathf.FloorToInt(this.shown * 100f);

		ShowBlocks();

		if(percentage != this.shownPercentage){
			this.shownPercentage = percentage;
			this.text.text = Localization.Format("common.percentage", percentage);
		}
	}

	private void ShowBlocks(){
		float filled = this.shown * BLOCKS;
		float glow = GLOW * (0.5f - 0.5f * Mathf.Cos(Time.unscaledTime * GLOW_SPEED * 2f * Mathf.PI));

		for(int i=0; i < BLOCKS; i++){
			bool isCurrent = this.working && i == (int)filled;

			this.fills[i].sizeDelta = new Vector2(Mathf.Round(Mathf.Clamp01(filled - i) * BLOCK_WIDTH), 0f);
			this.backgrounds[i].color = isCurrent ? Color.Lerp(this.emptyColor, this.fullColor, glow) : this.emptyColor;
		}
	}

	private void Build(float width){
		float blocksWidth = BLOCKS * (BLOCK_WIDTH + BLOCK_SPACING) - BLOCK_SPACING;
		float barWidth = blocksWidth + 4f*BORDER;
		Image frame = JournalArt.CreateBlock(this.transform, "Frame", JournalArt.BAR_FRAME, 0f, 0f, barWidth, HEIGHT);
		Image background = CreationArt.AddLayer(frame.transform, JournalArt.BAR_BACKGROUND, BORDER);

		this.fullColor = JournalArt.PROGRESS;
		this.emptyColor = Color.Lerp(JournalArt.BAR_BACKGROUND, Color.white, 0.1f);

		for(int i=0; i < BLOCKS; i++){
			this.backgrounds[i] = JournalArt.CreateBlock(background.transform, "Block", this.emptyColor, BORDER + i * (BLOCK_WIDTH + BLOCK_SPACING), BORDER, BLOCK_WIDTH, HEIGHT - 4f*BORDER);
			this.fills[i] = CreateFill(this.backgrounds[i].transform);
		}

		this.text = JournalArt.CreateText(this.transform, "Percentage", barWidth + TEXT_SPACING, 0f, width - barWidth - TEXT_SPACING, HEIGHT, TEXT_SIZE, JournalArt.VALUE, TextAlignmentOptions.Right);
		Clear();
	}

	// Grows from the left side of its block
	private RectTransform CreateFill(Transform block){
		RectTransform fill = JournalArt.CreateBlock(block, "Fill", this.fullColor, 0f, 0f, 0f, 0f).rectTransform;

		fill.anchorMin = new Vector2(0f, 0f);
		fill.anchorMax = new Vector2(0f, 1f);
		fill.pivot = new Vector2(0f, 0.5f);
		fill.anchoredPosition = Vector2.zero;

		CreateEdge(fill, Color.Lerp(this.fullColor, Color.white, 0.4f), 1f);
		CreateEdge(fill, Color.Lerp(this.fullColor, Color.black, 0.35f), 0f);
		return fill;
	}

	// side: 1 for the top one, 0 for the bottom one
	private static void CreateEdge(RectTransform fill, Color color, float side){
		RectTransform edge = JournalArt.CreateBlock(fill, "Edge", color, 0f, 0f, 0f, 0f).rectTransform;

		edge.anchorMin = new Vector2(0f, side);
		edge.anchorMax = new Vector2(1f, side);
		edge.pivot = new Vector2(0.5f, side);
		edge.anchoredPosition = Vector2.zero;
		edge.sizeDelta = new Vector2(0f, EDGE);
	}
}
