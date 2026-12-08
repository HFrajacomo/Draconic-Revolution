// How long the particles of an emitter live (see EmitterProfile)
public enum EmitterLifetimeMode : byte{
	FIXED,          // A random value of the lifetime range
	UNTIL_GROUND    // Until the particle falls to the first solid or liquid block below its Anchor, capped by the lifetime range's maximum
}
