using System;
using System.Threading.Tasks;
using StarterNG.Application;
using StarterNG.Infrastructure;

namespace StarterNG;

/// <summary>
/// Crash reports packed into starter/crash-reports/, one .zip a crash, for the player to attach to a bug report. Nothing
/// is asked and nothing is sent: the report of a crash the starter watched is packed as the crash is told of, the ones
/// of runs it didn't watch at the start of the starter, in the background.
/// </summary>
public partial class MainWindow
{
    /// <summary>At the start of the starter: the reports left from runs it didn't watch, packed in the background.</summary>
    private static void ArchiveCrashReportsInBackground()
    {
        var archive = AppServices.Current.CrashReports;
        _ = Task.Run(() =>
        {
            // whatever goes wrong here is said in the log: nobody waits for this task to hear of it
            try
            {
                int made = archive.ArchiveNew().Count;
                if (made > 0)
                    Diagnostics.Log($"crash reports archived: {made}");
            }
            catch (Exception ex)
            {
                Diagnostics.Log("archiving the crash reports", ex);
            }
        });
    }

    /// <summary>After a crash the starter watched: the package of its report, or null when it left none or it can't be made.</summary>
    private static async Task<string?> ArchiveCrashReportAsync(string? dump)
    {
        var archive = AppServices.Current.CrashReports;
        // the message of the crash shows either way: whatever goes wrong here is said in the log
        try
        {
            return await Task.Run(() => archive.ArchiveOfDump(dump));
        }
        catch (Exception ex)
        {
            Diagnostics.Log("archiving the crash report", ex);
            return null;
        }
    }
}
