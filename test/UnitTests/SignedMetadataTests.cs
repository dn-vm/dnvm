using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using Serde.Json;
using Spectre.Console.Testing;
using Xunit;
using Zio;
using Zio.FileSystems;

namespace Dnvm.Test;

/// <summary>
/// Uses a copy of the real releases-index.json and its signature, from November 2026.
/// </summary>
public sealed class SignedMetadataTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly byte[] _content = File.ReadAllBytes(Path.Combine(TestUtils.AssetsDir, "releases-index.json"));
    private readonly byte[] _signature = File.ReadAllBytes(Path.Combine(TestUtils.AssetsDir, "releases-index.json.p7s"));

    private void Verify(DateTimeOffset now)
        => SignedMetadata.Verify(_content, _signature, now, checkRevocation: false);

    [Fact]
    public void Valid() => Verify(s_now);

    [Fact]
    public void ContentTampered()
    {
        _content[^1] ^= 1;
        var e = Assert.ThrowsAny<CryptographicException>(() => Verify(s_now));
        Assert.Contains("SigCryptoInvalid", e.Message);
    }

    [Fact]
    public void SignatureTampered()
    {
        _signature[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => Verify(s_now));
    }

    [Fact]
    public void Expired()
    {
        var e = Assert.ThrowsAny<CryptographicException>(() => Verify(s_now.AddYears(1)));
        Assert.Contains("ExpiredNow", e.Message);
    }

    /// <summary>
    /// The right name isn't enough, the certificate has to be issued by DigiCert.
    /// </summary>
    [Fact]
    public void ImpostorSigner()
    {
        using var key = RSA.Create(4096);
        var request = new CertificateRequest(
            "CN=Microsoft Corporation, OU=.NET Release, O=Microsoft Corporation, L=Redmond, S=Washington, C=US",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], critical: false));
        using var cert = request.CreateSelfSigned(s_now.AddYears(-1), s_now.AddYears(1));
        var cms = new SignedCms(new ContentInfo(_content), detached: true);
        cms.ComputeSignature(new CmsSigner(cert));

        var e = Assert.ThrowsAny<CryptographicException>(
            () => SignedMetadata.Verify(_content, cms.Encode(), s_now, checkRevocation: false));
        Assert.Contains("IssuerMismatch", e.Message);
    }

    [Fact]
    public async Task DefaultFeedsMustBeSigned()
    {
        var json = JsonSerializer.Serialize(new DotnetReleasesIndex { ChannelIndices = [] });
        var client = new ScopedHttpClient(new HttpClient(new FakeHandler(json)));

        var index = await DotnetReleasesIndex.FetchLatestIndex(client, ["https://example.com/dotnet"]);
        Assert.Empty(index.ChannelIndices);

        foreach (var feed in DnvmEnv.DefaultDotnetFeedUrls)
        {
            var e = await Assert.ThrowsAnyAsync<CryptographicException>(
                () => DotnetReleasesIndex.FetchLatestIndex(client, [feed + "/"]));
            Assert.Contains("is not signed", e.Message);
        }
    }

    /// <summary>
    /// If the index is signed, the channels it points to must be too.
    /// </summary>
    [Fact]
    public async Task ChannelReleasesMustBeSigned()
    {
        const string unsigned = """{ "releases": [] }""";
        var client = new ScopedHttpClient(new HttpClient(new FakeHandler(unsigned)));
        var channel = s_signedIndex.ChannelIndices[0];

        var unsignedIndex = s_signedIndex with { IsSigned = false };
        Assert.Empty((await unsignedIndex.FetchChannelReleases(client, channel)).Releases);

        var e = await Assert.ThrowsAnyAsync<CryptographicException>(() => s_signedIndex.FetchChannelReleases(client, channel));
        Assert.Contains("is not signed", e.Message);

        // Has a signature, but doesn't match it
        var tampered = SignedMetadata.Decode(_content) + " ";
        client = new ScopedHttpClient(new HttpClient(new FakeHandler(tampered, _signature)));
        e = await Assert.ThrowsAnyAsync<CryptographicException>(() => s_signedIndex.FetchChannelReleases(client, channel));
        Assert.Contains("SigCryptoInvalid", e.Message);
    }

    [Theory]
    [InlineData("""{ "releases": [] }""")]
    [InlineData("""{ "releases": [], "signature": { "file": "missing.p7s" } }""")]
    public async Task ListRemoteFailsOnBadSignature(string content)
    {
        using var env = new DnvmEnv(
            userHome: "",
            homeFs: new MemoryFileSystem(),
            cwdFs: new MemoryFileSystem(),
            cwd: UPath.Root,
            isPhysical: false,
            getUserEnvVar: _ => null,
            setUserEnvVar: (_, _) => { },
            new TestConsole(),
            httpClient: new HttpClient(new FakeHandler(content)));

        await Assert.ThrowsAnyAsync<CryptographicException>(() => ListRemoteCommand.GetRemoteSdkVersions(env, s_signedIndex));
    }

    private static readonly DotnetReleasesIndex s_signedIndex = new()
    {
        IsSigned = true,
        ChannelIndices = [ new()
        {
            MajorMinorVersion = "42.42",
            LatestSdk = "42.42.142",
            LatestRelease = "42.42.42",
            ReleaseType = "lts",
            SupportPhase = "active",
            ChannelReleaseIndexUrl = "https://example.com/42.42/releases.json"
        } ]
    };

    /// <summary>
    /// Responds to every request with the same content, except that .p7s files get the signature,
    /// or a 404 if there isn't one.
    /// </summary>
    private sealed class FakeHandler(string content, byte[]? signature = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpContent? body = request.RequestUri!.AbsolutePath.EndsWith(".p7s")
                ? signature is null ? null : new ByteArrayContent(signature)
                : new StringContent(content);
            return Task.FromResult(new HttpResponseMessage(body is null ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            {
                Content = body
            });
        }
    }
}
