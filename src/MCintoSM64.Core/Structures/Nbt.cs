using System.IO.Compression;
using System.Text;
using MCintoSM64.Core.Models;

namespace MCintoSM64.Core.Structures;

/// <summary>NBT tag ids (Java edition, big-endian).</summary>
public enum NbtTagType : byte
{
    End = 0,
    Byte = 1,
    Short = 2,
    Int = 3,
    Long = 4,
    Float = 5,
    Double = 6,
    ByteArray = 7,
    String = 8,
    List = 9,
    Compound = 10,
    IntArray = 11,
    LongArray = 12,
}

public abstract class NbtTag
{
    public abstract NbtTagType Type { get; }
}

public sealed class NbtByte : NbtTag
{
    public NbtByte(sbyte value) => Value = value;

    public sbyte Value { get; }

    public byte UByte => (byte)(Value & 0xFF);

    public override NbtTagType Type => NbtTagType.Byte;
}

public sealed class NbtShort : NbtTag
{
    public NbtShort(short value) => Value = value;

    public short Value { get; }

    public override NbtTagType Type => NbtTagType.Short;
}

public sealed class NbtInt : NbtTag
{
    public NbtInt(int value) => Value = value;

    public int Value { get; }

    public override NbtTagType Type => NbtTagType.Int;
}

public sealed class NbtLong : NbtTag
{
    public NbtLong(long value) => Value = value;

    public long Value { get; }

    public override NbtTagType Type => NbtTagType.Long;
}

public sealed class NbtFloat : NbtTag
{
    public NbtFloat(float value) => Value = value;

    public float Value { get; }

    public override NbtTagType Type => NbtTagType.Float;
}

public sealed class NbtDouble : NbtTag
{
    public NbtDouble(double value) => Value = value;

    public double Value { get; }

    public override NbtTagType Type => NbtTagType.Double;
}

public sealed class NbtString : NbtTag
{
    public NbtString(string value) => Value = value;

    public string Value { get; }

    public override NbtTagType Type => NbtTagType.String;
}

public sealed class NbtByteArray : NbtTag
{
    public NbtByteArray(byte[] value) => Value = value;

    public byte[] Value { get; }

    public override NbtTagType Type => NbtTagType.ByteArray;
}

public sealed class NbtIntArray : NbtTag
{
    public NbtIntArray(int[] value) => Value = value;

    public int[] Value { get; }

    public override NbtTagType Type => NbtTagType.IntArray;
}

public sealed class NbtLongArray : NbtTag
{
    public NbtLongArray(long[] value) => Value = value;

    public long[] Value { get; }

    public override NbtTagType Type => NbtTagType.LongArray;
}

/// <summary>A list with one element type (NBT lists are homogeneous).</summary>
public sealed class NbtList : NbtTag
{
    public NbtList(NbtTagType elementType, List<NbtTag> items)
    {
        ElementType = elementType;
        Items = items;
    }

    public NbtTagType ElementType { get; }

    public List<NbtTag> Items { get; }

    public override NbtTagType Type => NbtTagType.List;
}

/// <summary>An ordered compound: lookup by name, iteration in file order.</summary>
public sealed class NbtCompound : NbtTag
{
    private readonly Dictionary<string, NbtTag> _map = new(StringComparer.Ordinal);
    private readonly List<string> _order = new();

    public override NbtTagType Type => NbtTagType.Compound;

    public IReadOnlyList<string> Keys => _order;

    public IEnumerable<KeyValuePair<string, NbtTag>> Entries =>
        _order.Select(name => new KeyValuePair<string, NbtTag>(name, _map[name]));

    public int Count => _order.Count;

    public void Add(string name, NbtTag tag)
    {
        if (_map.ContainsKey(name))
        {
            _order.Remove(name);
        }

        _map[name] = tag;
        _order.Add(name);
    }

    public bool ContainsKey(string name) => _map.ContainsKey(name);

    public NbtTag? Get(string name) => _map.GetValueOrDefault(name);

    public NbtCompound? GetCompound(string name) => Get(name) as NbtCompound;

    public NbtList? GetList(string name) => Get(name) as NbtList;

    public string? GetString(string name) => (Get(name) as NbtString)?.Value;
}

public sealed class NbtFile
{
    public NbtFile(string rootName, NbtTag root)
    {
        RootName = rootName;
        Root = root;
    }

