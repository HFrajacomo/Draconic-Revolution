using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/*
Runtime form of an EmitterProfile, validated against its Anchor and biomes.
The parameters of every level it's active in are resolved once here, so the ParticleEmissionHandler never applies modifiers
*/
public class ParticleEmitterDefinition{
	// Every emitter draws its texture with its own copy of this material, which uses the lit ParticleLit Shader Graph
	private static readonly string BASE_MATERIAL_RESPATH = "Particles/Materials/ParticleBase";
	private static readonly string TEXTURE_RESPATH = "Particles/Textures/";
	private static readonly string TEXTURE_PROPERTY = "_ParticleTexture";

	public readonly string name;
	public readonly int anchor;
	public readonly int minLevel;
	public readonly int maxLevel;
	public readonly float transitionSeconds;

	// Particles
	public readonly Material material;
	public readonly int sheetColumns;
	public readonly int sheetRows;
	public readonly EmitterLifetimeMode lifetimeMode;
	public readonly int maxDropScan;
	public readonly float fadeIn;
	public readonly float fadeOut;
	public readonly int capacity;             // Highest maxParticles among its levels

	// Wind
	public readonly bool windMovement;
	public readonly bool windRate;
	public readonly bool windNoise;

	private bool[] biomes;                    // Indexed by biome code. Null for every biome
	private EmitterLevelParameters[] levels;  // Indexed by Anchor level. Null outside of minLevel..maxLevel
	private Dictionary<ushort, int> variantRows = new Dictionary<ushort, int>();
	private Dictionary<ushort, Color> variantTints = new Dictionary<ushort, Color>();
	private List<int> usedRows = new List<int>();


