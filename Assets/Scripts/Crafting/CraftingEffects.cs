/*
Client only. What is seen and heard while the local player crafts: the Crafting animation of its third-person model and a sound in loop,
and another sound when the whole order is done (see Game Details/Crafting.md)
	Other players get the animation from the states the Animator enters (SENDANIMATIONLAYER) and the sounds from ENTITYSFX, like the ones
	created by animation events
*/
public class CraftingEffects{
	private static readonly string PROGRESS_SOUND = "crafting_in_progress"; // SFX_3D_LOOP
	private static readonly string DONE_SOUND = "crafting_done"; // SFX_3D

	private readonly ChunkLoader cl;
	private bool playing = false;


	public CraftingEffects(ChunkLoader cl){
		this.cl = cl;

		cl.audioManager.PreloadSFX(PROGRESS_SOUND);
		cl.audioManager.PreloadSFX(DONE_SOUND);
	}

	// An order started
	public void Start(){
		if(this.playing)
			return;

		this.playing = true;
		this.cl.playerActionController.SetCrafting(true);
		this.cl.sfx.LoadEntitySFX(PROGRESS_SOUND, GetPlayer());
		Send(EntityEffectOperation.CREATE, PROGRESS_SOUND);
	}

	// The order is over. done: all of it was crafted, instead of being stopped
	public void Stop(bool done){
		if(!this.playing)
			return;

		this.playing = false;

		// The session is ending, and the page was hidden with everything else
		if(this.cl == null || this.cl.client == null || this.cl.sfx == null)
			return;

		if(this.cl.playerActionController != null)
			this.cl.playerActionController.SetCrafting(false);

		this.cl.sfx.RemoveEntitySFX(GetPlayer(), PROGRESS_SOUND);
		Send(EntityEffectOperation.DESTROY, PROGRESS_SOUND);

		if(!done)
			return;

		this.cl.sfx.LoadEntitySFX(DONE_SOUND, GetPlayer());
		Send(EntityEffectOperation.CREATE, DONE_SOUND);
	}

	private EntityID GetPlayer(){return new EntityID(EntityType.PLAYER, Configurations.accountID);}

	private void Send(EntityEffectOperation operation, string sound){
		NetMessage message = new NetMessage(NetCode.ENTITYSFX);

		message.EntitySFX(operation, new EntitySFXData(sound, AudioLoader.IsLoop(sound), false, (BoneAnchorType)0, 0f, 0f, 0f));
		this.cl.client.Send(message);
	}
}