    public string RootName { get; }

    public NbtTag Root { get; }
}

/// <summary>
/// Minimal NBT reader: the ten payload types, gzip / zlib / raw detection and
/// the wrapper-compound descent used by the structure readers. No dependency.
/// </summary>
public static class NbtParser
{
    private const int MaxDepth = 512;

    public static NbtFile Load(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        return Parse(data);
    }

    public static NbtFile Parse(byte[] data)
    {
        if (data.Length == 0)
        {
            throw new StructureException("empty NBT file");
        }

        byte[] payload = Decompress(data);
        int offset = 0;
        NbtTagType type = (NbtTagType)ReadByte(payload, ref offset);
        string name = type == NbtTagType.End ? "" : ReadString(payload, ref offset);
        if (type == NbtTagType.End)
        {
            return new NbtFile(name, new NbtCompound());
        }

        NbtTag root = ReadPayload(payload, ref offset, type, 0);
        return new NbtFile(name, root);
    }

    private static byte[] Decompress(byte[] data)
    {
        if (data.Length > 2 && data[0] == 0x1F && data[1] == 0x8B)
        {
            using var input = new MemoryStream(data, writable: false);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            return output.ToArray();
        }

        // zlib streams start with 0x78 (CM=8) in practice.
        if (data.Length > 2 && data[0] == 0x78 && (data[1] is 0x01 or 0x5E or 0x9C or 0xDA))
        {
            try
            {
                using var zinput = new MemoryStream(data, writable: false);
                using var zlib = new ZLibStream(zinput, CompressionMode.Decompress);
                using var zoutput = new MemoryStream();
                zlib.CopyTo(zoutput);
                return zoutput.ToArray();
            }
            catch (Exception)
            {
                // Not actually zlib: fall back to the raw path below.
            }
        }

        return data;
    }

    private static NbtTag ReadPayload(byte[] data, ref int offset, NbtTagType type, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new StructureException("NBT nesting is too deep");
        }

        switch (type)
        {
            case NbtTagType.Byte:
                return new NbtByte(unchecked((sbyte)ReadByte(data, ref offset)));
            case NbtTagType.Short:
                return new NbtShort(ReadShort(data, ref offset));
            case NbtTagType.Int:
                return new NbtInt(ReadInt(data, ref offset));
            case NbtTagType.Long:
                return new NbtLong(ReadLong(data, ref offset));
            case NbtTagType.Float:
                return new NbtFloat(BitConverter.Int32BitsToSingle(ReadInt(data, ref offset)));
            case NbtTagType.Double:
                return new NbtDouble(BitConverter.Int64BitsToDouble(ReadLong(data, ref offset)));
            case NbtTagType.ByteArray:
            {
                int length = ReadLength(data, ref offset);
                return new NbtByteArray(ReadBytes(data, ref offset, length));
            }

            case NbtTagType.String:
                return new NbtString(ReadString(data, ref offset));
            case NbtTagType.List:
            {
                NbtTagType elementType = (NbtTagType)ReadByte(data, ref offset);
                int length = ReadLength(data, ref offset);
                var items = new List<NbtTag>(Math.Min(length, 1024));
                for (int i = 0; i < length; i++)
                {
                    items.Add(ReadPayload(data, ref offset, elementType, depth + 1));
                }

                return new NbtList(elementType, items);
            }

            case NbtTagType.Compound:
            {
                var compound = new NbtCompound();
                while (true)
                {
                    NbtTagType childType = (NbtTagType)ReadByte(data, ref offset);
                    if (childType == NbtTagType.End)
                    {
                        break;
                    }

                    string name = ReadString(data, ref offset);
                    compound.Add(name, ReadPayload(data, ref offset, childType, depth + 1));
                }

                return compound;
            }

            case NbtTagType.IntArray:
            {
                int length = ReadLength(data, ref offset);
                var values = new int[length];
                for (int i = 0; i < length; i++)
                {
                    values[i] = ReadInt(data, ref offset);
                }

                return new NbtIntArray(values);
            }

            case NbtTagType.LongArray:
            {
                int length = ReadLength(data, ref offset);
                var values = new long[length];
                for (int i = 0; i < length; i++)
                {
                    values[i] = ReadLong(data, ref offset);
                }

                return new NbtLongArray(values);
            }

            default:
                throw new StructureException($"unsupported NBT tag type {(byte)type}");
        }
    }

    private static int ReadLength(byte[] data, ref int offset)
    {
        int length = ReadInt(data, ref offset);
        if (length < 0 || length > data.Length)
        {
            throw new StructureException($"invalid NBT length {length}");
        }

        return length;
    }

    private static byte ReadByte(byte[] data, ref int offset)
    {
        if (offset >= data.Length)
        {
            throw new StructureException("unexpected end of NBT data");
        }

        return data[offset++];
    }

    private static byte[] ReadBytes(byte[] data, ref int offset, int length)
    {
        if (offset + length > data.Length)
        {
            throw new StructureException("unexpected end of NBT data");
        }

        var result = new byte[length];
        Buffer.BlockCopy(data, offset, result, 0, length);
        offset += length;
        return result;
    }

    private static short ReadShort(byte[] data, ref int offset)
    {
        if (offset + 2 > data.Length)
        {
            throw new StructureException("unexpected end of NBT data");
        }

        short value = (short)((data[offset] << 8) | data[offset + 1]);
        offset += 2;
        return value;
    }

    private static int ReadInt(byte[] data, ref int offset)
    {
        if (offset + 4 > data.Length)
        {
            throw new StructureException("unexpected end of NBT data");
        }

        int value = (data[offset] << 24)
                    | (data[offset + 1] << 16)
                    | (data[offset + 2] << 8)
                    | data[offset + 3];
        offset += 4;
        return value;
    }

    private static long ReadLong(byte[] data, ref int offset)
    {
        if (offset + 8 > data.Length)
        {
            throw new StructureException("unexpected end of NBT data");
        }

        long value = ((long)data[offset] << 56)
                     | ((long)data[offset + 1] << 48)
                     | ((long)data[offset + 2] << 40)
                     | ((long)data[offset + 3] << 32)
                     | ((long)data[offset + 4] << 24)
                     | ((long)data[offset + 5] << 16)
                     | ((long)data[offset + 6] << 8)
                     | data[offset + 7];
        offset += 8;
        return value;
    }

    private static string ReadString(byte[] data, ref int offset)
    {
        short length = ReadShort(data, ref offset);
        if (length < 0 || offset + length > data.Length)
        {
            throw new StructureException("invalid NBT string length");
        }

        string value = Encoding.UTF8.GetString(data, offset, length);
        offset += length;
        return value;
    }
}

