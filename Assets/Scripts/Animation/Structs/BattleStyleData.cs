using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public struct BattleStyleData{
	public bool firstPerson;
	public AttachmentData[] attachments;
	public int combo_hits;
	public bool allowsCarry;
	public Wrapper<StateClipPair> overrides;
	private StateClipPair[] clipPairs;
	private Dictionary<string, StateClipPair> map;
	private string name;
	private int code;
	// Codes of the attacks its swings land (AN_AttackHitBehaviour events). The Server only accepts PLAYERATTACK for these
	private HashSet<int> attackCodes;
	// Code of the attack of its first swing (the first AN_AttackHitBehaviour of its overrides, in Attack 1). -1 when it has none. Shown by action tooltips
	private int firstAttackCode;

	public void PostDeserializationSetup(string styleName, int styleCode, bool isClient){
		this.name = styleName;
		this.code = styleCode;

		this.map = new Dictionary<string, StateClipPair>();
		this.clipPairs = overrides.data;

		for(int i=0; i < this.clipPairs.Length; i++){
			this.clipPairs[i].SetFirstPerson(this.firstPerson);
			this.map.Add(this.clipPairs[i].state, this.clipPairs[i]);
		}

		if(this.attachments != null){
			for(int i=0; i < this.attachments.Length; i++){
				this.attachments[i].PostDeserializationSetup(this.firstPerson, isClient);
			}
		}

		CollectAttacks();
	}

	// Reads the attacks of the swings' events. Runs on clients and Server: the AttackLoader already loaded the attacks
	private void CollectAttacks(){
		AN_AttackHitBehaviour hit;
		int attackCode;

		this.attackCodes = new HashSet<int>();
		this.firstAttackCode = -1;

		for(int i=0; i < this.clipPairs.Length; i++){
			if(this.clipPairs[i].events == null)
				continue;

			foreach(AnimationEventData data in this.clipPairs[i].events){
				if(data.type != AN_AttackHitBehaviour.TYPE)
					continue;

				hit = JsonUtility.FromJson<AN_AttackHitBehaviour>(JsonFormatter.RemoveComments(data.json));
				attackCode = AttackLoader.Find(hit.attack, $"Battle style {this.name}, state {this.clipPairs[i].state}").code;
				this.attackCodes.Add(attackCode);

				if(this.firstAttackCode < 0)
					this.firstAttackCode = attackCode;
			}
		}
	}

	public bool HasAttack(int attackCode){return this.attackCodes != null && this.attackCodes.Contains(attackCode);}
	public int GetFirstAttackCode(){return this.firstAttackCode;}

	public string GetName(){return this.name;}
	public int GetCode(){return this.code;}
	public int GetComboHits(){return this.combo_hits;}
	// Whether a Carry Style can be layered on top of this style. First Person styles follow their Third Person counterpart
	public bool AllowsCarry(){return this.allowsCarry;}
	public StateClipPair[] GetOverrides(){return this.clipPairs;}
	public StateClipPair GetStateStyleData(string state){return this.map[state];}
	public override string ToString(){return this.name;}
}