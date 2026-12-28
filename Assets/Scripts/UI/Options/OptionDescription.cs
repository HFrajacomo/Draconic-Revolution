using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. The box of Options that explains the setting under the cursor: its name and value, what it does, and four bars with what that value uses of
the graphics card, the processor and their memories (OptionUsage)
*/
public class OptionDescription : MonoBehaviour{
	public static readonly float HEIGHT = 240f;

	private static readonly float MARGIN = 20f;
	private static readonly float TITLE_Y = 12f;
	private static readonly float TEXT_Y = 52f;
	private static readonly float TEXT_SIZE = 28f;
	private static readonly float BARS_Y = 162f;
	private static readonly float BAR_STEP = 34f;
	private static readonly float BAR_NAME_WIDTH = 90f;
	private static readonly Vector2 BLOCK_SIZE = new Vector2(46f, 20f);
	private static readonly float BLOCK_SPACING = 4f;
	private static readonly string[] BAR_KEYS = new string[]{"options.usage.gpu", "options.usage.cpu", "options.usage.vram", "options.usage.ram"};

	private TextMeshProUGUI title;
	private TextMeshProUGUI text;
	private GameObject bars;
	private float height;
	private Image[,] blocks = new Image[BAR_KEYS.Length, OptionRating.MAX];
	private Color emptyColor;


	// At the bottom of the page. The bars only fit in one of HEIGHT
	public static OptionDescription Create(RectTransform page, float height){
		OptionDescription description = CreationArt.CreateBox(page, "Description", 0f, CreationArt.PAGE_HEIGHT - height, CreationArt.PAGE_WIDTH, height).gameObject.AddComponent<OptionDescription>();

		description.height = height;
		description.Build();
		return description;
	}

	public void Show(OptionRow row){
		OptionRating usage = row.GetUsage();
		string value = row.GetValueText();
		string name = row.GetFullName();
		float bottom = usage == null ? this.height - MARGIN : BARS_Y - 8f;

		this.title.text = value == null ? name : name + ": " + value;
		this.text.text = row.GetDescription();
		JournalArt.Place(this.text.rectTransform, MARGIN, TEXT_Y, CreationArt.PAGE_WIDTH - 2f*MARGIN, bottom - TEXT_Y);
		this.bars.SetActive(usage != null);

		if(usage == null)
			return;

		// In the order of BAR_KEYS
		ShowBar(0, usage.gpu);
		ShowBar(1, usage.cpu);
		ShowBar(2, usage.vram);
		ShowBar(3, usage.ram);
	}

	private void ShowBar(int bar, int rating){
		for(int i=0; i < OptionRating.MAX; i++)
			this.blocks[bar, i].color = i < rating ? JournalArt.PROGRESS : this.emptyColor;
	}

	private void Build(){
		float width = CreationArt.PAGE_WIDTH - 2f*MARGIN;
		RectTransform area;
		Color titleColor;

		ColorUtility.TryParseHtmlString(CreationArt.BOX_NAME_COLOR, out titleColor);
		this.title = JournalArt.CreateText(this.transform, "Name", MARGIN, TITLE_Y, width, 38f, 34f, titleColor, TextAlignmentOptions.Left);
		this.text = CreationArt.Wrap(JournalArt.CreateText(this.transform, "Text", TEXT_SIZE, JournalArt.LIGHT_TEXT, TextAlignmentOptions.TopLeft));

		// Empty blocks are the light text, almost see-through over the box
		this.emptyColor = JournalArt.LIGHT_TEXT;
		this.emptyColor.a = 0.15f;

		area = JournalArt.CreateRect(this.transform, "Usage", MARGIN, BARS_Y, width, 2f*BAR_STEP);
		this.bars = area.gameObject;

		for(int i=0; i < BAR_KEYS.Length; i++)
			CreateBar(area, i, (i % 2) * width / 2f, (i / 2) * BAR_STEP);
	}

	private void CreateBar(RectTransform area, int bar, float x, float y){
		TextMeshProUGUI name = JournalArt.CreateText(area, "Name", x, y, BAR_NAME_WIDTH, BAR_STEP, 28f, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Left);

		name.text = Localization.Get(BAR_KEYS[bar]);

		for(int i=0; i < OptionRating.MAX; i++)
			this.blocks[bar, i] = JournalArt.CreateBlock(area, "Block", this.emptyColor, x + BAR_NAME_WIDTH + i * (BLOCK_SIZE.x + BLOCK_SPACING), y + (BAR_STEP - BLOCK_SIZE.y) / 2f, BLOCK_SIZE.x, BLOCK_SIZE.y);
	}
}
