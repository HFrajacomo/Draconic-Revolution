/*
What happens to an entity when its chunk leaves every player's render distance ("onUnload" of an EntityDefinition)
	SAVE: it's saved with the chunk and comes back when the chunk is loaded again
	DESPAWN: it's deleted instead, so it never takes disk space after its chunk is released. It's still saved when the world closes
		and when a player leaves the world (the chunks around it are kept for when it comes back): only walking away deletes it
*/
public enum EntityUnloadBehaviour : byte{
	SAVE,
	DESPAWN
}
