using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using StarterNG.Application.Abstractions;

namespace StarterNG.Infrastructure.Settings;

/// <summary>
/// Whether a simulator starts in a VR headset with <see cref="Argument"/>. One that doesn't know the
/// argument ends at once with its usage, so it is looked for in the program before it is offered.
/// </summary>
public sealed partial class VrSupport
{
    public const string Argument = "-vr";

    // What the simulator says of the argument when it is given one it doesn't know.
    private static readonly byte[] Usage = Encoding.ASCII.GetBytes($" [{Argument}]");

    private readonly IFileSystem _files;
    private readonly IEnvironment _environment;
    private readonly IDiagnosticsLog _log;

    private readonly object _gate = new();
    private (string Path, DateTime Written, long Size, bool Takes)? _last;

    public VrSupport(IFileSystem files, IEnvironment environment, IDiagnosticsLog log)
    {
        _files = files;
        _environment = environment;
        _log = log;
    }

    /// <summary>
    /// Whether <paramref name="executable"/> takes the argument. Reads the whole program the first time,
    /// so not for the UI thread; the answer is kept till the file changes.
    /// </summary>
    public bool TakesVr(string executable)
    {
        // No runtime of a headset runs there: the simulator is built without VR.
        if (_environment.IsMacOS)
            return false;

        try
        {
            string simulator = Simulator(executable);
            if (_files.LastWriteAndSize(simulator) is not { } file)
                return false;

            lock (_gate)
                if (_last is { } last && last.Path == simulator && last.Written == file.LastWriteUtc && last.Size == file.Size)
                    return last.Takes;

            bool takes = Contains(simulator, Usage);
            lock (_gate)
                _last = (simulator, file.LastWriteUtc, file.Size, takes);
            return takes;
        }
        catch (Exception ex)
        {
            _log.Log($"looking for VR in {executable}", ex);
            return false;
        }
    }

    /// <summary>The program that gets the arguments: eu07_starter.exe passes them on to the simulator named in it.</summary>
    private string Simulator(string executable)
    {
        if (!string.Equals(Path.GetFileName(executable), ExecutableLocator.WindowsStarterName, StringComparison.OrdinalIgnoreCase))
            return executable;

        string text = Encoding.Latin1.GetString(_files.ReadAllBytes(executable));
        string? name = SimulatorName().Matches(text)
            .Select(match => match.Value)
            .FirstOrDefault(found => !string.Equals(found, ExecutableLocator.WindowsStarterName, StringComparison.OrdinalIgnoreCase));
        return name is null ? executable : Path.Combine(Path.GetDirectoryName(executable) ?? "", name);
    }

    [GeneratedRegex(@"eu07[\w.\-]*\.exe", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SimulatorName();

    private bool Contains(string path, byte[] wanted)
    {
        using var stream = _files.OpenRead(path);
        byte[] block = new byte[1 << 20];
        // The end of a block is looked at again with the next one: what is looked for may lie across the two.
        int kept = 0;
        while (stream.Read(block, kept, block.Length - kept) is var read and > 0)
        {
            var filled = block.AsSpan(0, kept + read);
            if (filled.IndexOf(wanted) >= 0)
                return true;
            kept = Math.Min(wanted.Length - 1, filled.Length);
            filled[^kept..].CopyTo(block);
        }
        return false;
    }
}
