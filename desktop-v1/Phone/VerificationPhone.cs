using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using G7Probe;

namespace G7Pro;

internal static partial class Verification
{
    internal static void TestPhone(List<string> proof)
    {
        var address = IPAddress.Parse("192.168.31.29");
        var nic = new LanAdapter("WLAN", address, 24);
        bool Device(string name, NetworkInterfaceType kind = NetworkInterfaceType.Ethernet) =>
            LanAdapter.Eligible(name, "adapter", kind, OperationalStatus.Up, address, 24);
        Require(Device("Intel I225-V") && Device("WLAN", NetworkInterfaceType.Wireless80211), "实体有线和无线候选");
        foreach (var fake in new[] { "Clash Verge TUN", "Mihomo", "TAP-Windows Adapter V9", "VMware Network Adapter VMnet8",
            "VirtualBox", "Hyper-V", "vEthernet (WSL)", "WireGuard", "Tailscale", "ZeroTier", "虚拟网卡", "Wintun Userspace Tunnel" })
            Require(!Device(fake), "排除 " + fake);
        Require(!Device("WAN", NetworkInterfaceType.Tunnel) && !Device("Loopback", NetworkInterfaceType.Loopback) &&
            !LanAdapter.Eligible("LAN", "Intel", NetworkInterfaceType.Ethernet, OperationalStatus.Down, address, 24) &&
            !LanAdapter.Private(IPAddress.Parse("169.254.1.1")) && !LanAdapter.Private(IPAddress.Parse("172.32.1.1")) &&
            !LanAdapter.Private(IPAddress.Parse("198.18.0.1")) && !LanAdapter.Private(IPAddress.IPv6Loopback), "拒绝异常网络");
        Require(nic.LocalPeer(IPAddress.Parse("192.168.31.3")) && !nic.LocalPeer(IPAddress.Parse("192.168.32.3")) &&
            !nic.LocalPeer(IPAddress.Loopback), "只接受同一局域网");
        proof.Add("网卡：实体候选、停用、虚拟/TUN、跨子网拒绝逻辑通过；Windows 实体标志需另行实测。");

        var input = new PhoneInput();
        var setup = new ChannelSetup(ChannelSetup.PhoneMotion, Dashboard: true, Phone: input);
        var (source, mixer) = Channels.Create(setup, false);
        Require(ReferenceEquals(source, input) && mixer.Pedals.Name.Contains("扳机") &&
            mixer.Buttons.Name.Contains("按键"), "手机转向独立于手柄油刹和按键");
        var drive = new DriveSession(true);
        long start = Stopwatch.GetTimestamp();
        long At(int ms) => start + Stopwatch.Frequency * ms / 1000;
        PhoneSample Sample(int ms, double degrees = 0, double? gravity = null)
        {
            double radians = (gravity ?? degrees) * Math.PI / 180;
            return new PhoneSample(ms + 1, ms, degrees, default, new(9.81 * Math.Cos(radians), 9.81 * Math.Sin(radians), 0), At(ms));
        }
        Require(!drive.AcceptPhone(Sample(0, double.NaN)) && !drive.AcceptPhone(Sample(0) with { Gravity = default }),
            "拒绝无效六轴和角度");
        drive.AcceptPhone(Sample(0));
        drive.Center(true, default);
        Require(!drive.MaySend(true, default), "未停稳不可接通");
        for (int ms = 20; ms <= 400; ms += 20) drive.AcceptPhone(Sample(ms));
        foreach (var held in new[] { new Pad { Brake = 10 }, new Pad { Throttle = 8 }, new Pad { Buttons = 1 } })
        {
            drive.Center(true, held);
            Require(!drive.MaySend(true, held), "松开按键与扳机才能回中");
        }
        drive.Center(true, default);
        Require(drive.MaySend(true, default), "手动回中后可接入");
        for (int ms = 500; ms <= 1400; ms += 100) drive.AcceptPhone(Sample(ms, (ms - 400) * .45));
        Require(Math.Abs(drive.Angle - 450) < .001, "100ms 丢包间隔仍保留多圈累计角度");
        Require(Profiles.Forza.Output(drive.Angle) == 1 && Profiles.Forza.Output(-drive.Angle) == -1 &&
            Profiles.Forza.Output(1.4) == 0, "满舵、死区沿用游戏配置");
        drive.AcceptPhone(Sample(1420, 450, 445));
        Require(drive.Angle is > 445 and < 450, "重力按最近一圈小幅纠偏");
        Require(!drive.AcceptPhone(Sample(1410, 0)), "拒绝旧样本");
        drive.UpdateInput(At(1420), true, false, default);
        Require(!drive.UpdateInput(At(1670), true, false, default) && drive.Recenter &&
            !drive.MaySend(true, default) && drive.Angle == 0, "断流 250ms 归中并停发");
        for (int ms = 1680; ms <= 2100; ms += 20) drive.AcceptPhone(Sample(ms, 360));
        Require(!drive.MaySend(true, default), "数据恢复不可自动接通");
        drive.Center(true, default);
        Require(drive.Angle == 0 && drive.MaySend(true, default), "新基准手动回中");
        drive.AcceptPhone(Sample(2350, 800));
        Require(!drive.MaySend(true, default) && drive.Recenter, "长间隔先恢复新帧仍须回中");
        input.Offer(Sample(2370));
        input.RequestCenter();
        input.Interrupt();
        Require(!input.Drain(_ => throw new Exception()) && !input.TakeCenter(), "断线清空积压帧及旧回中请求");
        input.Offer(Sample(2400)); input.Offer(Sample(2410));
        int count = 0;
        Require(input.Drain(f => { Require(f.At == At(2410), "只消费新鲜帧"); count++; }) && count == 1, "最新值邮箱");
        drive.PhoneInterrupted();
        Require(!drive.IsFresh(At(2410)) && !drive.MaySend(true, default), "主动断开立即归中");
        proof.Add("手机：六轴检查、多圈、网络抖动、重力纠偏、手动回中、扳机门槛、断线停发与恢复保护通过。");
    }
}
