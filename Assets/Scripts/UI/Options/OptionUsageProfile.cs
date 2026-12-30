using System;

// The ratings of a setting in Resources/UI/OPTIONS_USAGE.json, from its lowest value to its highest
[Serializable]
public class OptionUsageProfile{
	public string name;
	public OptionRating[] ratings = new OptionRating[0];


	// The rating of a value: the last one that starts at it or before it
	public OptionRating Get(int value){
		OptionRating found = new OptionRating();

		foreach(OptionRating rating in this.ratings){
			if(rating.from <= value)
				found = rating;
		}

		return found;
	}
}
