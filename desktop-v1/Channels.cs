using G7Pro.Extensions;
using System.Diagnostics;
using System.IO;
using G7Probe;

namespace G7Pro;

// 多源输入的四个通道。转向、踏板、按键各自可以换来源，最后由 InputMixer 拼成一份手柄快照，
// 交给 DriveSession 做校准、断流保护和接通门槛。仪表盘只读状态，不参与输出，第 1 阶段接入。
// G7 Pro 预设供旧配置使用。新用户先在设备页选来源，手机仅在显式配对时启用。
internal sealed record ChannelSetup(
    string Steering = ChannelSetup.G7ProMotion,
    string Pedals = ChannelSetup.XInputTriggers,
    string Buttons = ChannelSetup.XInputButtons,
    bool Dashboard = false, PhoneInput Phone = null, Rack Rig = null, GamepadDevice Gamepad = null)
{
    internal const string Off = "off";
    internal const string PhoneMotion = "phone-imu";
    internal const string LeftStick = "xinput-left-x";
    internal const string G7ProMotion = "g7pro-imu";
    internal const string XInputTriggers = "xinput-triggers";
    internal const string XInputButtons = "xinput-buttons";
    internal static readonly ChannelSetup Default = new();
}

// 转向源：送来原始 6 轴样本（陀螺仪 + 重力）。校准、多圈角度和防漂移由 DriveSession 统一处理，
// 所以 G7 Pro 和以后的手机陀螺仪共用同一套算法。
internal interface IMotionSource : IDisposable
{
    string Name { get; }
    // 启动来源并等到第一份数据可读。取消或超时抛出异常；已启动的部分由 Dispose 清理。
    void Open(CancellationToken token);
    // 主循环每轮调用一次，告诉来源电脑端仍在读取。
    void Heartbeat(long now);
    // 约每 200 毫秒调用一次。来源报告故障时抛出 UserIssue。
    void Check();
    // 读出新到的样本。返回 false 表示数据积压或不连续，DriveSession 会回中。
    bool Drain(Action<Frame> consume);
}

internal readonly record struct PedalReading(bool Connected, bool Ambiguous, byte Throttle, byte Brake);
internal readonly record struct ButtonReading(bool Connected, bool Ambiguous, uint Buttons);

// 踏板源：油门和刹车，0–255。
internal interface IPedalSource
{
    string Name { get; }
    void Open();
    PedalReading Read(long now);
}

// 按键源：vJoy 的 14 个按键位。以后的震动反馈也挂在这个通道上。
internal interface IButtonSource
{
    string Name { get; }
    void Open();
    ButtonReading Read(long now);
}

// 合成层：每轮把踏板和按键两个通道读成一份 Pad。
// 两个通道都在线才算手柄在线；任一通道认出多个设备都按「多个手柄」处理。
// 离线通道的数值一律为 0，与 V1.3.1 读不到手柄时送出空手柄的做法一致。
internal sealed class InputMixer(IPedalSource pedals, IButtonSource buttons, ExtensionBus bus = null, XInputPad routed = null,
    AbsoluteSource stick = null)
{
    internal ExtensionBus Bus => bus;
    internal int GripSlot => routed?.BoundSlot ?? -1;
    internal bool PadLost => routed?.Lost == true;
    internal IPedalSource Pedals { get; } = pedals;
    internal IButtonSource Buttons { get; } = buttons;

    internal bool Read(long now, out Pad pad, out bool ambiguous)
    {
        PedalReading pedal = Pedals.Read(now);
        ButtonReading button = Buttons.Read(now);
        bool connected = pedal.Connected && button.Connected;
        ambiguous = pedal.Ambiguous || button.Ambiguous;
        if (stick != null)
        {
            connected &= routed.ReadStick(now, out var position, out var conflict);
            ambiguous |= conflict;
            if (connected && !ambiguous) stick.Offer(now, position * XInputPad.StickRange / 2);
        }
        pad = connected
            ? new Pad { Throttle = pedal.Throttle, Brake = pedal.Brake, Buttons = button.Buttons }
            : new Pad();
        if (!connected || ambiguous) bus?.Reset();
        else if (bus != null) return bus.Apply(now, ref pad, ref ambiguous);
        return connected;
    }
}

internal static class Channels
{
    // Only an explicitly disabled channel may contribute a constant neutral reading.
    private sealed class NoPedals : IPedalSource
    {
        public string Name => "油刹未启用";
        public void Open() { }
        public PedalReading Read(long now) => new(true, false, 0, 0);
    }
    private sealed class NoButtons : IButtonSource
    {
        public string Name => "按键未启用";
        public void Open() { }
        public ButtonReading Read(long now) => new(true, false, 0);
    }
    internal static (IMotionSource Motion, InputMixer Mixer) Create(ChannelSetup setup, bool wireless, XInputPad testPad = null, Func<Port,LiveProvider> factory = null)
    {
        setup ??= ChannelSetup.Default;
        XInputPad pad = testPad;
        XInputPad SharedPad() => pad ??= setup.Gamepad?.CreateInput(GamepadDevice.Detect, Pad.ReadSlot) ?? new XInputPad();

        IPedalSource pedals = setup.Pedals switch
        {
            ChannelSetup.Off => new NoPedals(),
            ChannelSetup.XInputTriggers => SharedPad().Triggers,
            _ => throw new UserIssue($"不认识的踏板来源：{setup.Pedals}。")
        };
        IButtonSource buttons = setup.Buttons switch
        {
            ChannelSetup.Off => new NoButtons(),
            ChannelSetup.XInputButtons => SharedPad().Keys,
            _ => throw new UserIssue($"不认识的按键来源：{setup.Buttons}。")
        };
        var bus = setup.Rig == null ? null : new ExtensionBus(setup.Rig, setup.Rig.Triggers ? SharedPad() : null, factory);
        var stick = setup.Steering == ChannelSetup.LeftStick ? new AbsoluteSource(SharedPad()) : null;
        IMotionSource motion = (IMotionSource)bus?.Steering ?? setup.Steering switch
        {
            ChannelSetup.PhoneMotion when setup.Phone != null => setup.Phone,
            ChannelSetup.LeftStick => stick,
            ChannelSetup.G7ProMotion => new G7ProMotionSource(wireless),
            _ => throw new UserIssue($"不认识的转向来源：{setup.Steering}。")
        };
        bool usesPad = stick != null || pedals is not NoPedals || buttons is not NoButtons || setup.Rig?.Triggers == true;
        return (motion, new InputMixer(pedals, buttons, bus, usesPad ? pad : null, stick));
    }
}

