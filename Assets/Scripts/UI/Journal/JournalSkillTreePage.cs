using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. The skill tree of a skill, on both pages of the journal's Skills section. Opened by clicking the skill (PlayerInventoryManager.ShowSkillTree)
	On the left page, the nodes are grouped by the level that gives them. Each level has a marker on a straight line, from the first level down to the last one,
	which scrolls, and its nodes are side by side next to it. The line is also a bar: it's filled up to the player's level and EXP
	On the right page is the node the cursor was last over, with its name
	Circles are PASSIVE nodes and squares are ACTIVE ones. Clicking an ACTIVE node the player has puts its action on the cursor, to be put in the action
	hotbar, which is under the book when the tree has any of them (HasActiveNodes)
	It's the same for every skill, whose tree comes from SkillTreeLoader
*/
public class JournalSkillTreePage{
	// Left page
	private static readonly float BACK_WIDTH = 150f;
	private static readonly float BACK_HEIGHT = 52f;
	private static readonly float LEVEL_Y = 62f;
	private static readonly float LEVEL_WIDTH = 150f;
	private static readonly float EXP_WIDTH = 220f;
	private static readonly float LEVEL_HEIGHT = 34f;
	private static readonly float BAR_HEIGHT = 20f;
	private static readonly float LIST_Y = 108f;
	private static readonly float LIST_HEIGHT = 586f;
	private static readonly float LIST_WIDTH = 664f; // The scroll bar is at its right

	// Group of a level: its marker on the line, its title and its nodes
	private static readonly float MARKER_X = 10f;
	private static readonly float MARKER_SIZE = 44f;
	private static readonly float TITLE_HEIGHT = 34f;
	private static readonly int NODES_PER_ROW = 5;
	private static readonly float NODES_X = 84f;
	private static readonly float NODE_WIDTH = 108f; // With the space between two of them
	private static readonly float NODE_HEIGHT = 98f;
	private static readonly float NODE_SIZE = 88f; // 44x44 pixels at 2x
	private static readonly float HIGHLIGHT_BORDER = 5f; // Around the selected node
	private static readonly float ICON_INSET = 12f; // Leaves 64 units for the 32x32 icon
	private static readonly float LINE_WIDTH = 16f;
	private static readonly float LINE_BORDER = 4f;
	private static readonly float NOT_REACHED_ALPHA = 0.45f; // Of the icon

	// Right page
	private static readonly float PICTURE_Y = 72f;
	private static readonly float PICTURE_SCALE = 2f; // From the nodes of the left page
	private static readonly float FACTS_X = 200f;
	private static readonly float DESCRIPTION_Y = 276f;
	private static readonly float DESCRIPTION_HEIGHT = 160f;
	private static readonly float EXP_Y = 444f;
	private static readonly float HINT_Y = 504f;
	private static readonly float HINT_HEIGHT = 130f;

	private readonly PlayerInventoryManager manager;
	private readonly SkillType skill;
	private readonly SkillNode[] nodes;
	private readonly LevelGroup[] groups;

	// Left page
	private readonly TextMeshProUGUI level;
	private readonly TextMeshProUGUI exp;
	private readonly RectTransform bar;
	private readonly RectTransform content;
	private readonly RectTransform line; // The filled part of the line that connects the levels
	private readonly JournalSkillNodeButton[] buttons; // One per node

	// Right page
	private readonly TextMeshProUGUI title;
	private readonly NodePicture picture;
	private readonly TextMeshProUGUI type;
	private readonly TextMeshProUGUI requirement;
	private readonly TextMeshProUGUI status;
	private readonly TextMeshProUGUI description;
	private readonly GameObject blockExp;
	private readonly TextMeshProUGUI blockExpValue;
	private readonly TextMeshProUGUI hint;

	private int selected = -1;
	private int shownLevel = 0; // 0 until the sheet arrives
	private int shownExp = -1;


