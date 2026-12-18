using System.Security.Cryptography;
using System.Text.Json;

namespace FrogLock.Core.AppUpdate;

public enum FeedRejection
{
    Malformed,

    UnknownKey,

    RevokedKey,

    BadSignature,

    BadManifest,

    RevocationNotByReserve,

    Expired,

    OlderSequence,
}

public sealed record FeedVerdict(ReleaseManifest? Manifest, TrustAnchor? SignedBy, FeedRejection? Rejection)
{
    public bool IsAccepted => Rejection is null;
}

public static class FeedVerifier
{
    public const int MaxFeedBytes = 64 * 1024;

    public const int Format = 1;

    private const string P256 = "1.2.840.10045.3.1.7";

    public static FeedVerdict Verify(ReadOnlyMemory<byte> feed, TrustAnchors anchors, IReadOnlyCollection<string> revoked, long lastSequence,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(anchors);
        ArgumentNullException.ThrowIfNull(revoked);
        if (feed.Length > MaxFeedBytes || ReadEnvelope(feed) is not { } envelope)
        {
            return Reject(FeedRejection.Malformed);
        }

        var (keyId, signature, manifestBytes) = envelope;
        if (anchors.Find(keyId) is not { } anchor)
        {
            return Reject(FeedRejection.UnknownKey);
        }

        if (revoked.Contains(anchor.Id))
        {
            return Reject(FeedRejection.RevokedKey);
        }

        if (!IsSignedBy(anchor, manifestBytes, signature))
        {
            return Reject(FeedRejection.BadSignature);
        }

        if (ReleaseManifest.Parse(manifestBytes) is not { } manifest)
        {
            return Reject(FeedRejection.BadManifest);
        }

        if (manifest.Revokes.Count > 0 && anchor.Role != TrustRole.Reserve)
        {
            return Reject(FeedRejection.RevocationNotByReserve);
        }

        if (now >= manifest.Expires)
        {
            return Reject(FeedRejection.Expired);
        }

        return manifest.Sequence < lastSequence ? Reject(FeedRejection.OlderSequence) : new FeedVerdict(manifest, anchor, null);
    }

    public static byte[] Envelope(string keyId, byte[] signature, byte[] manifest)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteNumber("format", Format);
            json.WriteString("key", keyId);
            json.WriteBase64String("signature", signature);
            json.WriteBase64String("manifest", manifest);
            json.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static (string KeyId, byte[] Signature, byte[] Manifest)? ReadEnvelope(ReadOnlyMemory<byte> feed)
    {
        try
        {
            using var document = JsonDocument.Parse(feed, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.Number || !format.TryGetInt32(out var number) || number != Format
                || !root.TryGetProperty("key", out var key) || key.ValueKind != JsonValueKind.String || key.GetString() is not { Length: > 0 and <= 64 } keyId
                || !root.TryGetProperty("signature", out var signature) || signature.ValueKind != JsonValueKind.String || !signature.TryGetBytesFromBase64(out var signatureBytes)
                || !root.TryGetProperty("manifest", out var manifest) || manifest.ValueKind != JsonValueKind.String || !manifest.TryGetBytesFromBase64(out var manifestBytes))
            {
                return null;
            }

            return (keyId, signatureBytes, manifestBytes);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsSignedBy(TrustAnchor anchor, byte[] manifest, byte[] signature)
    {
        if (signature.Length != 64)
        {
            return false;
        }

        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(anchor.PublicKey, out _);
            return key.ExportParameters(includePrivateParameters: false).Curve.Oid.Value == P256
                && key.VerifyData(manifest, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static FeedVerdict Reject(FeedRejection rejection) => new(null, null, rejection);
}
