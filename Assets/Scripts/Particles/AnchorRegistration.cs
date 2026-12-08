using System;
using System.Collections.Generic;

/*
Runtime form of an AnchorProfile. Its index is its position in ANCHOR_LIST and its bit in AnchorLoader.blockAnchorMask
*/
public class AnchorRegistration{
	public static readonly int MAX_RADIUS = 64;
	public static readonly int MAX_VERTICAL_RANGE = 128;

	public readonly string name;
	public readonly int index;
	public readonly ushort[] blocks;
	public readonly AnchorFace face;
	public readonly bool naturalOnly;
	public readonly int radius;
	public readonly int verticalRange;
	public readonly float hysteresis;
	private readonly int[] thresholds;
	private readonly HashSet<ushort> blockSet = new HashSet<ushort>();


	public AnchorRegistration(string name, int index, AnchorProfile profile, Action<string> error){
		AnchorFace parsedFace;
		List<ushort> codes = new List<ushort>();
		ushort code;

		this.name = name;
		this.index = index;
		this.naturalOnly = profile.naturalOnly;
		this.radius = profile.radius;
		this.verticalRange = profile.verticalRange;
		this.hysteresis = profile.hysteresis;

		if(profile.blocks == null || profile.blocks.Length == 0)
			error("has no blocks");
		else{
			foreach(string block in profile.blocks){
				if(!VoxelLoader.HasVoxel(block)){
					error($"watches the unknown block {block}");
					continue;
				}

				code = VoxelLoader.GetBlockID(block);

				if(!VoxelLoader.IsBlock(code)){
					error($"watches {block}, which is an Object. Only blocks can be Anchors");
					continue;
				}

				if(this.blockSet.Add(code))
					codes.Add(code);
			}
		}

		this.blocks = codes.ToArray();

		if(!Enum.TryParse(profile.exposedFace, out parsedFace) || !Enum.IsDefined(typeof(AnchorFace), parsedFace))
			error($"has an unknown exposedFace: {profile.exposedFace}");
		this.face = parsedFace;

		if(this.radius <= 0 || this.radius > MAX_RADIUS)
			error($"radius must be between 1 and {MAX_RADIUS}, but is {this.radius}");
		if(this.verticalRange <= 0 || this.verticalRange > MAX_VERTICAL_RANGE)
			error($"verticalRange must be between 1 and {MAX_VERTICAL_RANGE}, but is {this.verticalRange}");
		if(this.hysteresis <= 0f || this.hysteresis > 1f)
			error($"hysteresis must be above 0 and at most 1, but is {this.hysteresis}");

		if(profile.levels == null || profile.levels.Length == 0){
			error("has no levels");
			this.thresholds = new int[0];
		}
		else{
			this.thresholds = (int[])profile.levels.Clone();

			for(int i=0; i < this.thresholds.Length; i++){
				if(this.thresholds[i] <= 0)
					error($"level {i+1} must have a threshold above 0");
				if(i > 0 && this.thresholds[i] <= this.thresholds[i-1])
					error($"levels must be strictly ascending, but level {i+1} ({this.thresholds[i]}) isn't above level {i} ({this.thresholds[i-1]})");
			}
		}
	}

	public int GetMaxLevel(){return this.thresholds.Length;}
	public int GetThreshold(int level){return this.thresholds[level-1];}
	public bool HasBlock(ushort code){return this.blockSet.Contains(code);}

	/*
	Level of an estimated amount of exposed voxels. Levels up to currentLevel are kept until the estimate drops below
	their threshold * hysteresis, so standing at the edge of a forest doesn't flicker between levels
	*/
	public int GetLevel(float estimate, int currentLevel){
		int level = 0;
		float threshold;

		for(int i=0; i < this.thresholds.Length; i++){
			threshold = this.thresholds[i];

			if(i < currentLevel)
				threshold *= this.hysteresis;

			if(estimate < threshold)
				break;

			level = i+1;
		}

		return level;
	}
}
