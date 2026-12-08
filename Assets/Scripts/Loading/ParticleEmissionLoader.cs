using System.Collections.Generic;
using UnityEngine;

/*
Loads the particle emitters registered in EMITTER_LIST from "Resources/Particles/Emitters/" (see EmitterProfile) and assigns them to their Anchors.
Reads Anchors and biome codenames, so it loads after the AnchorLoader and the BiomeLoader. Only the client draws particles
*/
public class ParticleEmissionLoader : BaseLoader{
	private static readonly string EMITTER_RESPATH = "Particles/Emitters/";
	private static readonly string EMITTER_LIST_RESPATH = "Particles/Emitters/EMITTER_LIST";

	private static bool isClient;
	private static List<ParticleEmitterDefinition> emitters = new List<ParticleEmitterDefinition>();
	private static List<ParticleEmitterDefinition>[] emittersByAnchor = new List<ParticleEmitterDefinition>[0];
	private static HashSet<string> names = new HashSet<string>();


	public ParticleEmissionLoader(bool client){
		isClient = client;
	}

	public override bool Load(){
		if(!isClient)
			return false;

		bool failed = false;
		TextAsset textAsset;
		EmitterProfile profile;
		ParticleEmitterDefinition definition;

		emitters.Clear();
		names.Clear();
		emittersByAnchor = new List<ParticleEmitterDefinition>[AnchorLoader.Count()];

		for(int i=0; i < emittersByAnchor.Length; i++)
			emittersByAnchor[i] = new List<ParticleEmitterDefinition>();

		foreach(string name in LoaderList.Parse(EMITTER_LIST_RESPATH, "EMITTER_LIST")){
			if(!names.Add(name)){
				Debug.LogError($"Particle emitter {name} is registered twice in EMITTER_LIST");
				failed = true;
				continue;
			}

			textAsset = Resources.Load<TextAsset>($"{EMITTER_RESPATH}{name}");

			if(textAsset == null){
				Debug.LogError($"Particle emitter codename: {name} has no JSON in Resources/{EMITTER_RESPATH} and wasn't loaded");
				failed = true;
				continue;
			}

			try{
				profile = JsonUtility.FromJson<EmitterProfile>(JsonFormatter.RemoveComments(textAsset.text));
				definition = new ParticleEmitterDefinition(name, profile, (string message) => {
					Debug.LogError($"[Particle Emitter {name}] {message}");
					failed = true;
				});
			}
			catch(System.Exception e){
				Debug.LogError($"[Particle Emitter {name}] is missing a section or value: {e.Message}");
				failed = true;
				continue;
			}

			if(definition.anchor < 0)
				continue;

			emitters.Add(definition);
			emittersByAnchor[definition.anchor].Add(definition);
		}

		if(failed){
			Application.Quit();
			return false;
		}

		return true;
	}

	public static int Count(){return emitters.Count;}
	public static ParticleEmitterDefinition Get(int index){return emitters[index];}

	// Emitters listening to an Anchor
	public static List<ParticleEmitterDefinition> GetEmitters(int anchor){return emittersByAnchor[anchor];}
}
