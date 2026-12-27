using System;
using System.Collections.Generic;
using StarterNG.Domain.Sceneries;

namespace StarterNG.Application.Abstractions;

public readonly record struct SceneryLoadProgress(int Loaded, int Total, string FileName);

public interface ISceneryRepository
{
    IReadOnlyList<Scenery> LoadAll(IProgress<SceneryLoadProgress>? progress = null);

    Scenery? Load(string path);

    /// <summary>The scenery files there are now; null while their folder is away.</summary>
    IReadOnlyList<string>? ListFiles();

    /// <summary>The files a scenery's own text comes from: its file, and its stored scenario where that is all there is.</summary>
    IReadOnlyList<string> OwnFiles(string path);

    /// <summary>The simulator asked for what only it can read, as it stands now; null when none is.</summary>
    string? Simulator { get; }
}
