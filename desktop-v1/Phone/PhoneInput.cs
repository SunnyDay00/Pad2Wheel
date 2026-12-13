using System.Runtime.InteropServices;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using G7Probe;

namespace G7Pro;

internal sealed record LanAdapter(string Name, IPAddress Address, int Prefix)
{
    public override string ToString() => $"{Address}    ·    {Name}";

    internal static bool Private(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168;
    }

    internal bool LocalPeer(IPAddress peer)
    {
        if (Address.Equals(IPAddress.Loopback)) return Address.Equals(peer); // loopback-only integration tests
        if (peer == null || !Private(peer) || Prefix is < 1 or > 30) return false;
        var a = Address.GetAddressBytes();
        var b = peer.GetAddressBytes();
        for (int k = 0; k < Prefix; k++)
            if (((a[k / 8] ^ b[k / 8]) & (128 >> (k % 8))) != 0) return false;
        return true;
    }

    private static readonly Regex Virtual = new(
        @"virtual|虚拟|vpn|tun(?:nel)?\d*\b|wintun|tap[-_ ]|tun[-_ ]|clash|mihomo|sing-box|wireguard|tailscale|zerotier|hamachi|openvpn|vmware|vmnet|vbox|veth|hyper-v|hyperv|wsl|docker|npf_loopback|loopback|蓝牙|bluetooth|utun|anyconnect|fortinet|parallels|qemu|warp|vpnkit|surge|hiddify|shadowrocket|netbird",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static bool Eligible(string name, string description, NetworkInterfaceType type,
        OperationalStatus status, IPAddress ip, int prefix) =>
        status == OperationalStatus.Up && type is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 &&
        prefix is >= 1 and <= 30 && Private(ip) && !Virtual.IsMatch(name + " " + description);

    internal static LanAdapter[] Discover()
    {
        var found = new List<(LanAdapter Adapter, bool Gateway)>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                if (nic.OperationalStatus != OperationalStatus.Up || !nic.Supports(NetworkInterfaceComponent.IPv4)) continue;
                var properties = nic.GetIPProperties();
                foreach (var a in properties.UnicastAddresses)
                {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork ||
                        !Eligible(nic.Name, nic.Description, nic.NetworkInterfaceType, nic.OperationalStatus, a.Address, a.PrefixLength))
                        continue;
                    // Windows also marks virtual interfaces independently of the display name.
                    if (OperatingSystem.IsWindows() && !IsHardware(properties.GetIPv4Properties().Index)) continue;
                    var adapter = new LanAdapter(nic.Name, a.Address, a.PrefixLength);
                    found.Add((adapter, properties.GatewayAddresses.Any(g => adapter.LocalPeer(g.Address))));
                }
            }
            catch (NetworkInformationException) { /* adapter changed while enumerating */ }
        }
        return found.OrderByDescending(x => x.Gateway).Select(x => x.Adapter).DistinctBy(x => x.Address).ToArray();
    }

    // NET_LUID + GetIfEntry2: use hardware/interface flags even for renamed TAP adapters.
    [StructLayout(LayoutKind.Explicit, Size = 2048)]
    private struct InterfaceRow
    {
        // MIB_IF_ROW2 (Windows x64), oversized buffer. Skip NET_LUID at offset 0.
        [FieldOffset(8)] public uint Index;
        // Index, GUID, 2 x 257 UTF-16 chars, address length + 2 x 32 bytes,
        // MTU, type, tunnel, media, physical medium, access and direction precede flags.
        [FieldOffset(1152)] public byte Flags;
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetIfEntry2(ref InterfaceRow row);

    private static bool IsHardware(int index)
    {
        var row = new InterfaceRow { Index = (uint)index };
        return GetIfEntry2(ref row) == 0 && (row.Flags & 1) != 0;
    }
}

internal readonly record struct PhoneSample(long Sequence, double Time, double Angle, Vec Gyro, Vec Gravity, long At)
{
    internal Frame Frame => new(At, Gyro, Gravity);
    internal bool Valid => Sequence > 0 && double.IsFinite(Time) && Time >= 0 &&
        double.IsFinite(Angle) && Math.Abs(Angle) < 1e6 && Gyro.Length <= 3000 && Gravity.Length is > 0.1 and < 80;
}

// The browser integrates at sensor cadence. Use total angle, not arrival intervals, to survive dropped frames.
internal sealed class PhoneWheel
{
    private Vec zero;
    private double lastAngle, corrected, lastTime;
    private long stillSince;
    private PhoneSample sample;
    internal bool Centered { get; private set; }
    internal double Angle => Centered ? corrected : 0;

    internal void Invalidate()
    {
        Centered = false;
        stillSince = 0;
    }

    internal bool Center()
    {
        if (stillSince == 0 || Frame.Seconds(sample.At, stillSince) < .30) return false;
        zero = new Vec(sample.Gravity.X, sample.Gravity.Y, 0).Unit;
        lastAngle = sample.Angle;
        lastTime = sample.Time;
        corrected = 0;
        Centered = true;
        return true;
    }

    internal void Update(PhoneSample next)
    {
        sample = next;
        var plane = new Vec(next.Gravity.X, next.Gravity.Y, 0);
        bool reliable = plane.Length > 5.5 && next.Gravity.Length is >= 8.4 and <= 11.3;
        if (reliable && next.Gyro.Length < 5)
        {
            if (stillSince == 0) stillSince = next.At;
        }
        else stillSince = 0;
        if (!Centered) return;
        double dt = (next.Time - lastTime) / 1000;
        double predicted = corrected + next.Angle - lastAngle;
        if (reliable)
        {
            double measured = Calibration.Phase(zero, plane, new Vec(0, 0, 1));
            double error = Calibration.Wrap(measured - predicted);
            if (Math.Abs(error) < 85)
                predicted += Math.Clamp(error * Math.Clamp(dt * 5, 0, 1), -1.5, 1.5);
        }
        corrected = predicted;
        lastTime = next.Time;
        lastAngle = next.Angle;
    }
}

internal sealed class PhoneInput : IMotionSource
{
    private readonly object sync = new();
    private PhoneSample? pending, diagnostic;
    internal PhoneSample? Diagnostic { get { lock (sync) return diagnostic; } }
    private bool interrupted;
    private bool center;
    internal PhoneSample Current { get; private set; }
    public string Name => "手机陀螺仪";
    public void Open(CancellationToken token) => token.ThrowIfCancellationRequested();
    public void Check() { }
    public void Heartbeat(long now) { }
    public void Dispose() => Interrupt();
    internal void Offer(PhoneSample sample) { lock (sync) pending = diagnostic = sample; }
    internal void Interrupt() { lock (sync) { interrupted = true; pending = diagnostic = null; center = false; } }
    internal void RequestCenter() { lock (sync) center = true; }
    internal bool TakeCenter() { lock (sync) { bool pressed = center; center = false; return pressed; } }

    public bool Drain(Action<Frame> consume)
    {
        lock (sync)
        {
            if (interrupted) { interrupted = false; return false; }
            if (!pending.HasValue) return true;
            Current = pending.Value;
            pending = null;
        }
        consume(Current.Frame);
        return true;
    }
}
