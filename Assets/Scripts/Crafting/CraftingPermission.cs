using System;

/*
Client only. Asks the Server if it has a recipe before an order starts. It only says no to recipes that were injected into the game, or when the
Client and the Server are different versions (see Game Details/Crafting.md)
	Only one question at a time. The page that asked calls Tick every frame while it waits, and Cancel when it's hidden. Answers to anything else
	are ignored, so a late one never starts an order
*/
public class CraftingPermission{
	private static readonly float TIMEOUT = 5f; // Seconds. Servers older than this question never answer it

	private Action<CraftingAnswer> onAnswer; // null when nothing was asked
	private ushort requestID = 0;
	private float waited = 0f; // Seconds


	public void Ask(Client client, CraftingRecipe recipe, Action<CraftingAnswer> onAnswer){
		NetMessage message = new NetMessage(NetCode.CRAFTREQUEST);

		this.onAnswer = onAnswer;
		this.requestID++;
		this.waited = 0f;

		message.CraftRequest(this.requestID, recipe.GetSignature());
		client.Send(message);
	}

	public void Cancel(){
		this.onAnswer = null;
	}

	public void Tick(float seconds){
		if(!IsWaiting())
			return;

		this.waited += seconds;

		if(this.waited >= TIMEOUT)
			Answer(CraftingAnswer.NO_ANSWER);
	}

	// The Server answered
	public void ApplyAnswer(ushort id, bool allowed){
		if(IsWaiting() && id == this.requestID)
			Answer(allowed ? CraftingAnswer.ALLOWED : CraftingAnswer.DENIED);
	}

	public bool IsWaiting(){return this.onAnswer != null;}
	public float GetSecondsWaited(){return this.waited;}

	private void Answer(CraftingAnswer answer){
		Action<CraftingAnswer> callback = this.onAnswer;

		this.onAnswer = null;
		callback(answer);
	}
}

public enum CraftingAnswer : byte {
	ALLOWED,
	DENIED, // The Server doesn't have the recipe, or has a different one
	NO_ANSWER // It took too long
}
