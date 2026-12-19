using System;
using System.Text;
using System.Collections.Generic;
using UnityEngine;

public class CharacterSheet : CreatureSheet{
	// Runtime Information
	private byte hotbarSlot;
	private byte attackHotbarSlot;

	// Runtime unsaved
	private bool isInNormalHotbar = true;

	// Header
	private string name;
	private Alignment alignment;
	private Race race;
	private Religion religion;
	private bool isMale;
	private byte cronology;
	private int battleStyleCode;

	// Visuals
	private CharacterAppearance characterAppearance;

	// Bars, attributes, resistances, speed, defenses and flags shared with monsters are in CreatureSheet
	private DepletableAttribute equipmentWeight;
	private bool isWeaponDrawn;

	// Equipment
	private Item rightHand;
	private Item leftHand;
	private Item helmet;
	private Item armor;
	private Item legs;
	private Item boots;
	private Item ring1;
	private Item ring2;
	private Item ring3;
	private Item ring4;
	private Item amulet;
	private Item cape;

	private SkillType mainSkill;
	private SkillType secondarySkill;

	// Helpers and Handlers
	private Dictionary<SkillType, SkillExp> skillDict = new Dictionary<SkillType, SkillExp>();

	// DEBUG
	private List<string> DEBUG_LIST = new List<string>();


	public CharacterSheet() : base(){
		this.skillDict.Add(SkillType.ALCHEMY, null);
		this.skillDict.Add(SkillType.ARTIFICING, null);
		this.skillDict.Add(SkillType.BLOODMANCY, null);
		this.skillDict.Add(SkillType.CRAFTING, null);
		this.skillDict.Add(SkillType.COMBAT, null);
		this.skillDict.Add(SkillType.CONSTRUCTION, null);
		this.skillDict.Add(SkillType.COOKING, null);
		this.skillDict.Add(SkillType.ENCHANTING, null);
		this.skillDict.Add(SkillType.FARMING, null);
		this.skillDict.Add(SkillType.FISHING, null);
		this.skillDict.Add(SkillType.LEADERSHIP, null);
		this.skillDict.Add(SkillType.MINING, null);
		this.skillDict.Add(SkillType.MOUNTING, null);
		this.skillDict.Add(SkillType.MUSICALITY, null);
		this.skillDict.Add(SkillType.NATURALISM, null);
		this.skillDict.Add(SkillType.SMITHING, null);
		this.skillDict.Add(SkillType.SORCERY, null);
		this.skillDict.Add(SkillType.THIEVERY, null);
		this.skillDict.Add(SkillType.TECHNOLOGY, null);
		this.skillDict.Add(SkillType.TRANSMUTING, null);
		this.skillDict.Add(SkillType.WITCHCRAFT, null);

		this.hotbarSlot = 9;
		this.attackHotbarSlot = 0;
	}

	// Getter

	public SkillExp GetSkill(SkillType t){return this.skillDict[t];}
	public byte GetSkillLevel(SkillType t){return this.skillDict[t].GetLevel();}
	public string GetName() {return this.name;}
	public Alignment GetAlignment() {return this.alignment;}
	public Race GetRace() {return this.race;}
	public Religion GetReligion() {return this.religion;}
	public bool GetGender() {return this.isMale;}
	public byte GetCronology() {return this.cronology;}
	public int GetBattleStyleCode() {return this.battleStyleCode;}
	public CharacterAppearance GetCharacterAppearance() {return this.characterAppearance;}
	public DepletableAttribute GetEquipmentWeight() {return this.equipmentWeight;}
	public bool IsWeaponDrawn() {return this.isWeaponDrawn;}
	public SkillType GetMainSkill() {return this.mainSkill;}
	public SkillType GetSecondarySkill() {return this.secondarySkill;}
	public byte GetHotbarSlot() {return this.hotbarSlot;}
	public byte GetAttackHotbarSlot() {return this.attackHotbarSlot;}
	public bool IsInNormalHotbar() {return this.isInNormalHotbar;}


	// Setter

	public void SetName(string n) {this.name = n;}
	public void SetAlignment(Alignment a) {this.alignment = a;}
	public void SetRace(Race r) {this.race = r;}
	public void SetReligion(Religion r) {this.religion = r;}
	public void SetGender(bool isMale) {this.isMale = isMale;}
	public void SetCronology(byte c) {this.cronology = c;}
	public void SetBattleStyleCode(int code) {this.battleStyleCode = code;}
	public void SetCharacterAppearance(CharacterAppearance c) {this.characterAppearance = c;}
	public void SetEquipmentWeight(DepletableAttribute e) {this.equipmentWeight = e;}
	public void SetIsWeaponDrawn(bool i) {this.isWeaponDrawn = i;}
	public void SetSkill(SkillType type, SkillExp exp) {this.skillDict[type] = exp;}
	public void SetMainSkill(SkillType m) {this.mainSkill = m;}
	public void SetSecondarySkill(SkillType s) {this.secondarySkill = s;}
	public void SetHotbarSlot(byte slot) {this.hotbarSlot = slot;}
	public void SetAttackHotbarSlot(byte slot) {this.attackHotbarSlot = slot;}
	public void SetIsInNormalHotbar(bool b) {this.isInNormalHotbar = b;}

