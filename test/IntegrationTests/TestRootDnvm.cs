using System.Text;
using Xunit;

namespace Dnvm.Test;

/// <summary>
/// A copy of the published dnvm that trusts <see cref="MockServer.RootKey"/> instead of the real
/// root key, so it can update itself from the mock server.
/// </summary>
internal static class TestRootDnvm
{
    private static readonly Lazy<string> s_path = new(Create);

    public static string Path => s_path.Value;

    private static string Create()
    {
        using var resource = typeof(Program).Assembly.GetManifestResourceStream("dnvm.Resources.root-p384.pub")!;
        var realKey = new byte[resource.Length];
        resource.ReadExactly(realKey);

        // All P-384 keys have the same length, so we can replace the key embedded in the executable.
        var newLine = realKey.Contains((byte)'\r') ? "\r\n" : "\n";
        var testKey = Encoding.UTF8.GetBytes(
            (MockServer.RootKey.ExportSubjectPublicKeyInfoPem() + "\n").ReplaceLineEndings(newLine));
        Assert.Equal(realKey.Length, testKey.Length);

        var exe = File.ReadAllBytes(SelfInstallTests.DnvmExe);
        var offset = exe.AsSpan().IndexOf(realKey);
        Assert.NotEqual(-1, offset);
        testKey.CopyTo(exe, offset);
        Assert.Equal(-1, exe.AsSpan().IndexOf(realKey));

        var dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(SelfInstallTests.DnvmExe)!, "test_root");
        Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, Utilities.DnvmExeName);
        File.Delete(path);
        File.WriteAllBytes(path, exe);
        if (!OperatingSystem.IsWindows())
        {
            Utilities.ChmodExec(path);
        }
        if (OperatingSystem.IsMacOS())
        {
            // Changing the executable invalidated its code signature
            var result = ProcUtil.RunWithOutput("codesign", $"-f -s - \"{path}\"").GetAwaiter().GetResult();
            Assert.True(0 == result.ExitCode, result.Error);
        }
        return path;
    }
}
