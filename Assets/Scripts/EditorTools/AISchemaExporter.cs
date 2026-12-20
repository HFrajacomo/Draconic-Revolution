#if UNITY_EDITOR

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

/*
Writes the schema the AI Editor (DevScripts/AIEditor) builds its forms from: every AI document, every kind of the AITypeRegistry
with its classes, and every field of those classes, with their [AIDoc], [AIChild], [AIRef], [AIEnum] and [AIOptional] attributes and defaults
	Runs after each domain reload, but only exports when the AI scripts changed:
		1. It lists the scripts and takes their newest write time and their count (about 1-3 ms). If they match the schema's, it stops
		2. Otherwise it hashes their contents. The same hash only refreshes the times in the schema. A new hash exports the schema
	The editor's server hashes the same files the same way, so it can tell when the schema is older than the code
	Editor Tools > AI Editor > Export Schema always exports
	Warns about classes and JSON fields without an [AIDoc], so every new behaviour gets documented in the editor
*/
[InitializeOnLoad]
public static class AISchemaExporter{
	// Scripts the schema is made from. The AI Editor's server (ai_editor.py, SOURCE_FOLDERS and SOURCE_FILES) must list the same ones
	private static readonly string[] SOURCE_FOLDERS = {"Assets/Scripts/AI", "Assets/Scripts/Combat"};
	private static readonly string[] SOURCE_FILES = {"Assets/Scripts/Loading/Helper/AITypeRegistry.cs", "Assets/Scripts/Loading/Helper/AITypeTable.cs"};
	private static readonly string SCHEMA_PATH = "DevScripts/AIEditor/schema/ai_schema.json";
	private static readonly int SCHEMA_VERSION = 1;

	private static readonly Regex TICKS_REGEX = new Regex("\"newestTicks\":\\s*(\\d+)");
	private static readonly Regex COUNT_REGEX = new Regex("\"count\":\\s*(\\d+)");
	private static readonly Regex HASH_REGEX = new Regex("\"hash\":\\s*\"([0-9a-f]+)\"");


	static AISchemaExporter(){
		EditorApplication.delayCall += () => Export(false);
	}

	[MenuItem("Editor Tools/AI Editor/Export Schema")]
	private static void ExportFromMenu(){
		Export(true);
	}

	private static void Export(bool force){
		try{
			string root = Directory.GetParent(Application.dataPath).FullName;
			string schemaFile = Path.Combine(root, SCHEMA_PATH);
			List<string> sources = ListSources(root);
			long newestTicks = 0;
			string previous = File.Exists(schemaFile) ? File.ReadAllText(schemaFile) : null;
			string head = previous == null ? "" : previous.Substring(0, Math.Min(previous.Length, 2000));
			string hash;

			foreach(string source in sources)
				newestTicks = Math.Max(newestTicks, File.GetLastWriteTimeUtc(Path.Combine(root, source)).Ticks);

			if(!force && previous != null && ReadLong(TICKS_REGEX, head) == newestTicks && ReadLong(COUNT_REGEX, head) == sources.Count)
				return;

			hash = HashSources(root, sources);

			// Same code with newer times (a checkout): only the times are refreshed, so the next reload stops at step 1
			if(!force && previous != null && HASH_REGEX.Match(head).Groups[1].Value == hash){
				string refreshed = TICKS_REGEX.Replace(previous, "\"newestTicks\": " + newestTicks, 1);
				refreshed = COUNT_REGEX.Replace(refreshed, "\"count\": " + sources.Count, 1);
				File.WriteAllText(schemaFile, refreshed, new UTF8Encoding(false));
				return;
			}

			List<string> warnings = new List<string>();
			string json = BuildSchema(hash, newestTicks, sources.Count, warnings);

			Directory.CreateDirectory(Path.GetDirectoryName(schemaFile));
			File.WriteAllText(schemaFile, json, new UTF8Encoding(false));
			Debug.Log("[AISchemaExporter] Exported the AI Editor schema to " + SCHEMA_PATH);

			if(warnings.Count > 0)
				Debug.LogWarning("[AISchemaExporter] Missing [AIDoc] (the AI Editor shows these without a description):\n" + string.Join("\n", warnings));
		}
		catch(Exception e){
			Debug.LogError("[AISchemaExporter] Couldn't export the AI Editor schema: " + e);
		}
	}

