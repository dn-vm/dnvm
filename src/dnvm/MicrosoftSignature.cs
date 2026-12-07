using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace Dnvm;

/// <summary>
/// Verifies the detached CMS signatures that Microsoft publishes for .NET release metadata. The
/// rules come from
/// https://github.com/dotnet/sdk/blob/release/dnup/documentation/general/dotnetup/signature-verification.md
/// </summary>
public static class MicrosoftSignature
{
    private const string DataOid = "1.2.840.113549.1.7.1";
    private const string TimestampTokenOid = "1.2.840.113549.1.9.16.2.14";
    private const string CodeSigningOid = "1.3.6.1.5.5.7.3.3";
    private const string TimeStampingOid = "1.3.6.1.5.5.7.3.8";

    private static readonly string[] s_allowedDigests = [
        "2.16.840.1.101.3.4.2.1", // SHA-256
        "2.16.840.1.101.3.4.2.2", // SHA-384
        "2.16.840.1.101.3.4.2.3", // SHA-512
    ];

    // The extra usages are the ones the CA/Browser Forum permits for code signing certificates.
    private static readonly string[] s_allowedSignerUsages = [
        CodeSigningOid,
        "1.3.6.1.4.1.311.10.3.13",   // Lifetime signing
        "1.3.6.1.5.5.7.3.4",         // Email protection
        "1.3.6.1.4.1.311.3.10.3.12", // Document signing
    ];

    private const string CN = "2.5.4.3";
    private const string OU = "2.5.4.11";
    private const string O = "2.5.4.10";
    private const string L = "2.5.4.7";
    private const string S = "2.5.4.8";
    private const string C = "2.5.4.6";

    private static readonly (string, string)[] s_signerName = [
        (CN, "Microsoft Corporation"),
        (OU, ".NET Release"),
        (O, "Microsoft Corporation"),
        (L, "Redmond"),
        (S, "Washington"),
        (C, "US"),
    ];

    private static readonly (string, string)[] s_signerIssuer = [
        (CN, "DigiCert Trusted G4 Code Signing RSA4096 SHA384 2021 CA1"),
        (O, "DigiCert, Inc."),
        (C, "US"),
    ];

    private static readonly (string, string)[] s_timestampIssuer = [
        (CN, "DigiCert Trusted G4 TimeStamping RSA4096 SHA256 2025 CA1"),
        (O, "DigiCert, Inc."),
        (C, "US"),
    ];

    /// <summary>
    /// Verify that <paramref name="signature"/> is Microsoft's signature of <paramref name="content"/>.
    /// Returns the time of signing.
    /// </summary>
    /// <exception cref="CryptographicException">The signature is not valid.</exception>
    public static DateTimeOffset Verify(
        byte[] content,
        byte[] signature,
        DateTimeOffset now,
        X509RevocationMode revocationMode)
    {
        var cms = new SignedCms(new ContentInfo(content), detached: true);
        cms.Decode(signature);
        Check(cms.ContentInfo.ContentType.Value == DataOid, "unexpected content type");
        Check(cms.SignerInfos.Count == 1, "expected exactly one signer");

        var signer = cms.SignerInfos[0];
        Check(s_allowedDigests.Contains(signer.DigestAlgorithm.Value), "digest algorithm is not allowed");
        // Only checks the signature itself. The certificate is checked below.
        cms.CheckSignature(verifySignatureOnly: true);

        var cert = signer.Certificate;
        Check(cert is not null, "signer certificate is missing");
        using var key = cert.GetRSAPublicKey();
        Check(key is { KeySize: >= 4096 }, "signer key is not RSA with at least 4096 bits");
        Check(NameEquals(cert.SubjectName, s_signerName), $"unexpected signer '{cert.Subject}'");
        Check(NameEquals(cert.IssuerName, s_signerIssuer), $"unexpected signer issuer '{cert.Issuer}'");
        var usages = GetUsages(cert);
        Check(usages.Contains(CodeSigningOid) && usages.All(s_allowedSignerUsages.Contains),
            "signer certificate is not a code signing certificate");

        var signingTime = VerifyTimestamps(signer, now, revocationMode);
        CheckChain(cert, cms.Certificates, CodeSigningOid, signingTime, revocationMode);
        return signingTime;
    }