	public void DebugPrint(){
		this.DEBUG_LIST.Add("Name: " + GetName());
		this.DEBUG_LIST.Add("Alignment: " + GetAlignment());
		this.DEBUG_LIST.Add("Religion: " + GetReligion());
		this.DEBUG_LIST.Add("Race: " + GetRace());
		this.DEBUG_LIST.Add("IsMale: " + GetGender());
		this.DEBUG_LIST.Add("Cronology: " + GetCronology());
		this.DEBUG_LIST.Add("BattleStyle: " + GetBattleStyleCode());
		this.DEBUG_LIST.Add("STR: " + GetStrength());
		this.DEBUG_LIST.Add("PRE: " + GetPrecision());
		this.DEBUG_LIST.Add("VIT: " + GetVitality());
		this.DEBUG_LIST.Add("EVA: " + GetEvasion());
		this.DEBUG_LIST.Add("MAG: " + GetMagic());
		this.DEBUG_LIST.Add("CAR: " + GetCharisma());
		this.DEBUG_LIST.Add("FR: " + GetFireResistance());
		this.DEBUG_LIST.Add("IR: " + GetColdResistance());
		this.DEBUG_LIST.Add("LR: " + GetLightningResistance());
		this.DEBUG_LIST.Add("PR: " + GetPoisonResistance());
		this.DEBUG_LIST.Add("CR: " + GetCurseResistance());
		this.DEBUG_LIST.Add("SPD: " + GetSpeed());
		this.DEBUG_LIST.Add("Health: " + GetHealth());
		this.DEBUG_LIST.Add("Mana: " + GetMana());
		this.DEBUG_LIST.Add("Power: " + GetPower());
		this.DEBUG_LIST.Add("Sanity: " + GetSanity());
		this.DEBUG_LIST.Add("Protection: " + GetProtection());
		this.DEBUG_LIST.Add("Weight: " + GetEquipmentWeight());
		this.DEBUG_LIST.Add("Poise: " + GetPoise());
		this.DEBUG_LIST.Add("PhysDef: " + GetPhysicalDefense());
		this.DEBUG_LIST.Add("MagDef: " + GetMagicalDefense());
		this.DEBUG_LIST.Add("DmgR: " + GetDamageReductionMultiplier());
		this.DEBUG_LIST.Add("Blood: " + HasBlood());
		this.DEBUG_LIST.Add("WeaponDrawn: " + IsWeaponDrawn());
		this.DEBUG_LIST.Add("Imortal: " + IsImortal());
		this.DEBUG_LIST.Add("MainSkill: " + GetMainSkill());
		this.DEBUG_LIST.Add("SecSkill: " + GetSecondarySkill());
		this.DEBUG_LIST.Add("Alchemy: " + GetSkill(SkillType.ALCHEMY).ToString());
		this.DEBUG_LIST.Add("Artificing: " + GetSkill(SkillType.ARTIFICING).ToString());
		this.DEBUG_LIST.Add("Bloodmancy: " + GetSkill(SkillType.BLOODMANCY).ToString());
		this.DEBUG_LIST.Add("Crafting: " + GetSkill(SkillType.CRAFTING).ToString());
		this.DEBUG_LIST.Add("Combat: " + GetSkill(SkillType.COMBAT).ToString());
		this.DEBUG_LIST.Add("Construction: " + GetSkill(SkillType.CONSTRUCTION).ToString());
		this.DEBUG_LIST.Add("Cooking: " + GetSkill(SkillType.COOKING).ToString());
		this.DEBUG_LIST.Add("Enchanting: " + GetSkill(SkillType.ENCHANTING).ToString());
		this.DEBUG_LIST.Add("Farming: " + GetSkill(SkillType.FARMING).ToString());
		this.DEBUG_LIST.Add("Fishing: " + GetSkill(SkillType.FISHING).ToString());
		this.DEBUG_LIST.Add("Leadership: " + GetSkill(SkillType.LEADERSHIP).ToString());
		this.DEBUG_LIST.Add("Mining: " + GetSkill(SkillType.MINING).ToString());
		this.DEBUG_LIST.Add("Mounting: " + GetSkill(SkillType.MOUNTING).ToString());
		this.DEBUG_LIST.Add("Musicality: " + GetSkill(SkillType.MUSICALITY).ToString());
		this.DEBUG_LIST.Add("Naturalism: " + GetSkill(SkillType.NATURALISM).ToString());
		this.DEBUG_LIST.Add("Smithing: " + GetSkill(SkillType.SMITHING).ToString());
		this.DEBUG_LIST.Add("Sorcery: " + GetSkill(SkillType.SORCERY).ToString());
		this.DEBUG_LIST.Add("Thievery: " + GetSkill(SkillType.THIEVERY).ToString());
		this.DEBUG_LIST.Add("Technology: " + GetSkill(SkillType.TECHNOLOGY).ToString());
		this.DEBUG_LIST.Add("Transmuting: " + GetSkill(SkillType.TRANSMUTING).ToString());
		this.DEBUG_LIST.Add("Witchcraft: " + GetSkill(SkillType.WITCHCRAFT).ToString());
		this.DEBUG_LIST.Add("Appearance: " + GetCharacterAppearance());
		this.DEBUG_LIST.Add("HotbarSlot: " + GetHotbarSlot());

		foreach(SpecialEffect fx in GetSpecialEffectHandler().GetAllEffects()){
			this.DEBUG_LIST.Add("Effect: " + fx);
		}

		foreach(string s in this.DEBUG_LIST){
			Debug.Log(s);
		}
	}
}