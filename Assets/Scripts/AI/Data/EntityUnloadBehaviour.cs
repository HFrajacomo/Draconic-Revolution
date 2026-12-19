/*
What happens to an entity when its chunk leaves every player's render distance ("onUnload" of an EntityDefinition)
	SAVE: it's saved with the chunk and comes back when the chunk is loaded again
	DESPAWN: it's deleted instead, so it never takes disk space after its chunk is released. It's still saved when the world closes
*/
public enum EntityUnloadBehaviour : byte{
	SAVE,
	DESPAWN
}
