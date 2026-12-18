using UnityEngine;

/*
Creates the polymorphic parts of an EntityDefinition from the "type" field of their JSON
	Every class must be listed here: there is no reflection, so IL2CPP keeps working
	New types: add a case, and document it in Game Details/Entity_AI.md
*/
public static class AITypeRegistry{
	public static EntityBody CreateBody(string json, string context){
		string type = RequireType(json, context);

		switch(type){
			case "ProjectileBody":
				return Read<ProjectileBody>(json, context);
			case "ExternalBody":
				return Read<ExternalBody>(json, context);
			default:
				throw Unknown("body", type, context);
		}
	}

	public static TerrainVision CreateTerrainVision(string json, string context){
		string type = RequireType(json, context);

		switch(type){
			case "Point":
				return Read<PointTerrainVision>(json, context);
			default:
				throw Unknown("terrainVision", type, context);
		}
	}

	public static EntityFilter CreateFilter(string json, string context){
		string type = RequireType(json, context);

		switch(type){
			case "MergeableStack":
				return Read<EF_MergeableStack>(json, context);
			case "PickupableDrop":
				return Read<EF_PickupableDrop>(json, context);
			default:
				throw Unknown("filter", type, context);
		}
	}

	public static AITrigger CreateTrigger(string json, string context){
		string type = RequireType(json, context);

		switch(type){
			case "SeesEntity":
				return Read<TR_SeesEntity>(json, context);
			case "Age":
				return Read<TR_Age>(json, context);
			case "BodyLanded":
				return Read<TR_BodyLanded>(json, context);
			case "BodyAirborne":
				return Read<TR_BodyAirborne>(json, context);
			case "PickedUp":
				return Read<TR_PickedUp>(json, context);
			case "ActionFinished":
				return Read<TR_ActionFinished>(json, context);
			default:
				throw Unknown("trigger", type, context);
		}
	}

	public static AIAction CreateAction(string json, string context){
		string type = RequireType(json, context);

		switch(type){
			case "Despawn":
				return Read<AA_Despawn>(json, context);
			case "Idle":
				return Read<AA_Idle>(json, context);
			case "MergeStack":
				return Read<AA_MergeStack>(json, context);
			case "PickupItem":
				return Read<AA_PickupItem>(json, context);
			case "ClearOwner":
				return Read<AA_ClearOwner>(json, context);
			case "PickupFlight":
				return Read<AA_PickupFlight>(json, context);
			default:
				throw Unknown("action", type, context);
		}
	}

	public static StateSelector CreateSelector(string json, string context){
		string type = RequireType(json, context);

		switch(type){
			case "Triggers":
				return Read<TriggerSelector>(json, context);
			default:
				throw Unknown("selector", type, context);
		}
	}

	public static AIBrain CreateBrain(string json, string context){
		string type = RequireType(json, context);
		AIBrain brain;

		switch(type){
			case "StateMachine":
				HierarchicalStateMachineBrain stateMachine = JsonUtility.FromJson<HierarchicalStateMachineBrain>(json);
				PolymorphicJson.WarnUnknownKeys(json, typeof(HierarchicalStateMachineBrain), context, "selector", "anyState", "states");
				brain = stateMachine;
				break;
			default:
				throw Unknown("brain", type, context);
		}

		brain.Parse(json, context);
		return brain;
	}

	private static T Read<T>(string json, string context){
		T obj = JsonUtility.FromJson<T>(json);
		PolymorphicJson.WarnUnknownKeys(json, typeof(T), context);
		return obj;
	}

	private static string RequireType(string json, string context){
		string type = PolymorphicJson.GetTypeName(json);

		if(string.IsNullOrEmpty(type))
			throw new DeserializationErrorException($"[AITypeRegistry] {context} has no \"type\"");

		return type;
	}

	private static DeserializationErrorException Unknown(string kind, string type, string context){
		return new DeserializationErrorException($"[AITypeRegistry] {context}: unknown {kind} type \"{type}\"");
	}
}
