using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using StarterNG.Application;
using StarterNG.Domain.Settings;
using StarterNG.Infrastructure;
using StarterNG.Views;

namespace StarterNG;

/// <summary>
/// Sending crash reports: asked after a crash the starter watched, and at the start of the starter for the reports
/// of runs it didn't watch; sent in the background, again at a later start when the server couldn't be reached.
/// Nothing of it shows while there is no server (none set in the settings, no EU07_CRASH_SERVER).
/// </summary>
public partial class MainWindow
{
    private bool _askingAboutReports;

    /// <summary>Set once the reports left from before were dealt with in this run of the starter: asked about, or none to ask.</summary>
    private bool _reportsOfferedAtStart;

    /// <summary>
    /// From Opened and Activated: the reports left from before, asked about once in a run of the starter, when nothing
    /// else is on the screen. Not over another window of the starter (a question of its own at the start, the settings
    /// changed outside it) and not while the simulator runs: put off then, and tried again when the window is back.
    /// Looked at after the other handlers of the moment, so a window they open is there to be seen.
    /// </summary>
    private void OfferCrashReportsWhenFree() =>
        Dispatcher.UIThread.Post(() => _ = OfferCrashReportsAtStartAsync(), DispatcherPriority.Background);

    /// <summary>At the start of the starter: the reports nobody answered for, then whatever waits to go.</summary>
    private async Task OfferCrashReportsAtStartAsync()
    {
        if (_reportsOfferedAtStart || _askingAboutReports || OwnedWindows.Count > 0 || AppServices.Current.State.SimulatorRunning)
            return;
        // whatever goes wrong here is said in the log: nobody waits for this task to hear of it
        try
        {
            var services = AppServices.Current;
            if (!services.HasCrashServer)
            {
                _reportsOfferedAtStart = true;
                return;
            }
            services.CrashReports.Apply(services.Settings.CrashReports);
            var unanswered = services.CrashReports.Unanswered();
            // set as the question shows (or when there is none to ask), not while it is put off
            _reportsOfferedAtStart = true;
            if (unanswered.Count > 0)
                await AskAboutReportsAsync(unanswered);
            SendCrashReportsInBackground();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("offering the crash reports at the start", ex);
        }
    }

    /// <summary>After a crash the starter watched: the report of that crash.</summary>
    private async Task OfferCrashReportAsync(string? dump)
    {
        try
        {
            await OfferCrashReportOfAsync(dump);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("offering the crash report", ex);
        }
    }

    private async Task OfferCrashReportOfAsync(string? dump)
    {
        var services = AppServices.Current;
        if (dump is null || !services.HasCrashServer || services.CrashReports.ReportOf(dump) is not { } folder)
            return;
        switch (services.Settings.CrashReports)
        {
            case CrashReportConsent.Always:
                services.CrashReports.Queue(folder, CrashReportConsent.Always);
                break;
            case CrashReportConsent.Never:
                services.CrashReports.Decline(folder);
                break;
            default:
                if (services.CrashReports.State(folder) is null)
                    await AskAboutReportsAsync(new[] { folder });
                break;
        }
        SendCrashReportsInBackground();
    }

    private async Task AskAboutReportsAsync(IReadOnlyList<string> folders)
    {
        if (_askingAboutReports)
            return;
        _askingAboutReports = true;
        try
        {
            var outbox = AppServices.Current.CrashReports;
            var ids = folders.Select(folder => SimulatorAftermath.CrashIdOf(AppServices.Current.Files, Path.Combine(folder, "crash.dmp")))
                             .Where(id => id is not null)
                             .ToList();
            string which = ids.Count > 0 ? string.Join(", ", ids) : folders.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
            string message = string.Format(App.Loc["CrashSendQuestion"], which, outbox.Folder);
            bool? answer = await MessageBox.Choose(this, message, App.Loc["CrashSendTitle"], App.Loc["CrashSendYes"], App.Loc["CrashSendNo"]);
            // closed without an answer: asked again at the next start, for two weeks at most
            if (answer is null)
                return;
            foreach (string folder in folders)
            {
                if (answer.Value)
                    outbox.Queue(folder, CrashReportConsent.Ask);
                else
                    outbox.Decline(folder);
            }
        }
        finally
        {
            _askingAboutReports = false;
        }
    }

    private static void SendCrashReportsInBackground()
    {
        var services = AppServices.Current;
        if (services.CrashTransport() is not { } transport)
            return;
        _ = Task.Run(async () =>
        {
            try
            {
                int sent = await services.CrashReports.SendDueAsync(transport, CancellationToken.None).ConfigureAwait(false);
                if (sent > 0)
                    Diagnostics.Log($"crash reports sent: {sent}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                services.Log.Log("sending crash reports", ex);
            }
        });
    }
}
