using FrogLock.Core.Installations;
using FrogLock.Core.Settings;

namespace FrogLock.Core.Stats;

internal static class StatsFlow
{
    public static void EnsureAllowed(CurrentSettings settings)
    {
        if (!settings.Allows(DataFlow.DeadlockApiStats))
        {
            throw new StatsUnavailableException(StatsUnavailableReason.Withdrawn, "El flujo de Estadísticas está retirado: no se pidió nada.");
        }
    }
}

public sealed record LocalAccounts(IReadOnlyList<SteamAccountId> Accounts, SteamAccountId? Mine);

public sealed class FindLocalAccounts(ISteamLocator steam, CurrentSettings settings)
{
    public Task<LocalAccounts> ExecuteAsync(CancellationToken cancellationToken) => Task.Run(() =>
    {
        var accounts = steam.AccountsThatPlayedDeadlock().Where(value => value != 0).Select(value => new SteamAccountId(value)).Distinct().ToList();
        var chosen = SteamAccountId.FromStored(settings.Get(SettingsRegistry.StatsAccount));
        return new LocalAccounts(accounts, accounts.Count == 0 || (chosen is { } saved && accounts.Contains(saved)) ? chosen : accounts[0]);
    }, cancellationToken);
}

public sealed class NameAccounts(IStatsProvider provider, CurrentSettings settings)
{
    public async Task<IReadOnlyList<PlayerCard>> ExecuteAsync(IReadOnlyCollection<SteamAccountId> accounts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        StatsFlow.EnsureAllowed(settings);
        var known = (await provider.ProfilesAsync(accounts, cancellationToken).ConfigureAwait(false)).ToDictionary(card => card.Account);
        return accounts.Select(account => known.GetValueOrDefault(account) ?? new PlayerCard(account, account.ToString(), null)).ToList();
    }
}

public sealed class SearchPlayers(IStatsProvider provider, CurrentSettings settings)
{
    public const int MinimumNameLength = 2;

    public async Task<IReadOnlyList<PlayerCard>> ExecuteAsync(string text, CancellationToken cancellationToken)
    {
        var query = text?.Trim() ?? "";
        if (SteamAccountId.Parse(query) is { } account)
        {
            StatsFlow.EnsureAllowed(settings);
            var cards = await provider.ProfilesAsync([account], cancellationToken).ConfigureAwait(false);
            return cards.Count > 0 ? cards : [new PlayerCard(account, account.ToString(), null)];
        }

        if (query.Length < MinimumNameLength)
        {
            return [];
        }

        StatsFlow.EnsureAllowed(settings);
        return await provider.SearchAsync(query, cancellationToken).ConfigureAwait(false);
    }
}

public sealed class ChooseStatsAccount(UpdateSetting update, IStatsProvider provider)
{
    public async Task ExecuteAsync(SteamAccountId? account, CancellationToken cancellationToken)
    {
        await update.ExecuteAsync(SettingsRegistry.StatsAccount, (long)(account?.Value ?? 0), cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            provider.Forget();
        }
    }
}
