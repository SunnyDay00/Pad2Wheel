using System.Diagnostics;
using System.IO;

namespace G7Pro.Extensions;

internal enum MatrixPath { None, Usb, Bluetooth }

internal static class MatrixHub
{
    internal const string DefaultAxis = "Z";
    internal const string Mixed = "Steering";
    internal static readonly Descriptor Identity=new(1,"MatrixGyro",
        [new Axis("X",-90,90,0), new Axis("Y",-90,90,0), new Axis("Z",-90,90,0)],[]);
    private static readonly Descriptor Calibrated=Identity with { Axes=[..Identity.Axes,new Axis(Mixed,-90,90,0)] };
    internal static Descriptor DescriptorFor(SteeringAxis mount) => mount == null ? Identity : Calibrated;
    internal static SteeringAxis Mount(DeviceMap map) => map.Hardware.Ports.FirstOrDefault(p=>p.Type=="matrix")?.Mount;
    internal static string AxisName(string axis) => axis == Mixed ? "三轴合成" : axis + " 轴";
    internal static int PreviewIndex(string axis) => axis switch { "X" => 0, "Y" => 1, _ => 2 };
    private static readonly Descriptor Legacy=new(1,"MatrixGyro",[new Axis("Turn",-90,90,0)],[]);
    internal static readonly Port Endpoint=new("matrix","MatrixGyro",Identity);
    internal static readonly Gyro Sensor=new();
    internal static long Sequence;
    internal static MatrixPath Active { get; private set; }
    private static long lastPacket;

    // Both links carry the same sample. Hold one clock until it stops, rather
    // than feeding duplicate or reordered notifications to the integrator.
    internal static bool Receive(MatrixPath path, byte[] packet, int axis, bool reverse)
    {
        lock (Sensor)
        {
            long now = Environment.TickCount64;
            if (path != Active)
            {
                if (Active != MatrixPath.None && now - lastPacket < 200) return false;
                Sensor.Begin(axis, reverse);
                Active = path;
            }
            lastPacket = now;
            Feed(packet);
            return true;
        }
    }

    internal static void Disconnect(MatrixPath path, string reason)
    {
        lock (Sensor)
        {
            if (path != Active) return;
            Active = MatrixPath.None;
            Sensor.Stop(reason);
        }
    }
    internal static void Feed(byte[] packet)
    {
        lock(Sensor)
        {
            Sensor.Feed(packet,Environment.TickCount64);
            Sequence++;
        }
    }
    internal static bool Registered(DeviceMap map) => map.Hardware.Ports.Any(p => p.Type == Endpoint.Type);
    internal static Binding Selected(DeviceMap map) => Registered(map) ?
        map.Hardware.Routes.FirstOrDefault(r => r.Role == Role.Steering && r.Device == Identity.Id) : null;
    internal static bool Steering(DeviceMap map) => Selected(map) != null;

    // The old single Turn input used the session's default Z axis on restart.
    // Upgrade only this exact descriptor, leaving third-party ports untouched.
    internal static DeviceMap Upgrade(DeviceMap map)
    {
        if (map?.Rig?.Ports == null || map.Rig.Routes == null ||
            !map.Rig.Ports.Any(p => p is { Type: "matrix", Address: "MatrixGyro" } && Legacy.Matches(p.Identity))) return map;
        return map with { Rig = map.Rig with
        {
            Ports = map.Rig.Ports.Select(p => p is { Type: "matrix", Address: "MatrixGyro" } && Legacy.Matches(p.Identity) ? Endpoint : p).ToArray(),
            Routes = map.Rig.Routes.Select(r => r is { Device: "MatrixGyro", Input: "Turn" } ? r with { Input = DefaultAxis } : r).ToArray()
        }};
    }

    // The BLE protocol defines the axis even when no sensor is streaming.
    internal static DeviceMap Register(DeviceMap map)
    {
        if (Registered(map)) return map;
        if (map.Hardware.Ports.Length >= 8 || map.Hardware.Ports.Any(p => p.Identity?.Id == Identity.Id))
            throw new InvalidOperationException("外设库已满或名称 MatrixGyro 已被占用，请先检查设备库。");
        return map.Register([..map.Hardware.Ports, Endpoint]);
    }

    internal static DeviceMap CalibrateMount(DeviceMap map, SteeringAxis direction)
    {
        if (direction is not { Valid: true }) throw new InvalidOperationException("转轴校准无效，请重试。");
        map = Register(map);
        var updated = map.Register(map.Hardware.Ports.Select(p => p.Type == "matrix" ?
            p with { Identity = Calibrated, Mount = direction } : p).ToArray());
        return Steer(updated, Mixed, false);
    }

    internal static DeviceMap Steer(DeviceMap map, string axis = null, bool? reverse = null, Binding prior = null)
    {
        var current = Selected(map);
        var previous = current ?? prior;
        axis ??= previous?.Input ?? (Mount(map) == null ? DefaultAxis : Mixed);
        if (axis == Mixed && Mount(map) == null) throw new InvalidOperationException("使用三轴合成前请先学习转轴。");
        if (axis is not ("X" or "Y" or "Z" or Mixed)) throw new InvalidOperationException("开发板转轴无效。");
        var binding = previous?.Input == axis ? previous with { Reverse = reverse ?? previous.Reverse } :
            new Binding(Role.Steering, Identity.Id, axis, 0, reverse ?? previous?.Reverse ?? false,
                Degrees: previous?.Degrees ?? 360);
        return current == binding ? map : Register(map).Route(Role.Steering, binding);
    }

    internal static DeviceMap Assign(DeviceMap map, string axis = null, bool? reverse = null)
    {
        if(!map.Has(Source.Pad)) map=map.Add(Source.Pad);
        var result=Steer(map,axis,reverse).Assign(Role.Pedals,Source.Pad).Assign(Role.Buttons,Source.Pad);
        if(!result.Valid) throw new InvalidDataException("请检查外设数量、同名设备或辅助分配冲突。");
        return result;
    }
}

internal sealed class MatrixProvider(Port port):LiveProvider(port)
{
    private long epoch=-1;
    internal string Center(bool apply)
    {
        var g = MatrixHub.Sensor;
        lock(g)
        {
            if (apply) g.Zero();
            return !Failed && epoch == g.Epoch ? g.Center(Environment.TickCount64, false) : "input";
        }
    }
    protected override async Task Pump(CancellationToken ct)
    {
        Announce(MatrixHub.DescriptorFor(Connection.Mount));
        var g=MatrixHub.Sensor;
        long sent=-1;
        while(!ct.IsCancellationRequested)
        {
            lock(g)
            {
                if(!g.Fresh(Environment.TickCount64)||!g.Ready||epoch!=-1&&epoch!=g.Epoch)
                    throw new InvalidDataException("连接已中断，请扫描设备并重新回中");
                epoch=g.Epoch;
                if(sent!=MatrixHub.Sequence)
                {
                    sent=MatrixHub.Sequence;
                    Publish(new Report(sent,g.Snapshot(Connection.Mount),[]));
                }
            }
            await Task.Delay(4,ct);
        }
    }
    internal override ProviderSample Read(long now)
    {
        var g=MatrixHub.Sensor;
        lock(g) return g.Fresh(Environment.TickCount64)&&g.Ready&&epoch==g.Epoch?base.Read(now):null;
    }
}
