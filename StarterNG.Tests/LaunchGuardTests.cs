using System.IO;
using StarterNG.Application;
using StarterNG.Domain.Settings;
using StarterNG.Infrastructure.Adapters;
using StarterNG.Tests.Fakes;

namespace StarterNG.Tests;

/// <summary>
/// The start marker the simulator leaves while it starts (crashdumps/session.json,
/// utilities/sessionstate.cpp), the failed starts it tells of and the safe mode offered after them.
/// </summary>
public class LaunchGuardTests
{
    private const string Marker =
        "{\"schema\":\"eu07.session/1\",\"session_id\":\"5f0c2c7e-9a1b-4c55-8d3e-2b8f61a0c9d4\",\"short_id\":\"MSZ-7K3FQ-9QX2M\"," +
        "\"pid\":4242,\"written_unix\":1796260000,\"git_sha\":\"f4d31e78\",\"phase\":\"scenery_loading\",\"renderer\":\"vulkan\"," +
        "\"launcher\":\"starterng/1.5.0\",\"safe_mode\":false}";

    /// <summary>The written_unix of <see cref="Marker"/>.</summary>
    private static readonly DateTimeOffset Written = DateTimeOffset.FromUnixTimeSeconds(1796260000);

    private static (InMemoryFileSystem Files, LaunchGuard Guard) Setup(bool running = false) =>
        Setup(running ? Written.AddMinutes(-1) : null);

    /// <param name="processStarted">When the process with the marker's id was started, null when none runs.</param>
    private static (InMemoryFileSystem Files, LaunchGuard Guard) Setup(DateTimeOffset? processStarted)
    {
        var files = new InMemoryFileSystem();
        return (files, new LaunchGuard(files, new GamePaths("game"), TestLog.Over(files), _ => processStarted));
    }

    [Fact]
    public void Without_a_marker_the_start_before_went_well()
    {
        var (_, guard) = Setup();
        Assert.Null(guard.Offer());
        Assert.Equal(0, guard.ConsecutiveFailures);
    }

    /// <summary>The offer looked at, and the simulator started (in the safe mode or not): the failure counted.</summary>
    private static SafeModeOffer? StartAfter(LaunchGuard guard)
    {
        var offer = guard.Offer();
        if (offer is not null && guard.SetAside())
            guard.Count(offer);
        return offer;
    }

    [Fact]
    public void A_marker_of_a_process_that_is_gone_is_a_failed_start_counted_once()
    {
        var (files, guard) = Setup();
        files.WithFile(guard.MarkerPath, Marker);

        var offer = StartAfter(guard);

        Assert.NotNull(offer);
        Assert.Equal("scenery_loading", offer!.Last.Phase);
        Assert.Equal("vulkan", offer.Last.Renderer);
        Assert.Equal("MSZ-7K3FQ-9QX2M", offer.Last.ShortId);
        Assert.Equal(1, offer.Level);
        Assert.False(files.FileExists(guard.MarkerPath));
        Assert.True(files.FileExists(guard.MarkerPath + ".failed"));
        Assert.Equal(1, guard.ConsecutiveFailures);
        // counted once: nothing left to set aside again, and the next look finds no failure
        Assert.False(guard.SetAside());
        Assert.Equal(1, guard.ConsecutiveFailures);
        Assert.Null(guard.Offer());
    }

    [Fact]
    public void Going_back_from_the_offer_leaves_the_marker_and_the_count_for_the_next_start()
    {
        var (files, guard) = Setup();
        files.WithFile(guard.CountPath, "1");
        files.WithFile(guard.MarkerPath, Marker);

        // the question shown, and the player goes back: only looked at
        var first = guard.Offer();
        Assert.NotNull(first);
        Assert.Equal(2, first!.Failures);
        Assert.True(files.FileExists(guard.MarkerPath));
        Assert.False(files.FileExists(guard.MarkerPath + ".failed"));
        Assert.Equal(1, guard.ConsecutiveFailures);

        // Start again: the same offer, and the start then counts it once
        var again = guard.Offer();
        Assert.Equal(first, again);
        Assert.True(guard.SetAside());
        guard.Count(again!);
        Assert.Equal(2, guard.ConsecutiveFailures);
        Assert.False(files.FileExists(guard.MarkerPath));
        Assert.Null(guard.Offer());
    }

    [Fact]
    public void A_marker_of_a_simulator_still_starting_is_no_failure()
    {
        var (files, guard) = Setup(running: true);
        files.WithFile(guard.MarkerPath, Marker);
        Assert.Null(guard.Offer());
        Assert.True(files.FileExists(guard.MarkerPath));
    }

