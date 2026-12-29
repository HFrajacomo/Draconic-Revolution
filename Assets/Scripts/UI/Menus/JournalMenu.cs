using UnityEngine;
using UnityEngine.Events;
using TMPro;

/*
Client only. A menu without a stage, drawn as the journal over the theme's backdrop: Options, Multiplayer and the menus of worlds (WorldMenu).
It's one page of the closed journal, or the two of the open book.
See Game Details/Journal_Menus.md
	The scene only has its empty Canvas. The page is built in code when the menu opens, and again if the UI theme or the language changed since
*/
public abstract class JournalMenu : Menu{
	protected static readonly float LABEL_SIZE = 28f;
	protected static readonly float TEXT_SIZE = 32f;
	protected static readonly float FIELD_SIZE = 40f;
	protected static readonly float FIELD_HEIGHT = 60f;
	protected static readonly float LABEL_SPACE = 34f; // From the top of a field's name to the field

	protected JournalShell shell; // null until it's built
	private string builtLook = ""; // Theme and language it was built with


	// Text key of the title. null for a menu whose tabs already say it
	protected abstract string GetTitleKey();
	// Adds what the menu has to its left page, under the title, and its buttons to this.shell. The right page comes from this.shell too
	protected abstract void Build(RectTransform page);
	// Writes on the page what changes from one opening to the next
	protected abstract void Refresh();
	protected virtual bool HasOpenBook(){return false;}
	// Shows what is behind the menu, only tinted
	protected virtual bool IsSeeThrough(){return false;}
	// Text keys of the tabs over the journal. null for none
	protected virtual string[] GetTabKeys(){return null;}
	// A tab was clicked. this.shell.ShowOpenTab marks it as the open one
	protected virtual void OpenTab(int index){}


	public override void Enable(){
		base.Enable();
		BuildIfNeeded();
		this.shell.HideMessage();
		Refresh();
	}

	// Builds the journal, if it wasn't built yet or if the theme or the language changed since. Returns whether it did, and then it must be refreshed
	protected bool BuildIfNeeded(){
		string look = UITheme.GetCurrent() + "/" + Localization.CurrentCode();
		RectTransform page;

		if(this.shell != null && this.builtLook == look)
			return false;

		if(this.shell != null){
			// Destroyed at the end of the frame, so it's hidden until then
			this.shell.gameObject.SetActive(false);
			Destroy(this.shell.gameObject);
		}

		this.builtLook = look;
		this.shell = JournalShell.Create(this.mainObject.transform, "JournalUI", HasOpenBook(), GetTabKeys(), OpenTab, seeThrough:IsSeeThrough());
		page = this.shell.CreateLeftPage();

		if(GetTitleKey() != null)
			CreationArt.CreateHeader(page, 0f, GetTitleKey());

		Build(page);
		return true;
	}

	// Says what is wrong with a field, blinks a border around it and lets the player type in it again
	protected void ShowProblem(string key, TMP_InputField field){
		DeselectClickedButton();
		this.shell.ShowMessage(Localization.Get(key));
		this.shell.Flash((RectTransform)field.transform);
		field.ActivateInputField();
	}

	// A text of more than one line, which shrinks until it fits
	protected static TextMeshProUGUI CreateParagraph(Transform parent, string name, float y, float height, float size, Color color, TextAlignmentOptions alignment){
		return CreationArt.Wrap(JournalArt.CreateText(parent, name, 0f, y, CreationArt.PAGE_WIDTH, height, size, color, alignment));
	}

	// A field as wide as the page, with its name over it. Enter does the same as the menu's right button
	protected TMP_InputField CreateField(Transform parent, string name, float y, string labelKey, int limit, TMP_InputField.OnValidateInput validate, UnityAction submit){
		return CreateField(parent, name, 0f, y, CreationArt.PAGE_WIDTH, labelKey, limit, validate, submit);
	}

	// A field that shares its row with something else
	protected TMP_InputField CreateField(Transform parent, string name, float x, float y, float width, string labelKey, int limit, TMP_InputField.OnValidateInput validate, UnityAction submit){
		TMP_InputField field;

		CreationArt.CreateLabel(parent, x, y, width, 32f, LABEL_SIZE, labelKey);
		field = JournalArt.CreateInputField(parent, name, x, y + LABEL_SPACE, width, FIELD_HEIGHT, FIELD_SIZE, TextAlignmentOptions.Left, 20f);
		field.characterLimit = limit;
		field.onValidateInput = validate;
		field.onValueChanged.AddListener(_ => this.shell.HideMessage());
		field.onSubmit.AddListener(_ => submit());
		return field;
	}

	// Empties a field when the menu opens. focus: it can be typed in right away
	protected static void ResetField(TMP_InputField field, bool focus){
		field.SetTextWithoutNotify("");

		if(focus)
			field.ActivateInputField();
	}
}