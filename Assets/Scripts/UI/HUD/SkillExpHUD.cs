using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. Shows the EXP the player earns (SKILLEXP), in the top right corner of the screen: the icon of the skill, its level, the bar towards the next one
and the EXP earned, which adds up while the panel is visible
	Every skill has its own panel and its own time, one below the other. It stays for SHOW_SECONDS after the last gain, then fades out over FADE_SECONDS
	Built in code by Create (no scene objects), in the Canvas that holds the hotbars, so it's shown and hidden with the rest of the HUD
	A panel is built the first time its skill gains EXP, with the UI theme and the language of that moment. RefreshTheme makes them be built again
	It costs nothing while there are no panels: its Canvas is off and the component disables itself
*/
public class SkillExpHUD : MonoBehaviour{
	private static readonly float SHOW_SECONDS = 3f;
	private static readonly float FADE_SECONDS = 1f;
	private static readonly float SLIDE_SECONDS = 0.3f; // The bar moving to its new place

	// Sizes in reference pixels (the Canvas scales from 1920x1080)
	private static readonly float SCREEN_MARGIN = 16f;
	private static readonly float SPACING = 8f; // Between panels
	private static readonly float WIDTH = 340f;
	private static readonly float HEIGHT = 96f;
	private static readonly float PADDING = 16f;
	private static readonly float CONTENT_X = 92f; // Right of the icon
	private static readonly float LEVEL_WIDTH = 128f;
	private static readonly float TEXT_HEIGHT = 34f;
	private static readonly float FONT_SIZE = 30f;
	private static readonly float BAR_HEIGHT = 20f;

	private RectTransform rect;
	private Canvas canvas;
	private Dictionary<SkillType, Panel> panels = new Dictionary<SkillType, Panel>();
	private List<Panel> visible = new List<Panel>(); // From top to bottom


	// Called while the HUD is still inactive, so the Canvas is found through the parents (Graphic.canvas needs an active object)
	public static SkillExpHUD Create(PlayerHotbarHandler hotbar){
		Canvas[] canvases = hotbar.hotbarImage.GetComponentsInParent<Canvas>(true);
		GameObject root = new GameObject("SkillExpHUD", typeof(RectTransform));
		SkillExpHUD hud = root.AddComponent<SkillExpHUD>();

		hud.rect = (RectTransform)root.transform;
		hud.rect.SetParent(canvases[canvases.Length - 1].transform, false);
		hud.rect.anchorMin = Vector2.one;
		hud.rect.anchorMax = Vector2.one;
		hud.rect.pivot = Vector2.one;
		hud.rect.sizeDelta = new Vector2(WIDTH, HEIGHT);
		hud.rect.anchoredPosition = new Vector2(-SCREEN_MARGIN, -SCREEN_MARGIN);

		// Its own Canvas: only the panels are rebuilt when they change
		hud.canvas = root.AddComponent<Canvas>();
		hud.canvas.enabled = false;
		hud.enabled = false;
		return hud;
	}

	// The player went from an amount of EXP to another one. Shows nothing if it didn't earn any
	public void Show(SkillType skill, SkillExp before, SkillExp now){
		int gained = now.GetTotalExp() - before.GetTotalExp();
		Panel panel;

		if(gained <= 0)
			return;

		if(!this.panels.TryGetValue(skill, out panel)){
			panel = new Panel(this.rect, skill);
			this.panels.Add(skill, panel);
		}

		if(!this.visible.Contains(panel)){
			this.visible.Add(panel);
			panel.Open(before);
			PlacePanels();
		}

		panel.Gain(gained, now);
		this.canvas.enabled = true;
		this.enabled = true;
	}

	// The UI theme or the language changed inside a world (GameSettingsApplier)
	public void RefreshTheme(){
		foreach(Panel panel in this.panels.Values)
			Destroy(panel.root);

		this.panels.Clear();
		this.visible.Clear();
		TurnOff();
	}

	void Update(){
		bool removed = false;

		for(int i=this.visible.Count-1; i >= 0; i--){
			if(this.visible[i].Tick())
				continue;

			this.visible[i].root.SetActive(false);
			this.visible.RemoveAt(i);
			removed = true;
		}

		if(this.visible.Count == 0)
			TurnOff();
		else if(removed)
			PlacePanels();
	}

