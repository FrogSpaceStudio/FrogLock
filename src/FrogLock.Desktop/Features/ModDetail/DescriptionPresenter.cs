using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Shape = Avalonia.Controls.Shapes.Path;
using Avalonia.Layout;
using Avalonia.Media;
using FrogLock.Core.Catalog;
using FrogLock.Core.Inspection.Media;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.ModDetail;

public sealed class DescriptionImages(RequestThumbnail? thumbnails, bool hidden, bool blur)
{
    public ThumbnailSource? Source(Uri image) =>
        thumbnails is not null && !hidden && thumbnails.Accepts(image)
            ? new ThumbnailSource(thumbnails, image, ThumbnailSpec.Hero with { Blur = blur })
            : null;

    public string Placeholder(Uri image) =>
        hidden ? Strings.ModDetail_ImageHiddenAdultContentAccording
        : thumbnails is not null && !thumbnails.Accepts(image) ? Localized.Format(Strings.ModDetail_DescriptionImageNotOpened, image.IdnHost)
        : thumbnails?.Blocked() is { } blocked ? FailureTexts.Of(blocked)
        : Localized.Format(Strings.ModDetail_DescriptionImage, image.IdnHost);
}

public sealed class DescriptionPresenter : StackPanel
{
    public static readonly StyledProperty<ModDescription?> DescriptionProperty =
        AvaloniaProperty.Register<DescriptionPresenter, ModDescription?>(nameof(Description));

    public static readonly StyledProperty<DescriptionImages?> ImagesProperty =
        AvaloniaProperty.Register<DescriptionPresenter, DescriptionImages?>(nameof(Images));

    public ModDescription? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public DescriptionImages? Images
    {
        get => GetValue(ImagesProperty);
        set => SetValue(ImagesProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DescriptionProperty || change.Property == ImagesProperty)
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        Children.Clear();
        foreach (var block in Description?.Blocks ?? [])
        {
            switch (block.Kind)
            {
                case DescriptionBlockKind.Image when block.Image is { } image:
                    Children.Add(ImageBlock(image, block));
                    continue;
                case DescriptionBlockKind.Rule:
                    var rule = new Border();
                    rule.Classes.Add("rule");
                    Children.Add(rule);
                    continue;
            }

            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Inlines = new InlineCollection() };
            text.Classes.Add(block.Kind == DescriptionBlockKind.Heading ? "panel-title" : "body");
            if (block.Kind == DescriptionBlockKind.ListItem)
            {
                text.Inlines.Add(new Run("• "));
            }

            foreach (var run in block.Runs)
            {
                text.Inlines.AddRange(Inlines(run));
            }

            if (block.Kind == DescriptionBlockKind.Quote)
            {
                var quote = new Border { Child = text };
                quote.Classes.Add("quote");
                Children.Add(quote);
            }
            else
            {
                Children.Add(text);
            }
        }
    }

    private Control ImageBlock(Uri image, DescriptionBlock block)
    {
        var said = Images?.Placeholder(image) ?? Localized.Format(Strings.ModDetail_DescriptionImage, image.IdnHost);
        var icon = new Shape();
        icon.Bind(Shape.DataProperty, this.GetResourceObservable("IconPicture"));
        var glyph = new Viewbox { Child = icon };
        glyph.Classes.Add("glyph");
        var caption = new TextBlock { Text = said, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        caption.Classes.Add("meta");
        var wait = new Border
        {
            Child = new DockPanel { Children = { glyph, caption } },
        };
        DockPanel.SetDock(glyph, Dock.Left);
        wait.Classes.Add("description-image-wait");

        var slot = new ImageSlot { KeepsShape = true, Source = Images?.Source(image), Child = wait };
        slot.Bind(MaxHeightProperty, this.GetResourceObservable("DescriptionImageMaxHeight"));
        var alt = string.Concat(block.Runs.Select(run => run.Text));
        AutomationProperties.SetName(slot, alt.Length > 0 ? alt : said);
        var frame = new Border { Child = slot, HorizontalAlignment = HorizontalAlignment.Left };
        frame.Classes.Add("description-image");
        if (block.Link is not { } link)
        {
            return frame;
        }

        var target = new TextBlock { Text = link.AbsoluteUri, TextWrapping = TextWrapping.Wrap, TextDecorations = TextDecorations.Underline };
        target.Classes.Add("meta");
        var linked = new StackPanel { Children = { frame, target } };
        linked.Bind(SpacingProperty, this.GetResourceObservable("Space1"));
        return linked;
    }

    private IEnumerable<Inline> Inlines(DescriptionRun run)
    {
        var shown = new Run(run.Text)
        {
            FontWeight = run.Style.HasFlag(RunStyle.Strong) ? FontWeight.SemiBold : FontWeight.Normal,
            FontStyle = run.Style.HasFlag(RunStyle.Emphasis) ? FontStyle.Italic : FontStyle.Normal,
        };
        var decorations = new TextDecorationCollection();
        if (run.Style.HasFlag(RunStyle.Underline) || run.Link is not null)
        {
            decorations.AddRange(TextDecorations.Underline);
        }

        if (run.Style.HasFlag(RunStyle.Strike))
        {
            decorations.AddRange(TextDecorations.Strikethrough);
        }

        shown.TextDecorations = decorations.Count > 0 ? decorations : null;
        if (run.Style.HasFlag(RunStyle.Code))
        {
            shown.Bind(TextElement.FontFamilyProperty, this.GetResourceObservable("MonoFamily"));
            shown.Bind(TextElement.BackgroundProperty, this.GetResourceObservable("SurfaceBrush"));
        }

        if (ColorKey(run.Color) is { } color)
        {
            shown.Bind(TextElement.ForegroundProperty, this.GetResourceObservable(color));
        }

        if (run.Link is not { } link)
        {
            return [shown];
        }

        var target = link.AbsoluteUri;
        return run.Text.Trim() == target ? [shown] : [shown, new Run($" ({target})")];
    }

    private static string? ColorKey(DescriptionColor color) => color switch
    {
        DescriptionColor.Red => "TextRedBrush",
        DescriptionColor.Orange => "TextOrangeBrush",
        DescriptionColor.Yellow => "TextYellowBrush",
        DescriptionColor.Green => "TextGreenBrush",
        DescriptionColor.Blue => "TextBlueBrush",
        DescriptionColor.Purple => "TextPurpleBrush",
        DescriptionColor.Pink => "TextPinkBrush",
        _ => null,
    };
}
