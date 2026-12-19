using System.IO.Compression;
using System.Text;
using MCintoSM64.Core.Models;

namespace MCintoSM64.Core.Structures;

/// <summary>
/// Writes a normalised structure as a Sponge v3 <c>.schem</c> (gzipped NBT).
/// Used after a rotation or a mirror so the transformed structure can be saved
/// in the project with the same embedded bytes contract as an import.
/// </summary>
public static class StructureWriter
{
    public static byte[] WriteSchem(Structure structure)
    {
        var paletteTag = new NbtCompound();
        paletteTag.Add("minecraft:air", new NbtInt(0));
        var stateIds = new int[structure.Palette.Count];
        var ids = new Dictionary<string, int>(StringComparer.Ordinal) { ["minecraft:air"] = 0 };
        int nextId = 1;
        for (int i = 0; i < structure.Palette.Count; i++)
        {
            BlockState state = structure.Palette[i];
            if (state.IsAir)
            {
                stateIds[i] = 0;
                continue;
            }

            if (!ids.TryGetValue(state.Key, out int id))
            {
                id = nextId++;
                ids[state.Key] = id;
                paletteTag.Add(state.Key, new NbtInt(id));
            }

            stateIds[i] = id;
        }

        var data = new List<byte>(structure.Grid.Length + (structure.Grid.Length / 8));
        foreach (int value in structure.Grid)
        {
            int id = value >= 0 && value < stateIds.Length ? stateIds[value] : 0;
            uint current = (uint)id;
            while (current >= 0x80)
            {
                data.Add((byte)((current & 0x7F) | 0x80));
                current >>= 7;
            }

            data.Add((byte)current);
        }

        var blocks = new NbtCompound();
        blocks.Add("Palette", paletteTag);
        blocks.Add("Data", new NbtByteArray(data.ToArray()));

        var root = new NbtCompound();
        root.Add("Version", new NbtInt(3));
        root.Add("DataVersion", new NbtInt(3465));
        root.Add("Width", new NbtInt(structure.Size.X));
        root.Add("Height", new NbtInt(structure.Size.Y));
        root.Add("Length", new NbtInt(structure.Size.Z));
        root.Add("Offset", new NbtIntArray(new[] { 0, 0, 0 }));
        root.Add("Blocks", blocks);
        NbtList entities = BuildEntities(structure.Markers);
        if (entities.Items.Count > 0)
        {
            root.Add("Entities", entities);
        }

        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.WriteByte((byte)NbtTagType.Compound);
            WriteString(gzip, "Schematic");
            WritePayload(gzip, root);
        }

        return output.ToArray();
    }

    private static NbtList BuildEntities(IReadOnlyList<StructureMarker> markers)
    {
        var items = new List<NbtTag>();
        foreach (StructureMarker marker in markers)
        {
            string? tag = StructureReader.MarkerTagFor(marker.Kind);
            if (tag is null)
            {
                continue;
            }

            var pos = new NbtList(NbtTagType.Double, new List<NbtTag>
            {
                new NbtDouble(marker.X), new NbtDouble(marker.Y), new NbtDouble(marker.Z),
            });
            var tags = new NbtList(NbtTagType.String, new List<NbtTag>
            {
                new NbtString(tag), new NbtString("sm64"),
            });
            var data = new NbtCompound();
            data.Add("Tags", tags);
            var entity = new NbtCompound();
            entity.Add("Id", new NbtString("minecraft:marker"));
            entity.Add("Pos", pos);
            entity.Add("Data", data);
            items.Add(entity);
        }

        return new NbtList(NbtTagType.Compound, items);
    }

    // -- NBT big-endian encoding ------------------------------------------

    private static void WritePayload(Stream stream, NbtTag tag)
    {
        switch (tag)
        {
            case NbtByte value:
                stream.WriteByte(value.UByte);
                break;
            case NbtShort value:
                WriteInt16(stream, value.Value);
                break;
            case NbtInt value:
                WriteInt32(stream, value.Value);
                break;
            case NbtLong value:
                WriteInt64(stream, value.Value);
                break;
            case NbtFloat value:
                WriteInt32(stream, BitConverter.SingleToInt32Bits(value.Value));
                break;
            case NbtDouble value:
                WriteInt64(stream, BitConverter.DoubleToInt64Bits(value.Value));
                break;
            case NbtByteArray value:
                WriteInt32(stream, value.Value.Length);
                stream.Write(value.Value);
                break;
            case NbtString value:
                WriteString(stream, value.Value);
                break;
            case NbtList value:
                stream.WriteByte((byte)value.ElementType);
                WriteInt32(stream, value.Items.Count);
                foreach (NbtTag item in value.Items)
                {
                    WritePayload(stream, item);
                }

                break;
            case NbtCompound value:
                foreach (var entry in value.Entries)
                {
                    stream.WriteByte((byte)entry.Value.Type);
                    WriteString(stream, entry.Key);
                    WritePayload(stream, entry.Value);
                }

                stream.WriteByte((byte)NbtTagType.End);
                break;
            case NbtIntArray value:
                WriteInt32(stream, value.Value.Length);
                foreach (int item in value.Value)
                {
                    WriteInt32(stream, item);
                }

                break;
            case NbtLongArray value:
                WriteInt32(stream, value.Value.Length);
                foreach (long item in value.Value)
                {
                    WriteInt64(stream, item);
                }

                break;
            default:
                throw new StructureException($"unsupported NBT tag type {tag.Type}");
        }
    }

    private static void WriteString(Stream stream, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > short.MaxValue)
        {
            throw new StructureException("NBT string is too long");
        }

        WriteInt16(stream, (short)bytes.Length);
        stream.Write(bytes);
    }

    private static void WriteInt16(Stream stream, short value)
    {
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    private static void WriteInt32(Stream stream, int value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    private static void WriteInt64(Stream stream, long value)
    {
        for (int shift = 56; shift >= 0; shift -= 8)
        {
            stream.WriteByte((byte)(value >> shift));
        }
    }
}
