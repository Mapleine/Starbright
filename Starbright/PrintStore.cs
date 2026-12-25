using System.Buffers.Binary;
using System.IO;
using System.Text.Json;

namespace Starbright;

static class PrintStore
{
    const int Limit = 4 * 1024 * 1024;
    static uint Crc(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int i=0;i<8;i++) crc = (crc >> 1) ^ ((crc & 1)==0 ? 0u : 0xedb88320u);
        }
        return ~crc;
    }
    public static void Save(string source,string gallery,Print print)
    {
        string target = Path.Combine(gallery,print.File);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var payload = JsonSerializer.SerializeToUtf8Bytes(print);
        if(payload.Length > Limit) throw new InvalidDataException("Recipe too large.");
        byte[] chunk = new byte[payload.Length+12];
        BinaryPrimitives.WriteInt32BigEndian(chunk,payload.Length);
        "sbRt"u8.CopyTo(chunk.AsSpan(4));
        payload.CopyTo(chunk,8);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(chunk.Length-4),Crc(chunk.AsSpan(4,payload.Length+4)));
        using(var input = File.OpenRead(source))
        using(var output = new FileStream(target+".tmp",FileMode.CreateNew))
        {
            Span<byte> header = stackalloc byte[33];
            input.ReadExactly(header);
            if(!header[12..16].SequenceEqual("IHDR"u8)) throw new InvalidDataException("Expected PNG.");
            output.Write(header);
            output.Write(chunk);
            input.CopyTo(output);
        }
        File.Move(target+".tmp",target);
        File.Delete(source);
    }
    public static Print Read(string path)
    {
        using var file = Imaging.OpenShared(Path.ChangeExtension(path,"png"));
        Span<byte> start = stackalloc byte[41];
        file.ReadExactly(start);
        Print? p;
        if(start[37..].SequenceEqual("sbRt"u8))
        {
            int length=BinaryPrimitives.ReadInt32BigEndian(start[33..]);
            if(length is <=0 or >Limit) throw new InvalidDataException();
            var data=new byte[length+8];
            start[37..].CopyTo(data);
            file.ReadExactly(data.AsSpan(4));
            if(Crc(data.AsSpan(0,length+4))!=BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(length+4))) throw new InvalidDataException();
            p=JsonSerializer.Deserialize<Print>(data.AsSpan(4,length));
        }
        else p=JsonSerializer.Deserialize<Print>(File.ReadAllText(Path.ChangeExtension(path,"json")));
        if(p?.Recipe==null) throw new InvalidDataException();
        p.Recipe.Validate();
        return p;
    }
    public static IEnumerable<Print> Records(string gallery)
    {
        if(!Directory.Exists(gallery)) yield break;
        var options=new EnumerationOptions {AttributesToSkip=FileAttributes.ReparsePoint};
        var batches=Directory.EnumerateDirectories(gallery,"Batch-*",options).OrderDescending();
        foreach(var dir in batches.Append(gallery))
        foreach(var file in Directory.EnumerateFiles(dir,"*.png",options).OrderDescending())
        {
            Print print;
            try { print=Read(file); }
            catch(Exception e) when(e is IOException or InvalidDataException or JsonException or ArgumentException or UnauthorizedAccessException){continue;}
            if(print.File==Path.GetRelativePath(gallery,file)) yield return print;
        }
    }
}
