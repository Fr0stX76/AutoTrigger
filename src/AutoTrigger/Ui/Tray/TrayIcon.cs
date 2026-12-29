using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using AutoTrigger.Core.Logging;
using AutoTrigger.Core.Model;
using AutoTrigger.Core.Text;

namespace AutoTrigger.Ui
{
    internal enum TaskbarEdge
    {
        Bottom,
        Top,
        Left,
        Right,
    }

    internal sealed class TrayIcon : IDisposable
    {
        private const uint IconId = 1;
        private const int CallbackMessage = NativeUi.WM_APP + 1;
        private const int AppIconResourceId = 32512;

        // Fixed colors: the accent color can be too close to the icon's own purple. The red is darker than the green and
        // carries an exclamation mark where there is room for it, so that the two differ by more than their hue.
        private static readonly Color OpenColor = Color.FromArgb(0x6C, 0xCB, 0x5F);
        private static readonly Color ErrorColor = Color.FromArgb(0xD1, 0x34, 0x38);
        private static readonly Color UpdateColor = Color.FromArgb(0x1E, 0x88, 0xE5);
        private const int ErrorMarkMinSize = 24;

        private readonly HwndSource _window;
        private readonly string _name;
        private readonly uint _taskbarCreated;
        private readonly DispatcherTimer _retry;
        private readonly Dictionary<(bool Paused, TrayBadge Badge), IntPtr> _badged = new Dictionary<(bool Paused, TrayBadge Badge), IntPtr>();
        private IntPtr _normalIcon;
        private IntPtr _pausedIcon;
        private string _update;
        private IReadOnlyList<KeyValuePair<Guid, string>> _open = Array.Empty<KeyValuePair<Guid, string>>();
        private IReadOnlyList<KeyValuePair<Guid, string>> _errors = Array.Empty<KeyValuePair<Guid, string>>();
        private int _iconSize;
        private bool _added;
        private bool _paused;
        private int _retries;

        public TrayIcon(string version)
        {
            _name = Texts.AppName + " v" + version;
            _window = new HwndSource(new HwndSourceParameters("AutoTrigger tray")
            {
                WindowStyle = 0,
                Width = 0,
                Height = 0,
                PositionX = 0,
                PositionY = 0,
            });
            _window.AddHook(WndProc);
            // Sent when Explorer restarts; the icon has to be added again.
            _taskbarCreated = NativeUi.RegisterWindowMessage("TaskbarCreated");
            _retry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _retry.Tick += (s, e) => RetryAdd();
            LoadIcons();
            Add();
        }

        public event Action OpenRequested;

        public event Action<NativeUi.POINT> MenuRequested;

        public event Action ThemeChanged;

        public event Action DisplaysChanged;

        public bool Paused
        {
            get => _paused;
            set
            {
                if (_paused == value)
                    return;
                _paused = value;
                Update();
            }
        }

        public string UpdateVersion
        {
            get => _update;
            set
            {
                if (_update == value)
                    return;
                _update = value;
                Update();
            }
        }

        // The applications open now that are shown as running, by id and name, the most recent first.
        public void ShowOpen(IReadOnlyList<KeyValuePair<Guid, string>> apps)
        {
            if (_open.SequenceEqual(apps))
                return;
            _open = apps;
            Update();
        }

        // The sources of the error lines of the Status page, by id and name, the most recent first; none: no red dot.
        public void ShowErrors(IReadOnlyList<KeyValuePair<Guid, string>> sources)
        {
            if (_errors.SequenceEqual(sources))
                return;
            _errors = sources;
            Update();
        }

        public bool TryGetIconRect(out NativeUi.RECT rect)
        {
            var id = new NativeUi.NOTIFYICONIDENTIFIER
            {
                cbSize = (uint)Marshal.SizeOf<NativeUi.NOTIFYICONIDENTIFIER>(),
                hWnd = _window.Handle,
                uID = IconId,
            };
            return NativeUi.Shell_NotifyIconGetRect(ref id, out rect) == 0 && rect.Width > 0 && rect.Height > 0;
        }

        public void ReturnFocus()
        {
            if (!_added)
                return;
            NativeUi.NOTIFYICONDATAW data = NewData(0);
            NativeUi.Shell_NotifyIcon(NativeUi.NIM_SETFOCUS, ref data);
        }

