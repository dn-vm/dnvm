using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Dnvm.Signing;
using Xunit;

namespace Dnvm.Test;

public sealed class SigningTests
{
    private static string RepoRoot([CallerFilePath] string path = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));

    [Fact]
    public void GeneratedReleaseKeyIsP384()
    {
        var (_, pub) = KeyMgr.GenerateReleaseKey();
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(pub);
        Assert.Equal(384, ecdsa.KeySize);
    }

    [Fact]
    public void ReleaseRoundTrip()
    {
        var (priv, pub) = KeyMgr.GenerateReleaseKey();
        var data = Encoding.UTF8.GetBytes("release contents");

        var sig = KeyMgr.SignRelease(priv, new MemoryStream(data));

        Assert.True(KeyMgr.VerifyRelease(pub, new MemoryStream(data), sig));
        data[0] ^= 1;
        Assert.False(KeyMgr.VerifyRelease(pub, new MemoryStream(data), sig));
    }

    /// <summary>
    /// Key Vault signs with ES384 for a P-384 root key, which is ECDSA over a
    /// SHA-384 digest. Verification must use the same hash.
    /// </summary>
    [Fact]
    public void P384RootVerifiesReleaseKey()
    {
        using var root = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var (_, relPub) = KeyMgr.GenerateReleaseKey();
        var relPubBytes = Encoding.UTF8.GetBytes(relPub);
        var sig = root.SignHash(SHA384.HashData(relPubBytes));

        using var rootPub = KeyMgr.ParsePublicRootKey(root.ExportSubjectPublicKeyInfoPem());
        Assert.True(KeyMgr.VerifyReleaseKey(rootPub, relPubBytes, sig));
    }

    /// <summary>
    /// The P-384 release key must be signed by the root key embedded in dnvm.
    /// </summary>
    [Fact]
    public void P384ReleaseKeyVerifies()
        => AssertReleaseKeyVerifies(
            Path.Combine(RepoRoot(), "src", "dnvm", "Resources", "root-p384.pub"),
            "relkeys-p384.pub");

    /// <summary>
    /// Older clients only trust the P-256 root, so the P-256 release key is still
    /// published alongside the P-384 one and must keep verifying.
    /// </summary>
    [Fact]
    public void P256ReleaseKeyVerifies()
        => AssertReleaseKeyVerifies(
            Path.Combine(RepoRoot(), "tools", "keys", "root-p256.pub"),
            "relkeys.pub");

    private static void AssertReleaseKeyVerifies(string rootPubPath, string relKeyName)
    {
        var keysDir = Path.Combine(RepoRoot(), "tools", "keys");
        var relPub = File.ReadAllBytes(Path.Combine(keysDir, relKeyName));
        var relSig = File.ReadAllBytes(Path.Combine(keysDir, relKeyName + ".sig"));

        using var rootPub = KeyMgr.ParsePublicRootKey(File.ReadAllText(rootPubPath));
        Assert.True(KeyMgr.VerifyReleaseKey(rootPub, relPub, relSig));
    }
}
