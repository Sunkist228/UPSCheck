using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace UpsCheck
{
    // A replacement may get the same Windows path and no USB serial between two scans.
    internal sealed class Notifications : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct Filter
        {
            public int Size, Type, Reserved;
            public Guid Class;
            public char Name;
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr RegisterDeviceNotification(IntPtr window,ref Filter filter,int flags);
        [DllImport("user32.dll")] static extern bool UnregisterDeviceNotification(IntPtr handle);
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        readonly HwndSource source;
        readonly IntPtr token;
        readonly Action<string> removal;
        readonly Action refresh;
        public Notifications(Window window, Action<string> removed, Action scan)
        {
            removal=removed;
            refresh=scan;
            var hwnd = new WindowInteropHelper(window).Handle;
            source=HwndSource.FromHwnd(hwnd);
            source.AddHook(Watch);
            Filter filter = new Filter { Type=5, Size=Marshal.SizeOf(typeof(Filter)) };
            HidD_GetHidGuid(out filter.Class);
            token=RegisterDeviceNotification(hwnd,ref filter,0);
        }
        IntPtr Watch(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled)
        {
            if (message==0x219 && lp!=IntPtr.Zero && (wp.ToInt64()==0x8004 || wp.ToInt64()==0x8000) &&
                Marshal.ReadInt32(lp,4)==5 && Marshal.ReadInt32(lp)>=30)
            {
                string path=Marshal.PtrToStringUni(IntPtr.Add(lp,28));
                if (wp.ToInt64()==0x8004) removal(path);
                refresh();
            }
            return IntPtr.Zero;
        }
        public void Dispose()
        {
            if (token!=IntPtr.Zero) UnregisterDeviceNotification(token);
            source.RemoveHook(Watch);
        }
    }
}
