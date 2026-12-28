using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class StructureLoader : BaseLoader{
	private static readonly string STRUCTURE_RESPATH = "World Generation/Structures/Standalone/";
	private static readonly string STRUCTURE_LIST_RESPATH = "World Generation/Structures/Standalone/STRUCTURE_LIST";
	private static readonly string STRUCTUREGROUP_LIST_RESPATH = "World Generation/Structures/Group/STRUCTUREGROUPS";

	private static bool isClient;
	private static Dictionary<string, Structure> structures = new Dictionary<string, Structure>();
	private static List<Structure> structuresByCode = new List<Structure>();
	private static Dictionary<string, StructureGroup> structureGroups = new Dictionary<string, StructureGroup>();
	private static BiMap<string, ushort> codeBimap = new BiMap<string, ushort>();
	private static List<string> structureNames = new List<string>();
	private static HashSet<string> stageStructureNames; // Every name of STRUCTURE_LIST, only read in the Client (see IsListed)

	public StructureLoader(bool client){
		isClient = client;
	}

	public override bool Load(){
		if(isClient)
			return false;

		ParseStructureList();
		LoadStructures();
		LoadStructureGroups();

		return true;
	}

	public static Structure GetStructure(string name){return structures[name];}
	public static Structure GetStructure(ushort code){return structuresByCode[code];}
	public static bool HasStructure(string name){return structures.ContainsKey(name);}
	public static ushort GetStructureID(string name){return codeBimap.Get(name);}
	public static string GetStructureName(ushort id){return codeBimap.Get(id);}
	public static StructureGroup GetStructureGroup(string name){return structureGroups[name];}
	public static bool HasStructureGroup(string name){return structureGroups.ContainsKey(name);}

	// Whether STRUCTURE_LIST has a structure. For the Client, which doesn't load them (see GetForStage)
	public static bool IsListed(string name){
		if(stageStructureNames == null)
			stageStructureNames = new HashSet<string>(LoaderList.Parse(STRUCTURE_LIST_RESPATH, "STRUCTURE_LIST"));

		return stageStructureNames.Contains(name);
	}

	/*
	A structure of a stage behind a menu. The Client has no other use for structures, so it only loads the ones its stages ask for, when they do.
	Null if it has no JSON
	*/
	public static Structure GetForStage(string name){
		TextAsset textAsset;
		Structure structure;

		if(structures.TryGetValue(name, out structure))
			return structure;

		textAsset = Resources.Load<TextAsset>($"{STRUCTURE_RESPATH}{name}");

		if(textAsset == null)
			return null;

		structure = JsonUtility.FromJson<Structure>(JsonFormatter.RemoveComments(textAsset.text));
		structure.SetupAfterSerialize((ushort)structures.Count);
		structures.Add(name, structure);
		return structure;
	}

	public override void RunPostDeserializationRoutine(){
		if(isClient)
			return;

		for(int i=0; i < structuresByCode.Count; i++){
			structuresByCode[i].SetupAfterSerialize((ushort)i);
		}
	}

	private void ParseStructureList(){
		TextAsset textAsset = Resources.Load<TextAsset>(STRUCTURE_LIST_RESPATH);

		if(textAsset == null){
			Debug.Log("Couldn't Locate the STRUCTURE_LIST while loading the StructureLoader");
			Application.Quit();
		}


		foreach(string line in textAsset.text.Replace("\r", "").Split("\n")){
			if(line.Length == 0)
				continue;
			if(line[0] == '#')
				continue;
			if(line[0] == ' ')
				continue;

			structureNames.Add(line);
		}
	}

	// Structure codes are their position in STRUCTURE_LIST. They only exist in memory, so they can change freely
	private void LoadStructures(){
		TextAsset textAsset;
		Structure serializedStruct;

		foreach(string structure in structureNames){
			textAsset = Resources.Load<TextAsset>($"{STRUCTURE_RESPATH}{structure}");

			if(textAsset != null){
				serializedStruct = JsonUtility.FromJson<Structure>(JsonFormatter.RemoveComments(textAsset.text));
				structures.Add(structure, serializedStruct);
				codeBimap.Add(structure, (ushort)structuresByCode.Count);
				structuresByCode.Add(serializedStruct);
			}
			else{
				Debug.Log($"Structure codename: {structure} has no JSON information and wasn't loaded");
				Application.Quit();
			}
		}

		structureNames.Clear();
	}

	private void LoadStructureGroups(){
		TextAsset textAsset = Resources.Load<TextAsset>(STRUCTUREGROUP_LIST_RESPATH);

		if(textAsset == null){
			Debug.Log("Couldn't Locate the STRUCTUREGROUP file while loading the StructureLoader");
			Application.Quit();
		}

		Wrapper<StructureGroup> wrapper = JsonUtility.FromJson<Wrapper<StructureGroup>>(JsonFormatter.RemoveComments(textAsset.text));

		for(int i=0; i < wrapper.data.Length; i++){
			structureGroups.Add(wrapper.data[i].name, wrapper.data[i]);
		}
	}
}