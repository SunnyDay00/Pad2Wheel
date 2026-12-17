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

        TestDeviceMap(proof);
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
        var test = new DriveSession(true);
        var mailbox = new CenterMailbox();
        RemoteCenter Press(int ms, CancellationToken token = default)
        {
            var ticket = new RemoteCenter(ms, At(ms), token);
            mailbox.Submit(ticket);
            return ticket;
        }
        void Tick(int ms, double angle = 0, double velocity = 0, Pad pad = default)
        {
            test.AcceptPhone(Sample(ms, angle) with { Gyro = new(0, 0, velocity) });
            bool fresh = test.UpdateInput(At(ms), true, false, pad);
            mailbox.Process(test, At(ms), fresh, pad);
        }
        var tap = Press(0);
        Tick(0, 0, 12);
        for (int t = 20; t <= 300; t += 20) Tick(t);
        Require(tap.State == "queued" && test.Stage == 3 && !test.MaySend(true, default), "轻触扰动不可提前接通");
        Tick(340);
        Require(tap.State == "accepted" && test.Stage == 4, "一次手动请求通过原静止门槛");
        var again = Press(360);
        Tick(360, 1, 8);
        Require(again.State == "moving" && test.Stage == 4, "不能用现有第 4 阶段误报二次回中成功");
        test.PhoneInterrupted();
        var turnPress = Press(380);
        Tick(380);
        Tick(400, 3, 20);
        Require(turnPress.State == "moving" && test.Stage == 3, "转动取消请求");
        var heldPress = Press(420);
        Tick(420, pad: new Pad { Buttons = 1 });
        Require(heldPress.State == "release", "按键未松时明确拒绝");
        var expired = Press(440);
        for (int t = 440; t <= 1200; t += 20) Tick(t, 0, 7);
        Require(expired.State == "expired", "等待时间有限");
        using var disconnected = new CancellationTokenSource();
        var oldPress = Press(1220, disconnected.Token);
        Tick(1220);
        disconnected.Cancel();
        Tick(1240);
        var gapPress = Press(1260);
        Tick(1260);
        Tick(1520);
        for (int t = 1540; t <= 601540; t += 20) Tick(t);
        Require(oldPress.State == "cancelled" && gapPress.State == "cancelled" && test.Stage == 3,
            "断线或间断取消，静置不自动回中");
        var newPress = Press(601560);
        Tick(601560);
        for (int t = 601580; t <= 1201580; t += 20) Tick(t);
        Require(newPress.State == "accepted" && test.MaySend(true, default), "保持静止且帧正常不会失效");
        proof.Add("手机回中：触碰扰动、运动拒绝、按键、超时、断线取消和模拟 10 分钟静置通过。");
        // Manual center can differ from both the page origin and the uncorrected
        // gyro angle. A feedback pause must preserve the corrected preview only.
        var heldPose = new DriveSession(true);
        void Pose(int ms, double degrees, double bias = 0, long stream = 1)
        {
            var frame = Sample(ms, 137 + degrees + bias, degrees) with { StreamId = stream };
            Require(heldPose.AcceptPhone(frame), "record held pose");
            Require(heldPose.UpdateInput(At(ms), true, false, default), "held pose is fresh");
        }
        Pose(0, -15);
        for (int t = 20; t <= 420; t += 20) Pose(t, 0);
        Require(heldPose.Center(true, default), "manual zero differs from initial pose");
        for (int t = 440; t <= 300440; t += 20) Pose(t, 30, 5);
        Require(Math.Abs(heldPose.Angle - 30) < .001 && heldPose.MaySend(true, default), "five minutes at corrected +30 degrees");
        var delayedPress = new RemoteCenter(101, At(300440), CancellationToken.None, heldPose.CenterEpoch);
        heldPose.PhoneInterrupted();
        Require(heldPose.Preview == null && heldPose.Angle == 0 && !heldPose.MaySend(true, default), "interrupt immediately disarms");
        Pose(300865, 30, 5);
        delayedPress.Process(heldPose, At(300865), true, default);
        Require(delayedPress.State == "cancelled", "old press cannot cross the interruption before its first control tick");
        void CheckPreview(double expected)
        {
            Require(heldPose.Preview is double angle && Math.Abs(angle - expected) < .001 &&
                heldPose.Stage == 3 && heldPose.Angle == 0 && !heldPose.MaySend(true, default), "preview reference only, never rearms");
        }
        CheckPreview(30);
        int stepAt = 300865;
        for (int n = 1; n <= 90; n++) Pose(stepAt += 20, 30 + 4 * n, 5);
        CheckPreview(390);
        heldPose.PhoneInterrupted();
        Pose(stepAt += 425, 390, 5);
        CheckPreview(390);
        for (int n = 1; n <= 90; n++) Pose(stepAt += 20, 390 - 4 * n, 5);
        CheckPreview(30);
        // A new transport starts its own cumulative counter. No valid reference
        // survives, even if the first new reading happens to be the old +30 pose.
        for (int n = 0; n < 22; n++) Pose(stepAt += 20, 30, -167, 2);
        Require(heldPose.Preview == null && !heldPose.MaySend(true, default), "new stream has no implicit center");
        for (int n = 0; n < 22; n++) Pose(stepAt += 20, 0, -167, 2);
        Require(heldPose.Center(true, default) && heldPose.MaySend(true, default), "explicit center on new stream");
        Pose(stepAt += 20, 30, -167, 2);
        Require(Math.Abs(heldPose.Angle - 30) < .001, "new zero uses only the explicitly centered stream");
        Pose(stepAt += 20, 30, -167, 3);
        Require(heldPose.Stage == 3 && heldPose.Preview == null && !heldPose.MaySend(true, default),
            "unexpected stream change cannot inherit steering permission");
        proof.Add("偏角：模拟保持 30° 五分钟，反馈中断、多圈往返、旧回中取消、重连后无隐式零点通过。");
        var quick = new DriveSession(true);
        quick.AcceptPhone(Sample(0, 137));
        int k = 0;
        foreach (double target in new double[] { 4, -4, 2, -2, 0, 0 })
        {
            quick.AcceptPhone(Sample(++k * 16, 137 + target));
            Require(quick.Preview == target && quick.Angle == 0 && !quick.MaySend(true, default),
                "快速换向预览不接通 vJoy");
        }
        quick.PhoneInterrupted();
        Require(quick.Preview == null, "中断清除预览");
        for (int ms = 112; ms <= 512; ms += 16) quick.AcceptPhone(Sample(ms, 0));
        quick.Center(true, default);
        Require(quick.MaySend(true, default) && quick.Preview == null, "已回中采用真实角度");
        k = 0;
        foreach (double target in new double[] { 4, -4, 2, -2, 0, 0 })
        {
            quick.AcceptPhone(Sample(512 + ++k * 16, target));
            Require(Math.Abs(quick.Angle - target) < .001 && quick.Preview == null, "每帧响应小幅快转、反转与停止");
        }
        // A clockwise 60° sweep at 60 Hz followed by rest. The old screen-axis
        // error integrated X=0; after centering it moved solely by gravity correction.
        var oldAxis = new DriveSession(true);
        var screenAxis = new DriveSession(true);
        var uncentered = new DriveSession(true);
        for (int ms = 0; ms <= 400; ms += 20)
            foreach (var d in new[] { oldAxis, screenAxis, uncentered }) d.AcceptPhone(Sample(ms));
        oldAxis.Center(true, default);
        screenAxis.Center(true, default);
        double oldAtStop = 0;
        int catchup = -1;
        for (int n = 1; n <= 133; n++)
        {
            double z = n <= 12 ? -300 : 0;
            double physicalAngle = n <= 12 ? 5 * n - 2.5 : 60;
            var f = Sample(400 + (int)Math.Round(n * 1000.0 / 60), physicalAngle) with
                { Gyro = new Vec(0, 0, z) };
            oldAxis.AcceptPhone(f with { Angle = 0 });
            screenAxis.AcceptPhone(f);
            uncentered.AcceptPhone(f);
            Require(Math.Abs(screenAxis.Angle - physicalAngle) < .001 && uncentered.Preview == physicalAngle &&
                uncentered.Angle == 0 && !uncentered.MaySend(true, default), "60° 急转、停止和预览输出隔离");
            if (n == 13) oldAtStop = oldAxis.Angle;
            if (n >= 13 && oldAxis.Angle >= 57 && catchup < 0) catchup = (int)Math.Round((n - 13) * 1000.0 / 60);
        }
        Require(oldAtStop < 21 && catchup > 400, "重现错轴时只靠重力追赶");
        proof.Add($"60 Hz 模拟右转 60°：停下时原错轴 {oldAtStop:F1}°，再过 {catchup} ms 到达 57°；新轴同一帧 {screenAxis.Angle:F1}°。非真机延迟。");
        var meter = new PresentationMeter();
        for (int frame = 0; frame <= 60; frame++)
        {
            long at = 6000 + frame * 100;
            Require(meter.Tick(at, frame, at - 30, 6000) && !meter.Tick(at + 1, frame, at - 30, 6000), "帧时间戳去重");
        }
        Require(meter.Fps == 60 && meter.ReceiveToFrameMs == 5 && meter.Skipped == 0, "60 帧/秒与 5ms 软件呈现");
        for (int frame = 1; frame <= 30; frame++) meter.Tick(12000 + frame * 200, 60 + frame, 11970, 6000);
        Require(meter.Fps == 30 && meter.Skipped == 30, "重复渲染和样本率分开统计");
        proof.Add("首页：换向、停止、未回中预览与输出隔离、帧去重、软件时延和重复帧计数通过。");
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
        input.Offer(Sample(2360));
        input.Open(CancellationToken.None);
        Require(input.Drain(_ => throw new Exception()) && input.Diagnostic == null,
            "启动丢弃旧样本，但不误报断线");
        input.Offer(Sample(2370));
        input.Interrupt();
        Require(!input.Drain(_ => throw new Exception()), "断线清空积压帧");
        input.Offer(Sample(2400) with { Sequence = 1 });
        input.Offer(Sample(2410) with { Sequence = 3 });
        var timing = input.Intervals;
        Require(timing.Skipped == 2 && timing.Sensor == 5 && Math.Abs(timing.Arrival - 10) < .01, "分别统计发送缺号和邮箱覆盖");
        int count = 0;
        Require(input.Drain(f => { Require(f.At == At(2410), "只消费新鲜帧"); count++; }) && count == 1, "最新值邮箱");
        drive.PhoneInterrupted();
        Require(!drive.IsFresh(At(2410)) && !drive.MaySend(true, default), "主动断开立即归中");
        proof.Add("手机：六轴检查、多圈、网络抖动、重力纠偏、手动回中、扳机门槛、断线停发与恢复保护通过。");
    }

    private static void TestDeviceMap(List<string> proof)
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pad2wheel-map-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new Profiles(folder);
            Require(store.Devices == DeviceMap.Empty && !store.Devices.CanStart, "未配置时不预设 G7 Pro");
            store.SaveDevices(DeviceMap.Default);
            store = new Profiles(folder);
            Require(store.Devices == DeviceMap.Default && store.Devices.Bind(null) == ChannelSetup.Default, "旧版 G7 Pro 配置");
            var phone = new PhoneInput();
            var map = store.Devices.Add(Source.Phone).Assign(Role.Steering, Source.Phone);
            store.SaveDevices(map);
            Require(new Profiles(folder).Devices == map && map.Dashboard == Source.None, "加手机、只替换转向、持久化");
            var dashboard = map.Assign(Role.Dashboard, Source.Phone).Assign(Role.Steering, Source.G7);
            Require(dashboard.Bind(null).Dashboard && dashboard.Bind(null).Steering == ChannelSetup.G7ProMotion, "独立仪表盘");
            foreach (bool pedals in new[] { false, true })
            foreach (bool buttons in new[] { false, true })
            {
                bool online = true;
                var fake = new XInputPad(() => { }, (out Pad pad, out bool multiple) =>
                {
                    pad = new Pad { Brake = 18, Throttle = 91, Buttons = 5 };
                    multiple = false;
                    return online;
                });
                var custom = map.Assign(Role.Pedals, pedals ? Source.Pad : Source.None)
                    .Assign(Role.Buttons, buttons ? Source.Pad : Source.None);
                store.SaveDevices(custom);
                var saved = new Profiles(folder);
                var (motion, mixer) = Channels.Create(saved.Devices.Bind(phone), true, fake);
                mixer.Pedals.Open();
                mixer.Buttons.Open();
                Require(ReferenceEquals(motion, phone) && mixer.Read(1, out var values, out _) &&
                    values.Brake == (pedals ? 18 : 0) && values.Throttle == (pedals ? 91 : 0) &&
                    values.Buttons == (buttons ? 5u : 0u) && fake.Reads == (pedals || buttons ? 1 : 0),
                    "扳机按键独立启用，禁用时不读设备");
                online = false;
                Require(mixer.Read(2, out var neutral, out _) == (!pedals && !buttons) && neutral.Brake == 0 &&
                    neutral.Throttle == 0 && neutral.Buttons == 0, "关闭通道不同于设备离线");
            }
            var removed = map.Remove(Source.Phone);
            Require(!removed.CanStart && !removed.UsesPhone && removed.Pedals == Source.Pad, "移除仅清除相关绑定");
            static bool Refuses(Action invalid)
            {
                try { invalid(); return false; } catch (InvalidOperationException) { return true; }
            }
            Require(Refuses(() => map.Bind(null)) && Refuses(() => removed.Bind(null)) &&
                Refuses(() => map.Assign(Role.Buttons, Source.Phone)) && Refuses(() => map.Add(Source.Phone)) &&
                Refuses(() => removed.Assign(Role.Steering, Source.Phone)) &&
                Refuses(() => store.SaveDevices(map with { Devices = (Source)8 })), "拒绝失配或重复设备");
            foreach (string bad in new[] { "{", "{}", "{\"Version\":1,\"Devices\":3,\"Steering\":4,\"Buttons\":2,\"Pedals\":2,\"Dashboard\":0}" })
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "devices.json"), bad);
                var safe = new Profiles(folder);
                Require(safe.InvalidDevices && !safe.Devices.CanStart && safe.Devices == DeviceMap.Empty, "损坏配置禁止启动");
            }
        }
        finally { if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, true); }
        proof.Add("设备：迁移、添加、移除、独立启用油刹与按键、仪表、文件往返、异常配置和缺失来源保护通过。");
    }
}