        public static TaskbarEdge GetTaskbarEdge()
        {
            var data = new NativeUi.APPBARDATA { cbSize = (uint)Marshal.SizeOf<NativeUi.APPBARDATA>() };
            if (NativeUi.SHAppBarMessage(NativeUi.ABM_GETTASKBARPOS, ref data) == UIntPtr.Zero)
                return TaskbarEdge.Bottom;
            switch (data.uEdge)
            {
                case NativeUi.ABE_TOP: return TaskbarEdge.Top;
                case NativeUi.ABE_LEFT: return TaskbarEdge.Left;
                case NativeUi.ABE_RIGHT: return TaskbarEdge.Right;
                default: return TaskbarEdge.Bottom;
            }
        }

        private NativeUi.NOTIFYICONDATAW NewData(uint flags)
        {
            return new NativeUi.NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<NativeUi.NOTIFYICONDATAW>(),
                hWnd = _window.Handle,
                uID = IconId,
                uFlags = flags,
                uCallbackMessage = CallbackMessage,
                hIcon = CurrentIcon(),
                szTip = ToolTip(),
                szInfo = string.Empty,
                szInfoTitle = string.Empty,
            };
        }

        // Each icon with a dot is drawn the first time it shows, and kept until the size of the tray icons changes.
        private IntPtr CurrentIcon()
        {
            IntPtr plain = _paused ? _pausedIcon : _normalIcon;
            TrayBadge badge = TrayStatus.BadgeFor(_errors.Count > 0, _paused, _open.Count, _update != null);
            if (badge == TrayBadge.None || plain == IntPtr.Zero)
                return plain;
            if (!_badged.TryGetValue((_paused, badge), out IntPtr icon))
            {
                icon = Badged(plain, badge);
                _badged[(_paused, badge)] = icon;
            }
            return icon;
        }

        private static IntPtr Badged(IntPtr plain, TrayBadge badge)
        {
            try
            {
                Color color = badge == TrayBadge.Error ? ErrorColor : badge == TrayBadge.Open ? OpenColor : UpdateColor;
                return MakeBadged(plain, color, badge == TrayBadge.Error);
            }
            catch (Exception ex)
            {
                // The dot is cosmetic (GDI+ drawing); the tooltip still tells what it would have shown.
                Log.Detailed("Tray icon dot not available: " + ex.Message);
                return plain;
            }
        }

        private string ToolTip()
        {
            string head = _paused ? Texts.Paused(_name) : _name;
            List<string> lines = TrayStatus.Lines(_errors, _open, _paused, Texts.AppError, Texts.AppRunning);
            return TrayStatus.ToolTip(head, _update == null ? null : Texts.UpdateAvailable(_update), lines, Texts.OtherApplications);
        }

        private void Add()
        {
            NativeUi.NOTIFYICONDATAW data = NewData(NativeUi.NIF_MESSAGE | NativeUi.NIF_ICON | NativeUi.NIF_TIP | NativeUi.NIF_SHOWTIP);
            NativeUi.Shell_NotifyIcon(NativeUi.NIM_DELETE, ref data);
            _added = NativeUi.Shell_NotifyIcon(NativeUi.NIM_ADD, ref data);
            if (_added)
            {
                data.uTimeoutOrVersion = NativeUi.NOTIFYICON_VERSION_4;
                NativeUi.Shell_NotifyIcon(NativeUi.NIM_SETVERSION, ref data);
                _retry.Stop();
            }
            else if (!_retry.IsEnabled)
            {
                _retries = 0;
                _retry.Start();
            }
        }

        private void RetryAdd()
        {
            if (_added || ++_retries > 60)
            {
                _retry.Stop();
                if (!_added)
                    Log.Error("The tray icon could not be added");
                return;
            }
            Add();
        }

        private void Update()
        {
            if (!_added)
                return;
            NativeUi.NOTIFYICONDATAW data = NewData(NativeUi.NIF_ICON | NativeUi.NIF_TIP | NativeUi.NIF_SHOWTIP);
            NativeUi.Shell_NotifyIcon(NativeUi.NIM_MODIFY, ref data);
        }

