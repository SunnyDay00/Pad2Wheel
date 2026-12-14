using System.Buffers.Binary;
using System.Diagnostics;
using G7Pro.Extensions;
using G7Probe;
namespace G7Pro;

internal static partial class Verification
{
    static async Task TestMatrix(string folder)
    {
        static byte[] Packet(uint seq,short z=64)
        {
            var p=new byte[14];
            BinaryPrimitives.WriteUInt32LittleEndian(p,seq);
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4),seq*20);
            BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(8),-64);
            BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(12),z);
            return p;
        }
        var g=new Gyro();
        g.Begin(2,false);
        for(uint i=0;i<100;i++)g.Feed(Packet(i),i*20);
        Require(g.Ready&&g.X==-1&&g.Z==1&&g.Angle==0,"bias and signed");
        g.Feed(Packet(100,6464),2000);
        Require(g.Angle==2,"integration");
        for(uint i=101;i<160;i++)g.Feed(Packet(i,6464),i*20);
        Require(g.Angle==90,"clamp");
        g.Feed(Packet(159),3200);
        Require(!g.Ready&&!g.Fresh(3200),"replay");
        g.Begin(2,true);g.Feed(Packet(0,400),0);
        Require(g.Count==0&&!g.Ready,"calibration motion");
        g.Begin(2,true);
        for(uint i=0;i<100;i++)g.Feed(Packet(i),i*20);
        g.Feed(Packet(100,6464),2000);
        Require(g.Angle==-2&&g.Fresh(2199)&&!g.Fresh(2200)&&!g.Ready,"invert and expiry");
        g.Feed([1],2300);
        Require(!g.Fresh(2300),"malformed");
        var map=MatrixHub.Assign(DeviceMap.Default);
        foreach(var name in new[]{"Pad2Wheel.exe","PAD2WHEEL.EXE","G7Pro.exe","G7Pro.Motion.exe","race.exe"})
        {
            var profile=new GameProfile("sample","Sample",name,true,360,0,"linear",false,0,false);
            var routing=new Routing([profile],true,"sample");
            Require((routing.Match(name)!=null)==(name=="race.exe"),"process filter "+name);
        }
        var copy=System.Text.Json.JsonSerializer.Deserialize<DeviceMap>(System.Text.Json.JsonSerializer.Serialize(map));
        Require(copy.CanStart&&copy.UsesPad&&copy.Steering==Source.External&&copy.Pedals==Source.Pad&&copy.Buttons==Source.Pad,"persistence");
        var (source,mixer)=Channels.Create(copy.Bind(null),true,new XInputPad(()=>{},(out Pad pad,out bool ambiguous)=>{
            pad=new Pad{Throttle=133,Brake=11,Buttons=1};ambiguous=false;return true;
        }));
        Require(source is AbsoluteSource,"motion source");
        using var bus=mixer.Bus;
        MatrixHub.Sensor.Begin(2,false);
        for(uint i=0;i<100;i++)MatrixHub.Feed(Packet(i));
        bus.Open(default);mixer.Pedals.Open();mixer.Buttons.Open();source.Open(default);
        await Task.Delay(40);
        Require(mixer.Read(Stopwatch.GetTimestamp(),out var pad,out _)&&pad.Throttle==133&&pad.Brake==11,"Xbox");
        var session=new DriveSession(false,true);
        source.Drain(f=>session.AcceptAbsolute(f,((AbsoluteSource)source).Degrees));
        Require(!session.Center(true,pad)&&session.Center(true,default),"release to center");
        MatrixHub.Feed(Packet(100,6464));
        await Task.Delay(40);
        Require(mixer.Read(Stopwatch.GetTimestamp(),out _,out _)&&Math.Abs(bus.Steering.Degrees-4)<1e-8,"turn routed");
        await Task.Delay(230);
        Require(!mixer.Read(Stopwatch.GetTimestamp(),out _,out _)&&!MatrixHub.Sensor.Ready,"stale bus");
        session.Lost("test");
        Require(!session.MaySend(true,default),"center required");
        MatrixHub.Feed(Packet(101));
        Require(!mixer.Read(Stopwatch.GetTimestamp(),out _,out _),"cannot revive");
        using var fw=File.OpenRead(Path.Combine(folder,"MatrixGyro.bin"));
        using var tool=File.OpenRead(Path.Combine(folder,"esptool.exe"));
        MatrixFlash.Check(fw,MatrixFlash.Firmware);MatrixFlash.Check(tool,MatrixFlash.Tool);
        bool bad=false;
        try{MatrixFlash.Check(new MemoryStream([1]),MatrixFlash.Firmware);}catch(InvalidDataException){bad=true;}
        Require(bad,"tamper");
        Require(MatrixFlash.Args("COM12",true).SequenceEqual("--chip esp32s3 --port COM12 --baud 460800 --after hard_reset write_flash 0x0 MatrixGyro.bin".Split(' ')),"write");
        Require(MatrixFlash.Args("COM3",false).Last()=="flash_id"&&!MatrixFlash.Matches("ESP32-S3 Detected flash size: 8MB")&&
            !MatrixFlash.Matches("ESP32-C3 Detected flash size: 4MB")&&MatrixFlash.Matches("ESP32-S3 Detected flash size: 4MB"),"probe");
        bad=false;try{MatrixFlash.Args("COM3 --erase-all",true);}catch(InvalidDataException){bad=true;}
        Require(bad,"invalid port");
        Console.WriteLine("PASS Matrix BLE frames, calibration, steering, XInput, centering, timeout, reconnect gate, port, SHA256 and esptool arguments");
    }
}
