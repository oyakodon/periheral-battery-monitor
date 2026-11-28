using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;
using Point = System.Drawing.Point;

namespace PeripheralBatteryMonitor.Presentation.Overlay;

internal sealed class LayeredOverlay : Forms.NativeWindow, IDisposable
{
    private IntPtr foregroundBeforeMenu;

    public LayeredOverlay()
    {
        const int popup = unchecked((int)0x80000000);
        const int layeredTopmostToolWindowWithoutActivation = 0x08080088;
        CreateHandle(new Forms.CreateParams
        {
            Caption = "周辺機器の残量オーバーレイ",
            Style = popup,
            ExStyle = layeredTopmostToolWindowWithoutActivation,
            Width = 1,
            Height = 1
        });
    }

    public bool Visible => IsWindowVisible(Handle);
    public event Action<Point>? ContextMenuRequested;
    public event Action? OpenRequested;

    public void ActivateForMenu()
    {
        foregroundBeforeMenu = GetForegroundWindow();
        SetForegroundWindow(Handle);
    }

    public void RestoreFocusAfterMenu()
    {
        IntPtr previous = foregroundBeforeMenu;
        foregroundBeforeMenu = IntPtr.Zero;
        if (previous != IntPtr.Zero && previous != Handle && GetForegroundWindow() == Handle)
            SetForegroundWindow(previous);
    }

    protected override void WndProc(ref Forms.Message message)
    {
        const int mouseActivate = 0x0021;
        const int leftButtonUp = 0x0202;
        const int rightButtonUp = 0x0205;
        switch (message.Msg)
        {
            case mouseActivate:
                message.Result = new IntPtr(3); // MA_NOACTIVATE はウィンドウをアクティブにしない。
                return;
            case leftButtonUp:
                OpenRequested?.Invoke();
                return;
            case rightButtonUp:
                ContextMenuRequested?.Invoke(Forms.Cursor.Position);
                return;
        }
        base.WndProc(ref message);
    }

    public bool IsBehind(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindowVisible(window))
            return false;

        const uint previousInZOrder = 3;
        IntPtr previous = Handle;
        for (int i = 0; i < 64; i++)
        {
            previous = GetWindow(previous, previousInZOrder);
            if (previous == IntPtr.Zero)
                break;
            if (previous == window)
                return true;
        }
        return false;
    }

    public void Hide()
    {
        if (Visible)
            ShowWindow(Handle, 0);
    }

    public bool ShowOnTop()
    {
        const uint showWithoutMovingOrActivating = 0x0040 | 0x0010 | 0x0200 | 0x0002 | 0x0001;
        return SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, showWithoutMovingOrActivating) && Visible;
    }

    public void RaiseWithoutShowing()
    {
        const uint reorderOnly = 0x0010 | 0x0200 | 0x0002 | 0x0001 | 0x0400;
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, reorderOnly);
    }

    public bool Present(BitmapSource frame, Rectangle bounds)
    {
        IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
            return false;

        IntPtr bitmap = IntPtr.Zero;
        IntPtr previousBitmap = IntPtr.Zero;
        try
        {
            var header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = frame.PixelWidth,
                Height = -frame.PixelHeight,
                Planes = 1,
                BitCount = 32
            };
            bitmap = CreateDIBSection(dc, ref header, 0, out var pixels, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero || pixels == IntPtr.Zero)
                return false;

            previousBitmap = SelectObject(dc, bitmap);
            if (previousBitmap == IntPtr.Zero || previousBitmap == new IntPtr(-1))
                return false;

            int stride = frame.PixelWidth * 4;
            frame.CopyPixels(Int32Rect.Empty, pixels, stride * frame.PixelHeight, stride);

            var origin = new Coordinates { X = 0, Y = 0 };
            var position = new Coordinates { X = bounds.X, Y = bounds.Y };
            var size = new Coordinates { X = bounds.Width, Y = bounds.Height };
            var blend = new AlphaBlend { ConstantAlpha = 255, AlphaFormat = 1 };
            const uint premultipliedAlpha = 2;
            return UpdateLayeredWindow(Handle, IntPtr.Zero, ref position, ref size, dc,
                ref origin, 0, ref blend, premultipliedAlpha);
        }
        finally
        {
            if (previousBitmap != IntPtr.Zero && previousBitmap != new IntPtr(-1))
                SelectObject(dc, previousBitmap);
            if (bitmap != IntPtr.Zero)
                DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    public void Dispose() => DestroyHandle();

    [StructLayout(LayoutKind.Sequential)]
    private struct Coordinates
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPixelsPerMeter, YPixelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AlphaBlend
    {
        public byte Operation, Flags, ConstantAlpha, AlphaFormat;
    }

    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr destinationDc, ref Coordinates destination,
        ref Coordinates size, IntPtr sourceDc, ref Coordinates source, uint colorKey, ref AlphaBlend blend, uint flags);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint direction);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, uint use, out IntPtr pixels,
        IntPtr section, uint offset);
    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);
}
