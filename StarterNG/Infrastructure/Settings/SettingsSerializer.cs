using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using StarterNG.Classes;
using StarterNG.Domain.Settings;
using StarterNG.Infrastructure.Adapters;

namespace StarterNG.Infrastructure.Settings;

public sealed class SettingsSerializer
{
    /// <summary>
    /// An ini of before the tapes of the trains, its recording turned on ("blackbox yes", with the physics log of every
    /// vehicle, hundreds of files on a big scenery): moved to the tapes of the trains, the log of every vehicle off.
    /// Once: saved, the line of the trains' tapes is in the file, even turned off again before. A change of the
    /// starter's, after the file is read, so saving writes it.
    /// </summary>
    public static void MoveToTrainTapes(SimulatorSettings s)
    {
        if (s.PhysicsLogTrainsInIni || !s.BlackBoxInIni || !s.BlackBox)
            return;
        s.PhysicsLogTrains = true;
        s.PhysicsLogTrainsInIni = true;
        s.PhysicsLog = false;
    }

    public void Read(SimulatorSettings s, ConfigFile c)
    {
        s.LanguageWasSet = c.Has("lang");
        s.LanguageCode = c.GetString("lang", "");
        s.Language = s.LanguageCode;
        s.Fullscreen = c.GetBool("fullscreen", false);
        s.PauseWhenInactive = c.GetBool("inactivepause", true);
        s.NetworkServer = c.Has("network.server");
        s.FpsAverage = c.GetDouble("fpsaverage", 0);
        s.PauseOnStart = c.GetBool("pause", false);

        // As the old starter read it (src/uSettings.pas): of X its level and its sign, of Y
        // only the sign. Both are written as that starter wrote them, one of its four speeds
        // and 0.5, whatever the file had. A number that cannot be read leaves the standard level.
        var mouse = c.GetTokens("mousescale");
        if (mouse.Length >= 1 && TryParseMouseScale(mouse[0], out double mx))
        {
            s.InvertMouseHorizontal = mx < 0;
            s.CursorSensitivity = SimulatorSettings.MouseLevelOf(mx);
        }
        if (mouse.Length >= 1)
            s.InvertMouseVertical = mouse.Length >= 2 && TryParseMouseScale(mouse[1], out double my) && my < 0;

        s.IgnoreGamepad = !c.GetBool("input.gamepad", false);
        s.FeedbackMode = Clamp(c.GetInt("feedbackmode", 1), 0, 5);
        s.FeedbackPort = c.GetInt("feedbackport", 888);
        s.UartEnabled = c.Has("uart");
        var uart = c.GetTokens("uart");
        s.UartPort = uart.ElementAtOrDefault(0) ?? "";
        s.UartBaud = ParseInt(uart.ElementAtOrDefault(1) ?? "", 0) is > 0 and var baud ? baud : Uart.DefaultBaud;
        s.UartUpdateTime = uart.Length >= 3 &&
                           double.TryParse(uart[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double every) &&
                           every >= 0
            ? every
            : Uart.DefaultUpdateTime;
        s.UartTune = Uart.TuneInFile(c.GetString("uarttune", ""));
        s.UartDebug = c.GetBool("uartdebug", false);
        if (c.Has("uartfeature"))
        {
            var uf = Uart.FeaturesOn(c.GetRaw("uartfeature"));
            s.UartMain = uf.Contains("main"); s.UartScnd = uf.Contains("scnd"); s.UartTrain = uf.Contains("train");
            s.UartLocal = uf.Contains("local"); s.UartRadioVolume = uf.Contains("radiovolume"); s.UartRadioChannel = uf.Contains("radiochannel");
            s.UartDynamicBrake = uf.Contains("dynamicbrake");
        }
        else
        {
            s.UartMain = s.UartScnd = s.UartTrain = s.UartLocal = true;
            s.UartRadioVolume = s.UartRadioChannel = s.UartDynamicBrake = false;
        }

        s.SelectExeAutomatically = c.GetBool("starter.exe.auto", true);
        s.ExecutablePath = c.GetString("starter.exe.path", "eu07.exe");
        s.DebugMode = c.GetBool("debugmode", false);
        s.VirtualShunting = c.GetBool("ai.trainman", true);
        s.LogMissingVehicleFiles = c.GetBool("starter.logmissingvehicles", false);

        // Vulkan unless the file says otherwise: the simulator's own is OpenGL, so the starter always writes it.
        string renderer = c.GetString("gfxrenderer", SimulatorSettings.WordOf(GraphicsBackend.Vulkan)).Trim();
        s.Backend = SimulatorSettings.BackendOf(renderer);
        s.RendererWord = renderer.Length > 0 && !SimulatorSettings.KnownRendererWord(renderer) ? renderer : null;
        s.Width = c.GetInt("width", 1280);
        s.Height = c.GetInt("height", 720);
        s.BufferScalePercent = ReadBufferScale(c);
        s.MaxTextureSize = c.GetInt("maxtexturesize", 4096);
        s.MaxCabTextureSize = c.GetInt("maxcabtexturesize", 4096);
        s.TextureFiltering = Math.Max(1, c.GetDouble("anisotropicfiltering", 8));
        s.AntiAliasing = ReadAntiAliasing(c);
        s.DynamicLights = Clamp(c.GetInt("dynamiclights", 7), 0, 7);
        s.DrawRangeFactor = c.GetDouble("gfx.drawrange.factor.max", 3.0);
        s.VSync = c.GetBool("vsync", false);
        s.Smoke = c.GetBool("gfx.smoke", true);
        s.SmokeFidelity = Clamp(c.GetInt("gfx.smoke.fidelity", 1), 1, 4);
        s.ChromaticAberration = c.GetBool("gfx.postfx.chromaticaberration.enabled", true);
        s.MotionBlur = c.GetBool("gfx.postfx.motionblur.enabled", true);
        s.ExtraEffects = c.GetBool("gfx.extraeffects", true);
        s.EnvMap = c.GetBool("gfx.envmap.enabled", true);
        s.RenderShadows = c.GetBool("gfx.shadowmap.enabled", true);
        // A negative rate counts as its size; none at all, as never.
        double reflections = Math.Abs(c.GetDouble("gfx.reflections.framerate", 1 / 300.0));
        s.ReflectionsFramerate = reflections > 0 ? reflections : 1 / 300.0;

        // map size, unread, projection range, unread
        var shadowTune = c.GetTokens("shadowtune");
        if (shadowTune.Length >= 1) s.ShadowMapResolution = ParseInt(shadowTune[0], 2048);
        if (shadowTune.Length >= 3) s.ShadowProjectionRange = (int)Math.Round(ParseDouble(shadowTune[2], 250));
        if (shadowTune.Length >= 2) s.ShadowTuneUnused[0] = shadowTune[1];
        if (shadowTune.Length >= 4) s.ShadowTuneUnused[1] = shadowTune[3];

        s.ShadowRankCutoff = c.GetInt("gfx.shadow.rank.cutoff", 3);
        // the simulator's own: track sections, models and vehicles (Globals.h)
        s.ReflectionsFidelity = Clamp(c.GetInt("gfx.reflections.fidelity", 2), 0, 2);
        s.FieldOfView = Clamp((int)Math.Round(c.GetDouble("fieldofview", 45)), 10, 75);
        s.PythonScreens = c.GetBool("python.enabled", true);
        s.PythonThreadedUpload = c.GetBool("python.threadedupload", true);
        // The simulator takes any rate above zero; at or below it, no limit.
        double fpsLimit = c.GetDouble("fpslimit", 0);
        s.FpsLimitEnabled = fpsLimit > 0;
        if (s.FpsLimitEnabled) s.FpsLimit = fpsLimit;
        s.ShadowAngleLimit = c.GetDouble("gfx.shadow.angle.min", 0.2);
        s.FullscreenWindowed = c.GetBool("fullscreenwindowed", false);
        s.FullscreenMonitor = LegacyText.Utf8From1250(c.GetString("fullscreenmonitor", "").Trim());

        s.SplineFidelity = Clamp(c.GetInt("splinefidelity", 1), 1, 4);
        s.FullPhysics = c.GetBool("fullphysics", true);
        s.EnableTraction = c.GetBool("enabletraction", true);
        s.LiveTraction = c.GetBool("livetraction", true);
        s.PhysicsLog = c.GetBool("physicslog", false);
        s.PhysicsLogTrainsInIni = c.Has("physicslog.trains");
        s.PhysicsLogTrains = c.GetBool("physicslog.trains", false);
        // the simulator records the black box along with the physics logs when the ini says nothing of it
        s.BlackBoxInIni = c.Has("blackbox");
        s.BlackBox = s.BlackBoxInIni ? c.GetBool("blackbox", false) : s.PhysicsLog || s.PhysicsLogTrains;
        int debugLog = c.GetInt("debuglog", 3);
        s.DebugLog = (debugLog & 1) != 0;
        s.DebugLogVisible = (debugLog & 2) != 0;
        s.DebugLogExtraBits = debugLog & ~3;
        s.MultipleLogs = c.GetBool("multiplelogs", false);
        s.DisplaySimulation = !c.GetBool("gfx.skiprendering", false);
        s.CrashDamage = c.GetBool("crashdamage", true);
        s.Friction = c.GetDouble("friction", 1.0);
        s.BrakeStep = c.GetDouble("brakestep", 1.0);
        s.BrakeSpeed = c.GetDouble("brakespeed", 3.0);

        s.SoundEnabled = c.GetBool("soundenabled", true);
        s.Volume = Clamp((int)Math.Round(c.GetDouble("sound.volume", 1.0) * 50), 0, 100);
        s.RadioVolume = Clamp((int)Math.Round(c.GetDouble("sound.volume.radio", 0.75) * 100), 0, 100);
        s.VehiclesVolume = Clamp((int)Math.Round(c.GetDouble("sound.volume.vehicle", 1.0) * 100), 0, 100);
        s.PositionalVolume = Clamp((int)Math.Round(c.GetDouble("sound.volume.positional", 1.0) * 100), 0, 100);
        s.AmbientVolume = Clamp((int)Math.Round(c.GetDouble("sound.volume.ambient", 1.0) * 100), 0, 100);
        ReadAudioDevice(c, s);
        s.SkipPipeline = c.GetBool("gfx.skippipeline", false);
        s.PythonScreenUpdateRate = c.Has("python.updatetime")
            ? Clamp(c.GetInt("python.updatetime", 200), 0, 10000)
            : MapOldPyScreenPriority(c.GetString("pyscreenrendererpriority", "normal"));

        s.CompressTextures = c.GetBool("compresstex", true);
        s.ScaleSpeculars = c.GetBool("scalespeculars", true);
        s.ShaderGamma = c.GetBool("gfx.shadergamma", false);
        s.ScreenMipmaps = c.GetBool("python.mipmaps", true);
        s.ExtendedModelConversion = c.GetInt("convertmodels", 0) != 0;
        s.GfxResourceMove = c.GetBool("gfx.resource.move", false);
        s.GfxResourceSweep = c.GetBool("gfx.resource.sweep", true);
        s.TrainPhysicsThreads = Clamp(c.GetInt("async.trainThreads", 0), 0, Environment.ProcessorCount);
        s.IgnoreIrrelevantTrains = c.GetBool("starter.ignoreirrelevant", false);

        s.AutoCloseStarter = c.GetBool("starter.autoclose", false);
        s.LargeThumbnails = c.GetBool("starter.largethumbnails", false);
        s.AutoExpandSceneryTree = c.GetBool("starter.expandtree", false);
        s.AdvancedSettings = c.GetBool("starter.settings.advanced", false);
        s.MovedToStandard = c.GetBool("starter.settings.standard", false);
        s.Revision = c.GetInt("starter.settings.revision", 0);
        s.CpuNotice = c.GetBool("starter.cpunotice", true);
        s.Gpu = string.Equals(c.GetString("starter.gpu", "discrete"), "system", StringComparison.OrdinalIgnoreCase)
            ? GpuPreference.System
            : GpuPreference.Discrete;
        // An unrecognised value means "do not interfere" rather than the nearest
        // state: clamping upwards would silently force every consist ready.
        s.ReadyOverride = c.GetInt("starter.batterydefault", 0) switch
        {
            1 => ConsistReadyOverride.AlwaysCold,
            2 => ConsistReadyOverride.AlwaysReady,
            _ => ConsistReadyOverride.Scenery
        };
        s.ShowAiVehicles = c.GetBool("starter.show.ai", true);
        s.DrivableOnly = c.GetBool("starter.drivableonly", true);
        s.ShowArchivalSceneries = c.GetBool("starter.show.archival", true);
        s.HideArchivalVehicles = c.GetBool("starter.hide.archivalvehicles", true);
        s.LastScenery = c.GetString("starter.last.scenery", "");
        s.WindowMaximized = c.GetBool("starter.window.maximized", false);

        s.Extra.Clear();
        foreach (var key in SimulatorKeys.All)
            if (c.Has(key.Key))
                s.Extra[key.Key] = c.GetRaw(key.Key) ?? string.Empty;
            // the faster choice the simulator's own default is not: written whether or not the file had it
            else if (key.Writes)
                s.Extra[key.Key] = key.Default;

        GraphicsRules.Normalize(s);
    }

    /// <summary>
    /// Keys the simulator reads a set number of words after, whatever stands there:
    /// one the file holds short takes the next keys in, so a save puts it right
    /// even where nobody changed it.
    /// </summary>
    public static readonly string[] FixedLengthKeys = { "uart", "uarttune", "uartfeature" };

    /// <summary>
    /// Keys the simulator takes more than one line of (utilities/Globals.cpp), each adding one more: of these a
    /// line again is no duplicate.
    /// </summary>
    public static readonly string[] RepeatableKeys = { "network.server", "python.viewport", "extraviewport", "test.vehicle" };

    /// <summary>Keys written only when they say something, besides those of <see cref="SimulatorKeys"/>.</summary>
    public static readonly string[] OptionalKeys = { "fpslimit", "fullscreenmonitor" };

    /// <summary>
    /// Keys the simulator no longer goes by, taken out of the file on a save: those of the renderers it has no more,
    /// which it logs as unsupported (usevbo, gfx.usegles, gfx.angleplatform, the frame buffer's size in pixels in
    /// place of gfx.buffer.percent), those it reads and does nothing with, and the starter's own of before.
    /// </summary>
    public static readonly string[] ObsoleteKeys =
    {
        "gfx.postfx.tonemapping",
        "starter.developertools",
        "usevbo",
        "gfx.usegles",
        "gfx.angleplatform",
        "gfx.framebuffer.width",
        "gfx.framebuffer.height",
        "starter.bufferscale",
        "shadows",
        "gfx.shadows.cab.range",
        "smoothtraction",
        "skyenabled",
        "hideconsole",
        "slowmotion",
    };

    /// <summary>
    /// The settings into <paramref name="c"/> as the simulator would run with them,
    /// which leaves <paramref name="settings"/> as they are: a preview writes them too.
    /// </summary>
    public void Write(SimulatorSettings settings, ConfigFile c)
    {
        var s = settings.Copy();
        GraphicsRules.Normalize(s);

        c.Set("lang", string.IsNullOrWhiteSpace(s.LanguageCode)
            ? "en"
            : s.LanguageCode.Trim().ToLowerInvariant());
        c.SetBool("fullscreen", s.Fullscreen);
        c.SetBool("inactivepause", s.PauseWhenInactive);
        c.SetBool("pause", s.PauseOnStart);

        double mx = SimulatorSettings.MouseScaleOf(s.CursorSensitivity) * (s.InvertMouseHorizontal ? -1 : 1);
        double my = SimulatorSettings.MouseScaleY * (s.InvertMouseVertical ? -1 : 1);
        c.Set("mousescale",
            $"{mx.ToString("0.0", CultureInfo.InvariantCulture)} " +
            $"{my.ToString("0.0", CultureInfo.InvariantCulture)}");

        c.SetBool("input.gamepad", !s.IgnoreGamepad);
        c.SetInt("feedbackmode", s.FeedbackMode);
        c.SetInt("feedbackport", s.FeedbackPort);
        // The simulator reads three words after uart and eighteen numbers after
        // uarttune, whatever stands there - with fewer, the next keys of the file
        // go in their place.
        if (s.UartEnabled && Uart.IsPortName(s.UartPort) && s.UartBaud > 0 && s.UartUpdateTime >= 0)
            c.Set("uart", $"{s.UartPort.Trim()} {s.UartBaud.ToString(CultureInfo.InvariantCulture)} " +
                          s.UartUpdateTime.ToString("0.###", CultureInfo.InvariantCulture));
        if (Uart.NormalizeTune(s.UartTune) is { } tune) c.Set("uarttune", tune);
        c.SetBool("uartdebug", s.UartDebug);
        var sb = new StringBuilder();
        if (s.UartMain) sb.Append("main|");
        if (s.UartScnd) sb.Append("scnd|");
        if (s.UartTrain) sb.Append("train|");
        if (s.UartLocal) sb.Append("local|");
        if (s.UartRadioVolume) sb.Append("radiovolume|");
        if (s.UartRadioChannel) sb.Append("radiochannel|");
        if (s.UartDynamicBrake) sb.Append("dynamicbrake|");
        // Left bare, the key would have the simulator take the next four words for
        // its old yes/no form.
        c.Set("uartfeature", sb.Length > 0 ? sb.ToString() : Uart.NoFeatures);

        c.SetBool("starter.exe.auto", s.SelectExeAutomatically);
        c.Set("starter.exe.path", s.ExecutablePath);
        c.SetBool("debugmode", s.DebugMode);
        c.SetBool("ai.trainman", s.VirtualShunting);
        c.SetBool("starter.logmissingvehicles", s.LogMissingVehicleFiles);

        c.Set("gfxrenderer", s.RendererWord ?? SimulatorSettings.WordOf(s.Backend));
        c.SetInt("width", s.Width);
        c.SetInt("height", s.Height);
        // The simulator draws at this part of the window and stretches it to the window.
        c.SetDouble("gfx.buffer.percent", s.BufferScalePercent / 100.0);
        c.SetInt("maxtexturesize", s.MaxTextureSize);
        c.SetInt("maxcabtexturesize", s.MaxCabTextureSize);
        c.SetDouble("anisotropicfiltering", s.TextureFiltering);
        // The older key for the simulators before gfx.antialiasing; of the two, the simulator heeds the one further
        // down, which SettingsStore keeps gfx.antialiasing.
        c.SetInt("multisampling", MultisamplingLevel(s.AntiAliasing));
        c.Set("gfx.antialiasing", AntiAliasingWord(s.AntiAliasing));
        c.SetInt("dynamiclights", s.DynamicLights);
        c.SetDouble("gfx.drawrange.factor.max", s.DrawRangeFactor);
        c.SetBool("vsync", s.VSync);
        c.SetBool("gfx.smoke", s.Smoke);
        c.SetInt("gfx.smoke.fidelity", s.SmokeFidelity);
        c.SetBool("gfx.postfx.chromaticaberration.enabled", s.ChromaticAberration);
        c.SetBool("gfx.postfx.motionblur.enabled", s.MotionBlur);
        c.SetBool("gfx.extraeffects", s.ExtraEffects);
        c.SetBool("gfx.envmap.enabled", s.EnvMap);
        c.SetBool("gfx.shadowmap.enabled", s.RenderShadows);
        c.Set("gfx.reflections.framerate", s.ReflectionsFramerate.ToString("0.######", CultureInfo.InvariantCulture));
        c.Set("shadowtune",
            $"{s.ShadowMapResolution} {s.ShadowTuneUnused[0]} " +
            $"{s.ShadowProjectionRange} {s.ShadowTuneUnused[1]}");
        c.SetInt("gfx.shadow.rank.cutoff", s.ShadowRankCutoff);
        c.SetInt("gfx.reflections.fidelity", s.ReflectionsFidelity);
        c.SetInt("fieldofview", s.FieldOfView);
        c.SetBool("python.enabled", s.PythonScreens);
        c.SetBool("python.threadedupload", s.PythonThreadedUpload);
        if (s.FpsLimitEnabled) c.SetDouble("fpslimit", s.FpsLimit);
        c.SetDouble("gfx.shadow.angle.min", s.ShadowAngleLimit);
        c.SetBool("fullscreenwindowed", s.FullscreenWindowed);
        // The simulator compares the word with GLFW's name of the monitor, which is UTF-8.
        if (!string.IsNullOrWhiteSpace(s.FullscreenMonitor))
            c.Set("fullscreenmonitor", LegacyText.Utf8As1250(s.FullscreenMonitor.Trim()));

        c.SetInt("splinefidelity", s.SplineFidelity);
        c.SetBool("fullphysics", s.FullPhysics);
        c.SetBool("enabletraction", s.EnableTraction);
        c.SetBool("livetraction", s.LiveTraction);
        c.SetBool("physicslog", s.PhysicsLog);
        // written where it says more than the physics logs, or where the file has it already: an ini without it
        // stays so, and a line written once and no longer saying more goes away on the next save
        if (s.BlackBoxInIni || s.BlackBox != (s.PhysicsLog || s.PhysicsLogTrains))
            c.SetBool("blackbox", s.BlackBox);
        // a simulator before it doesn't know the line: an ini without it stays so while it is off
        if (s.PhysicsLogTrainsInIni || s.PhysicsLogTrains)
            c.SetBool("physicslog.trains", s.PhysicsLogTrains);
        c.SetInt("debuglog",
            (s.DebugLog ? 1 : 0) | (s.DebugLogVisible ? 2 : 0) | s.DebugLogExtraBits);
        c.SetBool("multiplelogs", s.MultipleLogs);
        c.SetBool("gfx.skiprendering", !s.DisplaySimulation);
        c.SetBool("crashdamage", s.CrashDamage);
        c.SetDouble("friction", s.Friction);
        c.SetDouble("brakestep", s.BrakeStep);
        c.SetDouble("brakespeed", s.BrakeSpeed);

        c.SetBool("soundenabled", s.SoundEnabled);
        c.SetDouble("sound.volume", s.Volume / 50.0);
        c.SetDouble("sound.volume.radio", s.RadioVolume / 100.0);
        c.SetDouble("sound.volume.vehicle", s.VehiclesVolume / 100.0);
        c.SetDouble("sound.volume.positional", s.PositionalVolume / 100.0);
        c.SetDouble("sound.volume.ambient", s.AmbientVolume / 100.0);
        WriteAudioDevice(c, s);
        c.SetBool("gfx.skippipeline", s.SkipPipeline);
        c.SetInt("python.updatetime", s.PythonScreenUpdateRate);

        c.SetBool("compresstex", s.CompressTextures);
        c.SetBool("scalespeculars", s.ScaleSpeculars);
        c.SetBool("gfx.shadergamma", s.ShaderGamma);
        c.SetBool("python.mipmaps", s.ScreenMipmaps);
        c.Set("convertmodels", s.ExtendedModelConversion ? "143" : "0");
        c.SetBool("gfx.resource.move", s.GfxResourceMove);
        c.SetBool("gfx.resource.sweep", s.GfxResourceSweep);
        c.SetInt("async.trainThreads", s.TrainPhysicsThreads);
        c.SetBool("starter.ignoreirrelevant", s.IgnoreIrrelevantTrains);

        c.SetBool("starter.autoclose", s.AutoCloseStarter);
        c.SetBool("starter.largethumbnails", s.LargeThumbnails);
        c.SetBool("starter.expandtree", s.AutoExpandSceneryTree);
        c.SetBool("starter.settings.advanced", s.AdvancedSettings);
        c.SetBool("starter.settings.standard", s.MovedToStandard);
        c.SetInt("starter.settings.revision", s.Revision);
        c.SetBool("starter.cpunotice", s.CpuNotice);
        c.Set("starter.gpu", s.Gpu == GpuPreference.System ? "system" : "discrete");
        c.SetInt("starter.batterydefault", (int)s.ReadyOverride);
        c.SetBool("starter.show.ai", s.ShowAiVehicles);
        c.SetBool("starter.drivableonly", s.DrivableOnly);
        c.SetBool("starter.show.archival", s.ShowArchivalSceneries);
        c.SetBool("starter.hide.archivalvehicles", s.HideArchivalVehicles);
        if (!string.IsNullOrWhiteSpace(s.LastScenery))
            c.Set("starter.last.scenery", s.LastScenery);
        c.SetBool("starter.window.maximized", s.WindowMaximized);

        // A key left bare would take the next line's key for its value, so an
        // emptied one goes.
        foreach (var key in SimulatorKeys.All)
            if (s.Extra.TryGetValue(key.Key, out string? value) && !string.IsNullOrWhiteSpace(value))
                c.Set(key.Key, value.Trim());
    }

    /// <summary>
    /// <paramref name="keys"/> with the keys that say the same setting along with them: the anti-aliasing is
    /// written in two keys, the older for the simulators before the newer one.
    /// </summary>
    public static IReadOnlyCollection<string> WithCompanions(IReadOnlyCollection<string> keys)
    {
        if (!keys.Intersect(GraphicsGroup.AntiAliasingKeys, StringComparer.OrdinalIgnoreCase).Any())
            return keys;
        var all = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
        all.UnionWith(GraphicsGroup.AntiAliasingKeys);
        return all;
    }

    // The OpenAL Soft options. The names (devices, HRTF data sets, resamplers) can hold spaces, so
    // the simulator takes them in quotes.
    private static void ReadAudioDevice(ConfigFile c, SimulatorSettings s)
    {
        s.AudioDevice = Unquoted(c.GetString("sound.openal.renderer", ""));
        s.AudioOutputMode = FirstTokenOr(c, "sound.outputmode", "auto");
        s.AudioHrtf = FirstTokenOr(c, "sound.hrtf", "auto");
        s.AudioHrtfProfile = Unquoted(c.GetString("sound.hrtf.profile", ""));
        s.AudioResampler = Unquoted(c.GetString("sound.resampler", ""));
        s.AudioLimiter = FirstTokenOr(c, "sound.limiter", "auto");
        s.AudioFrequency = Clamp(c.GetInt("sound.frequency", 0), 0, 192000);
        s.AudioDoppler = Math.Clamp(c.GetDouble("sound.doppler", 0.25), 0.0, 10.0);
        s.AudioLowpass = c.GetBool("sound.efx.lowpass", false);
        s.AudioAirAbsorption = Math.Clamp(c.GetDouble("sound.efx.airabsorption", 0.0), 0.0, 10.0);
    }

    // A key the file lacks is written only when the value differs from the simulator's default, so
    // saving with these left alone adds nothing an older simulator would not know.
    private static void WriteAudioDevice(ConfigFile c, SimulatorSettings s)
    {
        SetName(c, "sound.openal.renderer", s.AudioDevice);
        SetUnlessDefault(c, "sound.outputmode", s.AudioOutputMode, "auto");
        SetUnlessDefault(c, "sound.hrtf", s.AudioHrtf, "auto");
        SetName(c, "sound.hrtf.profile", s.AudioHrtfProfile);
        SetName(c, "sound.resampler", s.AudioResampler);
        SetUnlessDefault(c, "sound.limiter", s.AudioLimiter, "auto");
        if (c.Has("sound.frequency") || s.AudioFrequency != 0) c.SetInt("sound.frequency", s.AudioFrequency);
        if (c.Has("sound.doppler") || Math.Abs(s.AudioDoppler - 0.25) > 1e-9) c.SetDouble("sound.doppler", s.AudioDoppler);
        if (c.Has("sound.efx.lowpass") || s.AudioLowpass) c.SetBool("sound.efx.lowpass", s.AudioLowpass);
        if (c.Has("sound.efx.airabsorption") || s.AudioAirAbsorption != 0.0) c.SetDouble("sound.efx.airabsorption", s.AudioAirAbsorption);
    }

    private static void SetUnlessDefault(ConfigFile c, string key, string value, string fallback)
    {
        if (c.Has(key) || value != fallback)
            c.Set(key, value);
    }

    // An empty name is the library's choice: the line goes, rather than staying with a name in it.
    private static void SetName(ConfigFile c, string key, string name)
    {
        if (name.Length > 0)
            c.Set(key, name.Contains(' ') ? $"\"{name}\"" : name);
        else if (c.Has(key))
            c.Remove(key);
    }

    private static string Unquoted(string value)
    {
        value = value.Trim();
        return value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value;
    }

    private static string FirstTokenOr(ConfigFile c, string key, string fallback)
    {
        string token = FirstToken(c, key);
        return token.Length > 0 ? token : fallback;
    }

    private static string FirstToken(ConfigFile c, string key)
    {
        var tokens = c.GetTokens(key);
        return tokens.Length > 0 ? tokens[0].ToLowerInvariant() : string.Empty;
    }

    private static int ReadBufferScale(ConfigFile c) =>
        Clamp(BufferScaleIn(c), 25, GraphicsRules.MaxBufferScale);

    /// <summary>
    /// The render scale in percent: gfx.buffer.percent as the simulator reads it (a fraction, or above 4 a percent),
    /// else what a starter of before left - its own percent, or the frame buffer the file set against its window.
    /// </summary>
    private static int BufferScaleIn(ConfigFile c)
    {
        if (c.Has("gfx.buffer.percent"))
        {
            double part = c.GetDouble("gfx.buffer.percent", 1);
            return (int)Math.Round(part > 4 ? part : part * 100);
        }
        if (c.Has("starter.bufferscale"))
            return c.GetInt("starter.bufferscale", 100);
        int width = c.GetInt("width", 0);
        int framebuffer = c.GetInt("gfx.framebuffer.width", 0);
        return width > 0 && framebuffer > 0 ? (int)Math.Round(framebuffer * 100.0 / width) : 100;
    }

    /// <summary>
    /// The keys of <paramref name="c"/> set above what the starter lets them go to
    /// (<see cref="GraphicsRules"/>): the next save brings them down.
    /// </summary>
    public static IReadOnlySet<string> OverCapKeys(ConfigFile c)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (c.GetInt("maxcabtexturesize", 0) > GraphicsRules.MaxCabTextureSize)
            keys.Add("maxcabtexturesize");
        var shadowTune = c.GetTokens("shadowtune");
        if (shadowTune.Length >= 3 && ParseDouble(shadowTune[2], 0) > GraphicsRules.MaxShadowRange)
            keys.Add("shadowtune");
        if (BufferScaleIn(c) > GraphicsRules.MaxBufferScale)
            keys.Add("gfx.buffer.percent");
        return keys;
    }

