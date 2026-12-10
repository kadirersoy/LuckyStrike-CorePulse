using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CorePulse.App;

public class NativeTrayIcon : IDisposable
{
    private const int WM_USER = 0x0400;
    public const int WM_TRAYICON = WM_USER + 101;
    private const int NIM_ADD = 0x00000000;
    private const int NIM_MODIFY = 0x00000001;
    private const int NIM_DELETE = 0x00000002;
    private const int NIF_MESSAGE = 0x00000001;
    private const int NIF_ICON = 0x00000002;
    private const int NIF_TIP = 0x00000004;

    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_LBUTTONDBLCLK = 0x0203;
    public const int WM_RBUTTONUP = 0x0205;
    public static readonly uint WM_TASKBARCREATED = RegisterWindowMessage("TaskbarCreated");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractIconW(IntPtr hInst, string lpszExeFileName, int nIconIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint cPlanes, uint cBitsPerPel, IntPtr lpvBits);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    private const int IDI_APPLICATION = 32512;

    // 5x7 crisp pixel glyphs (MSB left: bit 4..bit 0)
    private static readonly byte[][] Font5x7 =
    {
        new byte[] { 0b01110, 0b10001, 0b10011, 0b10101, 0b11001, 0b10001, 0b01110 }, // 0
        new byte[] { 0b00100, 0b01100, 0b00100, 0b00100, 0b00100, 0b00100, 0b01110 }, // 1
        new byte[] { 0b01110, 0b10001, 0b00001, 0b00110, 0b01000, 0b10000, 0b11111 }, // 2
        new byte[] { 0b11110, 0b00001, 0b00001, 0b01110, 0b00001, 0b00001, 0b11110 }, // 3
        new byte[] { 0b00010, 0b00110, 0b01010, 0b10010, 0b11111, 0b00010, 0b00010 }, // 4
        new byte[] { 0b11111, 0b10000, 0b11110, 0b00001, 0b00001, 0b10001, 0b01110 }, // 5
        new byte[] { 0b00110, 0b01000, 0b10000, 0b11110, 0b10001, 0b10001, 0b01110 }, // 6
        new byte[] { 0b11111, 0b00001, 0b00010, 0b00100, 0b01000, 0b01000, 0b01000 }, // 7
        new byte[] { 0b01110, 0b10001, 0b10001, 0b01110, 0b10001, 0b10001, 0b01110 }, // 8
        new byte[] { 0b01110, 0b10001, 0b10001, 0b01111, 0b00001, 0b00010, 0b01100 }, // 9
    };

    private static readonly byte[][] Font3x5 =
    {
        new byte[] { 0b111, 0b101, 0b101, 0b101, 0b111 }, // 0
        new byte[] { 0b010, 0b110, 0b010, 0b010, 0b111 }, // 1
        new byte[] { 0b111, 0b001, 0b111, 0b100, 0b111 }, // 2
        new byte[] { 0b111, 0b001, 0b111, 0b001, 0b111 }, // 3
        new byte[] { 0b101, 0b101, 0b111, 0b001, 0b001 }, // 4
        new byte[] { 0b111, 0b100, 0b111, 0b001, 0b111 }, // 5
        new byte[] { 0b111, 0b100, 0b111, 0b101, 0b111 }, // 6
        new byte[] { 0b111, 0b001, 0b001, 0b010, 0b010 }, // 7
        new byte[] { 0b111, 0b101, 0b111, 0b101, 0b111 }, // 8
        new byte[] { 0b111, 0b101, 0b111, 0b001, 0b111 }, // 9
    };

    private readonly IntPtr _hwnd;
    private IntPtr _logoIcon;
    private IntPtr _dynamicIcon;
    private IntPtr _activeIcon;
    private bool _isCreated;
    private string _currentTip;
    private int _lastRenderedValue = int.MinValue;
    private uint _lastRenderedColor;

    public bool IsCreated => _isCreated;
    public event Action? LeftClicked;
    public event Action? RightClicked;

    public NativeTrayIcon(IntPtr hwnd, string iconPath, string tip)
    {
        _hwnd = hwnd;
        _currentTip = tip.Length > 127 ? tip[..127] : tip;
        if (File.Exists(iconPath))
        {
            _logoIcon = LoadImage(IntPtr.Zero, iconPath, 1 /*IMAGE_ICON*/, 16, 16, 0x00000010 /*LR_LOADFROMFILE*/);
        }

        if (_logoIcon == IntPtr.Zero)
        {
            try
            {
                var exePath = Environment.ProcessPath ?? "";
                if (!string.IsNullOrEmpty(exePath))
                {
                    _logoIcon = ExtractIconW(IntPtr.Zero, exePath, 0);
                }
            }
            catch { }
        }

        if (_logoIcon == IntPtr.Zero)
        {
            _logoIcon = LoadIcon(IntPtr.Zero, (IntPtr)IDI_APPLICATION);
        }

        _activeIcon = _logoIcon;
        AddIconInternal();
    }

