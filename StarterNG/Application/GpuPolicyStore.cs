using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using StarterNG.Application.Abstractions;

namespace StarterNG.Application;

public enum GpuPolicyAcceptance
{
    /// <summary>Checked and kept: the simulator reads it at its next start.</summary>
    Stored,

    /// <summary>Not newer than the one kept: a policy never goes back to an older version.</summary>
    NotNewer,

    /// <summary>No trusted key verifies its signature.</summary>
    BadSignature,

    /// <summary>Not a policy (eu07.gpupolicy/1) or without a version.</summary>
    Invalid,

    /// <summary>This starter trusts no key yet, so it takes no policy from the network.</summary>
    NoTrustedKey
}

/// <summary>
/// The GPU policy (eu07.gpupolicy/1, maszyna utilities/gpupolicy.h) the project publishes: which cards and drivers the
/// simulator crashes on and what to do there. The starter fetches it now and then, takes it only with a signature one
/// of the keys built into it verifies (ECDSA P-256, SHA-256, DER, base64) and only when it is newer than the one kept,
/// and keeps it in starter/gpupolicy.json, where the simulator reads it. Whether the signature is good is decided here,
/// not by the simulator, which trusts the files of its installation as it trusts eu07.ini.
/// </summary>
public sealed class GpuPolicyStore
{
    public const string Schema = "eu07.gpupolicy/1";
    public static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);

    /// <summary>
    /// The public keys (PEM) a published policy is signed with. Empty until the maintainers name who holds the key:
    /// until then the policy comes only with the installation, never from the network.
    /// </summary>
    public static readonly IReadOnlyList<string> BuiltInKeys = Array.Empty<string>();

    private readonly IFileSystem _files;
    private readonly IGamePaths _paths;
    private readonly IClock _clock;
    private readonly IDiagnosticsLog _log;
    private readonly IReadOnlyList<string> _keys;

    public GpuPolicyStore(IFileSystem files, IGamePaths paths, IClock clock, IDiagnosticsLog log, IReadOnlyList<string> keys)
    {
        _files = files;
        _paths = paths;
        _clock = clock;
        _log = log;
        _keys = keys;
    }

    public string PolicyPath => Path.Combine(_paths.StarterConfig, "gpupolicy.json");
    public string SignaturePath => PolicyPath + ".sig";
    private string CheckedPath => Path.Combine(_paths.StarterConfig, "gpupolicy.checked");

    public bool HasKeys => _keys.Count > 0;

    /// <summary>The version kept, 0 for none.</summary>
    public int Version => _files.FileExists(PolicyPath) ? VersionOf(_files.ReadAllBytes(PolicyPath)) ?? 0 : 0;

    /// <summary>Whether a day has passed since the last look.</summary>
    public bool Due()
    {
        try
        {
            return !_files.FileExists(CheckedPath) ||
                   !DateTime.TryParse(_files.ReadAllText(CheckedPath).Trim(), System.Globalization.CultureInfo.InvariantCulture,
                                      System.Globalization.DateTimeStyles.RoundtripKind, out var last) ||
                   _clock.UtcNow - last.ToUniversalTime() >= CheckEvery;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    public void MarkChecked()
    {
        try
        {
            _files.CreateDirectory(_paths.StarterConfig);
            _files.WriteAllTextAtomic(CheckedPath, _clock.UtcNow.ToString("O"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log($"writing {CheckedPath}", ex);
        }
    }

    public GpuPolicyAcceptance Accept(byte[] policy, string signature)
    {
        if (!HasKeys)
            return GpuPolicyAcceptance.NoTrustedKey;
        if (!Verifies(policy, signature))
            return GpuPolicyAcceptance.BadSignature;
        if (VersionOf(policy) is not { } version)
            return GpuPolicyAcceptance.Invalid;
        if (version <= Version)
            return GpuPolicyAcceptance.NotNewer;
        try
        {
            _files.CreateDirectory(_paths.StarterConfig);
            _files.WriteAllTextAtomic(SignaturePath, signature.Trim() + "\n");
            _files.WriteAllBytesAtomic(PolicyPath, policy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log($"writing {PolicyPath}", ex);
            return GpuPolicyAcceptance.Invalid;
        }
        _log.Log($"GPU policy {version} taken");
        return GpuPolicyAcceptance.Stored;
    }

    /// <summary>What the kept policy says of a rule, for telling the player why the card is marked.</summary>
    public string? NoteOf(string ruleId)
    {
        try
        {
            if (!_files.FileExists(PolicyPath))
                return null;
            using var document = JsonDocument.Parse(_files.ReadAllBytes(PolicyPath));
            if (!document.RootElement.TryGetProperty("rules", out var rules) || rules.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var rule in rules.EnumerateArray())
            {
                if (rule.ValueKind == JsonValueKind.Object && rule.TryGetProperty("id", out var id) && id.GetString() == ruleId &&
                    rule.TryGetProperty("note", out var note) && note.ValueKind == JsonValueKind.String)
                    return note.GetString();
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private bool Verifies(byte[] policy, string signature)
    {
        byte[] der;
        try
        {
            der = Convert.FromBase64String(signature.Trim());
        }
        catch (FormatException)
        {
            return false;
        }
        foreach (string pem in _keys)
        {
            try
            {
                using var key = ECDsa.Create();
                key.ImportFromPem(pem);
                if (key.VerifyData(policy, der, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                    return true;
            }
            catch (Exception ex) when (ex is CryptographicException or ArgumentException)
            {
                _log.Log("a trusted key of the GPU policy can't be read", ex);
            }
        }
        return false;
    }

    private static int? VersionOf(byte[] policy)
    {
        try
        {
            using var document = JsonDocument.Parse(policy);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.String || schema.GetString() != Schema ||
                !root.TryGetProperty("version", out var version) || !version.TryGetInt32(out int number) || number < 1)
                return null;
            return number;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
