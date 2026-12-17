using System;

/*
SetWeather <WeatherState>: forces a WeatherState on the Server for the next 4 in-game hours (see WeatherOverride)
	It eases in, holds, and eases back into the natural weather. The forced state keeps its natural chance of rain
	NATURAL ends a forced weather early. The forced weather is saved with the world and sent to every player
*/
public class SetWeatherCommand : ConsoleCommand {
	private static readonly string NATURAL = "NATURAL";
	private static readonly WeatherState[] STATES = new WeatherState[]{WeatherState.RAINY, WeatherState.OVERCAST, WeatherState.CLOUDY2, WeatherState.CLOUDY1, WeatherState.SUNNY};

	public SetWeatherCommand() : base("SetWeather",
		"Forces a weather on the server for the next " + (WeatherOverride.DURATION_MINUTES/60) + " in-game hours, then eases back into the natural weather. The forced weather keeps its natural chance of rain",
		true,
		new ConsoleParameter("WeatherState", "Weather to force. NATURAL ends a forced weather early", GetOptions())){}

	private static string[] GetOptions(){
		string[] options = new string[STATES.Length + 1];

		for(int i=0; i < STATES.Length; i++)
			options[i] = STATES[i].ToString();

		options[STATES.Length] = NATURAL;
		return options;
	}

	protected override bool ValidateArguments(string[] args, out string error){
		WeatherState state;

		if(!IsNatural(args[0]) && !TryParseState(args[0], out state)){
			error = "\"" + args[0] + "\" is not a weather. Use one of: " + string.Join(", ", this.parameters[0].options);
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		long now = context.cl.time.GetWorldMinute();
		WeatherState state;

		if(IsNatural(args[0])){
			if(!context.cl.weatherOverride.IsHeld(now))
				return ConsoleCommandResult.Ok("The weather is already natural");

			context.server.SetWeatherOverride(context.cl.weatherOverride.EndingAt(now));
			SaveWorld(context);

			return ConsoleCommandResult.Ok("The weather is easing back into the natural weather");
		}

		TryParseState(args[0], out state);

		// Forcing the state already forced renews it, without easing in again
		WeatherOverride current = context.cl.weatherOverride;
		WeatherOverride weatherOverride;

		if(current.active && current.state == state && !current.IsExpired(now))
			weatherOverride = current.Renewed(now);
		else
			weatherOverride = WeatherOverride.Create(state, now);

		context.server.SetWeatherOverride(weatherOverride);
		SaveWorld(context);

		return ConsoleCommandResult.Ok("Weather forced to " + state + " until " + FormatWorldMinute(weatherOverride.endMinute));
	}

	private static void SaveWorld(ServerCommandContext context){
		if(context.cl.regionHandler != null)
			context.cl.regionHandler.SaveWorld();
	}

	private static bool IsNatural(string text){
		return string.Equals(text, NATURAL, StringComparison.OrdinalIgnoreCase);
	}

	// Case-insensitive, and only the states that can be forced (not TRANSITION)
	private static bool TryParseState(string text, out WeatherState state){
		for(int i=0; i < STATES.Length; i++){
			if(string.Equals(text, STATES[i].ToString(), StringComparison.OrdinalIgnoreCase)){
				state = STATES[i];
				return true;
			}
		}

		state = WeatherState.SUNNY;
		return false;
	}

	// HH:MM (day N)
	private static string FormatWorldMinute(long minute){
		long day = minute / TimeOfDay.MINUTES_FOR_DAY;
		long minuteOfDay = minute % TimeOfDay.MINUTES_FOR_DAY;

		return (minuteOfDay / 60).ToString("00") + ":" + (minuteOfDay % 60).ToString("00") + " (day " + day + ")";
	}
}
