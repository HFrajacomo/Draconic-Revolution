using System;

/*
Time of day (type "TimeOfDay"): passes from "from" (included) to "to" (excluded), as "HH:MM" of the Server's clock
	A range that ends before it starts goes past midnight ("19:00" to "05:00" is the night)
*/
[AIDoc("Passes from from (included) to to (excluded) of the Server's clock. A range that ends before it starts goes past midnight")]
[Serializable]
public class SC_TimeOfDay : SpawnCondition{
	[AIDoc("Start, included (HH:MM)")]
	public string from;
	[AIDoc("End, excluded (HH:MM)")]
	public string to;

	[NonSerialized] private int fromMinute;
	[NonSerialized] private int toMinute;


	public override void PostDeserialize(string context){
		this.fromMinute = ParseTime(this.from, context);
		this.toMinute = ParseTime(this.to, context);

		if(this.fromMinute == this.toMinute)
			throw new DeserializationErrorException($"[SC_TimeOfDay] {context}: from and to are the same time");
	}

	public override bool Test(SpawnContext candidate){
		int minute = candidate.minuteOfDay;

		if(this.fromMinute < this.toMinute)
			return minute >= this.fromMinute && minute < this.toMinute;

		return minute >= this.fromMinute || minute < this.toMinute;
	}

	private static int ParseTime(string time, string context){
		string[] parts;
		int hours, minutes;

		if(string.IsNullOrEmpty(time))
			throw new DeserializationErrorException($"[SC_TimeOfDay] {context}: from and to are needed, as \"HH:MM\"");

		parts = time.Split(':');

		if(parts.Length != 2 || !int.TryParse(parts[0], out hours) || !int.TryParse(parts[1], out minutes) || hours < 0 || hours > 23 || minutes < 0 || minutes > 59)
			throw new DeserializationErrorException($"[SC_TimeOfDay] {context}: {time} isn't a time. Use \"HH:MM\", from 00:00 to 23:59");

		return hours * 60 + minutes;
	}
}