	public ParticleEmitterDefinition(string name, EmitterProfile profile, Action<string> error){
		EmitterParticleProfile particle = profile.particle;
		EmitterWindProfile wind = profile.wind;
		AnchorRegistration registration = null;
		EmitterLevelParameters baseParameters;
		EmitterLifetimeMode parsedMode;
		EmitterParameter parameter;
		EmitterOperation operation;
		string invalid;
		int highest = 1;

		this.name = name;
		this.minLevel = profile.minLevel;
		this.maxLevel = profile.maxLevel;
		this.transitionSeconds = profile.transitionSeconds;

		// Anchor
		if(string.IsNullOrEmpty(profile.anchor) || !AnchorLoader.Has(profile.anchor)){
			error($"listens to the unknown Anchor {profile.anchor}");
			this.anchor = -1;
		}
		else{
			this.anchor = AnchorLoader.GetIndex(profile.anchor);
			registration = AnchorLoader.Get(this.anchor);
		}

		if(this.minLevel < 1 || this.maxLevel < this.minLevel)
			error($"must have 1 <= minLevel <= maxLevel ({this.minLevel}, {this.maxLevel})");
		if(registration != null && this.maxLevel > registration.GetMaxLevel())
			error($"maxLevel is {this.maxLevel}, but Anchor {registration.name} only has {registration.GetMaxLevel()} levels");
		if(this.transitionSeconds < 0f)
			error($"transitionSeconds can't be negative ({this.transitionSeconds})");

		// Biomes
		if(profile.biomes != null && profile.biomes.Length > 0){
			this.biomes = new bool[BiomeLoader.Count()];

			foreach(string biome in profile.biomes){
				if(!BiomeLoader.HasCodename(biome)){
					error($"triggers in the unknown biome {biome}");
					continue;
				}

				this.biomes[BiomeLoader.GetCode(biome)] = true;
			}
		}

		// Particles
		if(particle == null){
			error("has no particle section");
			particle = new EmitterParticleProfile();
		}

		this.material = LoadMaterial(particle, error);
		this.sheetColumns = particle.sheetColumns;
		this.sheetRows = particle.sheetRows;
		this.maxDropScan = particle.maxDropScan;
		this.fadeIn = particle.fadeIn;
		this.fadeOut = particle.fadeOut;

		if(this.sheetColumns < 1 || this.sheetRows < 1)
			error($"sheetColumns and sheetRows must be at least 1 ({this.sheetColumns}, {this.sheetRows})");
		if(this.maxDropScan < 1)
			error($"maxDropScan must be at least 1 ({this.maxDropScan})");
		if(this.fadeIn < 0f || this.fadeOut < 0f || this.fadeIn + this.fadeOut > 1f)
			error($"fadeIn and fadeOut can't be negative and must add up to at most 1 ({this.fadeIn}, {this.fadeOut})");

		if(!Enum.TryParse(particle.lifetimeMode, out parsedMode) || !Enum.IsDefined(typeof(EmitterLifetimeMode), parsedMode))
			error($"has an unknown lifetimeMode: {particle.lifetimeMode}");
		this.lifetimeMode = parsedMode;

		// Wind
		if(wind == null)
			wind = new EmitterWindProfile();

		this.windMovement = wind.affectsMovement;
		this.windRate = wind.affectsRate;
		this.windNoise = wind.affectsNoise;

		baseParameters = new EmitterLevelParameters{
			rate = particle.rate,
			maxParticles = particle.maxParticles,
			size = ReadRange(particle.size, "size", Vector2.zero, true, error),
			fallSpeed = ReadRange(particle.fallSpeed, "fallSpeed", Vector2.zero, true, error),
			lifetime = ReadRange(particle.lifetime, "lifetime", Vector2.zero, true, error),
			rotationSpeed = ReadRange(particle.rotationSpeed, "rotationSpeed", Vector2.zero, false, error),
			noiseStrength = particle.noiseStrength,
			noiseFrequency = particle.noiseFrequency,
			windInfluence = wind.affectsMovement ? wind.movementInfluence : 0f,
			windRate = wind.affectsRate ? wind.rateAtMaxWind : 1f,
			windNoise = wind.affectsNoise ? wind.noiseAtMaxWind : 1f,
			rainRate = profile.rainRateMultiplier
		};

		// Block variants
		if(profile.blockVariants != null){
			foreach(EmitterBlockVariantProfile variant in profile.blockVariants)
				ReadVariant(variant, registration, error);
		}

		if(!this.usedRows.Contains(0))
			this.usedRows.Add(0);

		// Levels
		this.levels = new EmitterLevelParameters[Mathf.Max(this.maxLevel, 0) + 1];

		for(int level=Mathf.Max(this.minLevel, 1); level <= this.maxLevel; level++){
			this.levels[level] = new EmitterLevelParameters();
			this.levels[level].CopyFrom(baseParameters);
		}

		if(profile.levelModifiers != null){
			foreach(EmitterLevelModifierProfile modifier in profile.levelModifiers){
				if(modifier.level < this.minLevel || modifier.level > this.maxLevel || modifier.level < 1){
					error($"has a modifier for level {modifier.level}, outside of its levels {this.minLevel}-{this.maxLevel}");
					continue;
				}
				if(!Enum.TryParse(modifier.parameter, out parameter) || !Enum.IsDefined(typeof(EmitterParameter), parameter)){
					error($"has a modifier with the unknown parameter {modifier.parameter}");
					continue;
				}
				if(!Enum.TryParse(modifier.operation, out operation) || !Enum.IsDefined(typeof(EmitterOperation), operation)){
					error($"has a modifier with the unknown operation {modifier.operation}");
					continue;
				}

				this.levels[modifier.level].Apply(parameter, operation, modifier.value);
			}
		}

		for(int level=Mathf.Max(this.minLevel, 1); level <= this.maxLevel; level++){
			invalid = this.levels[level].Validate();

			if(invalid != null)
				error($"level {level}: {invalid}");

			highest = Mathf.Max(highest, Mathf.CeilToInt(this.levels[level].maxParticles));
		}

		this.capacity = highest;
	}

