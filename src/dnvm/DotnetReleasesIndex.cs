
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Xml.Schema;
using Semver;
using Serde;
using Serde.Json;

namespace Dnvm;

[GenerateSerde]
public partial record DotnetReleasesIndex
{
    public static readonly DotnetReleasesIndex Empty = new() { ChannelIndices = [ ] };

    [SerdeMemberOptions(Rename = "releases-index")]
    public required ImmutableArray<ChannelIndex> ChannelIndices { get; init; }

    [GenerateSerde]
    [SerdeTypeOptions(MemberFormat = MemberFormat.KebabCase)]
    public partial record ChannelIndex
    {
        /// <summary>
        /// The major and minor version of the release, e.g. '42.42'.
        /// </summary>
        [SerdeMemberOptions(Rename = "channel-version")]
        public required string MajorMinorVersion { get; init; }
        /// <summary>
        /// The version number of the latest SDK, e.g. '42.42.104'.
        /// </summary>
        public required string LatestSdk { get; init; }
        /// <summary>
        /// The version number of the release, e.g. '42.42.4'.
        /// </summary>
        public required string LatestRelease { get; init; }
        /// <summary>
        /// Whether this version is in an LTS or STS cadence.
        /// </summary>
        public required string ReleaseType { get; init; }
        /// <summary>
        /// The support phase the release is in, e.g. 'active' or 'eol'.
        /// </summary>
        public required string SupportPhase { get; init; }
        /// <summary>
        /// The URL to the releases index for this channel.
        /// </summary>
        [SerdeMemberOptions(Rename = "releases.json")]
        public required string ChannelReleaseIndexUrl { get; init; }
    }
}

[GenerateSerialize]
[GenerateDeserialize(As = typeof(RawIndex))]
public partial record ChannelReleaseIndex
{
    public static readonly ChannelReleaseIndex Empty = new() { Releases = [ ] };

    public ChannelReleaseIndex AddRelease(Release release) => this with {
        Releases = Releases.Add(release)
    };

    public required EqArray<Release> Releases { get; init; }

    [GenerateSerialize]
    [SerdeTypeOptions(MemberFormat = MemberFormat.KebabCase)]
    public partial record Release()
    {
        [SerdeMemberOptions(Proxy = typeof(SemVersionProxy))]
        public required SemVersion ReleaseVersion { get; init; }
        public required Component Runtime { get; init; }
        public required Component Sdk { get; init; }
        public required EqArray<Component> Sdks { get; init; }
        [SerdeMemberOptions(Rename = "aspnetcore-runtime")]
        public required Component AspNetCore { get; init; }
        [SerdeMemberOptions(Rename = "windowsdesktop")]
        public required Component WindowsDesktop { get; init; }
    }

    /// <summary>
    /// The index as it appears in the release metadata. Incomplete releases are skipped when
    /// converting to <see cref="ChannelReleaseIndex"/>.
    /// </summary>
    [GenerateDeserialize]
    internal sealed partial record RawIndex
    {
        public required EqArray<RawRelease> Releases { get; init; }

        public static explicit operator ChannelReleaseIndex(RawIndex raw) => new()
        {
            Releases = raw.Releases.Select(r => r.ToRelease()).OfType<Release>().ToEq()
        };
    }

    /// <summary>
    /// A <see cref="Release"/> as it appears in the release metadata. Many releases in the 3.1 and
    /// earlier channels are missing some of their components.
    /// </summary>
    [GenerateDeserialize]
    [SerdeTypeOptions(MemberFormat = MemberFormat.KebabCase)]
    internal sealed partial record RawRelease
    {
        [SerdeMemberOptions(DeserializeProxy = typeof(SemVersionProxy))]
        public required SemVersion ReleaseVersion { get; init; }
        public Component? Runtime { get; init; }
        public Component? Sdk { get; init; }
        public EqArray<Component>? Sdks { get; init; }
        [SerdeMemberOptions(Rename = "aspnetcore-runtime")]
        public Component? AspNetCore { get; init; }
        [SerdeMemberOptions(Rename = "windowsdesktop")]
        public Component? WindowsDesktop { get; init; }

        /// <summary>
        /// Returns null if any component is missing.
        /// </summary>
        public Release? ToRelease()
        {
            if (this is not
                {
                    Runtime: { } runtime,
                    Sdk: { } sdk,
                    Sdks: { } sdks,
                    AspNetCore: { } aspNetCore,
                    WindowsDesktop: { } windowsDesktop
                })
            {
                return null;
            }
            return new Release
            {
                ReleaseVersion = ReleaseVersion,
                Runtime = runtime,
                Sdk = sdk,
                Sdks = sdks,
                AspNetCore = aspNetCore,
                WindowsDesktop = windowsDesktop
            };
        }
    }