	public JournalSkillTreePage(PlayerInventoryManager manager, SkillType skill, RectTransform left, RectTransform right){
		RectTransform area, facts;
		float width = JournalUI.PAGE_WIDTH - FACTS_X;
		float barX = LEVEL_WIDTH;

		this.manager = manager;
		this.skill = skill;
		this.nodes = SkillTreeLoader.GetTree(skill);
		this.groups = GroupByLevel(this.nodes);

		// Left page. Long names get smaller instead of going under the button
		JournalArt.Place(JournalUI.CreateHeader(left, 0f, SkillUI.GetName(skill)).rectTransform, 0f, 0f, JournalUI.PAGE_WIDTH - BACK_WIDTH - 12f, 56f);
		JournalArt.CreateButton(left, "Back", Localization.Get("common.back"), JournalUI.PAGE_WIDTH - BACK_WIDTH, 2f, BACK_WIDTH, BACK_HEIGHT, () => manager.ShowSection(JournalSection.SKILLS));

		this.level = JournalArt.CreateText(left, "Level", 0f, LEVEL_Y, LEVEL_WIDTH - 10f, LEVEL_HEIGHT, 30f, JournalArt.LABEL, TextAlignmentOptions.Left);
		this.bar = JournalArt.CreateBar(left, barX, LEVEL_Y + (LEVEL_HEIGHT - BAR_HEIGHT) / 2f, JournalUI.PAGE_WIDTH - barX - EXP_WIDTH, BAR_HEIGHT, JournalArt.PROGRESS, Color.Lerp(JournalArt.PROGRESS, Color.white, 0.4f));
		this.exp = JournalArt.CreateText(left, "Exp", JournalUI.PAGE_WIDTH - EXP_WIDTH + 10f, LEVEL_Y, EXP_WIDTH - 10f, LEVEL_HEIGHT, 28f, JournalArt.INK, TextAlignmentOptions.Right);

		area = JournalArt.CreateRect(left, "Nodes", 0f, LIST_Y, JournalUI.PAGE_WIDTH, LIST_HEIGHT);
		this.content = JournalArt.CreateRect(area, "Content", 0f, 0f, LIST_WIDTH, GetListHeight());
		this.line = CreateLine();
		this.buttons = new JournalSkillNodeButton[this.nodes.Length];

		foreach(LevelGroup group in this.groups)
			CreateGroup(group);

		if(this.content.sizeDelta.y > LIST_HEIGHT)
			CreationArt.AddScroll(area, this.content, JournalUI.PAGE_WIDTH, LIST_HEIGHT);

		// Right page
		this.title = JournalUI.CreateHeader(right, 0f, "");
		this.picture = new NodePicture(right, 0f, PICTURE_Y, PICTURE_SCALE);
		facts = JournalArt.CreateRect(right, "Facts", FACTS_X, PICTURE_Y, width, NODE_SIZE * PICTURE_SCALE);
		this.type = JournalArt.CreateText(facts, "Type", 0f, 20f, width, 44f, 38f, JournalArt.INK, TextAlignmentOptions.Left);
		this.requirement = JournalArt.CreateText(facts, "Requirement", 0f, 68f, width, 38f, 32f, JournalArt.LABEL, TextAlignmentOptions.Left);
		this.status = JournalArt.CreateText(facts, "Status", 0f, 108f, width, 38f, 32f, JournalArt.INK, TextAlignmentOptions.Left);
		CreationArt.CreateLine(right, 0f, PICTURE_Y + NODE_SIZE * PICTURE_SCALE + 12f, JournalUI.PAGE_WIDTH);
		this.description = CreationArt.Wrap(JournalArt.CreateText(right, "Description", 0f, DESCRIPTION_Y, JournalUI.PAGE_WIDTH, DESCRIPTION_HEIGHT, 34f, JournalArt.INK, TextAlignmentOptions.TopLeft));

		this.blockExp = JournalArt.CreateRect(right, "BlockExp", 0f, EXP_Y, JournalUI.PAGE_WIDTH, 40f).gameObject;
		CreationArt.CreateLabel(this.blockExp.transform, 0f, 0f, JournalUI.PAGE_WIDTH - 130f, 40f, 32f, "skill_tree.block_exp");
		this.blockExpValue = JournalArt.CreateText(this.blockExp.transform, "Value", JournalUI.PAGE_WIDTH - 120f, 0f, 120f, 40f, 32f, JournalArt.VALUE, TextAlignmentOptions.Right);
		this.hint = CreationArt.Wrap(JournalArt.CreateText(right, "Hint", 0f, HINT_Y, JournalUI.PAGE_WIDTH, HINT_HEIGHT, 28f, JournalArt.LABEL, TextAlignmentOptions.TopLeft));
	}

