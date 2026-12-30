// What is drawn of a chunk (see ChunkVisibility)
public enum ChunkSight : byte{
	SHOWN,
	SHADOW_ONLY, // Can't be seen, but still blocks the light of the sun or the moon
	HIDDEN
}
