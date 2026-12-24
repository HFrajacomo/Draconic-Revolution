/*
What the SeeHitboxes command shows (sent in HITBOXVIEW)
	OFF: nothing
	CLIENT: the hitbox of every MOB, other player and dropped item, where this client shows them (HitboxDisplay)
	BOTH: CLIENT, plus the same hitboxes where the Server has them (HITBOXES, HitboxViewers)
*/
public enum HitboxViewMode : byte {
	OFF,
	CLIENT,
	BOTH
}
