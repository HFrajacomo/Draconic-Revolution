// Parameters of a particle emitter that its levelModifiers can change (see EmitterProfile). Ranges change both of their ends
public enum EmitterParameter : byte{
	RATE,             // Particles per second
	MAX_PARTICLES,    // Particles alive at once
	SIZE,             // Range
	FALL_SPEED,       // Range, blocks per second
	LIFETIME,         // Range, seconds
	ROTATION_SPEED,   // Range, degrees per second
	NOISE_STRENGTH,
	NOISE_FREQUENCY,
	WIND_INFLUENCE,   // Horizontal speed at full wind, blocks per second
	WIND_RATE,        // Rate multiplier at full wind
	WIND_NOISE,       // Noise strength multiplier at full wind
	RAIN_RATE         // Rate multiplier at full rain
}