    private bool AddIconInternal()
    {
        var nid = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1001,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _activeIcon != IntPtr.Zero ? _activeIcon : _logoIcon,
            szTip = _currentTip
        };

        _isCreated = Shell_NotifyIcon(NIM_ADD, ref nid);
        return _isCreated;
    }

    public bool Recreate()
    {
        return AddIconInternal();
    }

    public void SetLogoMode()
    {
        _lastRenderedValue = int.MinValue;
        _lastRenderedColor = 0;

        if (_activeIcon == _logoIcon)
            return;

        _activeIcon = _logoIcon;
        ApplyCurrentIcon();
        DestroyDynamicIcon();
    }

    public void UpdateDynamicNumberIcon(int? value, bool isPercent = false)
    {
        int displayVal = value.HasValue
            ? (isPercent ? Math.Clamp(value.Value, 0, 99) : Math.Clamp(value.Value, 0, 199))
            : -1;
        uint fgColor;
        if (!value.HasValue)
        {
            fgColor = 0xFF94A3B8u;
        }
        else if (isPercent)
        {
            fgColor = value.Value < 60 ? 0xFF34D399u : (value.Value < 80 ? 0xFF22D3EEu : (value.Value < 92 ? 0xFFF59E0Bu : 0xFFF43F5Eu));
        }
        else
        {
            fgColor = displayVal < 60 ? 0xFF34D399u : (displayVal < 75 ? 0xFF22D3EEu : (displayVal < 85 ? 0xFFF59E0Bu : 0xFFF43F5Eu));
        }

        if (_activeIcon == _dynamicIcon &&
            _dynamicIcon != IntPtr.Zero &&
            _lastRenderedValue == displayVal &&
            _lastRenderedColor == fgColor)
        {
            return;
        }

        IntPtr newIcon = CreateNumberIcon(displayVal, fgColor);
        if (newIcon == IntPtr.Zero)
            return;

        IntPtr oldDyn = _dynamicIcon;
        _dynamicIcon = newIcon;
        _activeIcon = newIcon;
        _lastRenderedValue = displayVal;
        _lastRenderedColor = fgColor;

        ApplyCurrentIcon();

        if (oldDyn != IntPtr.Zero)
        {
            DestroyIcon(oldDyn);
        }
    }

    private void ApplyCurrentIcon()
    {
        if (!_isCreated || _activeIcon == IntPtr.Zero) return;
        var nid = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1001,
            uFlags = NIF_ICON,
            hIcon = _activeIcon
        };
        Shell_NotifyIcon(NIM_MODIFY, ref nid);
    }

    private static IntPtr CreateNumberIcon(int value, uint fgColor)
    {
        const int size = 16;
        uint[] pixels = new uint[size * size];

        const uint bgColor = 0xFF0F172A;
        const uint borderColor = 0xFF334155;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                bool corner = (x == 0 || x == size - 1) && (y == 0 || y == size - 1);
                if (corner)
                {
                    pixels[y * size + x] = 0x00000000;
                }
                else if (x == 0 || x == size - 1 || y == 0 || y == size - 1)
                {
                    pixels[y * size + x] = borderColor;
                }
                else
                {
                    pixels[y * size + x] = bgColor;
                }
            }
        }

        if (value < 0)
        {
            for (int x = 3; x <= 6; x++) pixels[8 * size + x] = fgColor;
            for (int x = 9; x <= 12; x++) pixels[8 * size + x] = fgColor;
        }
        else if (value < 10)
        {
            DrawGlyph5x7(pixels, size, Font5x7[value], 5, 4, fgColor);
        }
        else if (value < 100)
        {
            DrawGlyph5x7(pixels, size, Font5x7[value / 10], 2, 4, fgColor);
            DrawGlyph5x7(pixels, size, Font5x7[value % 10], 9, 4, fgColor);
        }
        else
        {
            int hundreds = Math.Min(9, value / 100);
            int tens = (value / 10) % 10;
            int ones = value % 10;
            DrawGlyph3x5(pixels, size, Font3x5[hundreds], 2, 5, fgColor);
            DrawGlyph3x5(pixels, size, Font3x5[tens], 6, 5, fgColor);
            DrawGlyph3x5(pixels, size, Font3x5[ones], 10, 5, fgColor);
        }

        IntPtr hdc = GetDC(IntPtr.Zero);
        IntPtr hColorBmp = IntPtr.Zero;
        IntPtr hMaskBmp = IntPtr.Zero;
        try
        {
            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = size,
                biHeight = -size, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0 // BI_RGB
            };

            hColorBmp = CreateDIBSection(hdc, ref bmi, 0, out IntPtr bitsPtr, IntPtr.Zero, 0);
            if (hColorBmp == IntPtr.Zero || bitsPtr == IntPtr.Zero)
                return IntPtr.Zero;

            int[] signedPixels = new int[pixels.Length];
            Buffer.BlockCopy(pixels, 0, signedPixels, 0, pixels.Length * 4);
            Marshal.Copy(signedPixels, 0, bitsPtr, signedPixels.Length);

            byte[] maskBytes = new byte[size * 4]; // 1bpp padded to 32-bit stride
            IntPtr maskPtr = Marshal.AllocHGlobal(maskBytes.Length);
            try
            {
                Marshal.Copy(maskBytes, 0, maskPtr, maskBytes.Length);
                hMaskBmp = CreateBitmap(size, size, 1, 1, maskPtr);
            }
            finally
            {
                Marshal.FreeHGlobal(maskPtr);
            }

            if (hMaskBmp == IntPtr.Zero)
                return IntPtr.Zero;

            var ii = new ICONINFO
            {
                fIcon = true,
                hbmColor = hColorBmp,
                hbmMask = hMaskBmp
            };
            return CreateIconIndirect(ref ii);
        }
        catch
        {
            return IntPtr.Zero;
        }
        finally
        {
            if (hColorBmp != IntPtr.Zero) DeleteObject(hColorBmp);
            if (hMaskBmp != IntPtr.Zero) DeleteObject(hMaskBmp);
            if (hdc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdc);
        }
    }

    private static void DrawGlyph5x7(uint[] pixels, int stride, byte[] glyph, int startX, int startY, uint color)
    {
        for (int row = 0; row < 7; row++)
        {
            byte bits = glyph[row];
            for (int col = 0; col < 5; col++)
            {
                if ((bits & (1 << (4 - col))) != 0)
                {
                    int x = startX + col;
                    int y = startY + row;
                    if (x >= 0 && x < stride && y >= 0 && y < stride)
                        pixels[y * stride + x] = color;
                }
            }
        }
    }

    private static void DrawGlyph3x5(uint[] pixels, int stride, byte[] glyph, int startX, int startY, uint color)
    {
        for (int row = 0; row < 5; row++)
        {
            byte bits = glyph[row];
            for (int col = 0; col < 3; col++)
            {
                if ((bits & (1 << (2 - col))) != 0)
                {
                    int x = startX + col;
                    int y = startY + row;
                    if (x >= 0 && x < stride && y >= 0 && y < stride)
                        pixels[y * stride + x] = color;
                }
            }
        }
    }

    public void UpdateTooltip(string tip)
    {
        _currentTip = tip.Length > 127 ? tip[..127] : tip;
        if (!_isCreated) return;

        var nid = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1001,
            uFlags = NIF_TIP,
            szTip = _currentTip
        };

        Shell_NotifyIcon(NIM_MODIFY, ref nid);
    }

    public void HandleMessage(int msg, IntPtr lParam)
    {
        if (msg == WM_TRAYICON)
        {
            int l = lParam.ToInt32();
            if (l == WM_LBUTTONUP || l == WM_LBUTTONDBLCLK)
            {
                LeftClicked?.Invoke();
            }
            else if (l == WM_RBUTTONUP)
            {
                RightClicked?.Invoke();
            }
        }
    }

    private void DestroyDynamicIcon()
    {
        if (_dynamicIcon != IntPtr.Zero)
        {
            DestroyIcon(_dynamicIcon);
            _dynamicIcon = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        if (_isCreated)
        {
            var nid = new NOTIFYICONDATA
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = _hwnd,
                uID = 1001
            };
            Shell_NotifyIcon(NIM_DELETE, ref nid);
            _isCreated = false;
        }

        DestroyDynamicIcon();
        if (_logoIcon != IntPtr.Zero)
        {
            DestroyIcon(_logoIcon);
            _logoIcon = IntPtr.Zero;
        }
        _activeIcon = IntPtr.Zero;
    }
}
