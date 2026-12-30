/*
Client only. An order being crafted: a recipe, how many times, and the time of the current craft
	Each craft spends its materials and gives its items when its time is over. Dropping the process stops it: the crafts that ended stay,
	and the current one costs nothing. It knows nothing about the UI, so any crafting station can use it
*/
public class CraftingProcess{
	private readonly CraftingInventory inventory;
	private readonly CraftingRecipe recipe;
	private readonly int total;
	private int done = 0;
	private float elapsed = 0f; // Seconds of the current craft


	public CraftingProcess(CraftingInventory inventory, CraftingRecipe recipe, int total){
		this.inventory = inventory;
		this.recipe = recipe;
		this.total = total;
	}

	// Returns true when it's over: result is DONE if every craft was done, or what stopped it
	public bool Advance(float seconds, out CraftingResult result){
		result = CraftingResult.DONE;
		this.elapsed += seconds;

		while(this.elapsed >= this.recipe.craftingTime){
			result = this.inventory.Craft(this.recipe);

			if(result != CraftingResult.DONE)
				return true;

			this.elapsed -= this.recipe.craftingTime;
			this.done++;

			if(this.done >= this.total)
				return true;
		}

		return false;
	}

	public int GetTotal(){return this.total;}
	public int GetDone(){return this.done;}

	// Of the current craft, from 0 to 1
	public float GetProgress(){return this.elapsed / this.recipe.craftingTime;}

	// Of the whole order
	public float GetSecondsLeft(){return (this.total - this.done) * this.recipe.craftingTime - this.elapsed;}
}
