
using Semver;
using Spectre.Console.Testing;
using StaticCs;
using Xunit;
using Zio;

namespace Dnvm.Test;

public sealed class RestoreTests
{
    private readonly Logger _logger = new(new StringWriter());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NoGlobalJson(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        Assert.Equal(RestoreCommand.Error.NoGlobalJson, restoreResult);
        Assert.Equal("""

        Error: No global.json found in the current directory or any of its parents.


        """.NormalizeLineEndings(), ((TestConsole)env.Console).Output.TrimLines());
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GlobalJsonNoSdkSection(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {}
        """);
        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        Assert.Equal(RestoreCommand.Error.NoSdkSection, restoreResult);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GlobalJsonNoVersion(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {}
        }
        """);
        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        Assert.Equal(RestoreCommand.Error.NoVersion, restoreResult);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExactVersionMatch(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", $$"""
        {
            "sdk": {
                "version": "{{MockServer.DefaultLtsVersion}}"
            }
        }
        """);

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 42, 42);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExactMatchDirAbove(bool isLocalInstall) => await TestUtils.RunWithServer(UPath.Root / "a" / "b" / "c",
    async (server, env) =>
    {
        var jsonPath = UPath.Root / "global.json";
        env.CwdFs.WriteAllText(jsonPath, $$"""
        {
            "sdk": {
                "version": "{{MockServer.DefaultLtsVersion}}"
            }
        }
        """);

        Assert.False(env.CwdFs.DirectoryExists(UPath.Root / ".dotnet"));
        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 42, 42);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(UPath.Root / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(UPath.Root / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NewerPatchVersion(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.42"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 42, 43);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));


            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LatestPatch(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.42"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 42, 43);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LatestFeature(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.42",
                "rollForward": "latestFeature"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 42, 100);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LatestMinor(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.42",
                "rollForward": "latestMinor"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");
        server.RegisterReleaseVersion(new(42, 43, 0), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 43, 0);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LatestMajor(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.42",
                "rollForward": "latestMajor"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");
        server.RegisterReleaseVersion(new(42, 43, 0), "lts", "active");
        server.RegisterReleaseVersion(new(43, 0, 0), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = SemVersion.Parse("99.99.99-preview", SemVersionStyles.Strict);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LatestMajorNoPrerelease(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.42",
                "rollForward": "latestMajor",
                "allowPrerelease": false
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");
        server.RegisterReleaseVersion(new(42, 43, 0), "lts", "active");
        server.RegisterReleaseVersion(new(43, 0, 0), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = SemVersion.Parse("43.0.0", SemVersionStyles.Strict);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)

        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchAndExact(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.42",
                "rollForward": "patch"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 42, 42);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FeatureAndExact(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.42",
                "rollForward": "feature"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 42, 42);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MinorAndExact(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.42",
                "rollForward": "minor"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");
        server.RegisterReleaseVersion(new(42, 43, 0), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 42, 42);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MajorAndExact(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.42",
                "rollForward": "major"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");
        server.RegisterReleaseVersion(new(42, 43, 0), "lts", "active");
        server.RegisterReleaseVersion(new(43, 0, 0), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = SemVersion.Parse("42.42.42", SemVersionStyles.Strict);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchNoExact(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.40",
                "rollForward": "patch"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 42, 43);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FeatureNoExact(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.40",
                "rollForward": "feature"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 42, 100);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MinorNoExact(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.40",
                "rollForward": "minor"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");
        server.RegisterReleaseVersion(new(42, 43, 0), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 43, 0);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MajorNoExact(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.40",
                "rollForward": "major"
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");
        server.RegisterReleaseVersion(new(42, 43, 0), "lts", "active");
        server.RegisterReleaseVersion(new(43, 0, 0), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = SemVersion.Parse("99.99.99-preview", SemVersionStyles.Strict);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MajorNoExactNoPrerelease(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "42.42.40",
                "rollForward": "major",
                "allowPrerelease": false
            }
        }
        """);
        server.RegisterReleaseVersion(new(42, 42, 100), "lts", "active");
        server.RegisterReleaseVersion(new(42, 42, 43), "lts", "active");
        server.RegisterReleaseVersion(new(42, 43, 0), "lts", "active");
        server.RegisterReleaseVersion(new(43, 0, 0), "lts", "active");

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = SemVersion.Parse("43.0.0", SemVersionStyles.Strict);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ZipAndExeFiles(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        env.CwdFs.WriteAllText(env.Cwd / "global.json", $$"""
        {
            "sdk": {
                "version": "{{MockServer.DefaultLtsVersion}}"
            }
        }
        """);

        var index = server.ChannelIndexMap[MockServer.DefaultLtsVersion.ToMajorMinor()];
        var sdkComp = index.Releases.Single().Sdk;
        var newSdk = sdkComp with {
            Files = [
                sdkComp.Files[0],
                sdkComp.Files[0] with { Url = sdkComp.Files[0].Url.Replace(Utilities.ZipSuffix, ".exe") }
            ]
        };
        server.ChannelIndexMap[MockServer.DefaultLtsVersion.ToMajorMinor()] = index with {
            Releases = [ index.Releases[0] with { Sdk = newSdk, Sdks = [ newSdk ]} ]
        };

        Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        var expectedVersion = new SemVersion(42, 42, 42);
        Assert.Equal(expectedVersion, restoreResult);
        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
        }
        else
        {
            Assert.False(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));

            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty.AddSdk(expectedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });

