using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace FrogLock.Desktop.Features.Explore;

public sealed partial class ExploreView : UserControl
{
    public static readonly StyledProperty<int> SkeletonColumnsProperty = AvaloniaProperty.Register<ExploreView, int>(nameof(SkeletonColumns), 4);

    private ExploreViewModel? _explore;

    public ExploreView()
    {
        InitializeComponent();
        ResultsArea.SizeChanged += (_, e) => SkeletonColumns = CatalogGrid.ColumnsFor(this, e.NewSize.Width);
        DataContextChanged += (_, _) =>
        {
            if (_explore is not null)
            {
                _explore.Restarted -= OnRestarted;
            }

            _explore = DataContext as ExploreViewModel;
            if (_explore is not null)
            {
                _explore.Restarted += OnRestarted;
            }
        };
        AttachedToVisualTree += (_, _) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_explore is not { } explore)
                {
                    return;
                }

                if (explore.ScrollOffset > 0)
                {
                    Results.ScrollOffset = explore.ScrollOffset;
                }

                if (explore.LastOpened is { } opened)
                {
                    Results.FocusCard(opened.Index);
                }
                else if (explore.LastOpenedIndex >= 0 && explore.Cards.Count > 0)
                {
                    Results.FocusCard(Math.Min(explore.LastOpenedIndex, explore.Cards.Count - 1));
                }
            }, DispatcherPriority.Loaded);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (_explore is { } explore)
            {
                explore.ScrollOffset = Results.ScrollOffset;
            }
        };
    }

    public int SkeletonColumns
    {
        get => GetValue(SkeletonColumnsProperty);
        private set => SetValue(SkeletonColumnsProperty, value);
    }

    private void OnRestarted() => Results.ScrollOffset = 0;
}
