using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StarterNG.Application;

/// <summary>
/// Takes out of a crash report what says who sent it, before it leaves the computer: the user's name and home folder
/// in paths and in the log, the computer's name, e-mail addresses. What stays is what a crash is read by: versions,
/// the graphics card and its driver, the phase, the module offsets. The dump that goes along (crash.upload.dmp) is
/// written by the simulator without the process environment, handles or the memory the stack points to, its modules
/// named without their folders and its stacks cut down to the addresses a stack walk needs.
/// </summary>
public sealed class CrashReportScrubber
{
    public const string UserMark = "<user>";
    public const string HostMark = "<host>";

    private static readonly TimeSpan RegexBudget = TimeSpan.FromMilliseconds(250);

    // the user's folder in a Windows path, whoever's it is (Linux and macOS: UnixHome)
    private static readonly Regex UserFolder = new(
        @"(?<head>[A-Za-z]:[\\/]+(?:Users|Documents and Settings)[\\/]+)(?<name>[^\\/:*?""<>|\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexBudget);

    private static readonly Regex UnixHome = new(@"(?<head>/(?:home|Users)/)(?<name>[^/\s""']+)",
                                                 RegexOptions.CultureInvariant, RegexBudget);

    private static readonly Regex Email = new(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}",
                                              RegexOptions.CultureInvariant, RegexBudget);

    private readonly List<(Regex Pattern, string Mark)> _words = new();
    private readonly List<string> _homes = new();

    /// <param name="userNames">the names the user goes by on this computer (the account, its display form)</param>
    /// <param name="homes">the home folders, as they appear in paths</param>
    /// <param name="hostName">the computer's name</param>
    public CrashReportScrubber(IEnumerable<string?> userNames, IEnumerable<string?> homes, string? hostName)
    {
        _homes.AddRange(homes.Where(home => !string.IsNullOrWhiteSpace(home) && home!.Length > 3)
                             .Select(home => home!.TrimEnd('\\', '/'))
                             .OrderByDescending(home => home.Length));
        foreach (string name in userNames.Where(Meaningful).Select(name => name!).Distinct(StringComparer.OrdinalIgnoreCase))
            _words.Add((WholeWord(name), UserMark));
        if (Meaningful(hostName))
            _words.Add((WholeWord(hostName!), HostMark));
    }

    // two letters match too much of the rest of a report to take them out
    private static bool Meaningful(string? word) => word is { Length: >= 3 } && !string.IsNullOrWhiteSpace(word);

    private static Regex WholeWord(string word) =>
        new($@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}_])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexBudget);

    public string Scrub(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        string result = text;
        foreach (string home in _homes)
        {
            result = result.Replace(home, "%HOME%", StringComparison.OrdinalIgnoreCase)
                           .Replace(home.Replace('\\', '/'), "%HOME%", StringComparison.OrdinalIgnoreCase);
        }
        try
        {
            result = UserFolder.Replace(result, match => match.Groups["head"].Value + UserMark);
            result = UnixHome.Replace(result, match => match.Groups["head"].Value + UserMark);
            result = Email.Replace(result, "<email>");
            foreach (var (pattern, mark) in _words)
                result = pattern.Replace(result, mark);
        }
        catch (RegexMatchTimeoutException)
        {
            // a line nobody can read in time is no line to send
            return "<removed>";
        }
        return result;
    }

    /// <summary>Every string of a JSON document scrubbed, its keys and numbers as they were.</summary>
    public JsonNode? Scrub(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (string key in obj.Select(pair => pair.Key).ToList())
                    obj[key] = Scrub(obj[key]);
                return obj;
            case JsonArray array:
                for (int index = 0; index < array.Count; index++)
                    array[index] = Scrub(array[index]);
                return array;
            case JsonValue value when value.TryGetValue(out string? text):
                return JsonValue.Create(Scrub(text));
            default:
                return node;
        }
    }

    /// <summary>The scrubber for this computer and its user.</summary>
    public static CrashReportScrubber ForThisComputer()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new CrashReportScrubber(
            new[] { Environment.UserName, Environment.GetEnvironmentVariable("USER"), Environment.GetEnvironmentVariable("USERNAME") },
            new[] { home, Environment.GetEnvironmentVariable("HOME"), Environment.GetEnvironmentVariable("USERPROFILE") },
            Environment.MachineName);
    }
}
