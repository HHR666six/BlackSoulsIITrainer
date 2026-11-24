using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using BlackSoulsTrainer;

(string Name, Action Run)[] checks =
[
    ("Parameter target and clamping", TestParameter),
    ("Fixnum bounds", TestFixnum),
    ("Ruby shared arrays cannot be written", TestSharedArray),
    ("Script archive copies and preserves the original", TestArchive),
    ("Invalid archive fails without modifying the original", TestInvalidArchive)
];

foreach (var (name, run) in checks)
{
    run();
    Console.WriteLine($"PASS {name}");
}

static void TestParameter()
{
    var parameter = new ActorStats.Parameter(10, 3, 2, 2, 1, 100);
    Equal(30, parameter.Value);
    Equal((3, 30), parameter.ClosestTo(31));
    Equal((4, 32), parameter.ClosestTo(32));
    Equal((38, 100), parameter.ClosestTo(1000));
    Equal((-12, 1), parameter.ClosestTo(0));
    Equal((3, 1), (parameter with { Rate = 0 }).ClosestTo(100));
    Equal((-17, 10), (parameter with { Rate = -2 }).ClosestTo(10));
}

static void TestFixnum()
{
    foreach (int value in new[] { GameMemory.MinFixnum, -1, 0, 1, GameMemory.MaxFixnum })
        Equal<int?>(value, RgssRuntime.Fixnum(GameMemory.EncodeFixnum(value)));
    Throws<ArgumentOutOfRangeException>(() => GameMemory.EncodeFixnum(GameMemory.MinFixnum - 1));
    Throws<ArgumentOutOfRangeException>(() => GameMemory.EncodeFixnum(GameMemory.MaxFixnum + 1));
}

static void TestSharedArray()
{
    const int address = 0x20000, data = 0x20100;
    var memory = new FakeMemory();
    var runtime = new RgssRuntime(memory, 0);
    memory.Put(address, 7 | 0x4000, 0, 1, 0, data);
    memory.Put(data, GameMemory.EncodeFixnum(12));
    Equal<int?>(12, RgssRuntime.Fixnum(runtime.ArrayItem(address, 0)));
    Equal<long?>(null, runtime.WritableArrayItemAddress(address, 0));
    memory.Put(address, 7, 0, 1, 0, data);
    Equal<long?>(data, runtime.WritableArrayItemAddress(address, 0));
    Equal<long?>(null, runtime.WritableArrayItemAddress(address, 1));
    Equal(false, runtime.TryReplaceFixnum(data, 13, 20));
    Equal(true, runtime.TryReplaceFixnum(data, 12, 20));
    Equal<int?>(20, RgssRuntime.Fixnum(runtime.ArrayItem(address, 0)));
}

static void TestArchive()
{
    using var files = new TestFiles();
    byte[] original = CreateArchive();
    File.WriteAllBytes(files.Original, original);
    GameScripts.PrepareArchive(files.Original, files.Destination, "puts 'trainer bridge ready'");
    Equal(true, original.SequenceEqual(File.ReadAllBytes(files.Original)));
    byte[] archive = File.ReadAllBytes(files.Destination);
    const uint headerKey = 21;
    int offset = checked((int)(BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(12)) ^ headerKey));
    int size = checked((int)(BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(16)) ^ headerKey));
    Equal(original.Length, offset);
    byte[] scripts = archive.AsSpan(offset, size).ToArray();
    Transform(scripts, 0x12345678, true);
    Equal((byte)8, scripts[3]); // Three entries in the resulting Ruby Marshal array.
    string names = Encoding.ASCII.GetString(scripts);
    int bridge = names.IndexOf("Trainer inventory", StringComparison.Ordinal);
    int main = names.IndexOf("Main", StringComparison.Ordinal);
    Equal(true, bridge > names.IndexOf("Trainer game directory", StringComparison.Ordinal));
    Equal(true, main > bridge);
    int payload = bridge + "Trainer inventory".Length + 1;
    using var body = new MemoryStream(scripts, payload + 1, scripts[payload] - 5);
    using var compressed = new ZLibStream(body, CompressionMode.Decompress);
    using var reader = new StreamReader(compressed);
    Equal("puts 'trainer bridge ready'", reader.ReadToEnd());
}

static void TestInvalidArchive()
{
    using var files = new TestFiles();
    byte[] malformed = [1, 2, 3, 4];
    File.WriteAllBytes(files.Original, malformed);
    Throws<InvalidDataException>(() => GameScripts.PrepareArchive(files.Original, files.Destination, ""));
    Equal(true, malformed.SequenceEqual(File.ReadAllBytes(files.Original)));
}

static byte[] CreateArchive()
{
    byte[] scripts = [4, 8, (byte)'[', 6, (byte)'[', 8, (byte)'i', 6, (byte)'"', 9,
        (byte)'M', (byte)'a', (byte)'i', (byte)'n', (byte)'"', 0];
    byte[] name = Encoding.ASCII.GetBytes(@"Data\Scripts.rvdata2");
    using var stream = new MemoryStream();
    using var writer = new BinaryWriter(stream);
    const uint headerKey = 21, fileKey = 0x12345678;
    writer.Write("RGSSAD\0\u0003"u8);
    writer.Write(2u);
    writer.Write((uint)(32 + name.Length) ^ headerKey);
    writer.Write((uint)scripts.Length ^ headerKey);
    writer.Write(fileKey ^ headerKey);
    writer.Write((uint)name.Length ^ headerKey);
    Transform(name, headerKey, false);
    writer.Write(name);
    writer.Write(headerKey);
    Transform(scripts, fileKey, true);
    writer.Write(scripts);
    return stream.ToArray();
}

static void Transform(byte[] bytes, uint key, bool rolling)
{
    for (int offset = 0; offset < bytes.Length; offset += 4)
    {
        for (int index = 0; index < Math.Min(4, bytes.Length - offset); index++)
            bytes[offset + index] ^= (byte)(key >> (8 * index));
        if (rolling) key = unchecked(key * 7 + 3);
    }
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"Expected {expected}, got {actual}");
}

static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}");
}

file sealed class FakeMemory : IGameMemory
{
    private readonly Dictionary<long, int> _words = new();

    public void Put(long address, params int[] values)
    {
        for (int i = 0; i < values.Length; i++) _words[address + i * 4L] = values[i];
    }

    public bool TryRead(long address, int length, out byte[] buffer)
    {
        buffer = new byte[length];
        for (int i = 0; i < length; i += 4)
        {
            if (ReadRawInt32(address + i) is not int value) return false;
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(i), value);
        }
        return true;
    }

    public int? ReadRawInt32(long address) => _words.TryGetValue(address, out int value) ? value : null;
    public bool WriteRawInt32(long address, int raw)
    {
        Put(address, raw);
        return true;
    }
}

file sealed class TestFiles : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("BlackSoulsIITrainer-Test-");

    public string Original => Path.Combine(_directory.FullName, "original.rgss3a");
    public string Destination => Path.Combine(_directory.FullName, "destination.rgss3a");
    public void Dispose() => _directory.Delete(recursive: true);
}
