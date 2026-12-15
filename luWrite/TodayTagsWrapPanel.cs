using System;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Yumant
{
    /// <summary>
    /// Places each tag at its natural width and wraps whole tags to the next row.
    /// Compatible with Windows 8.1 WinRT and C# 5.
    /// </summary>
    public sealed class TodayTagsWrapPanel : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            double availableWidth = availableSize.Width;
            if (Double.IsNaN(availableWidth) || Double.IsInfinity(availableWidth))
                availableWidth = 4096.0;
            if (availableWidth < 0.0)
                availableWidth = 0.0;

            double x = 0.0;
            double y = 0.0;
            double rowHeight = 0.0;
            double measuredWidth = 0.0;

            foreach (UIElement child in Children)
            {
                child.Measure(new Size(availableWidth, Double.PositiveInfinity));
                Size desired = child.DesiredSize;
                double childWidth = Math.Min(desired.Width, availableWidth);

                if (x > 0.0 && x + childWidth > availableWidth)
                {
                    y += rowHeight;
                    x = 0.0;
                    rowHeight = 0.0;
                }

                x += childWidth;
                rowHeight = Math.Max(rowHeight, desired.Height);
                measuredWidth = Math.Max(measuredWidth, x);
            }

            return new Size(Math.Min(availableWidth, measuredWidth), y + rowHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double availableWidth = finalSize.Width;
            if (Double.IsNaN(availableWidth) || Double.IsInfinity(availableWidth))
                availableWidth = 4096.0;
            if (availableWidth < 0.0)
                availableWidth = 0.0;

            double x = 0.0;
            double y = 0.0;
            double rowHeight = 0.0;

            foreach (UIElement child in Children)
            {
                Size desired = child.DesiredSize;
                double childWidth = Math.Min(desired.Width, availableWidth);
                double childHeight = desired.Height;

                if (x > 0.0 && x + childWidth > availableWidth)
                {
                    y += rowHeight;
                    x = 0.0;
                    rowHeight = 0.0;
                }

                child.Arrange(new Rect(x, y, childWidth, childHeight));
                x += childWidth;
                rowHeight = Math.Max(rowHeight, childHeight);
            }

            return finalSize;
        }
    }
}
