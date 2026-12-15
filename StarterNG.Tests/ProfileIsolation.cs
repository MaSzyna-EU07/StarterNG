using System.Runtime.CompilerServices;

namespace StarterNG.Tests;

/// <summary>
/// The key bindings are saved through real files under the user's profile (KeyboardConfig.UserConfigPath, from
/// HOME or APPDATA), and every settings page saved in a test saves them too. The tests get a profile of their own,
/// removed when they end, so that a run never writes the player's eu07_input-keyboard.ini.
/// </summary>
internal static class ProfileIsolation
{
    [ModuleInitializer]
    internal static void Isolate()
    {
        string profile = Path.Combine(Path.GetTempPath(), $"starterng-tests-{Environment.ProcessId}");
        Directory.CreateDirectory(profile);
        Environment.SetEnvironmentVariable("HOME", profile);
        Environment.SetEnvironmentVariable("APPDATA", profile);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(profile, recursive: true); }
            catch (IOException) { }
        };
    }
}
