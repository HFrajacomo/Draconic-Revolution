using System;
using System.Globalization;
using UnityEngine;

/*
Client only. What the UI shows of a skill: its name and description in the player's language, its icon (Resources/UI/Skills), and the order skills are listed in
*/
public static class SkillUI{
	private static readonly string ICON_RESPATH = "UI/Skills/Icons/";
	private static readonly string MARK_RESPATH = "UI/Skills/Marks/";


	public static string GetName(SkillType skill){
		return Localization.Get(CreationArt.GetKey("skill.", skill) + ".name");
	}

	public static string GetDescription(SkillType skill){
		return Localization.Get(CreationArt.GetKey("skill.", skill) + ".description");
	}

	// 32x32 pixels. The same in every UI theme
	public static Sprite GetIcon(SkillType skill){
		return Resources.Load<Sprite>(ICON_RESPATH + skill);
	}

	// The star of the main skill, or of the secondary one. 11x11 pixels
	public static Sprite GetMark(bool isMain){
		return Resources.Load<Sprite>(MARK_RESPATH + (isMain ? "main" : "secondary"));
	}

	// Every skill, in the alphabetical order of its names in the player's language
	public static SkillType[] GetSorted(){
		SkillType[] skills = (SkillType[])Enum.GetValues(typeof(SkillType));
		CultureInfo culture = Localization.CurrentCulture();

		Array.Sort(skills, (a, b) => string.Compare(GetName(a), GetName(b), culture, CompareOptions.None));
		return skills;
	}
}
