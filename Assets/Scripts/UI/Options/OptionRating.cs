using System;
using UnityEngine;

// What a value of a setting uses, from 0 (nothing, or almost) to MAX (very high). Its fields are explained in Resources/UI/OPTIONS_USAGE.json
[Serializable]
public class OptionRating{
	public static readonly int MAX = 4;

	public int from; // The lowest value it's for, up to the next rating
	public int gpu;
	public int cpu;
	public int vram;
	public int ram;


	// The highest of both in each one
	public static OptionRating Highest(OptionRating a, OptionRating b){
		OptionRating highest = new OptionRating();

		highest.gpu = Mathf.Max(a.gpu, b.gpu);
		highest.cpu = Mathf.Max(a.cpu, b.cpu);
		highest.vram = Mathf.Max(a.vram, b.vram);
		highest.ram = Mathf.Max(a.ram, b.ram);
		return highest;
	}
}
