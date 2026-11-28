using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PeripheralBatteryMonitor.Monitoring;

namespace PeripheralBatteryMonitor.Presentation.Overlay;

internal static class OverlayRenderer
{
    public static BitmapSource Render((DeviceKind Kind, string Value, bool Waiting)[] items, uint dpi)
    {
        const double iconSize = 16;
        const double iconGap = 5;
        const double itemGap = 13;
        const double horizontalPadding = 10;
        const double verticalPadding = 5;
        double scale = dpi / 96.0;
        var typeface = new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var labels = items.Select(item => new FormattedText(item.Value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            typeface, 13, Brushes.WhiteSmoke, scale)).ToArray();

        double bodyWidth = labels.Sum(label => iconSize + iconGap + label.WidthIncludingTrailingWhitespace);
        double bodyHeight = Math.Max(iconSize, labels.Max(label => label.Height));
        int pixelWidth = (int)Math.Ceiling((horizontalPadding * 2 + bodyWidth + itemGap * (items.Length - 1)) * scale);
        int pixelHeight = (int)Math.Ceiling((verticalPadding * 2 + bodyHeight) * scale);
        double width = pixelWidth / scale;
        double height = pixelHeight / scale;
        double borderInset = 0.5 / scale;

        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            var background = new SolidColorBrush(Color.FromArgb(245, 26, 36, 44));
            var border = new Pen(new SolidColorBrush(Color.FromRgb(66, 78, 88)), 1 / scale);
            drawing.DrawRoundedRectangle(background, border,
                new Rect(borderInset, borderInset, width - borderInset * 2, height - borderInset * 2), 5, 5);

            var iconPen = new Pen(Brushes.WhiteSmoke, 1.2)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            double x = horizontalPadding;
            for (int index = 0; index < items.Length; index++)
            {
                var item = items[index];
                var label = labels[index];
                var icon = CreateIcon(item.Kind);
                if (item.Waiting)
                    drawing.PushOpacity(0.72);

                drawing.PushTransform(new TranslateTransform(x, (height - iconSize) / 2));
                drawing.DrawGeometry(null, iconPen, icon);
                drawing.Pop();

                double textX = x + iconSize + iconGap;
                drawing.DrawText(label, new Point(textX, (height - label.Height) / 2));

                if (item.Waiting)
                    drawing.Pop();
                x = textX + label.WidthIncludingTrailingWhitespace + itemGap;
            }
        }

        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static Geometry CreateIcon(DeviceKind kind)
    {
        string geometry = kind switch
        {
            DeviceKind.Headset => "M2 8 A6 6 0 0 1 14 8 M2 8 H5 V14 H3 A1 1 0 0 1 2 13 Z M14 8 H11 V14 H13 A1 1 0 0 0 14 13 Z",
            DeviceKind.Mouse => "M8 1 C4 1 3 3 3 6 V10 C3 13 5 15 8 15 C11 15 13 13 13 10 V6 C13 3 12 1 8 1 Z M8 2 V6",
            DeviceKind.Gamepad => "M5 4 H11 C14 4 15 7 15 10 C15 13 12 13 10 10 H6 C4 13 1 13 1 10 C1 7 2 4 5 4 Z M4 7 H7 M5.5 5.5 V8.5 M11 7 H11.2 M13 8.5 H13.2",
            _ => "M1 4 H13 V12 H1 Z M13 7 H15 V9 H13"
        };
        return Geometry.Parse(geometry);
    }
}
