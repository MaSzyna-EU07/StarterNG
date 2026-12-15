using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using StarterNG.Application;
using StarterNG.Infrastructure.Adapters;
using StarterNG.Tests.Fakes;

namespace StarterNG.Tests;

/// <summary>Crash reports packed into the local archive: what is taken out, what goes in, and how much is kept.</summary>
public class CrashReportTests
{
    private const string Folder = "game/crashdumps/crash_20261203_051200_MSZ-7K3FQ-9QX2M";
    private const string Package = "game/starter/crash-reports/crash_20261203_051200_MSZ-7K3FQ-9QX2M.zip";

    /// <summary>A while after the files of <see cref="InMemoryFileSystem"/> were written.</summary>
    private static readonly DateTime Now = new(2026, 12, 3, 6, 0, 0, DateTimeKind.Utc);

    private static readonly string Report =
        "{\"schema\":\"eu07.crash/1\",\"crash_id\":\"5f0c2c7e-9a1b-4c55-8d3e-2b8f61a0c9d4\",\"short_id\":\"MSZ-7K3FQ-9QX2M\"," +
        "\"build\":{\"exe\":\"C:\\\\Users\\\\Jan Kowalski\\\\Games\\\\MaSzyna\\\\eu07.exe\",\"git_sha\":\"f4d31e78\"}," +
        "\"gpu\":{\"name\":\"NVIDIA GeForce RTX 5080\",\"driver\":\"581.57\"}," +
        "\"session\":{\"scenery\":\"td.scn\",\"phase\":\"running\",\"uptime_s\":512}," +
        "\"log_tail\":{\"lines\":[\"loading textures from /home/jank/maszyna\",\"host JANS-PC ready, mail jan@example.org\"]}}";

    private static CrashReportScrubber Scrubber() =>
        new(new[] { "Jan Kowalski", "jank", "ab" }, new[] { @"C:\Users\Jan Kowalski" }, "JANS-PC");

    private static (InMemoryFileSystem Files, CrashReportArchive Archive, CrashPackageBuilder Builder) Setup() => Setup(new FixedClock(Now));

    private static (InMemoryFileSystem Files, CrashReportArchive Archive, CrashPackageBuilder Builder) Setup(FixedClock clock)
    {
        var files = new InMemoryFileSystem()
            .WithFile(Folder + "/crash.json", Report)
            .WithFile(Folder + "/crash.dmp", "MDMP the full dump, which never leaves")
            .WithFile(Folder + "/crash.upload.dmp", "MDMP the small dump")
            .WithFile(Folder + "/log.txt", "start\r\nC:\\Users\\Jan Kowalski\\Documents\\x.txt\r\nend\r\n");
        var builder = new CrashPackageBuilder(files, Scrubber(), "starterng/1.6.0");
        var archive = new CrashReportArchive(files, new GamePaths("game"), TestLog.Over(files), clock, builder);
        return (files, archive, builder);
    }

