using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace G7Pro;

internal static class DialogTaskbar
{
    // ShowInTaskbar creates a button. Explorer still combines buttons with the same AppUserModelID.
    internal static void Separate(Window window, string purpose)
    {
        var handle = new WindowInteropHelper(window).Handle;
        HwndSource.FromHwnd(handle).AddHook(OnWindowMessage);
        SetGroup(handle, "OpenBot.Pad2Wheel.Dialog." + purpose);
    }

    private static nint OnWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        // Release the window's shell properties only on actual destruction. Closing can be cancelled.
        if (message == 0x0002 /* WM_DESTROY */) SetGroup(hwnd, null);
        return 0;
    }

    private static unsafe void SetGroup(nint hwnd, string id)
    {
        if (SHGetPropertyStoreForWindow(hwnd, typeof(IPropertyStore).GUID, out var store) < 0) return;
        try
        {
            // Transient dialogs cannot be launched separately from a pinned shortcut.
            var preventPinning = id == null ? default : new PropVariant(VarEnum.VT_BOOL, -1);
            store.SetValue(new PropertyKey(9), preventPinning);
            fixed (char* text = id)
            {
                var appId = id == null ? default : new PropVariant(VarEnum.VT_LPWSTR, (nint)text);
                store.SetValue(new PropertyKey(5), appId);
            }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(uint id)
    {
        public readonly Guid Format = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
        public readonly uint Id = id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private readonly struct PropVariant(VarEnum type, nint value)
    {
        [FieldOffset(0)] public readonly ushort Type = (ushort)type;
        [FieldOffset(8)] public readonly nint Value = value;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(in PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(in PropertyKey key, in PropVariant value);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(nint hwnd, in Guid iid, out IPropertyStore store);
}
