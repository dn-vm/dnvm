using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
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
        public required string Expiration { get; init; }
    }

    /// <summary>
    /// Verify that the metadata downloaded from <paramref name="url"/> was signed by Microsoft and
    /// has not expired.
    /// </summary>
    /// <exception cref="CryptographicException">The metadata is not signed correctly.</exception>
    public static async Task Verify(ScopedHttpClient client, string url, byte[] content)
    {
        var info = JsonSerializer.Deserialize<SignedMetadata>(Decode(content)).Signature
            ?? throw new CryptographicException($"'{url}' is not signed");
        if (info.File.IndexOfAny(['/', '\\', ':']) >= 0)
        {
            throw new CryptographicException($"'{url}' has an invalid signature file name '{info.File}'");
        }

        var signature = await client.GetByteArrayAsync(new Uri(new Uri(url), info.File).ToString());
        try
        {
            Verify(content, signature, info, DateTimeOffset.UtcNow, X509RevocationMode.Online);
        }
        catch (CryptographicException e)
        {
            throw new CryptographicException($"Signature verification failed for '{url}': {e.Message}", e);
        }
    }

    public static void Verify(
        byte[] content,
        byte[] signature,
        SignatureInfo info,
        DateTimeOffset now,
        X509RevocationMode revocationMode)
    {
        var signingTime = MicrosoftSignature.Verify(content, signature, now, revocationMode);
        if (!DateTimeOffset.TryParse(info.Expiration, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expiration))
        {
            throw new CryptographicException($"invalid expiration '{info.Expiration}'");
        }
        if (signingTime >= expiration || now >= expiration)
        {
            throw new CryptographicException($"expired on {expiration:u}");
        }
    }

    /// <summary>
    /// Decode as UTF-8, with or without a BOM.
    /// </summary>
    public static string Decode(byte[] content) => Encoding.UTF8.GetString(content).TrimStart('﻿');
}
