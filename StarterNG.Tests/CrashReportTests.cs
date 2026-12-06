using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using StarterNG.Application;
using StarterNG.Domain.Settings;
using StarterNG.Infrastructure;
using StarterNG.Infrastructure.Adapters;
using StarterNG.Tests.Fakes;

namespace StarterNG.Tests;

/// <summary>Crash reports on their way to the server: what is taken out, what goes, when, and how often.</summary>
public class CrashReportTests
{
    private const string Folder = "game/crashdumps/crash_20261203_051200_MSZ-7K3FQ-9QX2M";
    private const string InstallationId = "0d9a3c6e-61a4-4b8e-9f43-5b2a7e1c0f11";

    private static readonly string Report =
        "{\"schema\":\"eu07.crash/1\",\"crash_id\":\"5f0c2c7e-9a1b-4c55-8d3e-2b8f61a0c9d4\",\"short_id\":\"MSZ-7K3FQ-9QX2M\"," +
        "\"build\":{\"exe\":\"C:\\\\Users\\\\Jan Kowalski\\\\Games\\\\MaSzyna\\\\eu07.exe\",\"git_sha\":\"f4d31e78\"}," +
        "\"gpu\":{\"name\":\"NVIDIA GeForce RTX 5080\",\"driver\":\"581.57\"}," +
        "\"session\":{\"scenery\":\"td.scn\",\"phase\":\"running\",\"uptime_s\":512}," +
        "\"log_tail\":{\"lines\":[\"loading textures from /home/jank/maszyna\",\"host JANS-PC ready, mail jan@example.org\"]}}";

    private sealed class Transport : ICrashTransport
    {
        public readonly Queue<CrashSendResult> Answers = new();
        public readonly List<CrashPackage> Sent = new();

