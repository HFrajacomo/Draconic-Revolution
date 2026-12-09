using System.Collections.Generic;
using System.IO;
using UnityEngine;

public struct RegionFile{
	public string name;
	public string fileFormat;
	public ChunkPos regionPos; // Variable to represent Region coordinates, and not Chunk coordinates
	private float chunkLength;
	private string worldDir;
	private long fileSize;

	// File Data
	public Stream file;
	public Stream indexFile;
	public Stream holeFile;
	public Dictionary<long, long> index;
	public FragmentationHandler fragHandler;

	// Cached Data
	private byte[] cachedIndex;
	private byte[] longArray;
	private byte[] cachedHoles;
	private byte[] emptyHole;

	// Opens the file and adds ".rdf" at the end (Region Data File)
	// Index and hole files use .ind and .hle unless other formats are given, so other region-based files can share a folder
	public RegionFile(string name, string fileFormat, ChunkPos pos, float chunkLen, string worldName="", bool isDefrag=false, string indexFormat=".ind", string holeFormat=".hle"){
		bool isLoaded = true;

		this.name = name;
		this.fileFormat = fileFormat;
		this.regionPos = pos;
		this.chunkLength = chunkLen;
		this.index = new Dictionary<long, long>();

		this.cachedIndex = new byte[16384];
		this.cachedHoles = new byte[16384];
		this.longArray = new byte[8];
		this.emptyHole = new byte[12];

		if(!isDefrag)
			this.worldDir = EnvironmentVariablesCentral.saveDir + World.worldName + "\\";	
		else
			this.worldDir = EnvironmentVariablesCentral.saveDir + worldName + "\\";

		try{
			this.file = File.Open(this.worldDir + name + this.fileFormat, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
		} 
		catch (FileNotFoundException){
			isLoaded = false;
			this.file = File.Open(this.worldDir + name + this.fileFormat, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
		}

		try{
			this.indexFile = File.Open(this.worldDir + name + indexFormat, FileMode.Open);
		} 
		catch (FileNotFoundException){
			isLoaded = false;
			this.indexFile = File.Open(this.worldDir + name + indexFormat, FileMode.Create);
		}

		try{
			this.holeFile = File.Open(this.worldDir + name + holeFormat, FileMode.Open);
		} 
		catch (FileNotFoundException){
			isLoaded = false;
			this.holeFile = File.Open(this.worldDir + name + holeFormat, FileMode.Create);
		}

		this.fragHandler = new FragmentationHandler(isLoaded);

		FileInfo info = new FileInfo(this.worldDir + this.name + this.fileFormat);

		if(info.Exists)
			this.fileSize = info.Length;
		else
			this.fileSize = 0;

		if(isLoaded){
			LoadIndex();
			LoadHoles();

			// The end of the data file is always free, so a lost end of file hole is rebuilt there. Chunks written after the last save of the holes become dead space
			if(this.fragHandler.EnsureInfiniteHole(this.fileSize))
				Debug.LogWarning($"Region file {name}{fileFormat}: its hole file ({holeFormat}) was empty or incomplete, so its free space was rebuilt from the end of the file");
		}
	}

	public long GetFileSize(){return this.fileSize;}

	// Path of the data file. Other streams can read it while it's open (see ChunkReader)
	public string GetFilePath(){return this.worldDir + this.name + this.fileFormat;}


	// Convert to linear Region Chunk Coordinates
	private long GetLinearRegionCoords(ChunkPos pos){
		return (long)(pos.z*chunkLength + pos.x);
	}

	// Overload?
	public void AddHole(long pos, int size, bool infinite=false){
		this.fragHandler.AddHole(pos, size, infinite:infinite);
	}

	// Overload?
	public long FindPosition(int size){
		return this.fragHandler.FindPosition(size);
	}

	// Writes buffer stream to file
	public void Write(long position, byte[] buffer, int size){
		this.file.Seek(position, SeekOrigin.Begin);
		this.file.Write(buffer, 0, size);
		this.file.Flush();
	}

	// Reads from header to buffer stream (Not used in Game Loop)
	public void ReadHeader(long position, byte[] buffer){
		this.file.Seek(position, SeekOrigin.Begin);
		this.file.Read(buffer, 0, RegionFileHandler.chunkHeaderSize);
	}

	// Reads from file to buffer stream (Not used in Game Loop)
	public void Read(long position, byte[] buffer, int bufferOffset, int size){
		this.file.Seek(position, SeekOrigin.Begin);
		this.file.Read(buffer, bufferOffset, size);
	}

	// Reads index data with IND file
	// Read in batches of cachedIndex, so regions can hold more entries than fit in it
	public void LoadIndex(){
		long remaining = this.indexFile.Length - (this.indexFile.Length % 16);
		int toRead, read;
		long a;
		long b;

		this.indexFile.Seek(0, SeekOrigin.Begin);
		this.index.Clear();

		while(remaining > 0){
			toRead = (int)System.Math.Min(remaining, (long)this.cachedIndex.Length);
			read = ReadIndexBatch(toRead);

			for(int i=0; i + 16 <= read; i+=16){
				a = ReadLong(i);
				b = ReadLong(i+8);

				this.index[a] = b;
			}

			if(read < toRead)
				break;

			remaining -= toRead;
		}

		this.indexFile.Seek(0, SeekOrigin.End);
	}

	// Save hole data to the HLE file
	public void SaveHoles(){
		bool done = false;
		int offset = 0;
		int writtenBytes = 0;

		this.holeFile.SetLength(0);
		writtenBytes = this.fragHandler.CacheHoles(offset, ref done);
		this.holeFile.Write(this.fragHandler.cachedHoles, 0, writtenBytes);
		this.holeFile.Flush();

		while(!done){
			offset++;
			writtenBytes = this.fragHandler.CacheHoles(offset, ref done);
			this.holeFile.Write(this.fragHandler.cachedHoles, 0, writtenBytes);
			this.holeFile.Flush();		
		}
	}

	// Save the first hole found in FragHandler to a new file (Not used in Game Loop)
	public void SaveBlankHole(Stream holeFile){
		holeFile.SetLength(0);
		
		this.fragHandler.GetFirstHole().Bytefy(this.emptyHole, 0);
		holeFile.Write(this.emptyHole, 0, 12);
		holeFile.Flush();
	}

	// Loads all DataHole data to Fragment Handlers list
	public void LoadHoles(){
		this.holeFile.Seek(0, SeekOrigin.Begin);

		if(this.holeFile.Length <= 16380){
			this.holeFile.Read(this.cachedHoles, 0, (int)holeFile.Length);
			AddHolesFromBuffer((int)holeFile.Length);
		}
		else{
			int times = 0;

			this.holeFile.Read(this.cachedHoles, 0, 16380);
			AddHolesFromBuffer(16380);
			times++;

			// While there is still data to be read
			while(holeFile.Length - times*16380 >= 16380){
				this.holeFile.Read(this.cachedHoles, 0, 16380);
				AddHolesFromBuffer(16380);
				times++;
			}

			// Reads remnants
			if(holeFile.Length - times*16380 > 0){
				this.holeFile.Read(this.cachedHoles, 0, (int)(holeFile.Length - times*16380));
				AddHolesFromBuffer((int)(holeFile.Length - times*16380));
			}

		}
	}

	// Adds holes read from buffer data
	private void AddHolesFromBuffer(int readBytes){
		long a;
		int b;

		for(int i=0; i < readBytes; i+= 12){
			a = ReadLongHole(i);
			b = ReadIntHole(i+8);

			if(b > 0){
				AddHole(a, b);
			}
			else{
				AddHole(a, -1, infinite:true);
			}
		}
	}

	// Writes all index data to index file
	// Written in batches of cachedIndex, so regions can hold more entries than fit in it
	public void UnloadIndex(){
		int position = 0;

		this.indexFile.SetLength(0);
		this.indexFile.Seek(0, SeekOrigin.Begin);

		foreach(long l in this.index.Keys){
			ReadIndexLong(l, position);
			position += 8;
			ReadIndexLong(this.index[l], position);
			position += 8;

			if(position == this.cachedIndex.Length){
				this.indexFile.Write(this.cachedIndex, 0, position);
				position = 0;
			}
		}

		if(position > 0)
			this.indexFile.Write(this.cachedIndex, 0, position);

		this.indexFile.Flush();
	}

	// Reads the next bytes of the index file to cachedIndex. Returns the amount of bytes read
	private int ReadIndexBatch(int size){
		int read = 0;
		int current;

		while(read < size){
			current = this.indexFile.Read(this.cachedIndex, read, size - read);

			if(current <= 0)
				break;

			read += current;
		}

		return read;
	}

	// Reads a long in byte[] cachedIndex at position n
	private long ReadLong(int pos){
		long a;

		a = cachedIndex[pos];
		a = a << 8;
		a += cachedIndex[pos+1];
		a = a << 8;
		a += cachedIndex[pos+2];
		a = a << 8;
		a += cachedIndex[pos+3];
		a = a << 8;
		a += cachedIndex[pos+4];
		a = a << 8;
		a += cachedIndex[pos+5];
		a = a << 8;
		a += cachedIndex[pos+6];
		a = a << 8;
		a += cachedIndex[pos+7];

		return a;
	}

	// Reads a long in byte[] cachedHoles at position n
	private long ReadLongHole(int pos){
		long a;

		a = this.cachedHoles[pos];
		a = a << 8;
		a += this.cachedHoles[pos+1];
		a = a << 8;
		a += this.cachedHoles[pos+2];
		a = a << 8;
		a += this.cachedHoles[pos+3];
		a = a << 8;
		a += this.cachedHoles[pos+4];
		a = a << 8;
		a += this.cachedHoles[pos+5];
		a = a << 8;
		a += this.cachedHoles[pos+6];
		a = a << 8;
		a += this.cachedHoles[pos+7];

		return a;
	}

	// Reads an int in byte[] cachedIndex at position n
	private int ReadInt(int pos){
		int a;

		a = cachedIndex[pos];
		a = a << 8;
		a += cachedIndex[pos+1];
		a = a << 8;
		a += cachedIndex[pos+2];
		a = a << 8;
		a += cachedIndex[pos+3];

		return a;
	}

	// Reads an int in byte[] cachedHoles at position n
	private int ReadIntHole(int pos){
		int a;

		a = this.cachedHoles[pos];
		a = a << 8;
		a += this.cachedHoles[pos+1];
		a = a << 8;
		a += this.cachedHoles[pos+2];
		a = a << 8;
		a += this.cachedHoles[pos+3];

		return a;
	}

	// Adds a long to cached byte array of index
	private void ReadIndexLong(long l, int position){
		this.cachedIndex[position] = (byte)(l >> 56);
		this.cachedIndex[position+1] = (byte)(l >> 48);
		this.cachedIndex[position+2] = (byte)(l >> 40);
		this.cachedIndex[position+3] = (byte)(l >> 32);
		this.cachedIndex[position+4] = (byte)(l >> 24);
		this.cachedIndex[position+5] = (byte)(l >> 16);
		this.cachedIndex[position+6] = (byte)(l >> 8);
		this.cachedIndex[position+7] = (byte)l;
	}

	// Closes all Streams
	public void Close(){
		UnloadIndex();
		SaveHoles();

		this.file.Close();
		this.indexFile.Close();
		this.holeFile.Close();
	}

	// Close all Streams and don't save data (Not used in Game Loop)
	public void CloseWithoutSaving(){
		this.file.Close();
		this.indexFile.Close();
		this.holeFile.Close();
	}
}