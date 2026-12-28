using StarterNG.Application.Abstractions;

namespace StarterNG.Application;

/// <summary>
/// The simulator refused by the application control of Windows: Smart App Control, or a policy a company set.
/// A file Windows calls malicious or unwanted (4556, 4557) is left out: nobody is told to turn the protection
/// off for one.
/// </summary>
public static class AppControl
{
    /// <summary>What Microsoft says of Smart App Control and of turning it off, in the language of the browser.</summary>
    public const string Guide =
        "https://support.microsoft.com/topic/what-is-smart-app-control-285ea03d-fa88-4d56-882e-6698afdb7003";

    /// <summary>The start itself was refused.</summary>
    public static bool Blocked(LaunchError? error) => error?.Code is
        4551 or // ERROR_SYSTEM_INTEGRITY_POLICY_VIOLATION
        4558 or // ERROR_SYSTEM_INTEGRITY_REPUTATION_DANGEROUS_EXT
        4559;   // ERROR_SYSTEM_INTEGRITY_REPUTATION_OFFLINE

    /// <summary>The simulator was started, and ended as one of its libraries was refused: the same errors as NTSTATUS.</summary>
    public static bool BlockedLibrary(int exitCode) =>
        unchecked((uint)exitCode) is 0xC0E90002 or 0xC0E90009 or 0xC0E9000A;
}
