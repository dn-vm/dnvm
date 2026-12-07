
using System.Security.Cryptography;
using Serde.Json;
using Xunit;

namespace Dnvm.Test;

public class VersionCheck
{
    // N.B. Hits the public releases endpoint. Could fail if the website is down or internet
    // connectivity is disrupted.
    [Fact]
    public async Task ReleasesEndpointIsUp()
    {
        var env = DnvmEnv.CreateDefault();
        var releasesIndex = await DotnetReleasesIndex.FetchLatestIndex(env.HttpClient, DnvmEnv.DefaultDotnetFeedUrls);
        Assert.NotEmpty(releasesIndex.ChannelIndices);
    }

    // N.B. Also hits the public releases endpoint.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChannelReleasesMustBeSigned(bool tamper)
    {
        var client = new ScopedHttpClient(new HttpClient(new TamperHandler(tamper)));
        var releasesIndex = await DotnetReleasesIndex.FetchLatestIndex(client, DnvmEnv.DefaultDotnetFeedUrls);
        var fetch = () => releasesIndex.FetchChannelReleases(client, releasesIndex.ChannelIndices[0]);
        if (tamper)
        {
            await Assert.ThrowsAnyAsync<CryptographicException>(fetch);
        }
        else
        {
            Assert.NotEmpty((await fetch()).Releases);
        }
    }

    /// <summary>
    /// Optionally modifies the releases.json files.
    /// </summary>
    private sealed class TamperHandler(bool tamper) : DelegatingHandler(new HttpClientHandler())
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (tamper && request.RequestUri!.AbsolutePath.EndsWith("/releases.json"))
            {
                response.Content = new StringContent(await response.Content.ReadAsStringAsync(cancellationToken) + " ");
            }
            return response;
        }
    }
}