        // The size follows the DPI of the monitor that holds the taskbar, which can change while AutoTrigger runs. The
        // monitor has its new DPI when Windows announces the change; the taskbar window gets it only once Explorer has
        // handled the announcement, which can be after AutoTrigger reads it.
        private static int TrayIconSize()
        {
            IntPtr taskbar = NativeUi.FindWindow("Shell_TrayWnd", null);
            IntPtr monitor = taskbar != IntPtr.Zero
                ? NativeUi.MonitorFromWindow(taskbar, NativeUi.MONITOR_DEFAULTTOPRIMARY)
                : NativeUi.MonitorFromPoint(new NativeUi.POINT(), NativeUi.MONITOR_DEFAULTTOPRIMARY);
            int result = NativeUi.GetDpiForMonitor(monitor, NativeUi.MDT_EFFECTIVE_DPI, out uint dpi, out _);
            if (result != 0)
            {
                Log.Detailed($"Tray icon size: DPI of the taskbar's monitor not read (0x{result:X8}), system size used");
                return Math.Max(16, NativeUi.GetSystemMetrics(NativeUi.SM_CXSMICON));
            }
            return Math.Max(16, NativeUi.GetSystemMetricsForDpi(NativeUi.SM_CXSMICON, dpi));
        }

        private void RefreshIconSize()
        {
            if (TrayIconSize() == _iconSize)
                return;
            LoadIcons();
            Update();
        }

        private void LoadIcons()
        {
            FreeIcons();
            _iconSize = TrayIconSize();
            Log.Detailed($"Tray icon drawn at {_iconSize} px");
            IntPtr module = NativeUi.GetModuleHandle(null);
            if (NativeUi.LoadIconWithScaleDown(module, new IntPtr(AppIconResourceId), _iconSize, _iconSize, out _normalIcon) != 0)
            {
                _normalIcon = IntPtr.Zero;
                Log.Warning("The tray icon image could not be loaded");
                return;
            }
            try
            {
                _pausedIcon = MakeGreyed(_normalIcon);
            }
            catch (Exception ex)
            {
                // The greyed icon is cosmetic; the normal icon is used if it cannot be drawn.
                Log.Detailed("Greyed tray icon not available: " + ex.Message);
                _pausedIcon = IntPtr.Zero;
            }
            if (_pausedIcon == IntPtr.Zero)
                _pausedIcon = _normalIcon;
        }

        // A dot at the bottom right, cut out from the icon by a thin transparent ring, like the badges on Windows 11
        // taskbar buttons. The dot and its "!" are drawn pixel by pixel from the same whole pixels, so that the "!" is
        // centered.
        private static IntPtr MakeBadged(IntPtr icon, Color color, bool exclamation)
        {
            using (Icon source = Icon.FromHandle(icon))
            using (Bitmap bitmap = source.ToBitmap())
            {
                int size = Math.Min(bitmap.Width, bitmap.Height);
                int diameter = Math.Max(8, size / 2);
                int dotLeft = bitmap.Width - diameter;
                int dotTop = bitmap.Height - diameter;
                float radius = diameter / 2f;
                float cutout = radius + Math.Max(1f, size / 16f);
                float centerX = dotLeft + radius;
                float centerY = dotTop + radius;
                for (int y = 0; y < bitmap.Height; y++)
                {
                    for (int x = 0; x < bitmap.Width; x++)
                    {
                        double distance = Math.Sqrt(Math.Pow(x + 0.5 - centerX, 2) + Math.Pow(y + 0.5 - centerY, 2));
                        double fill = Math.Max(0, Math.Min(1, radius - distance + 0.5));
                        double keep = Math.Max(0, Math.Min(1, distance - cutout + 0.5));
                        if (fill > 0)
                        {
                            bitmap.SetPixel(x, y, Color.FromArgb((int)Math.Round(255 * fill), color));
                        }
                        else if (keep < 1)
                        {
                            Color c = bitmap.GetPixel(x, y);
                            bitmap.SetPixel(x, y, Color.FromArgb((int)(c.A * keep), c.R, c.G, c.B));
                        }
                    }
                }
                if (exclamation && size >= ErrorMarkMinSize)
                {
                    ErrorMark mark = ErrorMark.For(diameter);
                    FillWhite(bitmap, dotLeft + mark.Left, dotTop + mark.Top, mark.Width, mark.Bar);
                    FillWhite(bitmap, dotLeft + mark.Left, dotTop + mark.DotTop, mark.Width, mark.Width);
                }
                return bitmap.GetHicon();
            }
        }

