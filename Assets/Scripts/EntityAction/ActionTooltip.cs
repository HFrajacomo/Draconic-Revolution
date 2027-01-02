using System;

/*
What the tooltip of an action slot shows, filled by the onTooltip behaviour of the action (EntityActionBehaviour.OnTooltip)
	It's filled every frame while the slot is hovered, so it follows equipment, Strength and stack changes, but ItemTooltip only rebuilds
	its text when it changes (Equals). That's why the two names are kept apart: ItemTooltip joins them with " & " only when it rebuilds
*/
public struct ActionTooltip : IEquatable<ActionTooltip> {
	public ActionTooltipType type;
	public string name; // Title of the tooltip
	public string secondName; // Joined to name with " & " (two equipped weapons). null when there's only one name
	public bool hasDamage; // Whether a damage line is shown
	public int damage; // Damage before the target's defenses (DamageResolver.EstimateOffense)
	public bool hasRange; // Whether a range line is shown
	public float range; // Blocks a thrown item goes

	public bool Equals(ActionTooltip other){
		return this.type == other.type && this.name == other.name && this.secondName == other.secondName && this.hasDamage == other.hasDamage && this.damage == other.damage
			&& this.hasRange == other.hasRange && this.range == other.range;
	}
}