	// Paths relative to the project, with '/', sorted the same way as the AI Editor's server (ordinal)
	private static List<string> ListSources(string root){
		List<string> sources = new List<string>();

		foreach(string folder in SOURCE_FOLDERS){
			string full = Path.Combine(root, folder);

			if(!Directory.Exists(full))
				continue;

			foreach(string file in Directory.GetFiles(full, "*.cs", SearchOption.AllDirectories))
				sources.Add(file.Substring(root.Length + 1).Replace('\\', '/'));
		}

		foreach(string file in SOURCE_FILES){
			if(File.Exists(Path.Combine(root, file)))
				sources.Add(file);
		}

		sources.Sort(string.CompareOrdinal);
		return sources;
	}

	// SHA-1 of every source: its path, a newline, its bytes and a newline
	private static string HashSources(string root, List<string> sources){
		using(SHA1 sha = SHA1.Create()){
			byte[] newline = Encoding.UTF8.GetBytes("\n");

			foreach(string source in sources){
				byte[] name = Encoding.UTF8.GetBytes(source);
				byte[] content = File.ReadAllBytes(Path.Combine(root, source));

				sha.TransformBlock(name, 0, name.Length, null, 0);
				sha.TransformBlock(newline, 0, newline.Length, null, 0);
				sha.TransformBlock(content, 0, content.Length, null, 0);
				sha.TransformBlock(newline, 0, newline.Length, null, 0);
			}

			sha.TransformFinalBlock(new byte[0], 0, 0);

			StringBuilder builder = new StringBuilder();

			foreach(byte b in sha.Hash)
				builder.Append(b.ToString("x2"));

			return builder.ToString();
		}
	}

	private static long ReadLong(Regex regex, string text){
		Match match = regex.Match(text);
		long value;

		if(match.Success && long.TryParse(match.Groups[1].Value, out value))
			return value;

		return -1;
	}

	// Schema -----------------------------------------------

	private static string BuildSchema(string hash, long newestTicks, int count, List<string> warnings){
		JsonObject schema = new JsonObject();
		JsonObject fingerprint = new JsonObject();
		List<object> documents = new List<object>();
		List<object> kinds = new List<object>();
		JsonObject classes = new JsonObject();
		Queue<Type> pending = new Queue<Type>();
		HashSet<Type> seen = new HashSet<Type>();
		Dictionary<Type, string> kindOfBase = new Dictionary<Type, string>();

		fingerprint.Add("hash", hash);
		fingerprint.Add("newestTicks", newestTicks);
		fingerprint.Add("count", count);

		schema.Add("fingerprint", fingerprint);
		schema.Add("version", SCHEMA_VERSION);
		schema.Add("generated", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));

		foreach(AITypeTable table in AITypeRegistry.KINDS)
			kindOfBase[table.GetBaseType()] = table.kind;

		foreach(Type type in typeof(AITypeRegistry).Assembly.GetTypes()){
			AIDocumentAttribute document = type.GetCustomAttribute<AIDocumentAttribute>(false);

			if(document == null)
				continue;

			JsonObject entry = new JsonObject();
			entry.Add("title", document.title);
			entry.Add("class", type.Name);
			entry.Add("path", document.path);
			entry.Add("listFile", document.listFile);
			entry.Add("appendOnly", document.appendOnly);
			documents.Add(entry);
			Enqueue(type, pending, seen);
		}

		foreach(AITypeTable table in AITypeRegistry.KINDS){
			JsonObject kind = new JsonObject();
			List<object> types = new List<object>();
			AIDocAttribute baseDoc = table.GetBaseType().GetCustomAttribute<AIDocAttribute>(false);

			for(int i=0; i < table.Count(); i++){
				JsonObject entry = new JsonObject();
				entry.Add("name", table.GetName(i));
				entry.Add("class", table.GetEntryType(i).Name);

				// Actions: whether it runs over many ticks (only states can run those, rules fire instant ones)
				if(typeof(AIAction).IsAssignableFrom(table.GetEntryType(i)) && !table.GetEntryType(i).IsAbstract)
					entry.Add("durative", ((AIAction)Activator.CreateInstance(table.GetEntryType(i))).IsDurative());

				types.Add(entry);
				Enqueue(table.GetEntryType(i), pending, seen);
			}

			kind.Add("kind", table.kind);
			kind.Add("label", table.label);
			kind.Add("base", table.GetBaseType().Name);
			kind.Add("doc", baseDoc == null ? "" : baseDoc.text);
			kind.Add("types", types);
			kinds.Add(kind);
		}