    [Fact]
    public void A_marker_set_aside_for_a_start_that_did_not_happen_goes_back_uncounted()
    {
        var (files, guard) = Setup();
        files.WithFile(guard.MarkerPath, Marker);
        var offer = guard.Offer();

        Assert.True(guard.SetAside());
        Assert.False(files.FileExists(guard.MarkerPath));
        guard.PutBack();

        Assert.Equal(Marker, files.ReadAllText(guard.MarkerPath));
        Assert.False(files.FileExists(guard.MarkerPath + ".failed"));
        Assert.Equal(0, guard.ConsecutiveFailures);
        Assert.Equal(offer, guard.Offer());
    }

    [Fact]
    public void A_marker_the_new_run_wrote_is_not_overwritten_when_putting_back()
    {
        var (files, guard) = Setup();
        files.WithFile(guard.MarkerPath, Marker);
        Assert.True(guard.SetAside());
        string fresh = Marker.Replace("4242", "5151");
        files.WithFile(guard.MarkerPath, fresh);

        guard.PutBack();

        Assert.Equal(fresh, files.ReadAllText(guard.MarkerPath));
    }

    [Fact]
    public void The_marker_says_when_it_was_written()
    {
        var marker = LaunchGuard.Parse(Marker);
        Assert.Equal(1796260000, marker!.WrittenUnix);
        Assert.Equal(4242, marker.ProcessId);
    }

    [Fact]
    public void A_process_that_got_the_id_of_the_simulator_after_it_crashed_is_not_the_simulator()
    {
        // the simulator crashed after writing the marker; its id now belongs to a process started later
        var (files, guard) = Setup(processStarted: Written.AddMinutes(3));
        files.WithFile(guard.MarkerPath, Marker);

        var offer = guard.Offer();

        Assert.NotNull(offer);
        Assert.Equal(4242, offer!.Last.ProcessId);
    }

    [Theory]
    [InlineData(-600)]
    [InlineData(0)]
    // the marker gives whole seconds, cut down
    [InlineData(1)]
    public void The_simulator_started_before_its_marker_was_written_is_still_starting(int secondsAfter)
    {
        var (files, guard) = Setup(processStarted: Written.AddSeconds(secondsAfter));
        files.WithFile(guard.MarkerPath, Marker);

        Assert.Null(guard.Offer());
        Assert.True(files.FileExists(guard.MarkerPath));
    }

    [Fact]
    public void A_marker_without_its_time_goes_by_the_id_alone()
    {
        var (files, guard) = Setup(processStarted: Written.AddDays(1));
        files.WithFile(guard.MarkerPath, Marker.Replace("\"written_unix\":1796260000,", ""));

        Assert.Null(guard.Offer());
    }

