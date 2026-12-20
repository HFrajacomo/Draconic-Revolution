using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/*
Minimal JSON navigation that lets JsonUtility read polymorphic data
	JsonUtility can't create a subclass from a field of an abstract type, so polymorphic elements carry a "type" field:
	their raw text is found here, the "type" picks the class (AITypeRegistry) and JsonUtility fills it
	Input must have its comments removed (JsonFormatter.RemoveComments)
*/
public static class PolymorphicJson{
	// Raw text of the value of a top-level key of an object, or null if the key isn't there
	public static string GetValue(string obj, string key){
		int i = OpenObject(obj);
		string currentKey;
		int valueStart, valueEnd;

		while(NextMember(obj, ref i, out currentKey, out valueStart, out valueEnd)){
			if(currentKey == key)
				return obj.Substring(valueStart, valueEnd - valueStart);
		}

		return null;
	}

	// Unquoted value of a top-level string key, or null
	public static string GetString(string obj, string key){
		string value = GetValue(obj, key);

		if(value == null)
			return null;

		value = value.Trim();

		if(value.Length >= 2 && value[0] == '"' && value[value.Length-1] == '"')
			return value.Substring(1, value.Length - 2);

		return value;
	}

	public static string GetTypeName(string obj){
		return GetString(obj, "type");
	}

	// Keys of the top level of an object
	public static List<string> GetKeys(string obj){
		List<string> keys = new List<string>();
		int i = OpenObject(obj);
		string key;
		int valueStart, valueEnd;

		while(NextMember(obj, ref i, out key, out valueStart, out valueEnd))
			keys.Add(key);

		return keys;
	}

	// Raw text of every element of an array. A null array gives an empty list
	public static List<string> SplitArray(string array){
		List<string> elements = new List<string>();

		if(array == null)
			return elements;

		int i = SkipWhitespace(array, 0);
		int start;

		if(i >= array.Length || array[i] != '[')
			throw new DeserializationErrorException($"[PolymorphicJson] Expected an array but found: {Preview(array)}");

		i++;

		while(true){
			i = SkipWhitespace(array, i);

			if(i >= array.Length)
				throw new DeserializationErrorException($"[PolymorphicJson] Unterminated array: {Preview(array)}");
			if(array[i] == ']')
				break;
			if(array[i] == ','){
				i++;
				continue;
			}

			start = i;
			i = SkipValue(array, i);
			elements.Add(array.Substring(start, i - start));
		}

		return elements;
	}

	/*
	Warns about keys of an object that the target class doesn't have, since JsonUtility silently ignores them (usually a typo)
		extraKeys are keys read by hand (polymorphic children). "type" is always accepted
	*/
	public static void WarnUnknownKeys(string obj, Type target, string context, params string[] extraKeys){
		FieldInfo[] fields = target.GetFields(BindingFlags.Public | BindingFlags.Instance);
		List<string> keys = GetKeys(obj);
		bool found;

		foreach(string key in keys){
			if(key == "type")
				continue;

			found = false;

			for(int i=0; i < fields.Length; i++){
				if(!fields[i].IsNotSerialized && fields[i].Name == key){
					found = true;
					break;
				}
			}

			for(int i=0; !found && i < extraKeys.Length; i++){
				if(extraKeys[i] == key)
					found = true;
			}

			if(!found)
				Debug.LogWarning($"[PolymorphicJson] {context}: unknown field \"{key}\" in {target.Name}. It was ignored");
		}
	}

	private static int OpenObject(string obj){
		int i = SkipWhitespace(obj, 0);

		if(i >= obj.Length || obj[i] != '{')
			throw new DeserializationErrorException($"[PolymorphicJson] Expected an object but found: {Preview(obj)}");

		return i + 1;
	}

	// Reads the next "key": value of an object. Returns false at the end of the object
	private static bool NextMember(string obj, ref int i, out string key, out int valueStart, out int valueEnd){
		int keyEnd;

		key = null;
		valueStart = 0;
		valueEnd = 0;

		while(true){
			i = SkipWhitespace(obj, i);

			if(i >= obj.Length)
				throw new DeserializationErrorException($"[PolymorphicJson] Unterminated object: {Preview(obj)}");
			if(obj[i] == '}')
				return false;
			if(obj[i] == ','){
				i++;
				continue;
			}
			break;
		}

		if(obj[i] != '"')
			throw new DeserializationErrorException($"[PolymorphicJson] Expected a key at position {i} of: {Preview(obj)}");

		keyEnd = SkipString(obj, i);
		key = obj.Substring(i + 1, keyEnd - i - 2);
		i = SkipWhitespace(obj, keyEnd);

		if(i >= obj.Length || obj[i] != ':')
			throw new DeserializationErrorException($"[PolymorphicJson] Expected ':' after key \"{key}\" in: {Preview(obj)}");

		i = SkipWhitespace(obj, i + 1);
		valueStart = i;
		valueEnd = SkipValue(obj, i);
		i = valueEnd;
		return true;
	}

	// Returns the index right after the value that starts at i
	private static int SkipValue(string s, int i){
		char c = s[i];

		if(c == '"')
			return SkipString(s, i);

		if(c == '{' || c == '['){
			int depth = 0;

			while(i < s.Length){
				c = s[i];

				if(c == '"'){
					i = SkipString(s, i);
					continue;
				}
				if(c == '{' || c == '[')
					depth++;
				else if(c == '}' || c == ']'){
					depth--;

					if(depth == 0)
						return i + 1;
				}

				i++;
			}

			throw new DeserializationErrorException($"[PolymorphicJson] Unterminated value in: {Preview(s)}");
		}

		// Number, true, false or null
		while(i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']' && !char.IsWhiteSpace(s[i]))
			i++;

		return i;
	}

	// i is at the opening quote. Returns the index right after the closing quote
	private static int SkipString(string s, int i){
		i++;

		while(i < s.Length){
			if(s[i] == '\\'){
				i += 2;
				continue;
			}
			if(s[i] == '"')
				return i + 1;

			i++;
		}

		throw new DeserializationErrorException($"[PolymorphicJson] Unterminated string in: {Preview(s)}");
	}

	private static int SkipWhitespace(string s, int i){
		while(i < s.Length && char.IsWhiteSpace(s[i]))
			i++;

		return i;
	}

	private static string Preview(string s){
		if(s == null)
			return "null";

		s = s.Trim();
		return s.Length > 80 ? s.Substring(0, 80) + "..." : s;
	}
}
