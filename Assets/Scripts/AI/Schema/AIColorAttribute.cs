using System;

/*
Marks a string field holding a color as "#RRGGBB", for the AI Editor: it shows a color picker next to the text
	Metadata only: nothing reads it at runtime
*/
[AttributeUsage(AttributeTargets.Field, Inherited = false)]
public class AIColorAttribute : System.Attribute{
}
