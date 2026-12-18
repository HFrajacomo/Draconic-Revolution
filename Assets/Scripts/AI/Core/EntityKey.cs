using System;

// Identifies a server entity regardless of the chunk it is in
public struct EntityKey : IEquatable<EntityKey>{
	public EntityType type;
	public ulong code;

	public EntityKey(EntityType type, ulong code){
		this.type = type;
		this.code = code;
	}

	public bool Equals(EntityKey other){
		return this.type == other.type && this.code == other.code;
	}

	public override bool Equals(object obj){
		return obj is EntityKey other && Equals(other);
	}

	public override int GetHashCode(){
		return this.code.GetHashCode() * 31 + (int)this.type;
	}

	public override string ToString(){
		return this.type + " " + this.code;
	}
}
