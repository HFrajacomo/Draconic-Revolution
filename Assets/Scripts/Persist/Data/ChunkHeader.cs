/*
Header of a chunk in the Region Data Files (see RegionFileHandler), in 20 bytes:
	[Biome 1][Time 7][Format, 4 bits | StoredSize, 20 bits][BlockSize 3][HPSize 3][StateSize 3]
		Time: LastDay(4) LastHour(1) LastMinute(1) LastTick(1)
		StoredSize: bytes of the chunk's data in the file, after the header
		BlockSize, HPSize and StateSize: bytes of the compressed data of each array, before being deflated

Headers of FIXED_PALETTES chunks are older: [Biome 1][Time 7][BlockSize 4][HPSize 4][StateSize 4]. Their BlockSize never uses its first byte,
where the others have the format, so its 0 is what identifies them
*/
public struct ChunkHeader{
	public const int SIZE = 20;

	private const int TIME_POS = 1;
	private const int TIME_SIZE = 7;
	private const int SIZES_POS = 8;

	public byte biome;
	public ChunkFormat format;
	public int storedSize;
	public int blockSize;
	public int hpSize;
	public int stateSize;


	public static ChunkHeader Read(byte[] data){
		ChunkHeader header = new ChunkHeader();

		header.biome = data[0];
		header.format = (ChunkFormat)(data[SIZES_POS] >> 4);

		if(header.format == ChunkFormat.FIXED_PALETTES){
			header.blockSize = NetDecoder.ReadInt(data, SIZES_POS);
			header.hpSize = NetDecoder.ReadInt(data, SIZES_POS+4);
			header.stateSize = NetDecoder.ReadInt(data, SIZES_POS+8);
			header.storedSize = header.GetDataSize();
		}
		else{
			header.storedSize = Read3(data, SIZES_POS) & 0xFFFFF;
			header.blockSize = Read3(data, SIZES_POS+3);
			header.hpSize = Read3(data, SIZES_POS+6);
			header.stateSize = Read3(data, SIZES_POS+9);
		}

		return header;
	}

	// Copies the time of a header to time
	public static void ReadTime(byte[] data, byte[] time){
		System.Array.Copy(data, TIME_POS, time, 0, TIME_SIZE);
	}

	// Writes the header in the current layout, so its format can't be FIXED_PALETTES
	public void Write(byte[] output, byte[] time){
		output[0] = this.biome;
		System.Array.Copy(time, 0, output, TIME_POS, TIME_SIZE);

		Write3((int)this.format << 20 | this.storedSize, output, SIZES_POS);
		Write3(this.blockSize, output, SIZES_POS+3);
		Write3(this.hpSize, output, SIZES_POS+6);
		Write3(this.stateSize, output, SIZES_POS+9);
	}

	// Bytes of the compressed blocks, HP and states together, before being deflated
	public int GetDataSize(){return this.blockSize + this.hpSize + this.stateSize;}

	// Whether it can be the header of a chunk
	public bool IsValid(){
		return this.format <= ChunkFormat.DEFLATED_RUNS && this.storedSize > 0 && this.blockSize > 0 && this.hpSize > 0 && this.stateSize > 0;
	}

	private static int Read3(byte[] data, int pos){
		return data[pos] << 16 | data[pos+1] << 8 | data[pos+2];
	}

	private static void Write3(int value, byte[] output, int pos){
		output[pos] = (byte)(value >> 16);
		output[pos+1] = (byte)(value >> 8);
		output[pos+2] = (byte)value;
	}
}

// How the data of a chunk is stored in a Region Data File. Saved in 4 bits, so values never change
public enum ChunkFormat : byte{
	FIXED_PALETTES = 0, // Before the palettes of each chunk existed. Only read, never written
	RUNS = 1, // See Compression
	DEFLATED_RUNS = 2 // RUNS, then deflated together (see ChunkDeflater)
}