    /// <summary>
    /// The anti-aliasing as the simulator reads it: of gfx.antialiasing and the older multisampling, the one further
    /// down the file, and with neither its own MSAA x4.
    /// </summary>
    private static AntiAliasingMode ReadAntiAliasing(ConfigFile c)
    {
        if (c.Has("gfx.antialiasing") && c.LineOf("gfx.antialiasing") > c.LineOf("multisampling") &&
            AntiAliasingOfWord(c.GetString("gfx.antialiasing", "")) is { } mode)
            return mode;
        return c.GetInt("multisampling", 2) switch
        {
            <= 0 => AntiAliasingMode.Off,
            1 => AntiAliasingMode.Msaa2,
            2 => AntiAliasingMode.Msaa4,
            3 => AntiAliasingMode.Msaa8,
            _ => AntiAliasingMode.Msaa16
        };
    }

    /// <summary>The mode of a gfx.antialiasing word; null for one the simulator does not know.</summary>
    private static AntiAliasingMode? AntiAliasingOfWord(string word) => word.Trim().ToLowerInvariant() switch
    {
        "off" or "no" or "none" or "0" => AntiAliasingMode.Off,
        "msaax2" => AntiAliasingMode.Msaa2,
        "msaax4" => AntiAliasingMode.Msaa4,
        "msaax8" => AntiAliasingMode.Msaa8,
        "msaax16" => AntiAliasingMode.Msaa16,
        "taa" => AntiAliasingMode.Taa,
        "dlss" => AntiAliasingMode.Dlss,
        "dlaa" => AntiAliasingMode.Dlaa,
        "metalfx" => AntiAliasingMode.MetalFx,
        _ => null
    };