        private static void FillWhite(Bitmap bitmap, int left, int top, int width, int height)
        {
            for (int y = top; y < top + height; y++)
            {
                for (int x = left; x < left + width; x++)
                    bitmap.SetPixel(x, y, Color.White);
            }
        }

        private void FreeBadges()
        {
            foreach (IntPtr icon in _badged.Values)
            {
                if (icon != _normalIcon && icon != _pausedIcon)
                    NativeUi.DestroyIcon(icon);
            }
            _badged.Clear();
        }

        private static IntPtr MakeGreyed(IntPtr icon)
        {
            using (Icon source = Icon.FromHandle(icon))
            using (Bitmap bitmap = source.ToBitmap())
            {
                for (int y = 0; y < bitmap.Height; y++)
                {
                    for (int x = 0; x < bitmap.Width; x++)
                    {
                        Color c = bitmap.GetPixel(x, y);
                        int grey = (int)(c.R * 0.3 + c.G * 0.59 + c.B * 0.11);
                        if (grey < 200)
                            grey += (255 - grey) * 15 / 100;
                        bitmap.SetPixel(x, y, Color.FromArgb(c.A, grey, grey, grey));
                    }
                }
                return bitmap.GetHicon();
            }
        }

        private void FreeIcons()
        {
            FreeBadges();
            if (_pausedIcon != IntPtr.Zero && _pausedIcon != _normalIcon)
                NativeUi.DestroyIcon(_pausedIcon);
            if (_normalIcon != IntPtr.Zero)
                NativeUi.DestroyIcon(_normalIcon);
            _pausedIcon = IntPtr.Zero;
            _normalIcon = IntPtr.Zero;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            try
            {
                if (msg == CallbackMessage)
                {
                    int evt = (int)((long)lParam & 0xFFFF);
                    switch (evt)
                    {
                        case NativeUi.WM_CONTEXTMENU:
                            long anchor = (long)wParam;
                            MenuRequested?.Invoke(new NativeUi.POINT { X = (short)(anchor & 0xFFFF), Y = (short)((anchor >> 16) & 0xFFFF) });
                            break;
                        case NativeUi.WM_LBUTTONDBLCLK:
                        case NativeUi.NIN_KEYSELECT:
                            OpenRequested?.Invoke();
                            break;
                    }
                    handled = true;
                }
                else if (msg == (int)_taskbarCreated && _taskbarCreated != 0)
                {
                    LoadIcons();
                    _added = false;
                    Add();
                }
                else if (msg == NativeUi.WM_SETTINGCHANGE)
                {
                    string area = lParam != IntPtr.Zero ? Marshal.PtrToStringUni(lParam) : null;
                    if (area == "ImmersiveColorSet")
                        ThemeChanged?.Invoke();
                    RefreshIconSize();
                }
                else if (msg == NativeUi.WM_DWMCOLORIZATIONCOLORCHANGED || msg == NativeUi.WM_THEMECHANGED)
                {
                    ThemeChanged?.Invoke();
                }
                else if (msg == NativeUi.WM_DISPLAYCHANGE)
                {
                    RefreshIconSize();
                    DisplaysChanged?.Invoke();
                }
                else if (msg == NativeUi.WM_DPICHANGED)
                {
                    RefreshIconSize();
                }
                // After sleep, monitors can come back in other modes; read them again.
                else if (msg == NativeUi.WM_POWERBROADCAST && (long)wParam == NativeUi.PBT_APMRESUMEAUTOMATIC)
                {
                    Log.Info("Resumed from sleep");
                    DisplaysChanged?.Invoke();
                }
            }
            catch (Exception ex)
            {
                // Exceptions must not escape a window procedure.
                Log.Error("Tray message handling failed", ex);
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            _retry.Stop();
            if (_added)
            {
                NativeUi.NOTIFYICONDATAW data = NewData(0);
                NativeUi.Shell_NotifyIcon(NativeUi.NIM_DELETE, ref data);
                _added = false;
            }
            FreeIcons();
            _window.RemoveHook(WndProc);
            _window.Dispose();
        }
    }
}
