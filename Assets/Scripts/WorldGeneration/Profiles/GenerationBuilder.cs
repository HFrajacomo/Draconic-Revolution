using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

/*
Turns profile JSON data into blittable generation data: validates splines, resolves voxel names into codes and packs splines and block lists
into flat buffers that Burst jobs can read. Errors name the file and field and mark the build as failed
*/
public class GenerationBuilder{
	private List<float> splines = new List<float>();
	private List<ushort> blocks = new List<ushort>();

	public string file;
	public bool failed = false;

	public void Error(string message){
		Debug.LogError($"[{this.file}] {message}");
		this.failed = true;
	}

	public void Warning(string message){
		Debug.LogWarning($"[{this.file}] {message}");
	}

	public ushort Block(string name, string field){
		if(string.IsNullOrEmpty(name)){
			Error($"{field}: a voxel name is required");
			return 0;
		}
		if(!VoxelLoader.HasVoxel(name)){
			Error($"{field}: voxel '{name}' isn't registered in BLOCK_LIST or OBJECT_LIST");
			return 0;
		}

		return VoxelLoader.GetBlockID(name);
	}

	// Adds a list of voxels to the block buffer and returns its offset
	public int AddBlocks(string[] names, string field){
		int offset = this.blocks.Count;

		if(names == null)
			return offset;

		for(int i=0; i < names.Length; i++)
			this.blocks.Add(Block(names[i], $"{field}[{i}]"));

		return offset;
	}

	public int AddBlock(ushort code){
		this.blocks.Add(code);
		return this.blocks.Count-1;
	}

	public int BlockCount(){return this.blocks.Count;}

	public SplineRef Add(SplineProfile spline, string field){
		SplineRef reference = new SplineRef();

		if(spline == null){
			Error($"{field}: spline is missing");
			return reference;
		}

		if(!Enum.TryParse(spline.mode, out reference.mode)){
			Error($"{field}.mode: '{spline.mode}' isn't a spline mode ({string.Join(", ", Enum.GetNames(typeof(SplineMode)))})");
			return reference;
		}

		if(!ValidateKnots(spline.x, spline.y, $"{field}"))
			return reference;

		reference.roundUp = spline.roundUp;
		reference.count = spline.x.Length;
		reference.xOffset = AddFloats(spline.x);
		reference.yOffset = AddFloats(spline.y);

		return reference;
	}

	public NestedSplineRef Add(NestedSplineProfile spline, string field){
		NestedSplineRef reference = new NestedSplineRef();

		if(spline == null || spline.keys == null || spline.x == null || spline.rows == null){
			Error($"{field}: needs 'keys', 'x' and 'rows'");
			return reference;
		}
		if(spline.keys.Length < 1 || !IsIncreasing(spline.keys)){
			Error($"{field}.keys: needs at least 1 key, in increasing order");
			return reference;
		}
		if(spline.rows.Length != spline.keys.Length){
			Error($"{field}.rows: needs one row per key ({spline.keys.Length}), but has {spline.rows.Length}");
			return reference;
		}

		for(int i=0; i < spline.rows.Length; i++){
			if(!ValidateKnots(spline.x, spline.rows[i].y, $"{field}.rows[{i}]"))
				return reference;
		}

		reference.keyCount = spline.keys.Length;
		reference.keyOffset = AddFloats(spline.keys);
		reference.xCount = spline.x.Length;
		reference.xOffset = AddFloats(spline.x);
		reference.rowsOffset = this.splines.Count;

		for(int i=0; i < spline.rows.Length; i++)
			AddFloats(spline.rows[i].y);

		return reference;
	}

	public NativeArray<float> BuildSplines(){
		return new NativeArray<float>(this.splines.ToArray(), Allocator.Persistent);
	}

	public NativeArray<ushort> BuildBlocks(){
		// Jobs can't take empty buffers, so there is always at least one entry
		if(this.blocks.Count == 0)
			this.blocks.Add(0);

		return new NativeArray<ushort>(this.blocks.ToArray(), Allocator.Persistent);
	}

	public bool ParseEnum<T>(string value, string field, out T result) where T : struct{
		if(Enum.TryParse(value, out result) && Enum.IsDefined(typeof(T), result))
			return true;

		Error($"{field}: '{value}' isn't one of {string.Join(", ", Enum.GetNames(typeof(T)))}");
		return false;
	}

	private bool ValidateKnots(float[] x, float[] y, string field){
		if(x == null || y == null){
			Error($"{field}: needs 'x' and 'y' knots");
			return false;
		}
		if(x.Length < 2 || x.Length != y.Length){
			Error($"{field}: needs at least 2 knots and as many 'x' as 'y' values (x: {x.Length}, y: {y.Length})");
			return false;
		}
		if(!IsIncreasing(x)){
			Error($"{field}.x: values must be in strictly increasing order");
			return false;
		}

		return true;
	}

	private bool IsIncreasing(float[] values){
		for(int i=1; i < values.Length; i++){
			if(values[i] <= values[i-1])
				return false;
		}
		return true;
	}

	private int AddFloats(float[] values){
		int offset = this.splines.Count;
		this.splines.AddRange(values);
		return offset;
	}
}
