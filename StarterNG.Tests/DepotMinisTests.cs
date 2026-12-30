using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using StarterNG.Application;
using StarterNG.Application.Abstractions;
using StarterNG.Tests.Fakes;
using StarterNG.Views;

namespace StarterNG.Tests;

/// <summary>The depot's button that has the simulator draw the vehicle thumbnails, from its menu to what it tells.</summary>
[Collection(AvaloniaControls.Name)]
public sealed class DepotMinisTests : IDisposable
{
    private static readonly string Build = Path.Combine(Path.GetTempPath(), "maszyna", "bin", "eu07_minis");

    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly FakeSimulator _simulator = new();
    private readonly AppServices _services;
    private readonly Depot _depot;
    private readonly Window _window;
    private int _made;

    public DepotMinisTests()
    {
        HeadlessDrawing.Ensure();
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext());

        var installation = new TestInstallation(new InMemoryFileSystem().WithExecutable(Build));
        _services = AppServices.Initialize(installation.Paths, installation.Files, installation.Clock,
                                           installation.Environment, _simulator);
        _services.Settings.SelectExeAutomatically = false;
        _services.Settings.ExecutablePath = Build;
        var scenery = TestScenery.Parser().Parse(
            TestInstallation.At("scenery", "td.scn"),
            """
            //$n Test
            trainset pociag tor_1 10 0
            node -1 -1 ep07-001 dynamic PKP/EP07 ep07 ep07.mmd 0 headdriver 0 enddynamic
            endtrainset
            FirstInit
            """);
        _services.State.CurrentScenery = scenery;
        _services.State.CurrentTrainset = scenery.Trainsets[0];

        _depot = new Depot();
        _depot.MinisMade += () => _made++;
        _window = Controls.Show(_depot, 1600, 1000, themed: true);
    }

    public void Dispose()
    {
        foreach (var dialog in _window.OwnedWindows.ToArray())
            dialog.Close();
        _window.Close();
        Controls.Settle();
        SynchronizationContext.SetSynchronizationContext(_context);
    }

    private Button GenerateButton => _depot.FindControl<Button>("generateMinisButton")!;

    private MenuItem[] OpenMenu()
    {
        ContextMenu? menu = null;
        using (MenuBase.OpenedEvent.AddClassHandler<ContextMenu>((opened, _) => menu = opened))
            GenerateButton.RaiseEvent(Controls.Click());
        Controls.Settle();
        Assert.NotNull(menu);
        return menu.Items.OfType<MenuItem>().ToArray();
    }

    private void Choose(string key)
    {
        var item = Assert.Single(OpenMenu(), i => i.Header as string == App.Loc[key]);
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Controls.Settle();
    }

    private Window Dialog() => Assert.Single(_window.OwnedWindows);

    private void Answer(int button)
    {
        Dialog().GetLogicalDescendants().OfType<Button>().ElementAt(button).RaiseEvent(Controls.Click());
        Controls.Settle();
        Assert.Empty(_window.OwnedWindows);
    }

    private static string Message(Window dialog) => dialog.GetLogicalDescendants().OfType<TextBlock>().First().Text!;

    [Theory]
    [InlineData("MinisConsistMissing", false)]
    [InlineData("MinisConsistAll", true)]
    public void The_thumbnails_of_the_consist_are_drawn_and_shown(string choice, bool overwrite)
    {
        int version = _services.MiniTextures.Version;

        Choose(choice);

        // one at a time: the button waits for the simulator to end
        Assert.False(GenerateButton.IsEnabled);
        Assert.Contains("-consist", _simulator.Arguments!);
        Assert.Equal(overwrite, _simulator.Arguments!.Contains("-force"));
        Assert.Equal(0, _made);

        _simulator.End(0);

        Assert.True(GenerateButton.IsEnabled);
        Assert.Equal(1, _made);
        Assert.NotEqual(version, _services.MiniTextures.Version);
        Assert.Empty(_window.OwnedWindows);
    }

    [Fact]
    public void Without_a_consist_only_every_vehicle_can_be_chosen()
    {
        _services.State.CurrentTrainset!.Vehicles.Clear();

        Assert.Equal(new[] { false, false, true, true }, OpenMenu().Select(item => item.IsEnabled));
    }

    [Fact]
    public void The_missing_thumbnails_of_every_vehicle_are_drawn_without_a_question()
    {
        Choose("MinisEveryMissing");

        Assert.Equal(new[] { "-generate-vehicle-minis" }, _simulator.Arguments);
        _simulator.End(0);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void Replacing_every_thumbnail_asks_first(int button, bool started)
    {
        Choose("MinisEveryAll");
        Assert.Null(_simulator.Arguments);
        Assert.Equal(App.Loc["MinisEveryAllConfirm"], Message(Dialog()));

        Answer(button);

        Assert.Equal(started ? new[] { "-generate-vehicle-minis", "-force" } : null, _simulator.Arguments);
        if (started)
            _simulator.End(0);
        Assert.True(GenerateButton.IsEnabled);
    }

    [Fact]
    public void A_simulator_that_fails_is_told_of_with_the_end_of_its_errors()
    {
        Choose("MinisConsistMissing");
        _simulator.End(1, "no such model");

        string message = Message(Dialog());
        Assert.Contains("(1)", message);
        Assert.Contains("no such model", message);
        // some may have been drawn before it failed
        Assert.Equal(1, _made);

        Answer(0);
        Assert.True(GenerateButton.IsEnabled);
    }

    [Fact]
    public void A_simulator_that_does_not_start_is_told_of()
    {
        _simulator.Refuses = "no rights to run it";

        Choose("MinisConsistMissing");

        Assert.Contains("no rights to run it", Message(Dialog()));
        Assert.Equal(0, _made);
        Answer(0);
        Assert.True(GenerateButton.IsEnabled);
    }

    /// <summary>A simulator that runs until the test ends it.</summary>
    private sealed class FakeSimulator : IProcessLauncher, IProcessHandle
    {
        private readonly TaskCompletionSource _ended = new();

        public string? Refuses { get; set; }

        public IReadOnlyList<string>? Arguments { get; private set; }

        public bool HasExited => _ended.Task.IsCompleted;

        public int? ExitCode { get; private set; }

        public IReadOnlyList<string> ErrorTail { get; private set; } = [];

        public void End(int code, params string[] errors)
        {
            ExitCode = code;
            ErrorTail = errors;
            _ended.SetResult();
            Controls.Settle();
        }

        public Task WaitForExitAsync(CancellationToken cancellationToken = default) => _ended.Task;

        public IProcessHandle? Start(string executablePath, IReadOnlyList<string> arguments, string? workingDirectory,
                                     IReadOnlyDictionary<string, string> environment, bool captureErrors,
                                     out LaunchError? error)
        {
            error = Refuses is null ? null : new LaunchError(Refuses);
            if (Refuses is not null)
                return null;
            Arguments = arguments;
            return this;
        }

        public bool OpenInShell(string pathOrUrl) => false;

        public IProcessHandle? FindRunning(string processName) => null;
    }
}