	public SkillType GetSkill(){return this.skill;}

	// Whether the player needs the action hotbar while the tree is open
	public bool HasActiveNodes(){
		foreach(SkillNode node in this.nodes){
			if(node.nodeType == SkillNodeType.ACTIVE)
				return true;
		}

		return false;
	}

	// The tree was opened: shows the next level that gives the player something, or the last one if it has them all, and its first node
	public void Open(){
		LevelGroup next;
		float y;

		Refresh();
		next = this.groups[Mathf.Min(CountReachedGroups(), this.groups.Length - 1)];
		y = next.y - (LIST_HEIGHT - next.GetHeight()) / 2f;
		this.content.anchoredPosition = new Vector2(0f, Mathf.Clamp(y, 0f, Mathf.Max(0f, this.content.sizeDelta.y - LIST_HEIGHT)));
		Select(next.first);
	}

	public void Refresh(){
		CharacterSheet sheet = this.manager.cl.playerSheetController.GetSheet();
		SkillExp current = sheet == null ? null : sheet.GetSkill(this.skill);
		bool changedLevel;

		if(current == null || (current.GetLevel() == this.shownLevel && current.GetCurrentExp() == this.shownExp))
			return;

		changedLevel = current.GetLevel() != this.shownLevel;
		this.shownLevel = current.GetLevel();
		this.shownExp = current.GetCurrentExp();

		this.level.text = Localization.Format("journal.skills.level", this.shownLevel);
		this.exp.text = current.IsMaxLevel() ? Localization.Get("journal.skills.max_level") : $"{Localization.Get("journal.skills.exp")} {this.shownExp} / {current.GetFinalExp()}";
		this.bar.anchorMax = new Vector2(current.GetProgress(), 1f);
		this.line.sizeDelta = new Vector2(this.line.sizeDelta.x, GetLineLength(current));

		if(!changedLevel)
			return;

		for(int i=0; i < this.buttons.Length; i++)
			this.buttons[i].SetState(GetState(i));

		foreach(LevelGroup group in this.groups)
			group.SetState(GetState(group.first));

		if(this.selected >= 0)
			ShowNode(this.selected);
	}

	// How many nodes the player has. They're the first ones, since nodes are in the order of their levels
	private int CountReached(){
		int count = 0;

		while(count < this.nodes.Length && this.nodes[count].IsReached(this.shownLevel))
			count++;

		return count;
	}

	// How many of the levels that give something the player has
	private int CountReachedGroups(){
		int count = 0;

		while(count < this.groups.Length && this.groups[count].level <= this.shownLevel)
			count++;

		return count;
	}

	// Every node of the next level is a next one
	private NodeState GetState(int index){
		int reached = CountReached();

		if(index < reached)
			return NodeState.REACHED;

		return this.nodes[index].level == this.nodes[reached].level ? NodeState.NEXT : NodeState.LOCKED;
	}

	// From the first marker to the last one the player has, and then as much of the way to the next one as it has of its levels
	// That way is only what shows between both markers, so that a bit of EXP isn't hidden under them
	private float GetLineLength(SkillExp current){
		int reached = CountReachedGroups();
		LevelGroup last, next;
		float progress;

		if(reached == 0)
			return 0f;

		last = this.groups[reached - 1];

		if(reached == this.groups.Length)
			return last.y;

		next = this.groups[reached];
		progress = (current.GetLevel() + current.GetProgress() - last.level) / (next.level - last.level);
		return last.y + MARKER_SIZE / 2f + progress * (next.y - last.y - MARKER_SIZE);
	}

