using System;
using System.Security.Cryptography;
using System.Text;
using StarterNG.Application;
using StarterNG.Infrastructure.Adapters;
using StarterNG.Tests.Fakes;

namespace StarterNG.Tests;

/// <summary>The GPU policy the starter keeps for the simulator: only signed, only newer, only with a trusted key.</summary>
public class GpuPolicyStoreTests
{
    private static byte[] Policy(int version, string note = "vulkan crashes in the driver") =>
        Encoding.UTF8.GetBytes(
            $"{{\"schema\":\"eu07.gpupolicy/1\",\"version\":{version},\"rules\":[{{\"id\":\"maxwell-old\",\"match\":{{\"vendor\":\"nvidia\"}}," +
            $"\"action\":\"use_opengl\",\"note\":\"{note}\"}}]}}");

    private static string Sign(ECDsa key, byte[] data) =>
        Convert.ToBase64String(key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));

    private static (InMemoryFileSystem Files, FixedClock Clock, GpuPolicyStore Store, ECDsa Key) Setup(bool trusted = true)
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var files = new InMemoryFileSystem();
        var clock = new FixedClock(new DateTime(2026, 12, 3, 6, 0, 0, DateTimeKind.Utc));
        var keys = trusted ? new[] { key.ExportSubjectPublicKeyInfoPem() } : Array.Empty<string>();
        return (files, clock, new GpuPolicyStore(files, new GamePaths("game"), clock, TestLog.Over(files), keys), key);
    }

    [Fact]
    public void A_signed_newer_policy_is_kept_where_the_simulator_reads_it()
    {
        var (files, _, store, key) = Setup();
        var policy = Policy(3);

        Assert.Equal(GpuPolicyAcceptance.Stored, store.Accept(policy, Sign(key, policy)));

        Assert.Equal(3, store.Version);
        Assert.Equal(policy, files.ReadAllBytes(store.PolicyPath));
        Assert.True(files.FileExists(store.SignaturePath));
        Assert.Equal("vulkan crashes in the driver", store.NoteOf("maxwell-old"));
        Assert.Null(store.NoteOf("another"));
    }

    [Fact]
    public void A_policy_never_goes_back_to_an_older_version()
    {
        var (_, _, store, key) = Setup();
        var newer = Policy(5);
        var older = Policy(4);
        store.Accept(newer, Sign(key, newer));

        Assert.Equal(GpuPolicyAcceptance.NotNewer, store.Accept(older, Sign(key, older)));
        Assert.Equal(GpuPolicyAcceptance.NotNewer, store.Accept(newer, Sign(key, newer)));
        Assert.Equal(5, store.Version);
    }

    [Fact]
    public void A_signature_of_another_key_or_of_other_bytes_is_refused()
    {
        var (files, _, store, key) = Setup();
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var policy = Policy(2);

        Assert.Equal(GpuPolicyAcceptance.BadSignature, store.Accept(policy, Sign(stranger, policy)));
        Assert.Equal(GpuPolicyAcceptance.BadSignature, store.Accept(Policy(2, "changed on the way"), Sign(key, policy)));
        Assert.Equal(GpuPolicyAcceptance.BadSignature, store.Accept(policy, "not base64 !"));
        Assert.False(files.FileExists(store.PolicyPath));
    }

    [Fact]
    public void A_signed_file_that_is_no_policy_is_refused()
    {
        var (_, _, store, key) = Setup();
        foreach (string text in new[] { "{\"schema\":\"eu07.gpupolicy/2\",\"version\":9}", "{\"schema\":\"eu07.gpupolicy/1\"}", "[]", "{" })
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            Assert.Equal(GpuPolicyAcceptance.Invalid, store.Accept(bytes, Sign(key, bytes)));
        }
    }

    [Fact]
    public void Without_a_trusted_key_nothing_comes_from_the_network()
    {
        var (_, _, store, key) = Setup(trusted: false);
        var policy = Policy(1);
        Assert.False(store.HasKeys);
        Assert.Equal(GpuPolicyAcceptance.NoTrustedKey, store.Accept(policy, Sign(key, policy)));
    }

    [Fact]
    public void The_policy_is_looked_for_once_a_day()
    {
        var (_, clock, store, _) = Setup();
        Assert.True(store.Due());
        store.MarkChecked();
        Assert.False(store.Due());
        clock.Now = clock.Now.AddHours(23);
        Assert.False(store.Due());
        clock.Now = clock.Now.AddHours(2);
        Assert.True(store.Due());
    }
}
