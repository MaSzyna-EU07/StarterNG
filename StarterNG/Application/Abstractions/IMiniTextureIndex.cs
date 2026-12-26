namespace StarterNG.Application.Abstractions;

public interface IMiniTextureIndex
{
    void Preload();

    bool Has(string? miniName);

    string? PathFor(string? miniName);

    string? FallbackPath { get; }

    /// <summary>Goes up with each <see cref="Refresh"/>: pictures kept from before are out of date.</summary>
    int Version { get; }

    /// <summary>The folder is read anew at the next look, after thumbnails were made.</summary>
    void Refresh();
}