    public static string AntiAliasingWord(AntiAliasingMode mode) => mode switch
    {
        AntiAliasingMode.Msaa2 => "msaax2",
        AntiAliasingMode.Msaa4 => "msaax4",
        AntiAliasingMode.Msaa8 => "msaax8",
        AntiAliasingMode.Msaa16 => "msaax16",
        AntiAliasingMode.Taa => "taa",
        AntiAliasingMode.Dlss => "dlss",
        AntiAliasingMode.Dlaa => "dlaa",
        AntiAliasingMode.MetalFx => "metalfx",
        _ => "off"
    };

    private static int MultisamplingLevel(AntiAliasingMode mode) => mode switch
    {
        AntiAliasingMode.Msaa2 => 1,
        AntiAliasingMode.Msaa4 => 2,
        AntiAliasingMode.Msaa8 => 3,
        AntiAliasingMode.Msaa16 => 4,
        _ => 0
    };

    private static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

    /// <summary>
    /// Whether the file's own mousescale can stay as it is: one of the old starter's four
    /// speeds, and 0.5 or -0.5 after it. Otherwise a save writes the one the starter holds,
    /// as every save of the old starter did.
    /// </summary>
    public static bool MouseScaleStands(string? raw)
    {
        string[] tokens = (raw ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return tokens.Length >= 2 &&
               TryParseMouseScale(tokens[0], out double x) &&
               Math.Abs(Math.Abs(x) - SimulatorSettings.MouseScaleOf(SimulatorSettings.MouseLevelOf(x))) < 1e-9 &&
               TryParseMouseScale(tokens[1], out double y) &&
               Math.Abs(Math.Abs(y) - SimulatorSettings.MouseScaleY) < 1e-9;
    }

    private static bool TryParseMouseScale(string token, out double scale) =>
        double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out scale) &&
        double.IsFinite(scale);
    private static double ParseDouble(string s, double fallback) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;

    private static int ParseInt(string s, int fallback) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : fallback;


    private static int MapOldPyScreenPriority(string priority) =>
        priority.ToLowerInvariant() switch
        {
            "lower" => 400,
            "lowest" => 800,
            "idle" => 1600,
            "off" => 0,
            _ => 200
        };
}