    /// <summary>
    /// Old channels contain releases with missing or null components, and files without a RID.
    /// Those releases should be skipped, without affecting the rest of the channel.
    /// </summary>
    private static void RegisterOldChannel(MockServer server)
    {
        var release = server.RegisterReleaseVersion(new(2, 1, 100), "lts", "eol");
        var component = """{ "version": "2.1.50", "files": [ { "name": "a.pkg", "rid": null, "url": "a.pkg" }, { "name": "b.pkg", "url": "b.pkg" } ] }""";
        server.RawChannelIndexMap["2.1"] = $$"""
        {
            "releases": [
                { "release-version": "2.1.50", "sdk": {{component}} },
                { "release-version": "2.1.50", "runtime": null, "sdk": {{component}}, "sdks": null, "aspnetcore-runtime": null, "windowsdesktop": null },
                {{Serde.Json.JsonSerializer.Serialize(release)}}
            ]
        }
        """;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IncompleteReleasesVersionNotFound(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        RegisterOldChannel(server);
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "0.0.0",
                "rollForward": "disable"
            }
        }
        """);

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        Assert.Equal(RestoreCommand.Error.CantFindRequestedVersion, restoreResult);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IncompleteReleasesSkipped(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        RegisterOldChannel(server);
        env.CwdFs.WriteAllText(env.Cwd / "global.json", """
        {
            "sdk": {
                "version": "2.1.100"
            }
        }
        """);

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        Assert.Equal(new SemVersion(2, 1, 100), restoreResult);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MalformedChannelIndex(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        server.RawChannelIndexMap[MockServer.DefaultLtsVersion.ToMajorMinor()] = "{}";
        env.CwdFs.WriteAllText(env.Cwd / "global.json", $$"""
        {
            "sdk": {
                "version": "{{MockServer.DefaultLtsVersion}}"
            }
        }
        """);

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        Assert.Equal(RestoreCommand.Error.CouldntFetchReleaseIndex, restoreResult);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SdkNotAvailableForRid(bool isLocalInstall) => await TestUtils.RunWithServer(async (server, env) =>
    {
        var majorMinor = MockServer.DefaultLtsVersion.ToMajorMinor();
        var index = server.ChannelIndexMap[majorMinor];
        var release = index.Releases.Single();
        var newSdk = release.Sdk with { Files = [ release.Sdk.Files[0] with { Rid = "other-rid" } ] };
        server.ChannelIndexMap[majorMinor] = index with {
            Releases = [ release with { Sdk = newSdk, Sdks = [ newSdk ] } ]
        };
        env.CwdFs.WriteAllText(env.Cwd / "global.json", $$"""
        {
            "sdk": {
                "version": "{{MockServer.DefaultLtsVersion}}"
            }
        }
        """);

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        Assert.Equal(RestoreCommand.Error.CantFindRequestedVersion, restoreResult);
    });

    [Theory]
    [InlineData(true, "major")]
    [InlineData(false, "minor")]
    [InlineData(false, "latestMajor")]
    [InlineData(false, "patch")]
    [InlineData(false, "latestPatch")]
    public async Task RestoreMissing_Preview(bool isLocalInstall, string rollForward)=> await TestUtils.RunWithServer(async (server, env) =>
    {
        // Arrange: Install an existing lower SDK version
        var existingVersion = SemVersion.Parse("10.0.100-preview.5.25277.114", SemVersionStyles.Strict);
        server.ClearVersions();
        server.RegisterReleaseVersion(existingVersion, "preview", "active");

        // Simulate the existing SDK as already installed
        if (isLocalInstall)
        {
            var dotnetDir = env.Cwd / ".dotnet" / "sdk" / existingVersion.ToString();
            env.CwdFs.CreateDirectory(dotnetDir);
        }
        else
        {
            var manifest = Manifest.Empty.AddSdk(existingVersion);
            await Manifest.WriteManifestUnsafe(env, manifest);
        }

        // Write global.json requesting a higher version with rollForward: minor
        var requestedVersion = SemVersion.Parse("10.0.100-preview.6.25272.112", SemVersionStyles.Strict);
        env.CwdFs.WriteAllText(env.Cwd / "global.json", $$"""
        {
            "sdk": {
                "version": "{{requestedVersion}}",
                "allowPrerelease": true,
                "rollForward": "{{rollForward}}"
            }
        }
        """);

        // Act
        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });

        // Assert: The requested version should not be found, since it's not on the server
        Assert.Equal(RestoreCommand.Error.CantFindRequestedVersion, restoreResult);
    });

    [Theory]
    [InlineData(true, "major")]
    [InlineData(false, "minor")]
    [InlineData(false, "latestMajor")]
    [InlineData(false, "patch")]
    [InlineData(false, "latestPatch")]
    public async Task RestoreDailyBuildPreview(bool isLocalInstall, string rollForward)=> await TestUtils.RunWithServer(async (server, env) =>
    {
        // Arrange: Install an existing lower SDK version
        var existingVersion = SemVersion.Parse("10.0.100-preview.5.25277.114", SemVersionStyles.Strict);
        server.ClearVersions();
        server.RegisterReleaseVersion(existingVersion, "preview", "active");
        var requestedVersion = SemVersion.Parse("10.0.100-preview.6.25272.112", SemVersionStyles.Strict);
        server.RegisterDailyBuild(requestedVersion);

        // Simulate the existing SDK as already installed
        if (isLocalInstall)
        {
            var dotnetDir = env.Cwd / ".dotnet" / "sdk" / existingVersion.ToString();
            env.CwdFs.CreateDirectory(dotnetDir);
        }
        else
        {
            var manifest = Manifest.Empty.AddSdk(existingVersion);
            await Manifest.WriteManifestUnsafe(env, manifest);
        }

        env.CwdFs.WriteAllText(env.Cwd / "global.json", $$"""
        {
            "sdk": {
                "version": "{{requestedVersion}}",
                "allowPrerelease": true,
                "rollForward": "{{rollForward}}"
            }
        }
        """);

        var restoreResult = await RestoreCommand.Run(env, _logger, new DnvmSubCommand.RestoreArgs() { Local = isLocalInstall });
        // Should be restored to the daily build version
        Assert.Equal(requestedVersion, restoreResult);

        if (isLocalInstall)
        {
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet"));
            Assert.True(env.CwdFs.DirectoryExists(env.Cwd / ".dotnet" / "sdk" / requestedVersion.ToString()));
        }
        else
        {
            var manifest = await Manifest.ReadManifestUnsafe(env);
            var expectedManifest = Manifest.Empty
                .AddSdk(existingVersion)
                .AddSdk(requestedVersion);
            Assert.Equal(expectedManifest, manifest);
        }
    });
}