	private void Select(int index){
		if(this.selected == index)
			return;

		if(this.selected >= 0)
			this.buttons[this.selected].SetSelected(false);

		this.selected = index;
		this.buttons[index].SetSelected(true);
		ShowNode(index);
	}

	// Writes the right page
	private void ShowNode(int index){
		SkillNode node = this.nodes[index];
		NodeState state = GetState(index);
		bool active = node.nodeType == SkillNodeType.ACTIVE;

		this.title.text = SkillUI.GetNodeName(node);
		this.picture.SetNode(node);
		this.picture.SetState(state);
		this.type.text = Localization.Get(active ? "skill_tree.active" : "skill_tree.passive");
		this.requirement.text = Localization.Format("skill_tree.requires", node.level);
		this.status.text = Localization.Get(state == NodeState.REACHED ? "skill_tree.unlocked" : "skill_tree.locked");
		this.status.color = state == NodeState.REACHED ? JournalArt.BONUS : JournalArt.VALUE;
		this.description.text = SkillUI.GetNodeDescription(node);
		this.blockExp.SetActive(node.exp > 0);
		this.blockExpValue.text = node.exp.ToString();
		this.hint.text = active && state == NodeState.REACHED ? Localization.Get("skill_tree.hold_hint") : "";
	}

	private void ClickNode(int index){
		SkillNode node = this.nodes[index];

		if(node.nodeType == SkillNodeType.ACTIVE && node.IsReached(this.shownLevel))
			this.manager.HoldSkillAction(node);
	}

	// Nodes with the same level follow each other, since a tree is in the order of its levels (SkillTreeLoader)
	private static LevelGroup[] GroupByLevel(SkillNode[] nodes){
		List<LevelGroup> groups = new List<LevelGroup>();
		LevelGroup group = null;
		float y = 0f;

		for(int i=0; i < nodes.Length; i++){
			if(group == null || nodes[i].level != group.level){
				if(group != null)
					y += group.GetHeight();

				group = new LevelGroup(nodes[i].level, i, y);
				groups.Add(group);
			}

			group.count++;
		}

		return groups.ToArray();
	}

	private float GetListHeight(){
		LevelGroup last = this.groups[this.groups.Length - 1];

		return last.y + last.GetHeight();
	}

	// A frame behind the markers, from the middle of the first one to the middle of the last one. Returns its filled part
	private RectTransform CreateLine(){
		float length = this.groups[this.groups.Length - 1].y;
		float inside = LINE_WIDTH - 2f * LINE_BORDER;
		Image frame = JournalArt.CreateBlock(this.content, "Line", JournalArt.BAR_FRAME, MARKER_X + (MARKER_SIZE - LINE_WIDTH) / 2f, MARKER_SIZE / 2f, LINE_WIDTH, length);

		JournalArt.CreateBlock(frame.transform, "Background", JournalArt.BAR_BACKGROUND, LINE_BORDER, 0f, inside, length);
		return JournalArt.CreateBlock(frame.transform, "Fill", JournalArt.PROGRESS, LINE_BORDER, 0f, inside, 0f).rectTransform;
	}

