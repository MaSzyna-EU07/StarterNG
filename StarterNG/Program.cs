using Avalonia;
using Avalonia.Threading;
using System;
using System.Threading.Tasks;
using StarterNG.Application;
using StarterNG.Controls;
using StarterNG.Infrastructure;

namespace StarterNG;

static class Program
{

    // What --software-render is looked for in; none for the designer, which calls BuildAvaloniaApp itself.
    private static string[] _args = Array.Empty<string>();

    [STAThread]
    public static void Main(string[] args)
    {
        // Ahead of everything that could draw: what lies beside the starter is the simulator's.
        var graphics = SystemGraphicsLibraries.TakeOnWindows();
        graphics?.ServeTo(typeof(Win32PlatformOptions).Assembly);

        _args = args;

        // Composition root first: everything below, including the crash handlers,
        // resolves its collaborators from this graph.
        AppServices.Initialize();
        if (graphics?.Note is { } note)
            Diagnostics.Log(note);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                Diagnostics.Log("Unhandled exception", ex);
            Diagnostics.Flush();
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Diagnostics.Log("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Fatal", ex);
            throw;
        }
        finally
        {
            Diagnostics.Flush();
        }
    }

    private static AppBuilder WithDiagnosticsLogging(this AppBuilder builder)
    {
        DiagnosticsLogSink.Install();
        return builder;
    }

    // After setup: the dispatcher takes its platform's implementation when first asked
    // for. Not marked handled: a handler that failed half way leaves the state unknown,
    // and the exception goes on to end the program as before, only no longer unexplained.
    private static void LogUiExceptions()
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Diagnostics.Log("Unhandled UI exception", e.Exception);
            Diagnostics.Flush();
        };
    }

    // On Windows the processor draws; on X11 the graphics card, unless --software-render.
    // Under gamescope popups are drawn inside their window, not as windows of their own.
    private static AppBuilder WithSoftwareRender(this AppBuilder builder) =>
        SoftwareRender.ApplyTo(builder, _args, GamescopeWindows.IsGamescope(Environment.GetEnvironmentVariable));

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithSoftwareRender()
            .WithInterFont()
            .WithDiagnosticsLogging()
            .AfterSetup(_ => LogUiExceptions());
}
