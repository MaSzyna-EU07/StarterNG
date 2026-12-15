using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StarterNG.Application.Abstractions;
using StarterNG.Domain.Settings;

namespace StarterNG.Infrastructure.Settings;

public sealed class ExecutableLocator
{
    private static readonly string[] NeverExecutable =
    {
        ".ini", ".log", ".txt", ".cfg", ".config", ".json", ".dll", ".so", ".dat", ".bak", ".csv", ".xml"
    };

    private readonly IFileSystem _files;
    private readonly IGamePaths _paths;
    private readonly IEnvironment _environment;
    private readonly IDiagnosticsLog _log;

    private string? _wine;
    private bool _wineLookedUp;
    private string? _missingPickLogged;
    private readonly bool _lacksAvx2;

    /// <param name="lacksAvx2">Whether this processor runs no AVX2; asked of it when left out.</param>
    public ExecutableLocator(IFileSystem files, IGamePaths paths, IEnvironment environment, IDiagnosticsLog log,
                             bool? lacksAvx2 = null)
    {
        _files = files;
        _paths = paths;
        _environment = environment;
        _log = log;
        _lacksAvx2 = lacksAvx2 ?? CpuFeatures.LacksAvx2;
    }

    /// <summary>
    /// The end of the name of a simulator built without AVX2, last before any extension:
    /// eu07-x64_2026-11-15_abc1234_noavx2.exe, eu07_noavx2. It runs on any x86-64 processor.
    /// </summary>
    public const string NoAvx2Suffix = "_noavx2";