    [Fact]
    public void Failures_in_a_row_raise_the_level_and_a_start_that_went_well_ends_the_row()
    {
        var (files, guard) = Setup();
        files.WithFile(guard.MarkerPath, Marker);
        Assert.Equal(1, StartAfter(guard)!.Level);
        files.WithFile(guard.MarkerPath, Marker);
        Assert.Equal(2, StartAfter(guard)!.Level);
        files.WithFile(guard.MarkerPath, Marker);
        Assert.Equal(3, StartAfter(guard)!.Level);
        files.WithFile(guard.MarkerPath, Marker);
        Assert.Equal(3, StartAfter(guard)!.Level);
        Assert.Equal(4, guard.ConsecutiveFailures);

        // the start after went to its first frame: the simulator took its marker away
        Assert.Null(StartAfter(guard));
        Assert.Equal(0, guard.ConsecutiveFailures);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"schema\":\"something/1\",\"phase\":\"startup\"}")]
    [InlineData("[1,2,3]")]
    public void What_is_no_marker_is_left_alone(string text)
    {
        Assert.Null(LaunchGuard.Parse(text));
    }

    [Fact]
    public void The_safe_mode_takes_the_other_renderer_than_the_one_that_failed()
    {
        var afterVulkan = SafeModePlan.For(new SafeModeOffer(new FailedStart("gfx_init", "vulkan", false, "", 1), 1));
        Assert.Equal("default", afterVulkan.Renderer);
        Assert.False(afterVulkan.LeastSettings);
        Assert.False(afterVulkan.RebuildShaderCache);

        var afterOpenGl = SafeModePlan.For(new SafeModeOffer(new FailedStart("gfx_init", "default", true, "", 1), 2));
        Assert.Equal("vulkan", afterOpenGl.Renderer);
        Assert.True(afterOpenGl.LeastSettings);
        Assert.True(afterOpenGl.RebuildShaderCache);

        // any other word is taken for OpenGL
        Assert.Equal("vulkan", SafeModePlan.For(new SafeModeOffer(new FailedStart("startup", "opengl", false, "", 1), 1)).Renderer);
        Assert.Equal("default", SafeModePlan.For(new SafeModeOffer(new FailedStart("startup", " Vulkan ", false, "", 1), 1)).Renderer);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_marker_that_doesnt_say_the_renderer_gets_opengl(string renderer)
    {
        var plan = SafeModePlan.For(new SafeModeOffer(new FailedStart("startup", renderer, false, "", 1), 1));
        Assert.Equal(SafeMode.OpenGl, plan.Renderer);
        Assert.Equal("default", plan.Renderer);
        Assert.False(SafeMode.IsVulkan(plan.Renderer));
    }

    [Fact]
    public void The_safe_mode_changes_a_copy_and_the_players_settings_stay()
    {
        var settings = new SimulatorSettings { RendererWord = "vulkan", MaxTextureSize = 8192 };
        var safe = SafeMode.Apply(settings, new SafeModePlan("default", LeastSettings: false, RebuildShaderCache: false));

        Assert.Null(safe.RendererWord);
        Assert.Equal("default", SafeMode.RendererOf(safe));
        Assert.True(GraphicsPreset.Low.Matches(safe) || safe.MaxTextureSize < 8192);
        Assert.Equal("vulkan", settings.RendererWord);
        Assert.Equal(8192, settings.MaxTextureSize);

        var vulkan = SafeMode.Apply(new SimulatorSettings(), new SafeModePlan("vulkan", true, true));
        Assert.Equal("vulkan", vulkan.RendererWord);
    }

    [Fact]
    public void The_shader_cache_goes_and_the_record_of_driver_crashes_stays()
    {
        var cacheFiles = new InMemoryFileSystem();
        var environment = new FakeEnvironment().AsWindows("C:/Users/kolejarz/AppData/Roaming");
        string cache = Path.Combine("C:/Users/kolejarz/AppData/Roaming", "MaSzyna", "cache", "vulkan14");
        cacheFiles.WithFile(Path.Combine(cache, "shaders", "mat_default.frag.0123.spv"), "spirv")
             .WithFile(Path.Combine(cache, "pipelines.bin"), "cache")
             .WithFile(Path.Combine(cache, "driver_crashes.txt"), "water_snowlayer.comp");

        int removed = SafeMode.RebuildShaderCache(cacheFiles, environment, TestLog.Over(cacheFiles));

        Assert.Equal(2, removed);
        Assert.False(cacheFiles.FileExists(Path.Combine(cache, "pipelines.bin")));
        Assert.True(cacheFiles.FileExists(Path.Combine(cache, "driver_crashes.txt")));
    }

    private const string Home = "/home/kolejarz";

    private static string LinuxFolder(params string[] parts) => Path.Combine(new[] { Home }.Concat(parts).ToArray());

    [Fact]
    public void On_linux_the_simulators_folder_is_under_an_absolute_xdg_config_home()
    {
        var files = new InMemoryFileSystem();
        var environment = new FakeEnvironment().With("HOME", Home).With("XDG_CONFIG_HOME", "/srv/cfg");

        Assert.Equal(Path.Combine("/srv/cfg", "MaSzyna"), SafeMode.SimulatorFolder(files, environment));
        // without the variable, ~/.config
        Assert.Equal(LinuxFolder(".config", "MaSzyna"),
                     SafeMode.SimulatorFolder(files, new FakeEnvironment().With("HOME", Home)));
    }

    [Theory]
    [InlineData("~/cfg")]
    [InlineData("cfg")]
    [InlineData("")]
    public void On_linux_an_xdg_config_home_that_is_not_absolute_counts_as_not_set(string xdg)
    {
        var files = new InMemoryFileSystem();
        var environment = new FakeEnvironment().With("HOME", Home).With("XDG_CONFIG_HOME", xdg);

        Assert.Equal(LinuxFolder(".config", "MaSzyna"), SafeMode.SimulatorFolder(files, environment));
    }

    [Fact]
    public void On_linux_the_folder_of_the_earlier_releases_is_kept_while_the_new_one_does_not_exist()
    {
        var files = new InMemoryFileSystem();
        string legacy = LinuxFolder(".config", "MaSzyna");
        files.WithFile(Path.Combine(legacy, "cache", "vulkan14", "pipelines.bin"), "cache");
        var environment = new FakeEnvironment().With("HOME", Home).With("XDG_CONFIG_HOME", "/srv/cfg");

        Assert.Equal(legacy, SafeMode.SimulatorFolder(files, environment));
        // the shader cache there is the one the safe mode removes
        Assert.Equal(new[] { Path.Combine(legacy, "cache", "vulkan14", "pipelines.bin") },
                     SafeMode.ShaderCacheFiles(files, environment));

        // once the new folder is there, it is the one
        files.WithDirectory(Path.Combine("/srv/cfg", "MaSzyna"));
        Assert.Equal(Path.Combine("/srv/cfg", "MaSzyna"), SafeMode.SimulatorFolder(files, environment));
    }

    [Fact]
    public void On_linux_without_a_home_or_an_absolute_xdg_config_home_there_is_no_folder()
    {
        Assert.Null(SafeMode.SimulatorFolder(new InMemoryFileSystem(), new FakeEnvironment().With("XDG_CONFIG_HOME", "cfg")));
    }
}
