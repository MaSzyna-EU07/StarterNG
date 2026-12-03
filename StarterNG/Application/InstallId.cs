using System;
using System.IO;
using StarterNG.Application.Abstractions;

namespace StarterNG.Application;

/// <summary>
/// A random id of this installation, sent with the crash reports so that one installation crashing a hundred times
/// counts as one player, not a hundred. Made of nothing on the computer: a new random UUID, kept in the starter's
/// folder; removing the file gives a new one.
/// </summary>
public sealed class InstallId
{
    private readonly IFileSystem _files;
    private readonly IGamePaths _paths;
    private readonly IDiagnosticsLog _log;
    private string? _id;

    public InstallId(IFileSystem files, IGamePaths paths, IDiagnosticsLog log)
    {
        _files = files;
        _paths = paths;
        _log = log;
    }

    public string Path => System.IO.Path.Combine(_paths.StarterConfig, "install-id.txt");

    public string Get()
    {
        if (_id is not null)
            return _id;
        try
        {
            if (_files.FileExists(Path) && Guid.TryParse(_files.ReadAllText(Path).Trim(), out var kept))
                return _id = kept.ToString("D");
            _id = Guid.NewGuid().ToString("D");
            _files.CreateDirectory(_paths.StarterConfig);
            _files.WriteAllTextAtomic(Path, _id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // an id that can't be kept still serves this run
            _log.Log($"keeping {Path}", ex);
            _id ??= Guid.NewGuid().ToString("D");
        }
        return _id;
    }
}
