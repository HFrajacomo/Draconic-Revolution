using System.IO;
using System.IO.Compression;

/*
Deflates and inflates the data written by Compression, for the Region Files (see RegionFileHandler) and chunk messages (see NetMessage.SendChunk)
	The same runs still repeat a lot, so deflating them makes chunks about 30% smaller
	Region Files are always deflated. Messages only are in dedicated Servers: a local Server has no bandwidth to save
	Its buffers are reused, so every thread needs its own instance
*/
public class ChunkDeflater
{
	private MemoryStream stream = new MemoryStream(16*1024);


	// Deflates length bytes of data into output, growing it if needed. Returns the deflated size, or 0 if deflating doesn't make it smaller
	public int Deflate(byte[] data, int offset, int length, ref byte[] output){
		int size;

		this.stream.SetLength(0);

		// Closing the stream is what writes its last bytes
		using(DeflateStream deflate = new DeflateStream(this.stream, CompressionLevel.Optimal, true)){
			deflate.Write(data, offset, length);
		}

		size = (int)this.stream.Length;

		if(size >= length)
			return 0;

		if(output.Length < size)
			output = new byte[size];

		System.Buffer.BlockCopy(this.stream.GetBuffer(), 0, output, 0, size);
		return size;
	}

	// Inflates length bytes of data into output, growing it if needed. inflatedSize is the exact size of the result
	public void Inflate(byte[] data, int offset, int length, ref byte[] output, int inflatedSize){
		int read = 0;
		int amount;

		if(output.Length < inflatedSize)
			output = new byte[inflatedSize];

		this.stream.SetLength(0);
		this.stream.Write(data, offset, length);
		this.stream.Position = 0;

		using(DeflateStream inflate = new DeflateStream(this.stream, CompressionMode.Decompress, true)){
			while(read < inflatedSize){
				amount = inflate.Read(output, read, inflatedSize - read);

				if(amount <= 0)
					throw new EndOfStreamException("Deflated chunk is incomplete");

				read += amount;
			}
		}
	}
}
