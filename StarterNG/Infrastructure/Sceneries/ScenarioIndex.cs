using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using StarterNG.Infrastructure.Adapters;

namespace StarterNG.Infrastructure.Sceneries;

/// <summary>
/// The index the simulator writes of a scenario beside the packages of its maps,
/// <c>scenery/source/&lt;scenario&gt;.scenario.eu07</c> (maszyna's
/// <c>docs/world-format-eu07.md</c>, section 13, "The index of a scenario"). With the
/// maps in their packages the files they were read from can be gone: the index names
/// the files the packages hold, and keeps whole those the scenario includes with
/// trainsets, which the starter puts in place of their includes.
/// </summary>
/// <remarks>
/// Lines of fields split by tabs, the first the key; a key not known here is one of a
/// later version of the same format, and is passed over. A <c>text</c> line gives the
/// name of a file and the number of its bytes, which follow it, then a line end.
/// </remarks>
public sealed class ScenarioIndex
{
    /// <summary>The version of the format read here; an index of a newer one is not read.</summary>
    public const int Version = 1;

    private readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> _texts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The index of the scenery, from the scenery folder.</summary>
    public static string FileName(string sceneryPath) =>
        $"source/{Path.GetFileNameWithoutExtension(sceneryPath)}.scenario.eu07";

    /// <summary>Whether the simulator reads the file, named as an include names it, from the packages.</summary>
    public bool Holds(string name) => _held.Contains(Key(name)) || _texts.ContainsKey(Key(name));

    /// <summary>The bytes of a file the scenario includes with trainsets, named as the include names it; null for another.</summary>
    public byte[]? Text(string name) => _texts.GetValueOrDefault(Key(name));

    /// <summary>
    /// Whether the file is of the binary form the simulator writes (its first bytes <c>EU07</c>),
    /// which the simulator gives in the text form read here (<c>eu07 -scenario-index</c>).
    /// </summary>
    public static bool IsBinary(byte[] bytes) =>
        bytes.Length >= 4 && bytes[0] == (byte)'E' && bytes[1] == (byte)'U' && bytes[2] == (byte)'0' && bytes[3] == (byte)'7';

    /// <summary>The index, or null for one of a newer version or one that cannot be read.</summary>
    public static ScenarioIndex? Parse(byte[] bytes)
    {
        var index = new ScenarioIndex();
        bool versioned = false;
        int at = 0;
        while (at < bytes.Length)
        {
            int end = Array.IndexOf(bytes, (byte)'\n', at);
            if (end < 0)
                end = bytes.Length;
            string[] fields = LegacyText.Decode(bytes[at..end]).Split('\t');
            at = end + 1;

            switch (fields[0])
            {
                case "version":
                    if (fields.Length < 2 || !Number(fields[1], out int version) || version > Version)
                        return null;
                    versioned = true;
                    break;
                case "held" when fields.Length >= 2:
                    index._held.Add(Key(fields[1]));
                    break;
                case "text":
                    if (fields.Length < 3 || !Number(fields[2], out int size) || size > bytes.Length - Math.Min(at, bytes.Length))
                        return null;
                    index._texts.TryAdd(Key(fields[1]), bytes[at..(at + size)]);
                    // The bytes, and the line end after them.
                    at += size + 1;
                    break;
            }
        }
        return versioned ? index : null;
    }

    private static bool Number(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    /// <summary>A name as the simulator finds its file: with either slash, in any case.</summary>
    private static string Key(string name) => name.Replace('\\', '/').TrimStart('/');
}
