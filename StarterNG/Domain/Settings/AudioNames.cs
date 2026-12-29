using System;
using System.Text;

namespace StarterNG.Domain.Settings;

/// <summary>Which names of the OpenAL library eu07.ini can hold, and how it holds them.</summary>
public static class AudioNames
{
    /// <summary>
    /// eu07.ini is written in code page 1250: a name it cannot hold (a device named in Cyrillic, say)
    /// would reach the simulator as question marks. Nor can the simulator read a quote mark or a
    /// backslash of a name in quotes as it stands.
    /// </summary>
    public static bool FitsTheFile(string name)
    {
        if (name.AsSpan().IndexOfAny('"', '\\') >= 0)
            return false;
        try
        {
            StrictCodePage1250.GetByteCount(name);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>
    /// The simulator finds a device named in code page 1250 too, but an HRTF data set or a resampler
    /// only by the library's own spelling, so of those only plain ASCII is offered.
    /// </summary>
    public static bool FitsAsPlainAscii(string name) => Ascii.IsValid(name) && FitsTheFile(name);

    /// <summary>The name as the file takes it: in quotes where the simulator would cut it, at a blank, a semicolon or a comment.</summary>
    public static string InTheFile(string name) =>
        name.AsSpan().IndexOfAny(" \t;/") >= 0 ? $"\"{name}\"" : name;

    private static readonly Encoding StrictCodePage1250 = CodePagesEncodingProvider.Instance.GetEncoding(
        1250, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;
}
