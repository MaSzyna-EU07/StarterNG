using StarterNG.Application;
using StarterNG.Infrastructure.Adapters;
using StarterNG.Tests.Fakes;

namespace StarterNG.Tests;

public class SimulatorExitTests
{
    private static readonly TimeSpan Session = TimeSpan.FromMinutes(20);

    [Fact]
    public void A_session_ended_cleanly_is_no_failure()
    {
        Assert.False(new SimulatorExit(0, Session, []).Failed);
    }

    [Fact]
    public void An_error_code_is_a_failure()
    {
        Assert.True(new SimulatorExit(1, Session, []).Failed);
    }

    [Fact]
    public void A_window_that_only_flashed_is_a_failure_even_with_a_clean_code()
    {
        var exit = new SimulatorExit(0, TimeSpan.FromSeconds(0.2), []);

        Assert.True(exit.Failed);
        Assert.True(exit.Quick);
    }

    [Theory]
    [InlineData(139, "139 (SIGSEGV)")]
    [InlineData(134, "134 (SIGABRT)")]
    [InlineData(-1073741819, "0xC0000005 (access violation)")]
    [InlineData(3, "3")]
    public void The_code_says_what_killed_it(int code, string described)
    {
        Assert.Equal(described, new SimulatorExit(code, Session, []).DescribeCode());
    }

    [Theory]
    [InlineData(0xC0E90002, true)]
    [InlineData(0xC0E90007, false)]
    [InlineData(0xC0000005, false)]
    public void A_library_application_control_refused_is_told_by_the_exit_code(uint code, bool blocked)
    {
        Assert.Equal(blocked, AppControl.BlockedLibrary(unchecked((int)code)));
    }

    [Fact]
    public void A_program_that_cannot_start_leaves_the_error_code_of_the_system()
    {
        var launcher = new SystemProcessLauncher(new TestInstallation().Log);

        var process = launcher.Start(Path.Combine(Path.GetTempPath(), "starterng-no-such-program"), [], null,
                                     new Dictionary<string, string>(), captureErrors: false, out var error);

        Assert.Null(process);
        Assert.Equal(2, error!.Code); // the file is not there, on Windows and on Linux alike
        Assert.Equal(error.Message, $"{error}"); // as the log has it
    }

    [Fact]
    public void Colour_codes_and_blank_lines_are_dropped_from_the_errors()
    {
        var exit = new SimulatorExit(1, Session, ["\u001b[31mBad file: texture\u001b[0m", "", "   "]);

        Assert.Equal(["Bad file: texture"], exit.CleanErrors);
    }

    private static SimulatorExit Ended(uint code) => new(unchecked((int)code), Session, []);

    [Theory]
    [InlineData(0xC0000135u)] // a library missing, explained by eu07_starter.exe
    [InlineData(0xC000001Du)] // an instruction the processor lacks
    [InlineData(0xC0000005u)] // a crash: its minidump by eu07_starter.exe, its box by the simulator
    public void An_error_code_of_the_system_was_explained_by_the_simulators_starter(uint code)
    {
        Assert.True(Ended(code).AlreadyExplained(throughStarter: true, simulatorRan: true));
        Assert.False(Ended(code).AlreadyExplained(throughStarter: false, simulatorRan: true));
    }

    [Fact]
    public void A_close_by_ctrl_c_is_left_without_a_word_by_the_simulators_starter()
    {
        Assert.False(Ended(0xC000013A).AlreadyExplained(throughStarter: true, simulatorRan: true));
    }

    [Fact]
    public void A_refusal_of_the_simulators_starter_is_one_where_the_simulator_never_ran()
    {
        Assert.True(Ended(1).AlreadyExplained(throughStarter: true, simulatorRan: false));
        Assert.False(Ended(1).AlreadyExplained(throughStarter: true, simulatorRan: true));
        Assert.False(Ended(1).AlreadyExplained(throughStarter: false, simulatorRan: false));
        Assert.False(Ended(3).AlreadyExplained(throughStarter: true, simulatorRan: false));
    }

    [Fact]
    public void A_processor_the_simulator_cannot_run_on_it_tells_of_itself()
    {
        Assert.True(Ended(SimulatorExit.UnsupportedProcessor).AlreadyExplained(throughStarter: false, simulatorRan: true));
    }

    [Fact]
    public async Task A_real_process_leaves_its_exit_code_and_error_stream()
    {
        var launcher = new SystemProcessLauncher(new TestInstallation().Log);
        var (shell, script) = OperatingSystem.IsWindows()
            ? ("cmd", new[] { "/c", "echo boom 1>&2 & exit 3" })
            : ("/bin/sh", new[] { "-c", "echo boom >&2; exit 3" });

        var process = launcher.Start(shell, script, null, new Dictionary<string, string>(), captureErrors: true,
                                     out var error);
        Assert.Null(error);
        await process!.WaitForExitAsync();

        Assert.Equal(3, process.ExitCode);
        Assert.Equal("boom", Assert.Single(process.ErrorTail).Trim());
    }

    [Fact]
    public async Task A_real_process_gets_the_environment_it_was_given()
    {
        var launcher = new SystemProcessLauncher(new TestInstallation().Log);
        var (shell, script) = OperatingSystem.IsWindows()
            ? ("cmd", new[] { "/c", "echo %__NV_PRIME_RENDER_OFFLOAD% 1>&2" })
            : ("/bin/sh", new[] { "-c", "echo $__NV_PRIME_RENDER_OFFLOAD >&2" });

        var process = launcher.Start(shell, script, null,
                                     new Dictionary<string, string> { ["__NV_PRIME_RENDER_OFFLOAD"] = "1" },
                                     captureErrors: true, out _);
        await process!.WaitForExitAsync();

        Assert.Equal("1", Assert.Single(process.ErrorTail).Trim());
    }
}
