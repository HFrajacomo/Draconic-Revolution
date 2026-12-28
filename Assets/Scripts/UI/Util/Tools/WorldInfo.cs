using System;
using System.Collections.Generic;
using System.IO;

/*
Client only. What the Select World menu says about a world, read from its folder
	It only reads, and closes every file at once: the Server can't open a world whose files are in use. The local Server also keeps them for a moment after
	the player leaves, and until then ReadClock and ReadDetails return false, and can be called again
*/
public class WorldInfo{
	private static readonly string WORLD_FILE = "world.wdat";
	private static readonly string PICTURE_FILE = "world_screenshot.png";
	private static readonly int CLOCK_SIZE = 11; // Seed and time, the start of the file. It's all that a world that was never played has

	public readonly string name;
	public DateTime lastPlayed; // When it was created, if it was never played
	public bool wasPlayed = false;

	// From ReadClock
	public bool hasClock = false; // False if the world has no data yet either
	public int seed;
	public uint day; // The first one is 0
	public byte hour;
	public byte minute;

	// From ReadDetails
	public CharacterSheet character; // null without one
	public long size; // Of all of its files, in bytes. Always known

	private bool readClock = false;
	private bool readDetails = false;


	public WorldInfo(string name){
		FileInfo world = new FileInfo(GetFolder(name) + WORLD_FILE);
		FileInfo picture = new FileInfo(GetFolder(name) + PICTURE_FILE);

		this.name = name;
		this.lastPlayed = world.Exists ? world.LastWriteTime : Directory.GetCreationTime(GetFolder(name));

		// The Server may still be writing its file, but the picture is taken when the player leaves
		if(picture.Exists && picture.LastWriteTime > this.lastPlayed)
			this.lastPlayed = picture.LastWriteTime;

		this.wasPlayed = picture.Exists || (world.Exists && world.Length > CLOCK_SIZE);
	}

	// Every world, the last played ones first
	public static List<WorldInfo> GetWorlds(){
		List<WorldInfo> worlds = new List<WorldInfo>();

		if(Directory.Exists(EnvironmentVariablesCentral.saveDir)){
			foreach(string folder in Directory.GetDirectories(EnvironmentVariablesCentral.saveDir))
				worlds.Add(new WorldInfo(Path.GetFileName(folder)));
		}

		worlds.Sort((a, b) => b.lastPlayed.CompareTo(a.lastPlayed));
		return worlds;
	}

	public bool IsClockRead(){return this.readClock;}
	public bool AreDetailsRead(){return this.readDetails;}

	// Reads the seed and the time of the world. False if the file is in use
	public bool ReadClock(){
		string path = GetFolder(this.name) + WORLD_FILE;
		byte[] data = new byte[CLOCK_SIZE];

		if(this.readClock)
			return true;

		try{
			if(File.Exists(path)){
				using(FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
					this.hasClock = stream.Read(data, 0, CLOCK_SIZE) == CLOCK_SIZE;
			}
		}
		catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){
			return false;
		}

		// See RegionFileHandler.SaveWorld
		this.seed = (data[0] << 24) | (data[1] << 16) | (data[2] << 8) | data[3];
		this.day = ((uint)data[4] << 24) | ((uint)data[5] << 16) | ((uint)data[6] << 8) | data[7];
		this.hour = data[8];
		this.minute = data[9];
		this.readClock = true;
		return true;
	}

	// Reads the character of the player and the size of the world. False if the files are in use, when only the size is known
	public bool ReadDetails(ulong account){
		if(this.readDetails)
			return true;

		try{
			this.size = GetSize(this.name);
			this.character = CharacterFileHandler.ReadCharacter(this.name, account);
		}
		catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){
			return false;
		}

		this.readDetails = true;
		return true;
	}

	// Of every file of a world, in bytes
	public static long GetSize(string name){
		long total = 0;

		foreach(FileInfo file in new DirectoryInfo(GetFolder(name)).EnumerateFiles("*", SearchOption.AllDirectories))
			total += file.Length;

		return total;
	}

	private static string GetFolder(string name){return EnvironmentVariablesCentral.saveDir + name + "/";}
}