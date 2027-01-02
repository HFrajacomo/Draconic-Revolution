/*
What an action is shown as in its tooltip (ItemTooltip), set by the onTooltip behaviour of the action (EntityActionBehaviour.OnTooltip)
	It decides the type line and its colour, under the name
*/
public enum ActionTooltipType : byte {
	PLACE, // Places a block (EA_PlaceBlockBehaviour)
	NORMAL_ATTACK, // The basic attack of the equipped weapons (EA_EquipmentBehaviour): also lists its damage
	SKILL, // From an ACTIVE node of a skill tree (EA_SkillBehaviour)
	THROW // Throws its item (EA_ThrowItemBehaviour): also lists its damage and range
}