    [GenerateSerde]
    [SerdeTypeOptions(MemberFormat = MemberFormat.KebabCase)]
    public partial record Component
    {
        [SerdeMemberOptions(Proxy = typeof(SemVersionProxy))]
        public required SemVersion Version { get; init; }

        public required EqArray<File> Files { get; init; }
    }

    [GenerateSerde]
    [SerdeTypeOptions(MemberFormat = MemberFormat.KebabCase)]
    public partial record File
    {
        public required string Name { get; init; }
        public required string Url { get; init; }
        /// <summary>
        /// Missing for some files in old releases.
        /// </summary>
        public string? Rid { get; init; } = null;
        public string? Hash { get; init; } = null;
    }
}

public partial record DotnetReleasesIndex
{
    /// <summary>
    /// True if this index was signed by Microsoft. Everything it points to must be signed as well.
    /// </summary>
    internal bool IsSigned { get; init; } = false;

    public const string ReleasesUrlSuffix = "/release-metadata/releases-index.json";

    /// <summary>
    /// Fetch the index from the first feed that has one. The default feeds must be signed by
    /// Microsoft. Other feeds were chosen by the user, and don't have to be.
    /// </summary>
    public async static Task<DotnetReleasesIndex> FetchLatestIndex(
        ScopedHttpClient client,
        IEnumerable<string> feeds,
        string urlSuffix = ReleasesUrlSuffix)
    {
        ScopedHttpResponseMessage? lastResponse = null;
        foreach (var feed in feeds)
        {
            var adjustedUrl = feed.TrimEnd('/') + urlSuffix;
            var response = await CancelScope.WithTimeoutAfter(DnvmEnv.DefaultTimeout,
                _ => client.GetAsync(adjustedUrl)
            );
            if (response.IsSuccessStatusCode)
            {
                var content = await CancelScope.WithTimeoutAfter(DnvmEnv.DefaultTimeout,
                    _ => response.Content.ReadAsByteArrayAsync()
                );
                var mustBeSigned = DnvmEnv.DefaultDotnetFeedUrls.Contains(feed.TrimEnd('/'));
                if (mustBeSigned)
                {
                    await SignedMetadata.Verify(client, adjustedUrl, content);
                }
                var index = JsonSerializer.Deserialize<DotnetReleasesIndex>(SignedMetadata.Decode(content));
                return index with { IsSigned = mustBeSigned };
            }
            else
            {
                lastResponse = response;
            }
        }
        lastResponse!.EnsureSuccessStatusCode();
        throw ExceptionUtilities.Unreachable;
    }

    /// <summary>
    /// Fetch the releases of the given channel.
    /// </summary>
    public async Task<ChannelReleaseIndex> FetchChannelReleases(ScopedHttpClient client, ChannelIndex channel)
    {
        var url = channel.ChannelReleaseIndexUrl;
        var content = await client.GetByteArrayAsync(url);
        if (IsSigned)
        {
            await SignedMetadata.Verify(client, url, content);
        }
        return JsonSerializer.Deserialize<ChannelReleaseIndex>(SignedMetadata.Decode(content));
    }

    public ChannelIndex? GetChannelIndex(Channel c)
    {
        (ChannelIndex Release, SemVersion Version)? latestRelease = null;
        foreach (var release in this.ChannelIndices)
        {
            var supportPhase = release.SupportPhase.ToLowerInvariant();
            var releaseType = release.ReleaseType.ToLowerInvariant();
            if (!SemVersion.TryParse(release.LatestRelease, SemVersionStyles.Strict, out var releaseVersion))
            {
                continue;
            }
            var found = (c, supportPhase, releaseType) switch
            {
                (Channel.Latest, "active", _)
                or (Channel.Lts, "active", "lts")
                or (Channel.Sts, "active", "sts")
                or (Channel.Preview, "go-live", _)
                or (Channel.Preview, "preview", _) => true,
                (Channel.VersionedMajorMinor v, _, _) when v.ToString() == releaseVersion.ToMajorMinor() => true,
                (Channel.VersionedFeature v, _, _) when v.ToString() == releaseVersion.ToFeature() => true,
                _ => false
            };
            if (found &&
                (latestRelease is not { } latest ||
                 SemVersion.ComparePrecedence(releaseVersion, latest.Version) > 0))
            {
                latestRelease = (release, releaseVersion);
            }
        }
        return latestRelease?.Release;
    }
}
