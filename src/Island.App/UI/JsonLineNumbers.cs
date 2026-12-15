using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Island.App.UI;

internal sealed class JsonLineNumbers : FrameworkElement
{
    private readonly TextBox _editor;
    private readonly List<int> _starts = [0];
    private static readonly Typeface Font = new("Consolas");

    public JsonLineNumbers(TextBox editor)
    {
        _editor = editor;
        Width = 32;
        IsHitTestVisible = false;
        editor.TextChanged += (_, _) => UpdateStarts();
        editor.SizeChanged += (_, _) => InvalidateVisual();
        editor.AddHandler(ScrollViewer.ScrollChangedEvent,
            new ScrollChangedEventHandler((_, _) => InvalidateVisual()), handledEventsToo: true);
    }

    private void UpdateStarts()
    {
        _starts.Clear();
        _starts.Add(0);
        string text = _editor.Text;
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
            if (text[index] is '\r' or '\n') _starts.Add(index + 1);
        }
        Width = System.Math.Max(32, _starts.Count.ToString(CultureInfo.InvariantCulture).Length * 8 + 12);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (TryFindResource(IslandTheme.Muted) is not Brush ink) return;
        int first = _editor.GetFirstVisibleLineIndex();
        int last = _editor.GetLastVisibleLineIndex();
        if (first < 0 || last < 0) return;
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (int line = first; line <= last; line++)
        {
            int start = _editor.GetCharacterIndexFromLineIndex(line);
            int number = _starts.BinarySearch(start);
            if (number < 0) continue;
            var bounds = _editor.GetRectFromCharacterIndex(start);
            if (bounds.IsEmpty) continue;
            var label = new FormattedText((number + 1).ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, _editor.FontSize, ink, pixelsPerDip);
            drawingContext.DrawText(label, new Point(ActualWidth - label.Width - 6,
                bounds.Top + (bounds.Height - label.Height) / 2));
        }
    }
}
