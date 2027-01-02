using UnityEngine;

/*
Client only. One of the three screens of character creation: Appearance (CharacterCreationMenu), Skills (CharacterCreationStatusMenu) and Religion
(CharacterCreationReligionMenu). See Game Details/Character_Creation.md
	A step keeps what the player chose and shows it on its pages. This class has what they share: building the pages, and going from step to step
	Pages are built in code, dressed by the player's UI theme, when the step is first opened and again if the theme or the language changed since
	Whatever changes calls Changed or MarkDirty, and the pages are written again once, at the end of that frame. Nothing is written while nothing changes
*/
public abstract class CharacterCreationStep : Menu{
	[Header("Character Creation")]
	[SerializeField]
	[Tooltip("The three steps, in their order: Appearance, Skills and Religion. The same in all of them")]
	protected CharacterCreationStep[] steps;

	protected CreationShell shell;
	private string builtLook;
	private bool dirty = false;


	// Text key of its tab
	public abstract string GetTitleKey();
	public abstract MenuID GetMenuID();
	// What the player still has to do here, in their language. null if the step is finished
	public abstract string GetMissing();
	// Forgets every choice. Not named Reset, which Unity calls by itself in the Editor
	public abstract void ResetStep();
	// Gives the choices to CharacterCreationData. Called whenever the player leaves the step, finished or not
	protected abstract void Save();

	protected abstract bool HasOpenBook();
	// Builds the pages, in this.shell
	protected abstract void Build();
	// Writes the choices on the pages
	protected abstract void Refresh();
	// Where on the pages the missing thing is
	protected abstract RectTransform GetMissingArea();
	// Next, on a finished step
	protected virtual void Finish(){Open(GetIndex() + 1);}
	protected virtual string GetNextKey(){return "common.next";}


	public override void Enable(){
		string look = UITheme.GetCurrent() + "/" + Localization.CurrentCode();

		base.Enable();

		if(this.shell == null || this.builtLook != look){
			if(this.shell != null){
				this.shell.gameObject.SetActive(false);
				Destroy(this.shell.gameObject);
			}

			this.builtLook = look;
			this.shell = CreationShell.Create(this.mainObject.transform, this, HasOpenBook(), GetNextKey());
			Build();
		}

		this.shell.HideMessage();
		RefreshNow();
	}

	void LateUpdate(){
		if(this.dirty && this.shell != null && this.mainObject.activeSelf)
			RefreshNow();
	}

	// Something the pages show is different
	public void MarkDirty(){
		this.dirty = true;
	}

	// The player chose something
	public void Changed(){
		this.shell.HideMessage();
		MarkDirty();
	}

	public int GetStepCount(){return this.steps.Length;}
	public CharacterCreationStep GetStep(int index){return this.steps[index];}

	// The step of a class, for what one step changes in another. null if this menu's list doesn't have it
	protected T FindStep<T>() where T : CharacterCreationStep{
		foreach(CharacterCreationStep step in this.steps){
			if(step is T)
				return (T)step;
		}

		return null;
	}

	// Opens a step, from its tab. If one before it isn't finished, opens that one instead and says what is missing
	public void GoTo(int index){
		DeselectClickedButton();

		if(!OpenUnfinished(index))
			Open(index);
	}

	public void Next(){
		DeselectClickedButton();

		if(!OpenUnfinished(GetIndex() + 1))
			Finish();
	}

	public virtual void Back(){
		DeselectClickedButton();
		Open(GetIndex() - 1);
	}

	// Opens the first unfinished step before the given one. False if there is none
	private bool OpenUnfinished(int end){
		for(int i=0; i < end; i++){
			if(this.steps[i].GetMissing() == null)
				continue;

			Open(i);
			this.steps[i].ShowMissing();
			return true;
		}

		return false;
	}

	private void Open(int index){
		if(this.steps[index] == this)
			return;

		Save();
		RequestMenuChange(this.steps[index].GetMenuID());
	}

	protected virtual void ShowMissing(){
		RefreshNow();
		this.shell.ShowMessage(GetMissing());
		this.shell.Flash(GetMissingArea());
	}

	private int GetIndex(){
		return System.Array.IndexOf(this.steps, this);
	}

	private void RefreshNow(){
		this.dirty = false;
		this.shell.RefreshTabs();
		Refresh();
	}
}
