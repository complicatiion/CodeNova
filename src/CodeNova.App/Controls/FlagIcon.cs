using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace CodeNova.App.Controls;

/// <summary>
/// Flat 2D country flag for the UI language list (drawn as vectors, no emoji): "en" = United Kingdom, "de" = Germany.
/// Size 20 × 12 by default, with a hairline border so light colors stay visible on light themes.
/// </summary>
public sealed class FlagIcon : Control
{
    public static readonly StyledProperty<string?> CodeProperty = AvaloniaProperty.Register<FlagIcon, string?>(nameof(Code));

    static FlagIcon() => AffectsRender<FlagIcon>(CodeProperty);

    public FlagIcon()
    {
        Width = 20;
        Height = 12;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
    }

    public string? Code
    {
        get => GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    private static readonly IBrush Black = new SolidColorBrush(Color.Parse("#000000"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#DD0000"));
    private static readonly IBrush Gold = new SolidColorBrush(Color.Parse("#FFCE00"));
    private static readonly IBrush Navy = new SolidColorBrush(Color.Parse("#012169"));
    private static readonly IBrush White = Brushes.White;
    private static readonly IBrush UkRed = new SolidColorBrush(Color.Parse("#C8102E"));
    private static readonly IPen Outline = new Pen(new SolidColorBrush(Color.FromArgb(70, 128, 128, 128)), 1);

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        var rect = new Rect(0, 0, w, h);
        using (context.PushClip(new RoundedRect(rect, 2)))
        {
            switch ((Code ?? "").ToLowerInvariant())
            {
                case "de":
                    context.FillRectangle(Black, new Rect(0, 0, w, h / 3));
                    context.FillRectangle(Red, new Rect(0, h / 3, w, h / 3 + 0.5));
                    context.FillRectangle(Gold, new Rect(0, 2 * h / 3, w, h / 3 + 0.5));
                    break;
                case "en":
                    DrawUnionJack(context, w, h);
                    break;
                default:
                    context.FillRectangle(Brushes.Gray, rect);
                    break;
            }
        }

        context.DrawRectangle(null, Outline, new RoundedRect(rect.Deflate(0.5), 2));
    }

    /// <summary>Union Jack, simplified for small sizes: white saltire with red saltire, white cross with red cross.</summary>
    private static void DrawUnionJack(DrawingContext c, double w, double h)
    {
        c.FillRectangle(Navy, new Rect(0, 0, w, h));
        var diagonalWhite = new Pen(White, h * 0.36);
        var diagonalRed = new Pen(UkRed, h * 0.14);
        c.DrawLine(diagonalWhite, new Point(0, 0), new Point(w, h));
        c.DrawLine(diagonalWhite, new Point(w, 0), new Point(0, h));
        c.DrawLine(diagonalRed, new Point(0, 0), new Point(w, h));
        c.DrawLine(diagonalRed, new Point(w, 0), new Point(0, h));
        var crossWhite = h * 0.36;
        var crossRed = h * 0.2;
        c.FillRectangle(White, new Rect((w - crossWhite) / 2, 0, crossWhite, h));
        c.FillRectangle(White, new Rect(0, (h - crossWhite) / 2, w, crossWhite));
        c.FillRectangle(UkRed, new Rect((w - crossRed) / 2, 0, crossRed, h));
        c.FillRectangle(UkRed, new Rect(0, (h - crossRed) / 2, w, crossRed));
    }
}