        public Task<CrashSendResult> SendAsync(CrashPackage package, CancellationToken token)
        {
            Sent.Add(package);
            return Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : new CrashSendResult(CrashSendOutcome.Accepted, package.ShortId));
        }
    }

    private static CrashReportScrubber Scrubber() =>
        new(new[] { "Jan Kowalski", "jank", "ab" }, new[] { @"C:\Users\Jan Kowalski" }, "JANS-PC");

    private static (InMemoryFileSystem Files, FixedClock Clock, CrashReportOutbox Outbox) Setup()
    {
        var files = new InMemoryFileSystem()
            .WithFile(Folder + "/crash.json", Report)
            .WithFile(Folder + "/crash.dmp", "MDMP the full dump, which never leaves")
            .WithFile(Folder + "/crash.upload.dmp", "MDMP the small dump")
            .WithFile(Folder + "/log.txt", "start\r\nC:\\Users\\Jan Kowalski\\Documents\\x.txt\r\nend\r\n");
        var clock = new FixedClock(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        var outbox = new CrashReportOutbox(files, new GamePaths("game"), clock, TestLog.Over(files), Scrubber(),
                                           () => InstallationId, "starterng/1.6.0");
        return (files, clock, outbox);
    }

    private static Dictionary<string, string> Unpack(CrashPackage package)
    {
        using var archive = new ZipArchive(new MemoryStream(package.Zip), ZipArchiveMode.Read);
        return archive.Entries.ToDictionary(entry => entry.FullName, entry =>
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        });
    }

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
        var (_, clock, outbox) = Setup();
        var package = outbox.Build(Folder, new UploadState(UploadStatus.Queued, clock.UtcNow, "once"));

        Assert.Equal("5f0c2c7e-9a1b-4c55-8d3e-2b8f61a0c9d4", package.CrashId);
        Assert.Equal("MSZ-7K3FQ-9QX2M", package.ShortId);
        var entries = Unpack(package);
        Assert.Equal(new[] { "crash.upload.dmp", "log.txt", "report.json" }, entries.Keys.OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal("MDMP the small dump", entries["crash.upload.dmp"]);

        var report = JsonNode.Parse(entries["report.json"])!;
        Assert.Equal(@"%HOME%\Games\MaSzyna\eu07.exe", report["build"]!["exe"]!.GetValue<string>());
        Assert.Equal("NVIDIA GeForce RTX 5080", report["gpu"]!["name"]!.GetValue<string>());
        Assert.Equal(512, report["session"]!["uptime_s"]!.GetValue<int>());
        Assert.Equal(InstallationId, report["install_id"]!.GetValue<string>());
        Assert.Equal("starterng/1.6.0", report["uploaded_by"]!.GetValue<string>());
        Assert.Equal("once", report["consent"]!["mode"]!.GetValue<string>());
        string all = entries["report.json"] + entries["log.txt"];
        foreach (string trace in new[] { "Kowalski", "jank", "JANS-PC", "jan@example.org" })
            Assert.DoesNotContain(trace, all, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"%HOME%\Documents\x.txt", entries["log.txt"]);
    }

    [Fact]
    public void A_dump_too_big_stays_home_and_the_report_goes_without_it()
    {
        var (files, clock, outbox) = Setup();
        files.WriteAllBytes(Folder + "/crash.upload.dmp", new byte[CrashReportOutbox.MaxDumpBytes + 1]);
        var entries = Unpack(outbox.Build(Folder, new UploadState(UploadStatus.Queued, clock.UtcNow, "once")));
        Assert.False(entries.ContainsKey("crash.upload.dmp"));
        Assert.True(entries.ContainsKey("report.json"));
    }

    [Fact]
    public async Task Nothing_goes_without_the_players_word()
    {
        var (_, _, outbox) = Setup();
        var transport = new Transport();

        Assert.Equal(new[] { Folder }, outbox.Unanswered().Select(f => f.Replace('\\', '/')));
        Assert.Equal(0, await outbox.SendDueAsync(transport, CancellationToken.None));
        Assert.Empty(transport.Sent);

        outbox.Decline(outbox.Unanswered()[0]);
        Assert.Empty(outbox.Unanswered());
        Assert.Equal(0, await outbox.SendDueAsync(transport, CancellationToken.None));
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task A_queued_report_goes_once()
    {
        var (_, _, outbox) = Setup();
        var transport = new Transport();
        string folder = outbox.Unanswered()[0];
        outbox.Queue(folder, CrashReportConsent.Ask);

        Assert.Equal(1, await outbox.SendDueAsync(transport, CancellationToken.None));
        Assert.Equal(0, await outbox.SendDueAsync(transport, CancellationToken.None));
        Assert.Single(transport.Sent);
        Assert.Equal(UploadStatus.Sent, outbox.State(folder)!.Status);
        // queued again (an answer given twice) it stays sent
        outbox.Queue(folder, CrashReportConsent.Ask);
        Assert.Equal(UploadStatus.Sent, outbox.State(folder)!.Status);
    }

    [Fact]
    public async Task Without_a_server_a_report_waits_and_is_tried_again_later_until_it_is_given_up()
    {
        var (_, clock, outbox) = Setup();
        var transport = new Transport();
        string folder = outbox.Unanswered()[0];
        outbox.Queue(folder, CrashReportConsent.Always);

        transport.Answers.Enqueue(new CrashSendResult(CrashSendOutcome.RetryLater, "no network"));
        Assert.Equal(0, await outbox.SendDueAsync(transport, CancellationToken.None));
        var state = outbox.State(folder)!;
        Assert.Equal((UploadStatus.Queued, 1), (state.Status, state.Attempts));
        Assert.Equal(clock.UtcNow + TimeSpan.FromMinutes(1), state.NextUtc);

        // not before its time
        Assert.Equal(0, await outbox.SendDueAsync(transport, CancellationToken.None));
        Assert.Single(transport.Sent);

        for (int attempt = 2; attempt <= CrashReportOutbox.MaxAttempts; attempt++)
        {
            clock.Now = clock.Now.AddDays(1);
            transport.Answers.Enqueue(new CrashSendResult(CrashSendOutcome.RetryLater, "503"));
            await outbox.SendDueAsync(transport, CancellationToken.None);
        }
        Assert.Equal(UploadStatus.Failed, outbox.State(folder)!.Status);
    }

    private const string Second = "game/crashdumps/crash_20261203_061200_MSZ-CCCCC-DDDDD";
    private const string Third = "game/crashdumps/crash_20261203_071200_MSZ-EEEEE-FFFFF";

    private static (FixedClock Clock, CrashReportOutbox Outbox) ThreeQueued()
    {
        var (files, clock, outbox) = Setup();
        files.WithFile(Second + "/crash.json", Report.Replace("5f0c2c7e", "6f0c2c7e")).WithFile(Second + "/crash.dmp", "MDMP")
             .WithFile(Third + "/crash.json", Report.Replace("5f0c2c7e", "7f0c2c7e")).WithFile(Third + "/crash.dmp", "MDMP");
        foreach (string folder in outbox.Unanswered())
            outbox.Queue(folder, CrashReportConsent.Always);
        return (clock, outbox);
    }

    [Fact]
    public async Task The_servers_limit_stops_the_pass_and_is_not_counted_as_an_attempt()
    {
        var (clock, outbox) = ThreeQueued();
        var transport = new Transport();
        transport.Answers.Enqueue(new CrashSendResult(CrashSendOutcome.Accepted, "MSZ-1"));
        transport.Answers.Enqueue(new CrashSendResult(CrashSendOutcome.Throttled, "429 too many reports"));

        Assert.Equal(1, await outbox.SendDueAsync(transport, CancellationToken.None));

        // the first went, the second met the limit, the third wasn't tried
        Assert.Equal(2, transport.Sent.Count);
        var held = outbox.Reports().Select(outbox.State).Where(s => s!.Status == UploadStatus.Queued).ToList();
        Assert.Equal(2, held.Count);
        Assert.All(held, s => Assert.Equal(0, s!.Attempts));
        Assert.Contains(held, s => s!.NextUtc == clock.UtcNow + CrashReportOutbox.ThrottledWait);
    }

    [Fact]
    public async Task A_report_held_back_by_the_limit_is_ended_only_by_the_30_days()
    {
        var (_, clock, outbox) = Setup();
        var transport = new Transport();
        string folder = outbox.Unanswered()[0];
        outbox.Queue(folder, CrashReportConsent.Always);

        for (int i = 0; i < CrashReportOutbox.MaxAttempts * 2; i++)
        {
            transport.Answers.Enqueue(new CrashSendResult(CrashSendOutcome.Throttled, "429"));
            await outbox.SendDueAsync(transport, CancellationToken.None);
            clock.Now = clock.Now.AddDays(1);
        }
        Assert.Equal((UploadStatus.Queued, 0), (outbox.State(folder)!.Status, outbox.State(folder)!.Attempts));

        clock.Now = clock.Now + CrashReportOutbox.GiveUpAfter;
        await outbox.SendDueAsync(transport, CancellationToken.None);
        Assert.Equal(UploadStatus.Failed, outbox.State(folder)!.Status);
    }

    [Theory]
    [InlineData(CrashSendOutcome.Throttled, 300, 300)]
    [InlineData(CrashSendOutcome.RetryLater, 7200, 7200)]
    [InlineData(CrashSendOutcome.Throttled, 5, 60)]
    [InlineData(CrashSendOutcome.RetryLater, 30 * 86400, 86400)]
    public async Task The_wait_the_server_asks_for_is_kept_within_a_minute_and_a_day(CrashSendOutcome outcome, int askedSeconds, int waitSeconds)
    {
        var (_, clock, outbox) = Setup();
        var transport = new Transport();
        string folder = outbox.Unanswered()[0];
        outbox.Queue(folder, CrashReportConsent.Always);
        transport.Answers.Enqueue(new CrashSendResult(outcome, "busy", TimeSpan.FromSeconds(askedSeconds)));

        await outbox.SendDueAsync(transport, CancellationToken.None);

        Assert.Equal(clock.UtcNow + TimeSpan.FromSeconds(waitSeconds), outbox.State(folder)!.NextUtc);
    }

    [Fact]
    public void Retry_after_is_read_in_seconds_or_as_a_date()
    {
        var now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        Assert.Null(IngestTransport.WaitAsked(null, now));
        Assert.Equal(TimeSpan.FromSeconds(120), IngestTransport.WaitAsked(new RetryConditionHeaderValue(TimeSpan.FromSeconds(120)), now));
        Assert.Equal(TimeSpan.FromMinutes(5), IngestTransport.WaitAsked(new RetryConditionHeaderValue(now.AddMinutes(5)), now));
        Assert.Equal(TimeSpan.Zero, IngestTransport.WaitAsked(new RetryConditionHeaderValue(now.AddMinutes(-5)), now));
    }

    [Fact]
    public void The_wait_asked_goes_with_a_429_and_a_503_but_not_with_a_refusal()
    {
        var wait = TimeSpan.FromMinutes(4);
        Assert.Equal(wait, IngestTransport.Judge(HttpStatusCode.TooManyRequests, "{}", wait).RetryAfter);
        Assert.Equal(wait, IngestTransport.Judge(HttpStatusCode.ServiceUnavailable, "{}", wait).RetryAfter);
        Assert.Null(IngestTransport.Judge(HttpStatusCode.BadRequest, "{}", wait).RetryAfter);
    }

    [Theory]
    [InlineData("{\"schema\":\"eu07.crash/1\",\"crash_id\":12345}")]
    [InlineData("{\"schema\":\"eu07.crash/1\",\"crash_id\":{\"id\":\"x\"}}")]
    [InlineData("{\"schema\":\"eu07.crash/1\",\"crash_id\":null}")]
    public async Task A_report_with_a_crash_id_of_another_kind_fails_and_the_rest_still_goes(string broken)
    {
        var (files, _, outbox) = Setup();
        const string other = "game/crashdumps/crash_20261203_041200_MSZ-AAAAA-BBBBB";
        files.WithFile(other + "/crash.json", broken).WithFile(other + "/crash.dmp", "MDMP");
        var transport = new Transport();
        foreach (string folder in outbox.Unanswered())
            outbox.Queue(folder, CrashReportConsent.Ask);

        Assert.Equal(1, await outbox.SendDueAsync(transport, CancellationToken.None));

        Assert.Equal(UploadStatus.Failed, outbox.State(other)!.Status);
        Assert.Equal(UploadStatus.Sent, outbox.State(Folder)!.Status);
        Assert.Single(transport.Sent);
    }

    [Fact]
    public void A_short_id_of_another_kind_is_left_out_and_the_report_still_goes()
    {
        var (files, _, outbox) = Setup();
        files.WithFile(Folder + "/crash.json", Report.Replace("\"short_id\":\"MSZ-7K3FQ-9QX2M\"", "\"short_id\":7"));
        var package = outbox.Build(Folder, new UploadState(UploadStatus.Queued, DateTime.UtcNow, "once"));
        Assert.Null(package.ShortId);
        Assert.Equal("5f0c2c7e-9a1b-4c55-8d3e-2b8f61a0c9d4", package.CrashId);
    }

    [Fact]
    public async Task A_report_the_server_refuses_is_not_sent_again()
    {
        var (_, _, outbox) = Setup();
        var transport = new Transport();
        string folder = outbox.Unanswered()[0];
        outbox.Queue(folder, CrashReportConsent.Ask);
        transport.Answers.Enqueue(new CrashSendResult(CrashSendOutcome.Refused, "400 report.json names another crash"));

        await outbox.SendDueAsync(transport, CancellationToken.None);
        await outbox.SendDueAsync(transport, CancellationToken.None);

        Assert.Single(transport.Sent);
        Assert.Equal(UploadStatus.Failed, outbox.State(folder)!.Status);
    }

    [Fact]
    public void Always_and_never_answer_for_the_reports_nobody_was_asked_about()
    {
        var (_, _, outbox) = Setup();
        string folder = outbox.Unanswered()[0];
        outbox.Apply(CrashReportConsent.Ask);
        Assert.Null(outbox.State(folder));
        outbox.Apply(CrashReportConsent.Always);
        Assert.Equal(("always", UploadStatus.Queued), (outbox.State(folder)!.Consent, outbox.State(folder)!.Status));
    }

    [Fact]
    public void Reports_older_than_two_weeks_are_not_asked_about()
    {
        var (_, clock, outbox) = Setup();
        clock.Now = clock.Now + CrashReportOutbox.OfferFor + TimeSpan.FromDays(1);
        Assert.Empty(outbox.Unanswered());
    }

    [Fact]
    public void The_report_of_a_dump_is_the_folder_with_its_crash_json()
    {
        var (files, _, outbox) = Setup();
        files.WithFile("game/crash_old.dmp", "MDMP");
        Assert.NotNull(outbox.ReportOf(Folder + "/crash.dmp"));
        Assert.Null(outbox.ReportOf("game/crash_old.dmp"));
    }

    [Fact]
    public void The_installation_id_is_random_kept_and_given_anew_when_removed()
    {
        var files = new InMemoryFileSystem();
        var paths = new GamePaths("game");
        var first = new InstallId(files, paths, TestLog.Over(files));
        string id = first.Get();
        Assert.True(Guid.TryParse(id, out _));
        Assert.Equal(id, new InstallId(files, paths, TestLog.Over(files)).Get());
        files.DeleteFile(first.Path);
        Assert.NotEqual(id, new InstallId(files, paths, TestLog.Over(files)).Get());
    }

    [Theory]
    [InlineData(HttpStatusCode.Created, CrashSendOutcome.Accepted)]
    [InlineData(HttpStatusCode.OK, CrashSendOutcome.Accepted)]
    [InlineData(HttpStatusCode.TooManyRequests, CrashSendOutcome.Throttled)]
    [InlineData(HttpStatusCode.RequestTimeout, CrashSendOutcome.RetryLater)]
    [InlineData(HttpStatusCode.BadGateway, CrashSendOutcome.RetryLater)]
    [InlineData(HttpStatusCode.BadRequest, CrashSendOutcome.Refused)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, CrashSendOutcome.Refused)]
    public void The_servers_answer_is_judged_by_its_status(HttpStatusCode status, CrashSendOutcome outcome)
    {
        var result = IngestTransport.Judge(status, "{\"short_id\":\"MSZ-7K3FQ-9QX2M\",\"error\":\"why\"}");
        Assert.Equal(outcome, result.Outcome);
        if (outcome == CrashSendOutcome.Accepted)
            Assert.Equal("MSZ-7K3FQ-9QX2M", result.Detail);
    }

    [Theory]
    [InlineData("https://crash.example", "https://crash.example/")]
    [InlineData("https://crash.example/eu07/", "https://crash.example/eu07/")]
    [InlineData("http://127.0.0.1:8707", "http://127.0.0.1:8707/")]
    [InlineData("http://crash.example", null)]
    [InlineData("ftp://crash.example", null)]
    [InlineData("", null)]
    [InlineData("not an address", null)]
    public void Reports_go_only_by_https_or_to_this_computer(string address, string? server)
    {
        Assert.Equal(server, IngestTransport.ServerOf(address)?.ToString());
    }
}
