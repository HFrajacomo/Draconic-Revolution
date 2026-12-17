using UnityEngine;

/*
A WeatherState forced on the world by the SetWeather command
	Kept by the Server (ChunkLoader_Server, saved in the World Data File) and sent to clients (WEATHEROVERRIDE), whose WeatherCast blends it into
	the natural weather. Times are absolute world minutes (TimeOfDay.GetWorldMinute)

	The forced state eases in over EASE_IN_MINUTES from startMinute, holds until endMinute and eases back into the natural weather over EASE_OUT_MINUTES,
	so the sky passes through the states in between instead of snapping. The forced state keeps its natural chance of rain
*/
public struct WeatherOverride {
	public static readonly int DURATION_MINUTES = 240; // 4 in-game hours
	public static readonly int EASE_IN_MINUTES = 10;
	public static readonly int EASE_OUT_MINUTES = 30;

	public bool active;
	public WeatherState state;
	public long startMinute;
	public long endMinute;

	public WeatherOverride(WeatherState state, long startMinute, long endMinute){
		this.active = true;
		this.state = state;
		this.startMinute = startMinute;
		this.endMinute = endMinute;
	}

	// Forces a state from now on, for DURATION_MINUTES
	public static WeatherOverride Create(WeatherState state, long now){
		return new WeatherOverride(state, now, now + DURATION_MINUTES);
	}

	// Forces the same state again for DURATION_MINUTES from now. Starts from its current share, so it doesn't ease in from zero again
	public WeatherOverride Renewed(long now){
		long start = now - (long)Mathf.Round(GetLinearShare(now) * EASE_IN_MINUTES);
		return new WeatherOverride(this.state, start, now + DURATION_MINUTES);
	}

	// Ends the override now, easing back into the natural weather
	public WeatherOverride EndingAt(long now){
		WeatherOverride ending = this;
		ending.endMinute = System.Math.Min(this.endMinute, now);
		return ending;
	}

	// Same override moved by a clock jump (SetTime), so it keeps its remaining duration
	public WeatherOverride Shifted(long minutes){
		WeatherOverride shifted = this;
		shifted.startMinute += minutes;
		shifted.endMinute += minutes;
		return shifted;
	}

	// Whether it ended and eased out completely, so it can be forgotten
	public bool IsExpired(long now){
		return !this.active || now >= this.endMinute + EASE_OUT_MINUTES;
	}

	// Whether the forced state is still being held or eased into (not easing out)
	public bool IsHeld(long now){
		return this.active && now < this.endMinute;
	}

	// Share of the forced state in the weather at a world minute (fraction included), from 0 to 1
	public float GetWeight(double minute){
		return Mathf.SmoothStep(0f, 1f, GetLinearShare(minute));
	}

	// Progress of the ease in or out, from 0 to 1, before smoothing
	private float GetLinearShare(double minute){
		if(!this.active)
			return 0f;

		float easeIn = Mathf.Clamp01((float)((minute - this.startMinute) / EASE_IN_MINUTES));
		float easeOut = Mathf.Clamp01(1f - (float)((minute - this.endMinute) / EASE_OUT_MINUTES));

		return Mathf.Min(easeIn, easeOut);
	}
}