	public bool TriggersIn(byte biome){
		return this.biomes == null || (biome < this.biomes.Length && this.biomes[biome]);
	}

	public bool IsActiveAt(int level){
		return level >= this.minLevel && level <= this.maxLevel;
	}

	// Parameters of an Anchor level the emitter is active in
	public EmitterLevelParameters GetParameters(int level){return this.levels[level];}

	// Texture sheet rows used by its variants. Row 0 is always used, by blocks without a variant
	public List<int> GetUsedRows(){return this.usedRows;}

	public int GetRow(ushort block){
		int row;
		return this.variantRows.TryGetValue(block, out row) ? row : 0;
	}

	public Color GetTint(ushort block){
		Color tint;
		return this.variantTints.TryGetValue(block, out tint) ? tint : Color.white;
	}

	private void ReadVariant(EmitterBlockVariantProfile variant, AnchorRegistration registration, Action<string> error){
		ushort code;

		if(string.IsNullOrEmpty(variant.block) || !VoxelLoader.HasVoxel(variant.block)){
			error($"has a variant for the unknown block {variant.block}");
			return;
		}

		code = VoxelLoader.GetBlockID(variant.block);

		if(registration != null && !registration.HasBlock(code)){
			error($"has a variant for {variant.block}, which isn't watched by Anchor {registration.name}");
			return;
		}
		if(variant.sheetRow < 0 || variant.sheetRow >= this.sheetRows){
			error($"variant {variant.block} uses sheetRow {variant.sheetRow}, but the sheet has {this.sheetRows} rows");
			return;
		}

		this.variantRows[code] = variant.sheetRow;
		this.variantTints[code] = ReadColor(variant.tint, variant.block, error);

		if(!this.usedRows.Contains(variant.sheetRow))
			this.usedRows.Add(variant.sheetRow);
	}

	// Copy of the ParticleBase material that draws the emitter's texture
	private static Material LoadMaterial(EmitterParticleProfile particle, Action<string> error){
		Material baseMaterial = Resources.Load<Material>(BASE_MATERIAL_RESPATH);
		Material material;
		Texture texture;

		if(baseMaterial == null){
			error($"needs the shared material Resources/{BASE_MATERIAL_RESPATH}, which is missing");
			return null;
		}
		if(!baseMaterial.HasProperty(TEXTURE_PROPERTY)){
			error($"needs the shared material Resources/{BASE_MATERIAL_RESPATH} to use the ParticleLit shader, which has {TEXTURE_PROPERTY}");
			return null;
		}

		if(string.IsNullOrEmpty(particle.texture)){
			error("has no texture");
			return null;
		}

		texture = Resources.Load<Texture>($"{TEXTURE_RESPATH}{particle.texture}");

		if(texture == null){
			error($"uses the texture {particle.texture}, which isn't in Resources/{TEXTURE_RESPATH}");
			return null;
		}

		material = new Material(baseMaterial);
		material.name = $"Particle {particle.texture}";
		material.SetTexture(TEXTURE_PROPERTY, texture);

		// Sets HDRP's keywords, render states and queue for the graph's transparent surface
		HDMaterial.ValidateMaterial(material);

		return material;
	}

	private static Vector2 ReadRange(float[] values, string field, Vector2 fallback, bool required, Action<string> error){
		if(values == null || values.Length == 0){
			if(required)
				error($"has no {field} range");
			return fallback;
		}

		if(values.Length != 2){
			error($"{field} must be a [min, max] range");
			return fallback;
		}

		return new Vector2(values[0], values[1]);
	}

	private static Color ReadColor(float[] values, string block, Action<string> error){
		if(values == null || values.Length == 0)
			return Color.white;

		if(values.Length != 3 && values.Length != 4){
			error($"variant {block} must have a [r, g, b] or [r, g, b, a] tint");
			return Color.white;
		}

		return new Color(values[0], values[1], values[2], values.Length == 4 ? values[3] : 1f);
	}
}