	private void CreateGroup(LevelGroup group){
		Image marker = JournalArt.CreateBlock(this.content, "Level" + group.level, JournalArt.BAR_FRAME, MARKER_X, group.y, MARKER_SIZE, MARKER_SIZE);
		TextMeshProUGUI number;

		group.marker = JournalArt.CreateBlock(marker.transform, "Fill", JournalArt.BAR_BACKGROUND, LINE_BORDER, LINE_BORDER, MARKER_SIZE - 2f * LINE_BORDER, MARKER_SIZE - 2f * LINE_BORDER);
		group.title = JournalArt.CreateText(this.content, "Title" + group.level, NODES_X, group.y, LIST_WIDTH - NODES_X - 12f, TITLE_HEIGHT, 30f, JournalArt.INK, TextAlignmentOptions.Left);
		group.title.text = Localization.Format("journal.skills.level", group.level);

		// White with an outline, to be read over the empty and the filled marker of any theme
		number = JournalArt.CreateAmountText(marker.transform, "Number");
		number.alignment = TextAlignmentOptions.Center;
		number.text = group.level.ToString();
		JournalArt.Fill(number.rectTransform);

		for(int i=0; i < group.count; i++)
			this.buttons[group.first + i] = CreateNode(group.first + i, NODES_X + (i % NODES_PER_ROW) * NODE_WIDTH, group.y + TITLE_HEIGHT + (i / NODES_PER_ROW) * NODE_HEIGHT);
	}

	// The highlight is under the picture, so it's seen around it
	private JournalSkillNodeButton CreateNode(int index, float x, float y){
		SkillNode node = this.nodes[index];
		float size = NODE_SIZE + 2f * HIGHLIGHT_BORDER;
		RectTransform rect = JournalArt.CreateRect(this.content, node.id, x, y, size, size);
		Image background = JournalArt.CreateBlock(rect, "Highlight", Color.clear, 0f, 0f, size, size);
		NodePicture nodePicture = new NodePicture(rect, HIGHLIGHT_BORDER, HIGHLIGHT_BORDER, 1f);

		nodePicture.SetNode(node);
		return JournalSkillNodeButton.Create(rect, background, nodePicture, () => Select(index), () => ClickNode(index));
	}


	public enum NodeState : byte {
		REACHED,
		NEXT,
		LOCKED
	}

	// The nodes that a level gives, and what the left page shows of that level
	private class LevelGroup{
		public readonly int level;
		public readonly int first; // Index of its first node
		public readonly float y; // In the list
		public int count = 0;
		public Image marker;
		public TextMeshProUGUI title;


		public LevelGroup(int level, int first, float y){
			this.level = level;
			this.first = first;
			this.y = y;
		}

		public float GetHeight(){
			return TITLE_HEIGHT + ((this.count + NODES_PER_ROW - 1) / NODES_PER_ROW) * NODE_HEIGHT;
		}

		public void SetState(NodeState state){
			this.marker.color = state == NodeState.REACHED ? JournalArt.PROGRESS : JournalArt.BAR_BACKGROUND;
			this.title.color = state == NodeState.LOCKED ? JournalArt.FADED : JournalArt.INK;
		}
	}

	// The circle or square of a node, with its icon. The icon is under the frame, which covers what doesn't fit in a circle
	public class NodePicture{
		private readonly Image back;
		private readonly RawImage icon;
		private readonly Image frame;
		private SkillNodeType type;


		public NodePicture(Transform parent, float x, float y, float scale){
			float size = NODE_SIZE * scale;

			this.back = JournalArt.CreateBlock(parent, "Node", JournalArt.HIGHLIGHT, x, y, size, size);
			this.icon = JournalArt.CreateRect(this.back.transform, "Icon").gameObject.AddComponent<RawImage>();
			this.icon.raycastTarget = false;
			JournalArt.Fill(this.icon.rectTransform, ICON_INSET * scale);
			this.frame = JournalArt.CreateBlock(this.back.transform, "Frame", Color.white, 0f, 0f, size, size);
		}

		public void SetNode(SkillNode node){
			this.type = node.nodeType;
			this.back.sprite = SkillUI.GetNodeBack(this.type);
			this.icon.texture = ItemLoader.GetSprite(ItemLoader.GetID(node.icon));
			SetState(NodeState.LOCKED);
		}

		public void SetState(NodeState state){
			this.frame.sprite = SkillUI.GetNodeFrame(this.type, state == NodeState.REACHED ? "reached" : state == NodeState.NEXT ? "next" : "locked");
			this.icon.color = new Color(1f, 1f, 1f, state == NodeState.REACHED ? 1f : NOT_REACHED_ALPHA);
		}
	}
}
