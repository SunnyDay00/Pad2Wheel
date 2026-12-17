using System.IO;
using G7Pro.Extensions;

namespace G7Pro;

// Serial and BLE have independent lifetimes and share one calibrated motion source.
internal sealed class MatrixLink : IDisposable
{
    internal readonly MatrixBle Ble = new();
    internal readonly MatrixSerial Usb = new();
    internal string[] UsbCandidates { get; private set; } = [];
    internal bool Found => UsbCandidates.Length != 0 || Ble.Seen.Length != 0;
    internal bool Attached => Usb.Port != null || Ble.ConnectedAddress.HasValue;
    internal bool HasData
    {
        get
        {
            var g = MatrixHub.Sensor;
            lock (g) return Attached && g.Fresh(Environment.TickCount64);
        }
    }
    internal string PathName => Usb.Port != null && Ble.ConnectedAddress.HasValue
        ? MatrixHub.Active == MatrixPath.Usb ? "双路 · 串口主用" : "双路 · 蓝牙主用"
        : Usb.Port ?? "蓝牙";
    internal (bool Connected, bool Ready) State
    {
        get
        {
            var g = MatrixHub.Sensor;
            lock (g) return (Attached, Attached && g.Fresh(Environment.TickCount64) && g.Ready);
        }
    }

    internal string InputStatus
    {
        get
        {
            var g = MatrixHub.Sensor;
            lock (g)
            {
                if (Attached)
                {
                    string path = PathName;
                    if (!g.Fresh(Environment.TickCount64)) return path + " · 等待数据";
                    return path + " · 在线";
                }
                if (Usb.Busy) return "串口连接中";
                if (UsbCandidates.Length > 0)
                    return (UsbCandidates.Length == 1 ? UsbCandidates[0] : "USB") +
                        (Usb.Error == null ? " · 待连接" : " · 请检查串口");
                return Ble.SearchStatus is "未发现广播" or "未连接" ? "离线" : Ble.SearchStatus;
            }
        }
    }
    internal void RefreshPorts() => UsbCandidates = WindowsPorts.EspUsbPorts();
    public void Dispose() { Usb.Dispose(); Ble.Dispose(); }
}

internal sealed partial class MainWindow
{
    private readonly MatrixLink matrix = new();
    private string attemptedUsb;
    private bool usbPaused;
    private long nextUsbAttempt;
    private bool boardDialog;

    private bool IsMatrixPort(Port port) => port.Type == "com" && port.Identity == null &&
        MatrixHub.Registered(Work) && port.Address == (matrix.Usb.Port ?? store.Settings.MatrixSerialPort);

    private async Task ConnectUsb(string name, int axis, bool reverse)
    {
        if (Work.Hardware.Used.Any(p => p.Type == "com" && p.Address == name))
            throw new IOException("此串口已分配给其他外设，请先解除原分配。");
        attemptedUsb = name;
        await matrix.Usb.Connect(name, axis, reverse);
        usbPaused = false;
        if (store.Settings.MatrixSerialPort != name)
            store.Save(store.Settings with { MatrixSerialPort = name });
    }

    private async Task ConnectBle(ulong address, int axis, bool reverse)
    {
        await matrix.Ble.Connect(address, axis, reverse);
        blePaused = false;
        var key = MatrixBle.Key(address);
        if (store.Settings.MatrixBleKey != key)
            store.Save(store.Settings with { MatrixBleKey = key });
    }

    private async Task RestoreMatrix(bool manual)
    {
        if (verifying || closing || (boardDialog && !manual) || clearing || changingHost || engine.State.Live || matrix.Usb.Busy) return;
        if (attemptedUsb != null && !matrix.UsbCandidates.Contains(attemptedUsb))
        {
            attemptedUsb = null;
            usbPaused = false;
        }
        if (matrix.Attached || matrix.UsbCandidates.Length == 0 || MatrixHub.Selected(Map) is not { } turn) return;
        var port = store.Settings.MatrixSerialPort ?? Map.Hardware.Ports.FirstOrDefault(p => p.Type == "com" && p.Identity == null &&
            matrix.UsbCandidates.Length == 1 && p.Address == matrix.UsbCandidates[0])?.Address;
        if (port == null || !matrix.UsbCandidates.Contains(port)) return;
        if (!manual && (usbPaused || port == attemptedUsb && Environment.TickCount64 < nextUsbAttempt)) return;
        usbPaused = false;
        nextUsbAttempt = Environment.TickCount64 + 12000;
        await ConnectUsb(port, MatrixHub.PreviewIndex(turn.Input), turn.Reverse);
    }
}