    private static Dictionary<string, string> Unpack(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        return archive.Entries.ToDictionary(entry => entry.FullName, entry =>
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        });
    }

    private static string Slashed(string path) => path.Replace('\\', '/');

    private static string ReportFolder(int hour) => $"game/crashdumps/crash_20261203_{hour:00}1200_MSZ-{hour:00}AAA-BBBBB";

    [Fact]
    public void The_scrubber_takes_out_names_homes_the_computer_and_addresses()
    {
        var scrubber = Scrubber();
        Assert.Equal(@"%HOME%\Games\eu07.exe", scrubber.Scrub(@"c:\users\jan kowalski\Games\eu07.exe"));
        Assert.Equal(@"D:\Users\<user>\x", scrubber.Scrub(@"D:\Users\someone\x"));
        Assert.Equal("/home/<user>/maszyna", scrubber.Scrub("/home/jank/maszyna"));
        Assert.Equal("host <host> ready, mail <email>", scrubber.Scrub("host JANS-PC ready, mail jan@example.org"));
        Assert.Equal("<user> started", scrubber.Scrub("jank started"));
        // a name is taken out as a word, not out of the middle of others; two letters are too few to take out
        Assert.Equal("jankowski stays, about stays", scrubber.Scrub("jankowski stays, about stays"));
        Assert.Equal("NVIDIA GeForce RTX 5080", scrubber.Scrub("NVIDIA GeForce RTX 5080"));
    }

    [Fact]
    public void A_package_holds_the_report_scrubbed_the_small_dump_and_the_log_never_the_full_dump()
    {
        var (_, _, builder) = Setup();
        var package = builder.Build(Folder);

        Assert.Equal("5f0c2c7e-9a1b-4c55-8d3e-2b8f61a0c9d4", package.CrashId);
        Assert.Equal("MSZ-7K3FQ-9QX2M", package.ShortId);
        var entries = Unpack(package.Zip);
        Assert.Equal(new[] { "crash.upload.dmp", "log.txt", "report.json" }, entries.Keys.OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal("MDMP the small dump", entries["crash.upload.dmp"]);

        var report = JsonNode.Parse(entries["report.json"])!;
        Assert.Equal(@"%HOME%\Games\MaSzyna\eu07.exe", report["build"]!["exe"]!.GetValue<string>());
        Assert.Equal("NVIDIA GeForce RTX 5080", report["gpu"]!["name"]!.GetValue<string>());
        Assert.Equal(512, report["session"]!["uptime_s"]!.GetValue<int>());
        // nothing that would tie the reports of one player together
        Assert.Null(report["install_id"]);
        Assert.Equal("starterng/1.6.0", report["packed_by"]!.GetValue<string>());
        Assert.Null(report["consent"]);
        string all = entries["report.json"] + entries["log.txt"];
        foreach (string trace in new[] { "Kowalski", "jank", "JANS-PC", "jan@example.org" })
            Assert.DoesNotContain(trace, all, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"%HOME%\Documents\x.txt", entries["log.txt"]);
    }

    [Fact]
    public void A_dump_too_big_stays_out_and_the_package_is_made_without_it()
    {
        var (files, _, builder) = Setup();
        files.WriteAllBytes(Folder + "/crash.upload.dmp", new byte[CrashPackageBuilder.MaxDumpBytes + 1]);
        var entries = Unpack(builder.Build(Folder).Zip);
        Assert.False(entries.ContainsKey("crash.upload.dmp"));
        Assert.True(entries.ContainsKey("report.json"));
    }

    [Fact]
    public void A_short_id_of_another_kind_is_left_out_and_the_package_is_still_made()
    {
        var (files, _, builder) = Setup();
        files.WithFile(Folder + "/crash.json", Report.Replace("\"short_id\":\"MSZ-7K3FQ-9QX2M\"", "\"short_id\":7"));
        var package = builder.Build(Folder);
        Assert.Null(package.ShortId);
        Assert.Equal("5f0c2c7e-9a1b-4c55-8d3e-2b8f61a0c9d4", package.CrashId);
    }

    [Fact]
    public void A_report_is_packed_into_the_archive_named_after_its_folder_and_its_folder_stays()
    {
        var (files, archive, _) = Setup();

        string? package = archive.Archive(Folder);

        Assert.Equal(Package, Slashed(package!));
        Assert.True(Unpack(files.ReadAllBytes(Package)).ContainsKey("report.json"));
        foreach (string left in new[] { "crash.json", "crash.dmp", "crash.upload.dmp", "log.txt" })
            Assert.True(files.FileExists(Folder + "/" + left));
        // the archive is no report of its own
        Assert.Equal(new[] { Folder }, archive.Reports().Select(Slashed));
    }

    [Fact]
    public void A_report_is_packed_once()
    {
        var (files, archive, _) = Setup();
        Assert.Single(archive.ArchiveNew());

        files.WithFile(Package, "the package as it was");
        Assert.Empty(archive.ArchiveNew());
        Assert.Equal(Package, Slashed(archive.Archive(Folder)!));
        Assert.Equal("the package as it was", files.ReadAllText(Package));
    }

    [Theory]
    [InlineData("{\"schema\":\"eu07.crash/1\",\"crash_id\":12345}")]
    [InlineData("{\"schema\":\"eu07.crash/1\",\"crash_id\":{\"id\":\"x\"}}")]
    [InlineData("{\"schema\":\"eu07.crash/1\",\"crash_id\":null}")]
    [InlineData("[1, 2]")]
    [InlineData("not json")]
    public void A_report_that_cant_be_read_leaves_no_package_and_the_rest_are_still_packed(string broken)
    {
        var (files, archive, _) = Setup();
        const string other = "game/crashdumps/crash_20261203_041200_MSZ-AAAAA-BBBBB";
        files.WithFile(other + "/crash.json", broken).WithFile(other + "/crash.dmp", "MDMP");

        Assert.Equal(new[] { Package }, archive.ArchiveNew().Select(Slashed));
        Assert.Null(archive.Archive(other));
        Assert.False(files.FileExists(archive.PackageOf(other)));
    }

    [Fact]
    public void The_archive_keeps_the_newest_packages_up_to_its_count()
    {
        var (files, archive, _) = Setup();
        for (int hour = 0; hour < CrashReportArchive.MaxPackages + 3; hour++)
            files.WithFile(ReportFolder(hour) + "/crash.json", Report);

        archive.ArchiveNew();

        var kept = archive.Packages().Select(path => Path.GetFileNameWithoutExtension(path)).ToList();
        Assert.Equal(CrashReportArchive.MaxPackages, kept.Count);
        Assert.DoesNotContain(Path.GetFileName(ReportFolder(0)), kept);
        // the 24 reports of the day, with the one of 05:12 among them: the four oldest go
        Assert.DoesNotContain(Path.GetFileName(ReportFolder(3)), kept);
        Assert.Contains(Path.GetFileName(ReportFolder(4)), kept);
        Assert.Contains(Path.GetFileName(Folder), kept);
        // only packages go: every report of the simulator stays
        Assert.Equal(CrashReportArchive.MaxPackages + 4, archive.Reports().Count);
    }

    [Fact]
    public void The_archive_keeps_the_newest_packages_up_to_its_size_and_always_the_newest()
    {
        var (files, archive, _) = Setup();
        files.WithFile(ReportFolder(1) + "/crash.json", Report).WithFile(ReportFolder(2) + "/crash.json", Report);
        archive.ArchiveNew();
        Assert.Equal(3, archive.Packages().Count);

        // a package too big on its own: the newest, so it stays, and the older ones make room
        string newest = "game/starter/crash-reports/crash_20261204_000000_MSZ-ZZZZZ-ZZZZZ.zip";
        files.WriteAllBytes(newest, new byte[CrashReportArchive.MaxBytes + 1]);
        archive.ArchiveNew();

        Assert.Equal(new[] { newest }, archive.Packages().Select(Slashed));
    }

    [Fact]
    public void The_package_just_made_after_a_crash_is_kept_even_past_the_limit()
    {
        var (files, archive, _) = Setup();
        // a newer package, too big to leave room for any other
        files.WriteAllBytes("game/starter/crash-reports/crash_20261204_000000_MSZ-ZZZZZ-ZZZZZ.zip", new byte[CrashReportArchive.MaxBytes]);

        Assert.Equal(Package, Slashed(archive.Archive(Folder)!));
        Assert.True(files.FileExists(Package));
    }

    [Fact]
    public void After_a_crash_the_report_beside_its_dump_is_packed()
    {
        var (files, archive, _) = Setup();
        files.WithFile("game/crash_old.dmp", "MDMP");

        Assert.Null(archive.ArchiveOfDump(null));
        Assert.Null(archive.ArchiveOfDump("game/crash_old.dmp"));
        Assert.Empty(archive.Packages());
        Assert.Equal(Package, Slashed(archive.ArchiveOfDump(Folder + "/crash.dmp")!));
    }

    [Fact]
    public void Without_reports_or_with_their_folder_shut_nothing_is_packed()
    {
        var empty = new InMemoryFileSystem();
        var nothing = new CrashReportArchive(empty, new GamePaths("game"), TestLog.Over(empty), new FixedClock(Now),
                                             new CrashPackageBuilder(empty, Scrubber(), "starterng/1.6.0"));
        Assert.Empty(nothing.ArchiveNew());

        var (files, archive, _) = Setup();
        files.DenyListing("game/crashdumps");
        Assert.Empty(archive.Reports());
        Assert.Empty(archive.ArchiveNew());
    }

    [Fact]
    public void The_archive_is_in_the_starters_folder_apart_from_the_simulators()
    {
        var (_, archive, _) = Setup();
        Assert.Equal("game/starter/crash-reports", Slashed(archive.ArchiveFolder));
        Assert.Equal("game/crashdumps", Slashed(archive.Folder));
    }

    [Fact]
    public void The_report_of_a_dump_is_the_folder_with_its_crash_json()
    {
        var (files, archive, _) = Setup();
        files.WithFile("game/crash_old.dmp", "MDMP");
        Assert.NotNull(archive.ReportOf(Folder + "/crash.dmp"));
        Assert.Null(archive.ReportOf("game/crash_old.dmp"));
    }

    [Fact]
    public void A_report_without_its_log_is_left_while_the_simulator_may_still_be_writing_it()
    {
        var clock = new FixedClock(Now);
        var (files, archive, _) = Setup(clock);
        files.DeleteFile(Folder + "/log.txt");
        // crash.json just written: the log is copied after it
        files.WrittenAt(Folder + "/crash.json", Now.AddSeconds(-2));

        Assert.Empty(archive.ArchiveNew());
        Assert.False(files.FileExists(Package));

        // the log came: packed with it
        files.WithFile(Folder + "/log.txt", "start\r\nend\r\n");
        Assert.Equal(new[] { Package }, archive.ArchiveNew().Select(Slashed));
        Assert.True(Unpack(files.ReadAllBytes(Package)).ContainsKey("log.txt"));
    }

    [Fact]
    public void A_report_whose_log_never_comes_is_packed_once_it_has_settled()
    {
        var clock = new FixedClock(Now);
        var (files, archive, _) = Setup(clock);
        files.DeleteFile(Folder + "/log.txt");
        files.WrittenAt(Folder + "/crash.json", Now);

        Assert.Empty(archive.ArchiveNew());
        clock.Now = Now + CrashReportArchive.SettleTime;

        Assert.Equal(new[] { Package }, archive.ArchiveNew().Select(Slashed));
        Assert.False(Unpack(files.ReadAllBytes(Package)).ContainsKey("log.txt"));
    }

    [Fact]
    public void A_report_older_than_the_oldest_package_kept_is_not_packed_again()
    {
        var (files, archive, _) = Setup();
        for (int hour = 0; hour < CrashReportArchive.MaxPackages + 3; hour++)
            files.WithFile(ReportFolder(hour) + "/crash.json", Report);
        archive.ArchiveNew();
        var kept = archive.Packages();

        // the four oldest, whose packages the limit removed, are not packed and removed again at every start
        Assert.Empty(archive.ArchiveNew());
        Assert.Equal(kept, archive.Packages());

        // a report newer than the oldest kept is still packed
        files.WithFile(ReportFolder(23) + "/crash.json", Report);
        Assert.Equal(new[] { archive.PackageOf(ReportFolder(23)) }, archive.ArchiveNew());
    }

    /// <summary>A log of <paramref name="lines"/> numbered lines, more than <see cref="CrashPackageBuilder.MaxLogBytes"/> when long.</summary>
    private static string LongLog(int lines)
    {
        var text = new StringBuilder();
        for (int line = 0; line < lines; line++)
            text.Append("line ").Append(line.ToString("D7")).Append(' ', 120).Append("\r\n");
        return text.ToString();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Of_a_long_log_only_its_end_is_read_and_its_last_lines_packed(bool forwardOnly)
    {
        var (files, _, builder) = Setup();
        // about 1.4 MB, past the limit of reading
        string log = LongLog(11000);
        Assert.True(Encoding.UTF8.GetByteCount(log) > CrashPackageBuilder.MaxLogBytes);
        files.WithFile(Folder + "/log.txt", log);
        if (forwardOnly)
            files.OpenedForwardOnly(Folder + "/log.txt");

        var lines = Unpack(builder.Build(Folder).Zip)["log.txt"].Split('\n');

        Assert.Equal(CrashPackageBuilder.LogLines, lines.Length);
        // the log ends with its line break, so the last of the 1000 is empty
        Assert.StartsWith("line 0010001 ", lines[0]);
        Assert.StartsWith("line 0010999 ", lines[^2]);
        Assert.Equal("", lines[^1]);
    }

    [Fact]
    public void A_log_whose_end_is_one_long_line_gives_no_half_line()
    {
        var (files, _, builder) = Setup();
        files.WithFile(Folder + "/log.txt", "first\n" + new string('x', CrashPackageBuilder.MaxLogBytes + 10));

        Assert.Equal("", Unpack(builder.Build(Folder).Zip)["log.txt"]);
    }
}