    /// <summary>
    /// Verify all the timestamps of the signature and return the earliest.
    /// </summary>
    private static DateTimeOffset VerifyTimestamps(SignerInfo signer, DateTimeOffset now, X509RevocationMode revocationMode)
    {
        var tokens = signer.UnsignedAttributes.Cast<CryptographicAttributeObject>()
            .Where(attr => attr.Oid.Value == TimestampTokenOid)
            .SelectMany(attr => attr.Values.Cast<AsnEncodedData>())
            .Select(value => DecodeTimestamp(value.RawData))
            .OrderBy(token => token.TokenInfo.Timestamp)
            .ToList();
        Check(tokens.Count > 0, "timestamp is missing");

        foreach (var token in tokens)
        {
            Check(token.VerifySignatureForSignerInfo(signer, out var cert), "timestamp does not match the signature");
            Check(NameEquals(cert.IssuerName, s_timestampIssuer), $"unexpected timestamp issuer '{cert.Issuer}'");
            Check(GetUsages(cert) is [TimeStampingOid], "timestamp certificate is not a timestamping certificate");

            var certs = token.AsSignedCms().Certificates;
            CheckChain(cert, certs, TimeStampingOid, token.TokenInfo.Timestamp, revocationMode);
            if (token == tokens[^1])
            {
                // The newest timestamp must still be good, so that a timestamp certificate revoked
                // after the fact is rejected.
                CheckChain(cert, certs, TimeStampingOid, now, revocationMode);
            }
        }

        return tokens[0].TokenInfo.Timestamp;
    }

    private static Rfc3161TimestampToken DecodeTimestamp(byte[] bytes)
    {
        Check(Rfc3161TimestampToken.TryDecode(bytes, out var token, out _), "timestamp is malformed");
        return token;
    }

    private static void CheckChain(
        X509Certificate2 cert,
        X509Certificate2Collection intermediates,
        string usage,
        DateTimeOffset time,
        X509RevocationMode revocationMode)
    {
        using var root = X509Certificate2.CreateFromPem(Resources.GetDigiCertRootContent());
        using var chain = new X509Chain();
        var policy = chain.ChainPolicy;
        policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        policy.CustomTrustStore.Add(root);
        policy.ExtraStore.AddRange(intermediates);
        policy.ApplicationPolicy.Add(new Oid(usage));
        policy.VerificationTime = time.UtcDateTime;
        policy.RevocationMode = revocationMode;
        policy.RevocationFlag = X509RevocationFlag.EntireChain;
        policy.UrlRetrievalTimeout = DnvmEnv.DefaultTimeout;

        if (!chain.Build(cert))
        {
            var status = string.Join(", ", chain.ChainStatus.Select(s => $"{s.Status} ({s.StatusInformation.Trim()})"));
            throw new CryptographicException($"certificate '{cert.Subject}' is not trusted: {status}");
        }
    }

    private static List<string?> GetUsages(X509Certificate2 cert)
    {
        var extensions = cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().ToList();
        Check(extensions.Count == 1, "certificate must have exactly one extended key usage");
        return extensions[0].EnhancedKeyUsages.Cast<Oid>().Select(oid => oid.Value).ToList();
    }

    private static bool NameEquals(X500DistinguishedName name, (string Oid, string Value)[] expected)
    {
        var parts = name.EnumerateRelativeDistinguishedNames().ToList();
        return parts.All(p => !p.HasMultipleElements)
            && parts.Select(p => (p.GetSingleElementType().Value!, p.GetSingleElementValue()!)).Order()
                .SequenceEqual(expected.Order());
    }

    private static void Check([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
        {
            throw new CryptographicException(message);
        }
    }
}