// 摇杆、扳机和按键共用同一轮读取，避免多个通道使用不同时间的手柄状态。
internal sealed class XInputPad
{
    internal const double StickRange = 900;
    internal delegate bool Reader(out Pad pad, out bool ambiguous);
    private readonly Action bind;
    private readonly Reader read;
    private bool bound;
    private long readAt = long.MinValue;
    private bool connected, ambiguous;
    private Pad latest;

    internal XInputPad() : this(new Controller()) { }
    private XInputPad(Controller controller) : this(controller.Bind, controller.Read, () => controller.BoundSlot) { }
    private readonly Func<int> slot;
    internal bool Lost { get; private set; }
    internal int BoundSlot => bound && !Lost ? slot?.Invoke() ?? -1 : -1;

    internal XInputPad(Action bind, Reader read, Func<int> slot = null)
    {
        this.slot = slot;
        this.bind = bind;
        this.read = read;
        Triggers = new TriggerChannel(this);
        Keys = new KeyChannel(this);
    }

    internal IPedalSource Triggers { get; }
    internal IButtonSource Keys { get; }
    internal int Reads { get; private set; }

    internal void Open()
    {
        if (bound) return;
        bind();
        bound = true;
    }

    internal bool ReadStick(long now, out double position, out bool conflict)
    {
        Poll(now);
        conflict = ambiguous;
        // Remove resting drift and rescale both halves to reach full lock.
        const double deadzone = 0.10;
        double x = latest.LeftX / (latest.LeftX < 0 ? 32768d : 32767d);
        position = Math.Abs(x) <= deadzone ? 0 : Math.CopySign((Math.Abs(x) - deadzone) / (1 - deadzone), x);
        return connected;
    }

    private void Poll(long now)
    {
        if (now == readAt) return;
        readAt = now;
        connected = read(out latest, out ambiguous);
        if (!connected || ambiguous) Lost = true;
        Reads++;
    }

    private sealed class TriggerChannel(XInputPad owner) : IPedalSource
    {
        public string Name => "XInput 手柄扳机";
        public void Open() => owner.Open();
        public PedalReading Read(long now)
        {
            owner.Poll(now);
            return new(owner.connected, owner.ambiguous, owner.latest.Throttle, owner.latest.Brake);
        }
    }

    private sealed class KeyChannel(XInputPad owner) : IButtonSource
    {
        public string Name => "XInput 手柄按键";
        public void Open() => owner.Open();
        public ButtonReading Read(long now)
        {
            owner.Poll(now);
            return new(owner.connected, owner.ambiguous, owner.latest.Buttons);
        }
    }
}

// G7 Pro 2.4G / 有线体感：由临时服务 G7Pro.Motion.exe 读取，经共享内存 motion.bin 送来。
internal sealed class G7ProMotionSource(bool wireless) : IMotionSource
{
    private MotionStream stream;
    private bool serviceTouched;

    public string Name => wireless ? "G7 Pro 陀螺仪（2.4G）" : "G7 Pro 陀螺仪（有线）";

    public void Open(CancellationToken token)
    {
        serviceTouched = true;
        Diagnostics.Write("starting motion service");
        ServiceAccess.Run("start", wireless ? "wireless" : "wired", Environment.ProcessId.ToString());
        string scratch = Path.Combine(Install.Root, MotionStream.FileName);
        var startup = Stopwatch.StartNew();
        while (!File.Exists(scratch))
        {
            Check();
            if (startup.ElapsedMilliseconds > 10000) throw new UserIssue("体感数据等待超时。");
            if (token.WaitHandle.WaitOne(15)) token.ThrowIfCancellationRequested();
        }
        while (stream is null)
        {
            try { stream = new MotionStream(false); }
            catch (IOException) when (startup.ElapsedMilliseconds < 10000)
            { if (token.WaitHandle.WaitOne(15)) token.ThrowIfCancellationRequested(); }
        }
        Diagnostics.Write("motion stream opened");
    }

    public void Heartbeat(long now) => stream.Beat(now);

    public void Check()
    {
        string reason = Path.Combine(Install.Root, "reason.txt");
        if (File.Exists(reason)) throw new UserIssue(File.ReadAllText(reason));
    }

    public bool Drain(Action<Frame> consume) => stream.Drain(consume);

    // 退出顺序的第二步：关闭共享内存，再移除临时服务。失败照常抛出，由 Engine.Shutdown 如实报告。
    public void Dispose()
    {
        try { stream?.Dispose(); }
        finally
        {
            stream = null;
            if (serviceTouched)
            {
                serviceTouched = false;
                ServiceAccess.Run("remove");
            }
        }
    }
}
