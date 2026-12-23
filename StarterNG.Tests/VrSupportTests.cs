using StarterNG.Infrastructure.Settings;
using StarterNG.Tests.Fakes;

namespace StarterNG.Tests;

public class VrSupportTests
{
    private const string WithVr = "MZ usage:  [-ini settingsfile] [-vr] [-crashtest av|cpp]";
    private const string WithoutVr = "MZ usage:  [-ini settingsfile] [-crashtest av|cpp] vr.enabled";

    private static VrSupport Over(InMemoryFileSystem files, bool macOs = false) =>
        new(files, new FakeEnvironment { IsMacOS = macOs }, TestLog.Over());

    [Fact]
    public void Only_a_simulator_that_knows_the_argument_takes_vr()
    {
        var files = new InMemoryFileSystem()
            .WithExecutable(TestInstallation.At("eu07-new.exe"), WithVr)
            .WithExecutable(TestInstallation.At("eu07-old.exe"), WithoutVr);
        var vr = Over(files);

        Assert.True(vr.TakesVr(TestInstallation.At("eu07-new.exe")));
        Assert.False(vr.TakesVr(TestInstallation.At("eu07-old.exe")));
        Assert.False(vr.TakesVr(TestInstallation.At("eu07-gone.exe")));
    }

    [Theory]
    [InlineData((1 << 20) - 3)]
    [InlineData((1 << 20) + 7)]
    public void The_argument_is_found_wherever_it_lies_in_the_program(int before)
    {
        var files = new InMemoryFileSystem().WithExecutable(TestInstallation.At("eu07.exe"), new string('x', before) + " [-vr]");

        Assert.True(Over(files).TakesVr(TestInstallation.At("eu07.exe")));
    }

    [Fact]
    public void For_the_simulators_own_starter_the_simulator_it_starts_answers()
    {
        string starter = TestInstallation.At(ExecutableLocator.WindowsStarterName);
        var files = new InMemoryFileSystem()
            .WithExecutable(TestInstallation.At("eu07-x64_2026-12-23_465855dcf-dirty.exe"), WithVr)
            .WithExecutable(TestInstallation.At("eu07-x64_2026-12-20_d289d952a.exe"), WithoutVr)
            .WithExecutable(starter, "MZ eu07_starter.exe\0eu07-x64_2026-12-23_465855dcf-dirty.exe\0");
        Assert.True(Over(files).TakesVr(starter));

        files.WithExecutable(starter, "MZ eu07-x64_2026-12-20_d289d952a.exe\0");
        Assert.False(Over(files).TakesVr(starter));
    }

    [Fact]
    public void An_own_starter_that_names_no_simulator_takes_no_vr()
    {
        string starter = TestInstallation.At(ExecutableLocator.WindowsStarterName);
        var files = new InMemoryFileSystem().WithExecutable(starter, "MZ eu07_starter.exe");

        Assert.False(Over(files).TakesVr(starter));
    }

    [Fact]
    public void A_simulator_replaced_by_another_is_looked_at_again()
    {
        string simulator = TestInstallation.At("eu07.exe");
        var files = new InMemoryFileSystem().WithExecutable(simulator, WithoutVr);
        var vr = Over(files);
        Assert.False(vr.TakesVr(simulator));

        files.WithExecutable(simulator, WithVr).WrittenAt(simulator, files.LastWriteTimeUtc.AddDays(1));

        Assert.True(vr.TakesVr(simulator));
    }

    [Fact]
    public void A_simulator_that_cannot_be_read_takes_no_vr()
    {
        string simulator = TestInstallation.At("eu07.exe");
        var files = new InMemoryFileSystem().WithExecutable(simulator, WithVr).FailReading(simulator);

        Assert.False(Over(files).TakesVr(simulator));
    }

    [Fact]
    public async Task Asked_off_the_ui_thread_the_answer_is_the_same()
    {
        string simulator = Path.GetFullPath(TestInstallation.At("eu07.exe"));
        var files = new InMemoryFileSystem().WithExecutable(simulator, WithVr);

        Assert.True(await Over(files).TakesVrAsync(simulator));
    }

    [Fact]
    public void On_macos_there_is_no_vr()
    {
        var files = new InMemoryFileSystem().WithExecutable(TestInstallation.At("eu07"), WithVr);

        Assert.False(Over(files, macOs: true).TakesVr(TestInstallation.At("eu07")));
    }
}
