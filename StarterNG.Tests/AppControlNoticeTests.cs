using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using StarterNG.Application;
using StarterNG.Application.Abstractions;
using StarterNG.Tests.Fakes;
using StarterNG.Views;

namespace StarterNG.Tests;

/// <summary>What the player is told, and can open, when Windows blocks the simulator.</summary>
[Collection(AvaloniaControls.Name)]
public class AppControlNoticeTests
{
    static AppControlNoticeTests()
    {
        HeadlessDrawing.Ensure();
        if (AppServices.CurrentOrNull is null)
        {
            var installation = new TestInstallation(new InMemoryFileSystem());
            AppServices.Initialize(installation.Paths, installation.Files, installation.Clock, installation.Environment);
        }
    }

    /// <summary>Shows a notice, clicks one of its buttons, and gives its text and the pages opened.</summary>
    private static (string? Text, IReadOnlyList<string> Opened) Answer(Func<Window, IProcessLauncher, Task> show, int clicked)
    {
        // What follows the dialog runs here, in Settle(): left to xunit's threads it could outlast the test,
        // and the tests after it then ran on a thread that is not Avalonia's.
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext());
        var shell = new Shell();
        var owner = new Window();
        owner.Show();
        try
        {
            var notice = show(owner, shell);
            Controls.Settle();
            var dialog = Assert.Single(owner.OwnedWindows);
            string? text = dialog.GetLogicalDescendants().OfType<TextBlock>().First().Text;

            dialog.GetLogicalDescendants().OfType<Button>().ElementAt(clicked).RaiseEvent(Controls.Click());

            Assert.True(SpinWait.SpinUntil(() =>
            {
                Controls.Settle();
                return notice.IsCompleted;
            }, TimeSpan.FromSeconds(5)));
            return (text, shell.Opened);
        }
        finally
        {
            owner.Close();
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Fact]
    public void The_first_button_opens_the_page_of_microsoft()
    {
        var (text, opened) = Answer((owner, shell) => AppControlNotice.ShowAsync(owner, shell, "eu07.exe", "blocked"), 0);

        Assert.Equal($"eu07.exe\nblocked\n\n{App.Loc["AppControlBlocked"]}", text);
        Assert.Equal([AppControl.Guide], opened);
    }

    [Fact]
    public void The_second_button_opens_nothing()
    {
        var (text, opened) = Answer((owner, shell) => AppControlNotice.ShowAsync(owner, shell, "eu07.exe", null), 1);

        Assert.StartsWith("eu07.exe\n\n", text);
        Assert.Empty(opened);
    }

    [Fact]
    public void A_blocked_library_is_told_with_the_exit_code()
    {
        var exit = new SimulatorExit(unchecked((int)0xC0E90002), TimeSpan.FromSeconds(1), []);

        var (text, _) = Answer((owner, shell) => AppControlNotice.ShowForLibraryAsync(owner, shell, "eu07.exe", exit), 1);

        Assert.Contains("0xC0E90002", text);
    }

    [Fact]
    public async Task Another_way_to_end_is_left_to_the_report_of_a_crash()
    {
        var owner = new Window();

        Assert.False(await AppControlNotice.ShowForLibraryAsync(owner, new Shell(), "eu07.exe",
                                                                new SimulatorExit(1, TimeSpan.FromSeconds(1), [])));
        Assert.Empty(owner.OwnedWindows);
    }

    private sealed class Shell : IProcessLauncher
    {
        public List<string> Opened { get; } = [];

        public bool OpenInShell(string pathOrUrl)
        {
            Opened.Add(pathOrUrl);
            return true;
        }

        public IProcessHandle? Start(string executablePath, IReadOnlyList<string> arguments, string? workingDirectory,
                                     IReadOnlyDictionary<string, string> environment, bool captureErrors,
                                     out LaunchError? error) => throw new NotSupportedException();

        public IProcessHandle? FindRunning(string processName) => null;
    }
}
