using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.EventSystems;

public abstract class Menu : MonoBehaviour{
	[Header("Management References")]
	[SerializeField]
	protected MenuManager manager;
	[SerializeField]
	protected GameObject mainObject;
	[SerializeField]
	[Tooltip("Codename of the stage shown behind this menu (see STAGE_LIST). Empty for none")]
	protected string stage = "";
	
	public virtual void Disable(){
		DeselectClickedButton();
		this.mainObject.SetActive(false);
	}

	public virtual void Enable(){
		this.mainObject.SetActive(true);
	}

	// Only hides the menu, without the clean-up of Disable(). MenuManager hides every menu when the scene starts, so a menu left
	// visible in the scene (to edit it) can't show up without its Enable(), which fills its values
	public void Hide(){
		if(this.mainObject != null)
			this.mainObject.SetActive(false);
	}

	public virtual string GetStage(){return this.stage;}

	public void RequestMenuChange(MenuID id){this.manager.ChangeMenu(id);}

	protected void DeselectClickedButton(){
		EventSystem.current.SetSelectedGameObject(null);
	}
}