    public static bool IsNoAvx2(string path) =>
        Path.GetFileNameWithoutExtension(path).EndsWith(NoAvx2Suffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <paramref name="executable"/> stops at its first instruction here: a build
    /// with AVX2 on a processor without it. Such a processor is told so before a start.
    /// </summary>
    public bool WillNotRunHere(string executable) => _lacksAvx2 && !IsNoAvx2(executable);

    /// <summary>The newest build without AVX2 in the installation, or null where there is none.</summary>
    public string? NewestNoAvx2() => ListCandidates().FirstOrDefault(IsNoAvx2);

    public string CanonicalName => _environment.IsWindows ? "eu07.exe" : _environment.IsMacOS ? MacBundleName : "eu07";

    /// <summary>The simulator on macOS: an application bundle in the installation, with eu07 inside.</summary>
    public const string MacBundleName = "MaSzyna.app";

    /// <summary>
    /// The program to start for <paramref name="path"/>: inside a macOS bundle (MaSzyna.app/Contents/MacOS/eu07),
    /// any other path as it is.
    /// </summary>
    // shortcut: the program's name is taken to be eu07, not read from the bundle's Info.plist; read it when a bundle names another.
    public static string Program(string path) =>
        string.Equals(Path.GetExtension(Path.TrimEndingDirectorySeparator(path)), ".app", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(path, "Contents", "MacOS", "eu07")
            : path;

    /// <summary>
    /// The simulator's own starter on Windows, built beside eu07.exe: it checks the processor and the
    /// libraries first, explains a start the system refuses with a bare code, writes the minidump of a
    /// crash from outside, passes the arguments on and returns the simulator's exit code.
    /// </summary>
    public const string WindowsStarterName = "eu07_starter.exe";

    // Picked ahead of the simulator next to it on Windows alone: under Wine neither its checks nor its
    // minidumps are of any use.
    private bool IsWindowsStarter(string path) =>
        _environment.IsWindows &&
        string.Equals(Path.GetFileName(path), WindowsStarterName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The simulator to start: the one picked in the settings, or the best one in
    /// the installation. A pick that is not there - the settings live per user and
    /// are shared by every installation, so it may come from another one - gives
    /// way to the search rather than stopping the start.
    /// </summary>
    public string Resolve(SimulatorSettings settings, out ExeProblem problem)
    {
        if (!settings.SelectExeAutomatically && !string.IsNullOrWhiteSpace(settings.ExecutablePath))
        {
            problem = Validate(FullPath(settings.ExecutablePath));
            if (problem != ExeProblem.NotFound)
                return Program(settings.ExecutablePath);

            string found = Search(out var searched);
            if (searched == ExeProblem.NotFound)
                return Program(settings.ExecutablePath);

            // Resolved on every start and for the title bar, so said once.
            if (_missingPickLogged != settings.ExecutablePath)
            {
                _log.Log($"The chosen simulator {settings.ExecutablePath} is not in {_paths.Root}, using {found}");
                _missingPickLogged = settings.ExecutablePath;
            }
            problem = searched;
            return found;
        }

        return Search(out problem);
    }

    private string Search(out ExeProblem problem)
    {
        string? fallback = null;
        try
        {
            var candidates = Candidates(_paths.Root)
                .OrderBy(Rank)
                .ThenByDescending(path => _lacksAvx2 && IsNoAvx2(path) ? _files.GetLastWriteTimeUtc(path) : DateTime.MinValue)
                .ThenBy(path => IsWindowsStarter(path) ? 0 : 1)
                .ThenBy(path => string.Equals(Path.GetFileName(path), CanonicalName,
                                              StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(path => Path.GetFileName(path).Length);

            foreach (string path in candidates)
            {
                if (Validate(path) == ExeProblem.None)
                {
                    problem = ExeProblem.None;
                    return Program(path);
                }
                fallback ??= Program(path);
            }
        }
        catch (Exception ex)
        {
            _log.Log("looking for the simulator executable", ex);
        }

        if (fallback is not null)
        {
            problem = Validate(fallback);
            return fallback;
        }

        problem = ExeProblem.NotFound;
        return CanonicalName;
    }

    /// <summary>
    /// The order of the search. Without AVX2 a build without it comes first, the newest of
    /// them, even through Wine: the others stop at once. With AVX2 one is the last resort,
    /// as the build made for the processor runs faster; native before Wine either way.
    /// </summary>
    private int Rank(string path)
    {
        int wine = IsExeOnLinux(path) ? 1 : 0;
        int noAvx2 = IsNoAvx2(path) ? 1 : 0;
        return _lacksAvx2 ? (1 - noAvx2) * 2 + wine : wine * 2 + noAvx2;
    }

    public List<string> ListCandidates(string? directory = null)
    {
        try
        {
            return Candidates(directory ?? _paths.Root)
                .OrderByDescending(path => _files.GetLastWriteTimeUtc(Program(path)))
                .Select(Path.GetFileName)
                .ToList()!;
        }
        catch (Exception)
        {
            return new List<string>();
        }
    }

    public ExeProblem Validate(string path)
    {
        path = Program(path);
        try
        {
            if (!_files.FileExists(path))
                return ExeProblem.NotFound;

            if (_environment.IsLinux && Format(path) == BinaryFormat.Unknown)
                return ExeProblem.NotAProgram;

            bool foreign = !MatchesPlatform(path);

            // Started through Wine, a Windows build needs no execute bit of its own.
            if (foreign && RunsThroughWine(path))
                return ExeProblem.WrongPlatform;

            if (!_environment.IsWindows && !_files.IsExecutable(path))
                return ExeProblem.NotExecutable;

            return foreign ? ExeProblem.WrongPlatform : ExeProblem.None;
        }
        catch (Exception)
        {
            return ExeProblem.NotFound;
        }
    }

    /// <summary>
    /// What to start for a simulator binary: the binary itself, or Wine with the
    /// binary as its first argument when it is a Windows build on Linux.
    /// </summary>
    public (string FileName, IReadOnlyList<string> Arguments) LaunchCommand(string executable,
                                                                            IReadOnlyList<string> arguments)
    {
        if (!RunsThroughWine(executable))
            return (executable, arguments);

        return (Wine()!, new[] { executable }.Concat(arguments).ToList());
    }

    /// <summary>Wine from the PATH, or null where there is none - and always on Windows.</summary>
    public string? Wine()
    {
        if (_environment.IsWindows)
            return null;

        if (!_wineLookedUp)
        {
            _wine = FindOnPath("wine") ?? FindOnPath("wine64");
            _wineLookedUp = true;
        }

        return _wine;
    }

    private string? FindOnPath(string name)
    {
        // The PATH of Linux and macOS, whatever the host the tests run on.
        string[] directories = (_environment.GetVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries);
        foreach (string directory in directories)
        {
            string candidate = Path.Combine(directory, name);
            if (_files.FileExists(candidate) && _files.IsExecutable(candidate))
                return candidate;
        }

        return null;
    }

    /// <summary>Whether <paramref name="path"/> is a Windows build the starter hands to Wine.</summary>
    public bool RunsThroughWine(string path)
    {
        try
        {
            return !_environment.IsWindows && Wine() is not null && Format(path) == BinaryFormat.PortableExecutable;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private bool MatchesPlatform(string path) => Format(path) switch
    {
        BinaryFormat.Elf => _environment.IsLinux,
        BinaryFormat.PortableExecutable => _environment.IsWindows,
        _ => true
    };

    private enum BinaryFormat
    {
        Unknown,
        Elf,
        PortableExecutable,
        Script
    }

    private BinaryFormat Format(string path)
    {
        byte[] head = new byte[4];
        using var stream = _files.OpenRead(path);
        if (stream.Read(head, 0, 4) != 4)
            return BinaryFormat.Unknown;

        if (head[0] == 0x4D && head[1] == 0x5A)
            return BinaryFormat.PortableExecutable;
        if (head[0] == 0x7F && head[1] == 0x45 && head[2] == 0x4C && head[3] == 0x46)
            return BinaryFormat.Elf;
        if (head[0] == (byte)'#' && head[1] == (byte)'!')
            return BinaryFormat.Script;

        return BinaryFormat.Unknown;
    }

    // Linux starts nothing else, and on a Windows partition every file has the execute
    // bit: only what is inside tells a program from a note called eu07_todo.
    private bool IsProgramOnLinux(string path)
    {
        try
        {
            return Format(path) != BinaryFormat.Unknown;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private bool IsExeOnLinux(string path) =>
        _environment.IsLinux && string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>The simulators in <paramref name="directory"/>: eu07* files, and on macOS the bundles with eu07 inside.</summary>
    private IEnumerable<string> Candidates(string directory)
    {
        var files = _files.GetFiles(directory, "eu07*").Where(IsCandidate);
        if (!_environment.IsMacOS)
            return files;

        return _files.GetDirectories(directory)
            .Where(path => !string.Equals(Program(path), path, StringComparison.Ordinal) && _files.FileExists(Program(path)))
            .Concat(files);
    }

    private bool IsCandidate(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();

        if (NeverExecutable.Contains(extension))
            return false;

        if (_environment.IsWindows)
            return extension == ".exe";

        // A Windows build is offered only where Wine can start it, and after any
        // native one - see the ordering in Resolve.
        if (_environment.IsLinux)
            return (extension.Length == 0 || extension is ".x86_64" or ".run" or ".appimage" ||
                    (IsExeOnLinux(path) && Wine() is not null)) && IsProgramOnLinux(path);

        // macOS: a native build, or a Windows one where Wine can start it.
        return extension.Length == 0 || (extension == ".exe" && Wine() is not null);
    }

    /// <summary>A path as <see cref="Resolve"/> gives it, which may be relative to the installation, made whole.</summary>
    public string FullPath(string path) =>
        Path.IsPathRooted(path) ? path : Path.Combine(_paths.Root, path);

    /// <summary>
    /// Whether the binary is a Windows build, which runs the Windows code of the
    /// simulator even under Wine. One that cannot be read is taken to suit the host.
    /// </summary>
    public bool IsWindowsBuild(string path)
    {
        try
        {
            return Format(FullPath(path)) switch
            {
                BinaryFormat.PortableExecutable => true,
                BinaryFormat.Elf => false,
                _ => _environment.IsWindows
            };
        }
        catch (Exception)
        {
            return _environment.IsWindows;
        }
    }
}
