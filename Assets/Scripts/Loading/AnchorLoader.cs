using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

/*
Loads the Anchors registered in ANCHOR_LIST from "Resources/Particles/Anchors/" (see AnchorProfile).
Builds the lookups FindAnchorsJob uses to find the Anchors of a chunk in one pass. Only the client uses Anchors
*/
public class AnchorLoader : BaseLoader{
	private static readonly string ANCHOR_RESPATH = "Particles/Anchors/";
	private static readonly string ANCHOR_LIST_RESPATH = "Particles/Anchors/ANCHOR_LIST";

	// Every Anchor is one bit of blockAnchorMask
	public static readonly int MAX_ANCHORS = 32;

	private static bool isClient;
	private static bool hasNativeData = false;
	private static List<AnchorRegistration> registrations = new List<AnchorRegistration>();
	private static Dictionary<string, int> nameToIndex = new Dictionary<string, int>();

	// Bit i is set for the blocks watched by the Anchor of index i. Indexed by block code
	public static NativeArray<uint> blockAnchorMask;
	// AnchorFace of every Anchor, indexed by Anchor
	public static NativeArray<byte> anchorFace;
	// naturalOnly of every Anchor, indexed by Anchor
	public static NativeArray<bool> anchorNaturalOnly;


	public AnchorLoader(bool client){
		isClient = client;
	}

	public override bool Load(){
		if(!isClient)
			return false;

		bool failed = false;
		TextAsset textAsset;
		AnchorProfile profile;
		AnchorRegistration registration;
		List<string> names = LoaderList.Parse(ANCHOR_LIST_RESPATH, "ANCHOR_LIST");

		registrations.Clear();
		nameToIndex.Clear();

		if(names.Count > MAX_ANCHORS){
			Debug.LogError($"ANCHOR_LIST has {names.Count} Anchors, but only {MAX_ANCHORS} are supported");
			Application.Quit();
			return false;
		}

		foreach(string name in names){
			if(nameToIndex.ContainsKey(name)){
				Debug.LogError($"Anchor {name} is registered twice in ANCHOR_LIST");
				failed = true;
				continue;
			}

			textAsset = Resources.Load<TextAsset>($"{ANCHOR_RESPATH}{name}");

			if(textAsset == null){
				Debug.LogError($"Anchor codename: {name} has no JSON in Resources/{ANCHOR_RESPATH} and wasn't loaded");
				failed = true;
				continue;
			}

			try{
				profile = JsonUtility.FromJson<AnchorProfile>(JsonFormatter.RemoveComments(textAsset.text));
				registration = new AnchorRegistration(name, registrations.Count, profile, (string message) => {
					Debug.LogError($"[Anchor {name}] {message}");
					failed = true;
				});
			}
			catch(System.Exception e){
				Debug.LogError($"[Anchor {name}] is missing a section or value: {e.Message}");
				failed = true;
				continue;
			}

			nameToIndex.Add(name, registrations.Count);
			registrations.Add(registration);
		}

		if(failed){
			Application.Quit();
			return false;
		}

		BuildNativeData();
		return true;
	}

	public static int Count(){return registrations.Count;}
	public static bool Has(string name){return nameToIndex.ContainsKey(name);}
	public static int GetIndex(string name){return nameToIndex[name];}
	public static AnchorRegistration Get(int index){return registrations[index];}

	public static void Destroy(){
		if(!hasNativeData)
			return;

		blockAnchorMask.Dispose();
		anchorFace.Dispose();
		anchorNaturalOnly.Dispose();
		hasNativeData = false;
	}

	private static void BuildNativeData(){
		uint[] masks = new uint[VoxelLoader.GetAmountOfBlocks()];
		byte[] faces = new byte[registrations.Count];
		bool[] naturals = new bool[registrations.Count];

		for(int i=0; i < registrations.Count; i++){
			faces[i] = (byte)registrations[i].face;
			naturals[i] = registrations[i].naturalOnly;

			foreach(ushort code in registrations[i].blocks)
				masks[code] |= 1u << i;
		}

		Destroy();

		blockAnchorMask = new NativeArray<uint>(masks, Allocator.Persistent);
		anchorFace = new NativeArray<byte>(faces, Allocator.Persistent);
		anchorNaturalOnly = new NativeArray<bool>(naturals, Allocator.Persistent);
		hasNativeData = true;
	}
}
