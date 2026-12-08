using System.Windows;
using System.Windows.Controls;

namespace CorePulse.App.UI.Controls;

/// <summary>
/// 12 kolonlu responsive grid mantığını WPF'te eksiksiz uygulayan akışkan panel.
/// </summary>
public sealed class ResponsiveCardGrid : Panel
{
    public static readonly DependencyProperty SpanModeProperty =
        DependencyProperty.RegisterAttached(
            "SpanMode",
            typeof(int),
            typeof(ResponsiveCardGrid),
            new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static void SetSpanMode(DependencyObject element, int value) => element.SetValue(SpanModeProperty, value);
    public static int GetSpanMode(DependencyObject element) => (int)element.GetValue(SpanModeProperty);

    private const double Gap = 12.0;

    private static int GetColumnCount(double width)
    {
        if (width >= 1460) return 4;
        if (width >= 1040) return 3;
        if (width >= 660) return 2;
        return 1;
    }

    private List<List<(UIElement Child, int Span)>> BuildRows(double availableWidth, out int totalCols)
    {
        totalCols = GetColumnCount(availableWidth);
        int baseSpan = Math.Max(1, 12 / totalCols);

        var visible = new List<(UIElement Child, int Span)>();
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            int mode = GetSpanMode(child);
            int span = mode switch
            {
                3 => 12,
                2 => Math.Min(12, baseSpan * 2),
                _ => baseSpan
            };
            visible.Add((child, span));
        }

        var rows = new List<List<(UIElement Child, int Span)>>();
        var curRow = new List<(UIElement Child, int Span)>();
        int curUsed = 0;

        foreach (var item in visible)
        {
            if (curRow.Count > 0 && curUsed + item.Span > 12)
            {
                rows.Add(curRow);
                curRow = new List<(UIElement Child, int Span)> { item };
                curUsed = item.Span;
            }
            else
            {
                curRow.Add(item);
                curUsed += item.Span;
            }
        }
        if (curRow.Count > 0) rows.Add(curRow);

        // Son veya tek kalan kartları boşluk kalmayacak şekilde genişlet
        foreach (var row in rows)
        {
            int used = row.Sum(x => x.Span);
            int leftover = 12 - used;
            if (leftover > 0 && row.Count > 0)
            {
                int addEach = leftover / row.Count;
                int extra = leftover % row.Count;
                for (int i = 0; i < row.Count; i++)
                {
                    int add = addEach + (i == row.Count - 1 ? extra : 0);
                    row[i] = (row[i].Child, row[i].Span + add);
                }
            }
        }

        return rows;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) || availableSize.Width <= 0 ? 1200 : availableSize.Width;
        var rows = BuildRows(width, out _);

        double colWidth = Math.Max(40, (width - Gap * 11) / 12.0);
        double totalHeight = 0;

        for (int r = 0; r < rows.Count; r++)
        {
            double rowHeight = 0;
            foreach (var (child, span) in rows[r])
            {
                double itemW = colWidth * span + Gap * Math.Max(0, span - 1);
                child.Measure(new Size(itemW, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }
            totalHeight += rowHeight;
            if (r < rows.Count - 1) totalHeight += Gap;
        }

        return new Size(width, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double width = Math.Max(260, finalSize.Width);
        var rows = BuildRows(width, out _);

        double colWidth = Math.Max(40, (width - Gap * 11) / 12.0);
        double y = 0;

        for (int r = 0; r < rows.Count; r++)
        {
            double rowHeight = 0;
            foreach (var (child, span) in rows[r])
            {
                double itemW = colWidth * span + Gap * Math.Max(0, span - 1);
                child.Measure(new Size(itemW, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }

            double x = 0;
            foreach (var (child, span) in rows[r])
            {
                double itemW = colWidth * span + Gap * Math.Max(0, span - 1);
                child.Arrange(new Rect(x, y, itemW, rowHeight));
                x += itemW + Gap;
            }

            y += rowHeight + Gap;
        }

        return finalSize;
    }
}
