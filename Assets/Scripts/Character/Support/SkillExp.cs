using System;

/*
Level of a skill, and the EXP gained in that level. EXP goes back to 0 at every level up
*/
public class SkillExp{
	public static readonly byte MAX_LEVEL = 100;

	private static int[] levelCap; // EXP that each level takes, from 0 to the next level. The position is the level
	private byte level;
	private int currentExp; // Gained in the current level

	public SkillExp(){
		PopulateRequiredExp();

		this.level = 1;
		this.currentExp = 0;
	}

	public SkillExp(byte level, int currentExp){
		PopulateRequiredExp();

		this.level = level;
		this.currentExp = currentExp;
	}

	// Calculates the EXP that each level takes
	private static void PopulateRequiredExp(){
		if(levelCap != null)
			return;

		int initial = 80;
		int levelAdd = 20;
		float multiplier = .08607f;

		levelCap = new int[MAX_LEVEL];
		levelCap[0] = 0;
		levelCap[1] = initial;

		for(int i=2; i < MAX_LEVEL; i++){
			levelCap[i] = (int)(levelCap[i-1] + levelCap[i-1]*multiplier + levelAdd);
		}
	}

	public byte GetLevel(){return this.level;}
	public int GetCurrentExp(){return this.currentExp;}
	public bool IsMaxLevel(){return this.level >= MAX_LEVEL;}

	// Gains EXP. What's left after a level up counts for the next level. Returns true if the level went up
	public bool Add(int amount){
		bool leveled = false;

		if(amount <= 0 || IsMaxLevel())
			return false;

		this.currentExp += amount;

		while(!IsMaxLevel() && this.currentExp >= GetFinalExp()){
			this.currentExp -= GetFinalExp();
			this.level++;
			leveled = true;
		}

		if(IsMaxLevel())
			this.currentExp = 0;

		return leveled;
	}

	// EXP that the current level takes. The maximum level has no next one
	public int GetFinalExp(){return IsMaxLevel() ? 0 : SkillExp.levelCap[this.level];}

	// Everything gained since level 1: the levels already finished and the current one
	public int GetTotalExp(){
		int total = this.currentExp;

		for(int i=1; i < this.level && i < MAX_LEVEL; i++)
			total += SkillExp.levelCap[i];

		return total;
	}

	// How far into the current level it is, from 0 to 1. Full at the maximum level
	public float GetProgress(){
		if(IsMaxLevel())
			return 1f;

		return Math.Min(1f, (float)this.currentExp / GetFinalExp());
	}

	public override string ToString(){
		return level + " | " + currentExp;
	}
}