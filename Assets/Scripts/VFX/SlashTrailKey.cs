// Which trail an event starts or stops: one per entity, view and trail name
public struct SlashTrailKey : System.IEquatable<SlashTrailKey>{
	public ulong entity;
	public byte owner;
	public int nameHash;

	// Players and MOBs have separate codes, and a player has a Third Person and a First Person model
	public static readonly byte PLAYER_TP = 0;
	public static readonly byte PLAYER_FP = 1;
	public static readonly byte MOB = 2;

	public SlashTrailKey(ulong entity, byte owner, string trailName){
		this.entity = entity;
		this.owner = owner;
		this.nameHash = string.IsNullOrEmpty(trailName) ? 0 : trailName.GetHashCode();
	}

	// MOB trails are told apart by their index in the model's trails
	public SlashTrailKey(ulong entity, byte owner, int nameHash){
		this.entity = entity;
		this.owner = owner;
		this.nameHash = nameHash;
	}

	public bool Equals(SlashTrailKey other){return this.entity == other.entity && this.owner == other.owner && this.nameHash == other.nameHash;}
	public override bool Equals(object obj){return obj is SlashTrailKey other && Equals(other);}
	public override int GetHashCode(){return (int)this.entity ^ ((int)(this.entity >> 32) * 397) ^ (this.owner << 24) ^ this.nameHash;}
}
