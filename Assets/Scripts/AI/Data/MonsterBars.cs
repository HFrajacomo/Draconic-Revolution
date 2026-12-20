/*
The current values of a monster's bars, as saved in its MOB record (EntityFileHandler) and restored by MonsterSheet.LoadBars
*/
public struct MonsterBars{
	public ushort health;
	public ushort mana;
	public ushort power;
	public ushort sanity;
	public ushort protection;
	public ushort poise;

	public MonsterBars(ushort health, ushort mana, ushort power, ushort sanity, ushort protection, ushort poise){
		this.health = health;
		this.mana = mana;
		this.power = power;
		this.sanity = sanity;
		this.protection = protection;
		this.poise = poise;
	}
}
