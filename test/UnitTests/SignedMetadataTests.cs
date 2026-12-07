using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using Serde.Json;
using Xunit;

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
    {
        var info = JsonSerializer.Deserialize<SignedMetadata>(SignedMetadata.Decode(_content)).Signature!;
        SignedMetadata.Verify(_content, _signature, info, now, X509RevocationMode.NoCheck);
    }

    [Fact]
    public void Valid() => Verify(s_now);

    [Fact]
    public void ContentTampered()
    {
        _content[^1] ^= 1;
        var info = new SignedMetadata.SignatureInfo { File = "", Expiration = s_now.AddDays(1).ToString("O") };
        Assert.ThrowsAny<CryptographicException>(
            () => SignedMetadata.Verify(_content, _signature, info, s_now, X509RevocationMode.NoCheck));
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
        Assert.Contains("expired", e.Message);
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
            () => MicrosoftSignature.Verify(_content, cms.Encode(), s_now, X509RevocationMode.NoCheck));
        Assert.Contains("unexpected signer issuer", e.Message);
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

    private sealed class FakeHandler(string response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) });
    }
}