	private void PlacePanels(){
		for(int i=0; i < this.visible.Count; i++)
			JournalArt.Place((RectTransform)this.visible[i].root.transform, 0f, i * (HEIGHT + SPACING), WIDTH, HEIGHT);
	}

	private void TurnOff(){
		this.canvas.enabled = false;
		this.enabled = false;
	}


	private class Panel{
		public readonly GameObject root;

		private readonly CanvasGroup group;
		private readonly TextMeshProUGUI level;
		private readonly TextMeshProUGUI amount;
		private readonly RectTransform fill;

		private int earned; // Since the panel showed up
		private float fadeAt;

		// Where the bar is and where it's going: the level plus the progress towards the next one, so level ups fill the bar and start it over
		private float shown;
		private float target;
		private float speed;
		private int shownLevel = -1;


		public Panel(RectTransform parent, SkillType skill){
			Image background = JournalArt.CreatePicture(parent, skill.ToString(), JournalArt.TOOLTIP, 0f, 0f, WIDTH, HEIGHT);
			Image icon = JournalArt.CreateBlock(background.transform, "Icon", Color.white, PADDING, PADDING, JournalArt.ICON_SIZE, JournalArt.ICON_SIZE);
			float contentWidth = WIDTH - PADDING - CONTENT_X;

			JournalArt.Stretch(background);
			icon.sprite = SkillUI.GetIcon(skill);

			this.root = background.gameObject;
			this.group = this.root.AddComponent<CanvasGroup>();
			this.group.interactable = false;
			this.group.blocksRaycasts = false;

			this.level = JournalArt.CreateText(this.root.transform, "Level", CONTENT_X, PADDING, LEVEL_WIDTH, TEXT_HEIGHT, FONT_SIZE, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Left);
			this.amount = JournalArt.CreateText(this.root.transform, "Amount", CONTENT_X + LEVEL_WIDTH, PADDING, contentWidth - LEVEL_WIDTH, TEXT_HEIGHT, FONT_SIZE, JournalArt.LIGHT_TEXT, TextAlignmentOptions.Right);
			this.fill = JournalArt.CreateBar(this.root.transform, CONTENT_X, HEIGHT - PADDING - BAR_HEIGHT, contentWidth, BAR_HEIGHT, JournalArt.PROGRESS, Color.Lerp(JournalArt.PROGRESS, Color.white, 0.4f));
		}

		// Shows up with nothing earned yet
		public void Open(SkillExp exp){
			this.earned = 0;
			this.shown = GetPosition(exp);
			this.root.SetActive(true);
			DrawBar();
		}

		public void Gain(int gained, SkillExp exp){
			this.earned += gained;
			this.amount.text = "+" + this.earned;
			this.target = GetPosition(exp);
			this.speed = (this.target - this.shown) / SLIDE_SECONDS;
			this.fadeAt = Time.time + SHOW_SECONDS;
			this.group.alpha = 1f;
		}

		// Returns false once it has faded out
		public bool Tick(){
			if(this.shown != this.target){
				this.shown = Mathf.MoveTowards(this.shown, this.target, this.speed * Time.deltaTime);
				DrawBar();
			}

			if(Time.time < this.fadeAt)
				return true;

			this.group.alpha = 1f - (Time.time - this.fadeAt) / FADE_SECONDS;
			return this.group.alpha > 0f;
		}

		private void DrawBar(){
			int level = Mathf.Min((int)this.shown, SkillExp.MAX_LEVEL);

			this.fill.anchorMax = new Vector2(level >= SkillExp.MAX_LEVEL ? 1f : this.shown - level, 1f);

			if(level != this.shownLevel){
				this.shownLevel = level;
				this.level.text = Localization.Format("journal.skills.level", level);
			}
		}

		// The progress never rounds up to the next level
		private static float GetPosition(SkillExp exp){
			return exp.IsMaxLevel() ? SkillExp.MAX_LEVEL : exp.GetLevel() + Mathf.Min(exp.GetProgress(), 0.999f);
		}
	}
}
