using System;
using System.Collections.Generic;
using System.IO;
using StarterNG.Application.Abstractions;
using StarterNG.Domain.Settings;

namespace StarterNG.Application;

/// <summary>
/// How a start in the safe mode differs from the player's own: the other renderer than the one that
/// failed, low settings, and at a second failure in a row the least settings and the shaders made
/// anew. Started with an extra settings file (eu07.exe -ini, read on top of eu07.ini), so the
/// player's eu07.ini stays as it is: what the safe mode changes is kept only if the player says so.
/// </summary>
public sealed record SafeModePlan(string Renderer, bool LeastSettings, bool RebuildShaderCache)
{
    /// <summary>
    /// The plan for an offer: what failed decides the renderer, how many times in a row how far it
    /// goes. OpenGL after Vulkan, Vulkan after OpenGL; a marker that doesn't say which one failed
    /// gets OpenGL, the way the most cards start.
    /// </summary>
    public static SafeModePlan For(SafeModeOffer offer)
    {
        string failed = offer.Last.Renderer.Trim();
        string renderer = failed.Length == 0 ? SafeMode.OpenGl : SafeMode.OtherRenderer(failed);
        return new SafeModePlan(renderer, offer.Level >= 2, offer.Level >= 2);
    }
}

public static class SafeMode
{
    /// <summary>The simulator's variable that tells it the starter started it in the safe mode.</summary>
    public const string Variable = "EU07_SAFE_MODE";

    /// <summary>The simulator's variable with the name of the starter that started it: it then leaves telling of a crash to it.</summary>
    public const string LauncherVariable = "EU07_LAUNCHER";

    public const string Vulkan = "vulkan";

    /// <summary>The gfxrenderer word of OpenGL, the simulator's own renderer.</summary>
    public static string OpenGl => SimulatorSettings.RenderEngines[0];

    /// <summary>The gfxrenderer word the settings start the simulator with.</summary>
    public static string RendererOf(SimulatorSettings s) =>
        s.RendererWord ?? SimulatorSettings.RenderEngines[Math.Clamp(s.RenderEngine, 0, SimulatorSettings.RenderEngines.Length - 1)];

    public static bool IsVulkan(string renderer) => renderer.Trim().Equals(Vulkan, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The other way of drawing: OpenGL after Vulkan, and Vulkan after anything else, which is taken
    /// for OpenGL. The simulator falls back to OpenGL by itself where Vulkan can't run
    /// (application.cpp, select_gfx_backend), so Vulkan is safe to try.
    /// </summary>
    public static string OtherRenderer(string renderer) => IsVulkan(renderer) ? OpenGl : Vulkan;

    /// <summary>The settings of the safe mode, made on a copy of the player's.</summary>
    public static SimulatorSettings Apply(SimulatorSettings settings, SafeModePlan plan)
    {
        var copy = settings.Copy();
        if (SimulatorSettings.KnownRendererWord(plan.Renderer))
        {
            copy.RendererWord = null;
            copy.RenderEngine = SimulatorSettings.RenderEngineOf(plan.Renderer);
        }
        else
        {
            copy.RendererWord = plan.Renderer;
        }
        (plan.LeastSettings ? GraphicsPreset.Minimal : GraphicsPreset.Low).ApplyTo(copy);
        return copy;
    }

    /// <summary>
    /// The folders of the shader cache of the Vulkan renderer (vulkan14shaders.cpp, user_cache_dir):
    /// the compiled SPIR-V and the pipeline cache, which the simulator makes again. The record of the
    /// shaders a driver crashed on (driver_crashes.txt) beside them is left alone: without it the
    /// shader that took the driver down would be tried again.
    /// </summary>
    public static IReadOnlyList<string> ShaderCacheFiles(IFileSystem files, IEnvironment environment)
    {
        var found = new List<string>();
        if (SimulatorFolder(files, environment) is not { } folder)
            return found;
        string cache = Path.Combine(folder, "cache", "vulkan14");
        string shaders = Path.Combine(cache, "shaders");
        if (files.DirectoryExists(shaders))
            found.AddRange(files.GetFiles(shaders, "*.spv"));
        string pipelines = Path.Combine(cache, "pipelines.bin");
        if (files.FileExists(pipelines))
            found.Add(pipelines);
        return found;
    }

    /// <summary>Removes the shader cache; the files that couldn't be removed are logged and left.</summary>
    public static int RebuildShaderCache(IFileSystem files, IEnvironment environment, IDiagnosticsLog log)
    {
        int removed = 0;
        foreach (string file in ShaderCacheFiles(files, environment))
        {
            try
            {
                files.DeleteFile(file);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Log($"removing {file}", ex);
            }
        }
        log.Log($"Safe mode: {removed} files of the shader cache removed, the simulator makes them again");
        return removed;
    }

    /// <summary>
    /// The simulator's own folder of settings and caches, the MaSzyna folder itself, found the way
    /// the simulator finds it (utilities.cpp, user_config_path and xdg_config_folder). On Linux an
    /// XDG_CONFIG_HOME that isn't an absolute path counts as not set, and ~/.config/MaSzyna, the folder
    /// of the earlier releases, is kept while the folder under XDG_CONFIG_HOME doesn't exist.
    /// </summary>
    public static string? SimulatorFolder(IFileSystem files, IEnvironment environment)
    {
        if (environment.IsWindows)
            return environment.GetVariable("APPDATA") is { Length: > 0 } appData ? Path.Combine(appData, "MaSzyna") : null;
        string? home = environment.GetVariable("HOME");
        bool hasHome = !string.IsNullOrEmpty(home);
        if (environment.IsMacOS)
            return hasHome ? Path.Combine(home!, "Library", "Application Support", "MaSzyna") : null;

        // absolute the way a posix system says it, as the simulator checks it
        string? xdg = environment.GetVariable("XDG_CONFIG_HOME");
        string? configBase = xdg is { Length: > 0 } && xdg[0] == '/' ? xdg
            : hasHome ? Path.Combine(home!, ".config")
            : null;
        if (configBase is null)
            return null;
        string folder = Path.Combine(configBase, "MaSzyna");
        if (hasHome)
        {
            string legacy = Path.Combine(home!, ".config", "MaSzyna");
            if (legacy != folder && !files.DirectoryExists(folder) && !files.FileExists(folder) && files.DirectoryExists(legacy))
                return legacy;
        }
        return folder;
    }
}
