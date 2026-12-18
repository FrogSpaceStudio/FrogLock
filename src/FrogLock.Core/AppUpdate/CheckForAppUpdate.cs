using FrogLock.Core.Settings;

namespace FrogLock.Core.AppUpdate;

public enum AppUpdateStatus
{
    UpToDate,

    Available,

    Rejected,

    Unavailable,

    Withdrawn,

    NotConfigured,
}

public sealed record AppUpdateCheck(AppUpdateStatus Status, DateTimeOffset CheckedAt)
{
    public ReleaseManifest? Manifest { get; init; }

    public FeedRejection? Rejection { get; init; }

    public FeedUnavailableReason? Unavailable { get; init; }
}

public sealed class CheckForAppUpdate(IAppUpdateFeed feed, TrustAnchors? anchors, AppVersion installed, CurrentSettings settings,
    UpdateSetting update, TimeProvider time)
{
    public async Task<AppUpdateCheck> ExecuteAsync(CancellationToken cancellationToken)
    {
        if (anchors is null)
        {
            return new AppUpdateCheck(AppUpdateStatus.NotConfigured, time.GetUtcNow());
        }

        if (!settings.Allows(DataFlow.AppUpdates))
        {
            return new AppUpdateCheck(AppUpdateStatus.Withdrawn, time.GetUtcNow());
        }

        byte[] bytes;
        try
        {
            bytes = await feed.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (AppUpdateUnavailableException unavailable)
        {
            return new AppUpdateCheck(AppUpdateStatus.Unavailable, time.GetUtcNow()) { Unavailable = unavailable.Reason };
        }

        var now = time.GetUtcNow();
        var revoked = RevokedKeys();
        var lastSequence = settings.Get(SettingsRegistry.AppUpdateSequence);
        var verdict = FeedVerifier.Verify(bytes, anchors, revoked, lastSequence, now);
        if (verdict is not { Manifest: { } manifest, SignedBy: { } signer })
        {
            return new AppUpdateCheck(AppUpdateStatus.Rejected, now) { Rejection = verdict.Rejection };
        }

        if (manifest.Sequence > lastSequence)
        {
            await update.ExecuteAsync(SettingsRegistry.AppUpdateSequence, manifest.Sequence, cancellationToken).ConfigureAwait(false);
        }

        var newlyRevoked = signer.Role == TrustRole.Reserve ? manifest.Revokes.Except(revoked, StringComparer.Ordinal).ToList() : [];
        if (newlyRevoked.Count > 0)
        {
            await update.ExecuteAsync(SettingsRegistry.AppUpdateRevokedKeys, string.Join(',', revoked.Concat(newlyRevoked)), cancellationToken)
                .ConfigureAwait(false);
        }

        var status = manifest.Version.IsNewerThan(installed) ? AppUpdateStatus.Available : AppUpdateStatus.UpToDate;
        return new AppUpdateCheck(status, now) { Manifest = manifest };
    }

    private HashSet<string> RevokedKeys() =>
        new(settings.Get(SettingsRegistry.AppUpdateRevokedKeys).Split(',', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
}
