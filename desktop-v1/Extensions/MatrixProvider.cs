using System.Diagnostics;
using System.IO;

namespace G7Pro.Extensions;

internal static class MatrixHub
{
    internal static readonly Descriptor Identity=new(1,"MatrixGyro",[new Axis("Turn",-90,90,0)],[]);
    internal static readonly Port Endpoint=new("matrix","MatrixGyro",Identity);
    internal static readonly Gyro Sensor=new();
    internal static long Sequence;
    internal static void Feed(byte[] packet)
    {
        lock(Sensor)
        {
            Sensor.Feed(packet,Environment.TickCount64);
            Sequence++;
        }
    }
    internal static DeviceMap Assign(DeviceMap map)
    {
        if(!map.Has(Source.Pad)) map=map.Add(Source.Pad);
        Port[] ports=[..map.Hardware.Ports.Where(p=>p.Type!="matrix"),Endpoint];
        var result=map.Register(ports).Assign(Role.Pedals,Source.Pad).Assign(Role.Buttons,Source.Pad)
            .Route(Role.Steering,new Binding(Role.Steering,Identity.Id,"Turn",0,Degrees:360));
        if(!result.Valid) throw new InvalidDataException("请检查外设数量、同名设备或辅助分配冲突。");
        return result;
    }
}

internal sealed class MatrixProvider(Port port):LiveProvider(port)
{
    private long epoch=-1;
    protected override async Task Pump(CancellationToken ct)
    {
        Announce(MatrixHub.Identity);
        var g=MatrixHub.Sensor;
        long sent=-1;
        while(!ct.IsCancellationRequested)
        {
            lock(g)
            {
                if(!g.Fresh(Environment.TickCount64)||!g.Ready||epoch!=-1&&epoch!=g.Epoch)
                    throw new InvalidDataException("请连接开发板并校准，再重启底座并回中");
                epoch=g.Epoch;
                if(sent!=MatrixHub.Sequence)
                {
                    sent=MatrixHub.Sequence;
                    Publish(new Report(sent,[g.Angle],[]));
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