/// <summary>Tag accessors that tolerate missing or differently-typed tags.</summary>
public static class NbtExtensions
{
    public static NbtTag? Child(this NbtCompound? compound, string key) => compound?.Get(key);

    public static string? AsString(this NbtTag? tag) => tag switch
    {
        NbtString text => text.Value,
        NbtInt number => number.Value.ToString(),
        NbtShort number => number.Value.ToString(),
        NbtLong number => number.Value.ToString(),
        NbtByte number => number.Value.ToString(),
        _ => null,
    };

    public static int? AsInt(this NbtTag? tag) => tag switch
    {
        NbtByte number => number.UByte,
        NbtShort number => number.Value,
        NbtInt number => number.Value,
        NbtLong number => (int)number.Value,
        NbtFloat number => (int)number.Value,
        NbtDouble number => (int)number.Value,
        _ => null,
    };

    public static long? AsLong(this NbtTag? tag) => tag switch
    {
        NbtByte number => number.UByte,
        NbtShort number => number.Value,
        NbtInt number => number.Value,
        NbtLong number => number.Value,
        _ => null,
    };

    public static double? AsDouble(this NbtTag? tag) => tag switch
    {
        NbtByte number => number.UByte,
        NbtShort number => number.Value,
        NbtInt number => number.Value,
        NbtLong number => number.Value,
        NbtFloat number => number.Value,
        NbtDouble number => number.Value,
        _ => null,
    };

    public static byte[]? AsByteArray(this NbtTag? tag) => tag switch
    {
        NbtByteArray array => array.Value,
        NbtLongArray longs => LongsToBytes(longs.Value),
        _ => null,
    };

    private static byte[] LongsToBytes(long[] values)
    {
        var result = new byte[values.Length * 8];
        for (int i = 0; i < values.Length; i++)
        {
            for (int b = 0; b < 8; b++)
            {
                result[(i * 8) + b] = (byte)((ulong)values[i] >> (8 * b));
            }
        }

        return result;
    }
}
