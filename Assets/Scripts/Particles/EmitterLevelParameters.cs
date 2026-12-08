using UnityEngine;

/*
Parameters of a particle emitter at one Anchor level, with its levelModifiers already applied (see ParticleEmitterDefinition).
Ranges are (min, max). The ParticleEmissionHandler eases between two of them when the level changes
*/
public class EmitterLevelParameters{
	public float rate;
	public float maxParticles;
	public Vector2 size;
	public Vector2 fallSpeed;
	public Vector2 lifetime;
	public Vector2 rotationSpeed;
	public float noiseStrength;
	public float noiseFrequency;
	public float windInfluence;
	public float windRate;
	public float windNoise;
	public float rainRate;


	public void CopyFrom(EmitterLevelParameters other){
		this.rate = other.rate;
		this.maxParticles = other.maxParticles;
		this.size = other.size;
		this.fallSpeed = other.fallSpeed;
		this.lifetime = other.lifetime;
		this.rotationSpeed = other.rotationSpeed;
		this.noiseStrength = other.noiseStrength;
		this.noiseFrequency = other.noiseFrequency;
		this.windInfluence = other.windInfluence;
		this.windRate = other.windRate;
		this.windNoise = other.windNoise;
		this.rainRate = other.rainRate;
	}

	// Writes the parameters between a and b into this. a, b and this may be the same instance
	public void Lerp(EmitterLevelParameters a, EmitterLevelParameters b, float t){
		this.rate = Mathf.Lerp(a.rate, b.rate, t);
		this.maxParticles = Mathf.Lerp(a.maxParticles, b.maxParticles, t);
		this.size = Vector2.Lerp(a.size, b.size, t);
		this.fallSpeed = Vector2.Lerp(a.fallSpeed, b.fallSpeed, t);
		this.lifetime = Vector2.Lerp(a.lifetime, b.lifetime, t);
		this.rotationSpeed = Vector2.Lerp(a.rotationSpeed, b.rotationSpeed, t);
		this.noiseStrength = Mathf.Lerp(a.noiseStrength, b.noiseStrength, t);
		this.noiseFrequency = Mathf.Lerp(a.noiseFrequency, b.noiseFrequency, t);
		this.windInfluence = Mathf.Lerp(a.windInfluence, b.windInfluence, t);
		this.windRate = Mathf.Lerp(a.windRate, b.windRate, t);
		this.windNoise = Mathf.Lerp(a.windNoise, b.windNoise, t);
		this.rainRate = Mathf.Lerp(a.rainRate, b.rainRate, t);
	}

	public void Apply(EmitterParameter parameter, EmitterOperation operation, float value){
		switch(parameter){
			case EmitterParameter.RATE:
				this.rate = Operate(this.rate, operation, value);
				break;
			case EmitterParameter.MAX_PARTICLES:
				this.maxParticles = Operate(this.maxParticles, operation, value);
				break;
			case EmitterParameter.SIZE:
				this.size = Operate(this.size, operation, value);
				break;
			case EmitterParameter.FALL_SPEED:
				this.fallSpeed = Operate(this.fallSpeed, operation, value);
				break;
			case EmitterParameter.LIFETIME:
				this.lifetime = Operate(this.lifetime, operation, value);
				break;
			case EmitterParameter.ROTATION_SPEED:
				this.rotationSpeed = Operate(this.rotationSpeed, operation, value);
				break;
			case EmitterParameter.NOISE_STRENGTH:
				this.noiseStrength = Operate(this.noiseStrength, operation, value);
				break;
			case EmitterParameter.NOISE_FREQUENCY:
				this.noiseFrequency = Operate(this.noiseFrequency, operation, value);
				break;
			case EmitterParameter.WIND_INFLUENCE:
				this.windInfluence = Operate(this.windInfluence, operation, value);
				break;
			case EmitterParameter.WIND_RATE:
				this.windRate = Operate(this.windRate, operation, value);
				break;
			case EmitterParameter.WIND_NOISE:
				this.windNoise = Operate(this.windNoise, operation, value);
				break;
			case EmitterParameter.RAIN_RATE:
				this.rainRate = Operate(this.rainRate, operation, value);
				break;
			default:
				break;
		}
	}

	// Returns the first invalid parameter, or null if all are valid
	public string Validate(){
		if(this.rate < 0f)
			return $"rate can't be negative ({this.rate})";
		if(this.maxParticles < 1f)
			return $"maxParticles must be at least 1 ({this.maxParticles})";
		if(this.size.x <= 0f || this.size.x > this.size.y)
			return $"size must be above 0, with min <= max ({this.size.x}, {this.size.y})";
		if(this.fallSpeed.x < 0f || this.fallSpeed.x > this.fallSpeed.y)
			return $"fallSpeed can't be negative, with min <= max ({this.fallSpeed.x}, {this.fallSpeed.y})";
		if(this.lifetime.x <= 0f || this.lifetime.x > this.lifetime.y)
			return $"lifetime must be above 0, with min <= max ({this.lifetime.x}, {this.lifetime.y})";
		if(this.rotationSpeed.x > this.rotationSpeed.y)
			return $"rotationSpeed must have min <= max ({this.rotationSpeed.x}, {this.rotationSpeed.y})";
		if(this.noiseStrength < 0f || this.noiseFrequency < 0f)
			return $"noiseStrength and noiseFrequency can't be negative ({this.noiseStrength}, {this.noiseFrequency})";
		if(this.windInfluence < 0f || this.windRate < 0f || this.windNoise < 0f || this.rainRate < 0f)
			return "wind and rain values can't be negative";

		return null;
	}

	private static float Operate(float current, EmitterOperation operation, float value){
		switch(operation){
			case EmitterOperation.SET:
				return value;
			case EmitterOperation.ADD:
				return current + value;
			case EmitterOperation.MULTIPLY:
				return current * value;
			default:
				return current;
		}
	}

	private static Vector2 Operate(Vector2 current, EmitterOperation operation, float value){
		return new Vector2(Operate(current.x, operation, value), Operate(current.y, operation, value));
	}
}