		while(pending.Count > 0){
			Type type = pending.Dequeue();
			classes.Add(type.Name, DescribeClass(type, kindOfBase, pending, seen, warnings));
		}

		schema.Add("documents", documents);
		schema.Add("kinds", kinds);
		schema.Add("classes", classes);

		StringBuilder builder = new StringBuilder();
		WriteJson(builder, schema, 0);
		builder.Append('\n');
		return builder.ToString();
	}

	private static void Enqueue(Type type, Queue<Type> pending, HashSet<Type> seen){
		if(seen.Add(type))
			pending.Enqueue(type);
	}

	private static JsonObject DescribeClass(Type type, Dictionary<Type, string> kindOfBase, Queue<Type> pending, HashSet<Type> seen, List<string> warnings){
		JsonObject entry = new JsonObject();
		List<object> fields = new List<object>();
		AIDocAttribute doc = type.GetCustomAttribute<AIDocAttribute>(false);
		object instance = null;
		bool polymorphic = false;

		if(doc == null)
			warnings.Add(type.Name);

		if(!type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null)
			instance = Activator.CreateInstance(type);

		foreach(FieldInfo field in GetFieldsInOrder(type)){
			AIChildAttribute child = field.GetCustomAttribute<AIChildAttribute>(false);
			bool serialized = !field.IsNotSerialized && (field.IsPublic || field.GetCustomAttribute<SerializeField>(false) != null);

			if(!serialized && child == null)
				continue;

			// The "type" of a polymorphic class picks the class: the editor writes it from the kind
			if(field.Name == "type" && kindOfBase.ContainsKey(field.DeclaringType)){
				polymorphic = true;
				continue;
			}

			fields.Add(DescribeField(type, field, child, instance, kindOfBase, pending, seen, warnings));
		}

		entry.Add("doc", doc == null ? "" : doc.text);
		entry.Add("polymorphic", polymorphic);
		entry.Add("fields", fields);
		return entry;
	}

	// Base class fields first, each class in declaration order
	private static List<FieldInfo> GetFieldsInOrder(Type type){
		List<Type> chain = new List<Type>();
		List<FieldInfo> fields = new List<FieldInfo>();

		for(Type t = type; t != null && t != typeof(object); t = t.BaseType)
			chain.Insert(0, t);

		foreach(Type t in chain){
			FieldInfo[] declared = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
			Array.Sort(declared, (a, b) => a.MetadataToken.CompareTo(b.MetadataToken));
			fields.AddRange(declared);
		}

		return fields;
	}

	private static JsonObject DescribeField(Type owner, FieldInfo field, AIChildAttribute child, object instance, Dictionary<Type, string> kindOfBase,
		Queue<Type> pending, HashSet<Type> seen, List<string> warnings){

		JsonObject entry = new JsonObject();
		AIDocAttribute doc = field.GetCustomAttribute<AIDocAttribute>(false);
		AIRefAttribute reference = field.GetCustomAttribute<AIRefAttribute>(false);
		AIEnumAttribute enumeration = field.GetCustomAttribute<AIEnumAttribute>(false);
		Type type = field.FieldType;
		bool isArray = type.IsArray || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>));
		Type element = type.IsArray ? type.GetElementType() : (isArray ? type.GetGenericArguments()[0] : type);

		if(doc == null)
			warnings.Add(owner.Name + "." + field.Name);

		entry.Add("key", field.Name);
		entry.Add("doc", doc == null ? "" : doc.text);
		entry.Add("optional", field.GetCustomAttribute<AIOptionalAttribute>(false) != null);
		entry.Add("array", isArray);

		if(child != null && child.kind != null){
			entry.Add("type", "child");
			entry.Add("of", child.kind);
		}
		else if(child != null || IsDataClass(element)){
			entry.Add("type", "object");
			entry.Add("of", element.Name);
			Enqueue(element, pending, seen);

			// A field of a kind's base type without a kind would hide the "type": use [AIChild(kind)]
			if(kindOfBase.ContainsKey(element))
				warnings.Add(owner.Name + "." + field.Name + " holds a " + element.Name + ": mark it [AIChild(\"" + kindOfBase[element] + "\")]");
		}
		else
			entry.Add("type", PrimitiveName(element));

		if(reference != null)
			entry.Add("ref", reference.kind);

		if(field.GetCustomAttribute<AIColorAttribute>(false) != null)
			entry.Add("color", true);

		if(enumeration != null)
			entry.Add("values", new List<object>(enumeration.enumType != null ? Enum.GetNames(enumeration.enumType) : enumeration.values));
		else if(element.IsEnum)
			entry.Add("values", new List<object>(Enum.GetNames(element)));

		if(instance != null && child == null && !IsDataClass(element))
			entry.Add("default", DefaultValue(field.GetValue(instance), element, isArray));

		return entry;
	}

	private static bool IsDataClass(Type type){
		return type.IsClass && type != typeof(string) && type.GetCustomAttribute<SerializableAttribute>(false) != null;
	}

	private static string PrimitiveName(Type type){
		if(type == typeof(int) || type == typeof(short) || type == typeof(byte) || type == typeof(long) || type == typeof(ushort) || type == typeof(uint) || type == typeof(sbyte))
			return "int";
		if(type == typeof(float) || type == typeof(double))
			return "float";
		if(type == typeof(bool))
			return "bool";
		if(type == typeof(string))
			return "string";
		if(type == typeof(Vector3))
			return "vector3";
		if(type == typeof(Vector2))
			return "vector2";
		if(type.IsEnum)
			return "enum";

		return "unknown:" + type.Name;
	}

	private static object DefaultValue(object value, Type element, bool isArray){
		if(isArray){
			List<object> list = new List<object>();

			if(value is IEnumerable enumerable){
				foreach(object item in enumerable)
					list.Add(DefaultValue(item, element, false));
			}

			return list;
		}

		if(value == null)
			return element == typeof(string) ? "" : null;
		if(value is Vector3 v3){
			JsonObject obj = new JsonObject();
			obj.Add("x", v3.x);
			obj.Add("y", v3.y);
			obj.Add("z", v3.z);
			return obj;
		}
		if(value is Vector2 v2){
			JsonObject obj = new JsonObject();
			obj.Add("x", v2.x);
			obj.Add("y", v2.y);
			return obj;
		}
		if(value is Enum)
			return value.ToString();

		return value;
	}

	// JSON writing ------------------------------------------

	// An object that keeps the order its keys were added in
	private class JsonObject{
		public readonly List<string> keys = new List<string>();
		public readonly List<object> values = new List<object>();

		public void Add(string key, object value){
			this.keys.Add(key);
			this.values.Add(value);
		}
	}

	private static void WriteJson(StringBuilder builder, object value, int depth){
		if(value == null)
			builder.Append("null");
		else if(value is string text)
			WriteString(builder, text);
		else if(value is bool flag)
			builder.Append(flag ? "true" : "false");
		else if(value is float f)
			builder.Append(f.ToString("R", CultureInfo.InvariantCulture));
		else if(value is double d)
			builder.Append(d.ToString("R", CultureInfo.InvariantCulture));
		else if(value is JsonObject obj){
			if(obj.keys.Count == 0){
				builder.Append("{}");
				return;
			}

			builder.Append("{\n");

			for(int i=0; i < obj.keys.Count; i++){
				builder.Append(' ', (depth + 1) * 2);
				WriteString(builder, obj.keys[i]);
				builder.Append(": ");
				WriteJson(builder, obj.values[i], depth + 1);
				builder.Append(i < obj.keys.Count - 1 ? ",\n" : "\n");
			}

			builder.Append(' ', depth * 2);
			builder.Append('}');
		}
		else if(value is IList list){
			if(list.Count == 0){
				builder.Append("[]");
				return;
			}

			builder.Append("[\n");

			for(int i=0; i < list.Count; i++){
				builder.Append(' ', (depth + 1) * 2);
				WriteJson(builder, list[i], depth + 1);
				builder.Append(i < list.Count - 1 ? ",\n" : "\n");
			}

			builder.Append(' ', depth * 2);
			builder.Append(']');
		}
		else if(value is IFormattable number)
			builder.Append(number.ToString(null, CultureInfo.InvariantCulture));
		else
			WriteString(builder, value.ToString());
	}

	private static void WriteString(StringBuilder builder, string text){
		builder.Append('"');

		foreach(char c in text){
			switch(c){
				case '"': builder.Append("\\\""); break;
				case '\\': builder.Append("\\\\"); break;
				case '\n': builder.Append("\\n"); break;
				case '\r': builder.Append("\\r"); break;
				case '\t': builder.Append("\\t"); break;
				default:
					if(c < 0x20)
						builder.Append("\\u").Append(((int)c).ToString("x4"));
					else
						builder.Append(c);
					break;
			}
		}

		builder.Append('"');
	}
}

#endif
