using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Dotnet.Installation.Internal.Signing;
using Serde;
using Serde.Json;

namespace Dnvm;

/// <summary>
/// The part of the .NET release metadata that describes its own signature.
/// </summary>
[GenerateDeserialize]
public sealed partial record SignedMetadata
{
    public SignatureInfo? Signature { get; init; }

    [GenerateDeserialize]
    public sealed partial record SignatureInfo
    {
        /// <summary>
        /// Name of the signature file, which is in the same directory as the metadata.
        /// </summary>
        public required string File { get; init; }
    }

    /// <summary>
    /// Verify that the metadata downloaded from <paramref name="url"/> was signed by Microsoft and
    /// has not expired.
    /// </summary>
    /// <exception cref="CryptographicException">
    /// The metadata is not signed correctly, or the signature could not be downloaded.
    /// </exception>
    public static async Task Verify(ScopedHttpClient client, string url, byte[] content)
    {
        var info = JsonSerializer.Deserialize<SignedMetadata>(Decode(content)).Signature
            ?? throw new CryptographicException($"'{url}' is not signed");
        if (info.File.IndexOfAny(['/', '\\', ':']) >= 0)
        {
            throw new CryptographicException($"'{url}' has an invalid signature file name '{info.File}'");
        }

        try
        {
            var signature = await client.GetByteArrayAsync(new Uri(new Uri(url), info.File).ToString());
            Verify(content, signature, DateTimeOffset.UtcNow, checkRevocation: true);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new CryptographicException($"Signature verification failed for '{url}': {e.Message}", e);
        }
    }

    /// <exception cref="CryptographicException">The metadata is not signed correctly.</exception>
    public static void Verify(byte[] content, byte[] signature, DateTimeOffset now, bool checkRevocation)
    {
        // Microsoft's code signing and timestamp certificates both come from this root
        using var root = X509Certificate2.CreateFromPem(Resources.GetDigiCertRootContent());
        var roots = new X509Certificate2Collection(root);
        var options = new SignatureVerificationOptions(roots, roots)
        {
            RevocationMode = checkRevocation ? RevocationCheckMode.Online : RevocationCheckMode.NoCheck
        };
        var result = SignatureVerifier.Verify(content, signature, options, now);
        if (!result.IsValid)
        {
            var failure = result.Failures[0];
            throw new CryptographicException($"{failure.Code}: {failure.Reason}");
        }
    }

    /// <summary>
    /// Decode as UTF-8, with or without a BOM.
    /// </summary>
    public static string Decode(byte[] content) => Encoding.UTF8.GetString(content).TrimStart('﻿');
}
