using System;

/*
Marks a JSON key that may be left out of the file, for the AI Editor. Leaving it out has a meaning (a derived value, a whole range, no model...),
so the editor only writes it when it's set
	Metadata only: nothing reads it at runtime
*/
[AttributeUsage(AttributeTargets.Field, Inherited = false)]
public class AIOptionalAttribute : System.Attribute{
}
