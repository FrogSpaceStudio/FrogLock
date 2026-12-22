using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace FrogLock.Desktop.Features.Stats;

public sealed partial class StatsMatchView : UserControl
{
    public StatsMatchView()
    {
        InitializeComponent();
        CopyNumber.Click += async (_, _) =>
        {
            if (DataContext is StatsMatchViewModel match && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(match.MatchId.ToString(CultureInfo.InvariantCulture));
            }
        };
    }
}
