using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using AutoTrigger.Core.Engine;
using AutoTrigger.Core.Logging;

namespace AutoTrigger.Core.Platform
{
    public sealed class WindowsWindowFocus : IWindowFocus
    {
        private const int LeftAlt = 0xA4;
        // Windows assigns nothing to this key, so no program reacts to it.
        private const int UnassignedKey = 0xE8;
        private const int KeyGapMs = 20;
        private const int FrontWaitMs = 500;
        private const int FrontPollMs = 10;
        // Longer than the round trip at its slowest: two tries for the invisible window, then the wait for the program.
        private const int RoundTripLimitMs = 2000;
        // A class built into Windows, so the invisible window needs no class of its own.
        private const string HelperClass = "Static";

        // The largest window, as a game or a program can keep small helper windows next to its main one.
        public IntPtr MainWindow(int pid)
        {
            IntPtr best = IntPtr.Zero;
            long bestArea = 0;
            WindowsProcessSystem.TopWindows((hwnd, owner, isVisible) =>
            {
                if (owner != pid || !isVisible || WindowsProcessSystem.IsCloakedByApp(hwnd)
                    || !NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT rect))
                    return;
                long area = (long)Math.Max(0, rect.Right - rect.Left) * Math.Max(0, rect.Bottom - rect.Top);
                if (area > bestArea)
                {
                    best = hwnd;
                    bestArea = area;
                }
            });
            return best;
        }

        public bool IsInFront(IntPtr window) => NativeMethods.GetForegroundWindow() == window;

        public int FrontProcess()
        {
            IntPtr front = NativeMethods.GetForegroundWindow();
            if (front == IntPtr.Zero)
                return 0;
            _ = NativeMethods.GetWindowThreadProcessId(front, out int pid);
            return pid;
        }

        public bool IsMinimized(IntPtr window) => NativeMethods.IsIconic(window);

        public bool BringToFront(IntPtr window, bool withAlt)
        {
            if (NativeMethods.IsIconic(window))
                _ = NativeMethods.ShowWindow(window, NativeMethods.SW_RESTORE);
            int key = withAlt ? LeftAlt : UnassignedKey;
            bool down = WindowsKeyboard.Send(key, false);
            // The key reaches Windows a moment after it is sent; the change is asked for once it has.
            Thread.Sleep(KeyGapMs);
            bool accepted = NativeMethods.SetForegroundWindow(window);
            if (down)
                WindowsKeyboard.Send(key, true);
            return accepted;
        }

        public int Notifications => ForegroundWatcher.Notifications;

        // A window needs a thread that handles its messages, so the round trip runs on a thread of its own.
        public bool RoundTrip(IntPtr window)
        {
            bool back = false;
            var thread = new Thread(() =>
            {
                try
                {
                    back = RoundTripOnThread(window);
                }
                catch (Exception ex)
                {
                    // An exception that escapes a thread of its own would close AutoTrigger.
                    Log.Error("The round trip failed", ex);
                }
            })
            {
                IsBackground = true,
                Name = "Focus round trip",
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (thread.Join(RoundTripLimitMs))
                return back;
            Log.Detailed($"Round trip: still running after {RoundTripLimitMs} ms");
            return false;
        }

        private bool RoundTripOnThread(IntPtr window)
        {
            // Fully transparent, without a taskbar button, and clicks go through it.
            IntPtr helper = NativeMethods.CreateWindowEx(
                NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW,
                HelperClass, string.Empty, NativeMethods.WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (helper == IntPtr.Zero)
            {
                Log.Detailed($"Round trip: the invisible window could not be created (error {Marshal.GetLastWin32Error()})");
                return false;
            }
            try
            {
                _ = NativeMethods.SetLayeredWindowAttributes(helper, 0, 0, NativeMethods.LWA_ALPHA);
                _ = NativeMethods.ShowWindow(helper, NativeMethods.SW_SHOWNOACTIVATE);
                if (!(BringToFront(helper, false) && WaitFront(helper)) && !(BringToFront(helper, true) && WaitFront(helper)))
                {
                    Log.Detailed("Round trip: Windows did not give the front to the invisible window");
                    return false;
                }
                // AutoTrigger is now the program in front, and Windows lets that program give the front to another window.
                _ = NativeMethods.SetForegroundWindow(window);
                if (WaitFront(window))
                    return true;
                Log.Detailed("Round trip: Windows did not give the front back to the program");
                return false;
            }
            finally
            {
                // Destroyed in every case, so the invisible window never keeps the keyboard.
                _ = NativeMethods.DestroyWindow(helper);
            }
        }

        // Handles the invisible window's messages while waiting, so Windows can activate it.
        private static bool WaitFront(IntPtr window)
        {
            var waited = Stopwatch.StartNew();
            while (true)
            {
                while (NativeMethods.PeekMessage(out NativeMethods.MSG message, IntPtr.Zero, 0, 0, NativeMethods.PM_REMOVE))
                {
                    _ = NativeMethods.TranslateMessage(ref message);
                    _ = NativeMethods.DispatchMessage(ref message);
                }
                if (NativeMethods.GetForegroundWindow() == window)
                    return true;
                if (waited.ElapsedMilliseconds >= FrontWaitMs)
                    return false;
                Thread.Sleep(FrontPollMs);
            }
        }
    }
}
