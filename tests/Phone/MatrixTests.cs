using System.Buffers.Binary;
using System.Diagnostics;
using G7Pro.Extensions;
using G7Probe;
namespace G7Pro;

internal static partial class Verification
{
    static async Task TestMatrix(string folder)
    {
        static byte[] Packet(uint seq,short z=64,short x=-64,short y=0)
        {
            var p=new byte[14];
            BinaryPrimitives.WriteUInt32LittleEndian(p,seq);
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4),seq*20);
            BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(8),x);
            BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(10),y);
            BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(12),z);
            return p;
        }
        Require(MatrixFramer.Crc("123456789"u8)==0x29b1,"CCITT-FALSE reference");
        byte[] SerialPacket(uint n)
        {
            var payload=Packet(n);
            byte[] bytes=[.. "MGY1"u8, ..payload, 0, 0];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(18),MatrixFramer.Crc(payload));
            return bytes;
        }
        var corrupt=SerialPacket(4);
        corrupt[6]^=0x42;
        byte[] stream=[.. "boot log\r\nMG"u8, ..SerialPacket(2)[..9], ..SerialPacket(3), ..corrupt, ..SerialPacket(5)];
        for(int size=1;size<=stream.Length;size++)
        {
            var decoder=new MatrixFramer();
            List<byte[]> frames=[];
            foreach(var chunk in stream.Chunk(size))decoder.Push(chunk,frames.Add);
            Require(frames.Count==2 && frames[0].SequenceEqual(Packet(3)) && frames[1].SequenceEqual(Packet(5)),
                "serial framing, resync, CRC and arbitrary read boundaries");
        }
        foreach (var first in new[]{ MatrixPath.Usb, MatrixPath.Bluetooth })
        {
            var second=first==MatrixPath.Usb?MatrixPath.Bluetooth:MatrixPath.Usb;
            long start=MatrixHub.Sequence;
            for(uint i=0;i<100;i++)
            {
                Require(MatrixHub.Receive(first,Packet(i),2,false),"active source");
                Require(!MatrixHub.Receive(second,Packet(i),2,false),"duplicate ignored");
            }
            Require(MatrixHub.Sensor.Ready && MatrixHub.Sequence==start+100,"dual transport single integration");
            MatrixHub.Disconnect(second,"standby disconnected");
            Require(MatrixHub.Sensor.Ready,"standby does not interrupt active stream");
            var epoch=MatrixHub.Sensor.Epoch;
            MatrixHub.Disconnect(first,"active disconnected");
            Require(MatrixHub.Receive(second,Packet(100),2,false) && MatrixHub.Sensor.Ready &&
                MatrixHub.Sensor.Epoch!=epoch,"first valid frame on other transport is ready without rearming output");
            MatrixHub.Disconnect(second,"test complete");
        }
        var g=new Gyro();
        g.Begin(2,false);
        for(uint i=0;i<100;i++)g.Feed(Packet(i),i*20);
        Require(g.Ready&&g.Raw.X==-1&&g.Raw.Z==1&&g.Angle==0,"bias and signed");
        g.Feed(Packet(100,6464),2000);
        Require(g.Angle==2,"integration");
        for(uint i=101;i<160;i++)g.Feed(Packet(i,6464),i*20);
        Require(g.Angle==90,"clamp");
        g.Feed(Packet(159),3200);
        Require(!g.Ready&&!g.Fresh(3200),"replay");
        g.Feed(Packet(160),3220);
        Require(g.Ready && g.Angle==0,"resume immediately after broken sequence");
        g.Begin(2,true);g.Feed(Packet(0,-19,456,539),0);
        Require(g.Ready && g.Fresh(0) && g.Angle==0,"online on first frame with nonzero bias");
        g.Feed(Packet(1,25,456,539),20);
        g.Feed(Packet(2,-19,456,539),40);
        Require(g.Angle==0,"isolated noise does not turn");
        g.Begin(0,false);
        for(uint i=0;i<100;i++)g.Feed(Packet(i,-19,456,539),i*20);
        g.Feed(Packet(100,-19,6856,539),2000);
        for(uint i=101;i<301;i++)g.Feed(Packet(i,-19,462,539),i*20);
        Require(g.Ready&&g.Angle==2&&g.Rates.LengthSquared()==0,"biased X axis and held turn");
        g.Begin(2,false);
        g.Feed(Packet(0,6400,0,1600),0);
        Require(g.Ready && g.Rates.Z==100,"moving first frame is visible");
        g.Feed(Packet(1,6400,0,1600),20);
        Require(g.Angle==2 && g.Center(20,true)=="ready" && g.Angle==0,"zero immediately while moving");
        g.Feed(Packet(2,6400,0,1600),40);
        Require(g.Angle==2,"zero does not learn movement as bias");
        Require(g.Center(250,true)=="input" && g.Angle==0,"offline zero never arms stale input");
        g.Feed(Packet(10,6400,0,1600),310);
        Require(g.Ready && g.Angle==0,"first frame after outage starts at zero");
        g.Begin(2,true);
        for(uint i=0;i<100;i++)g.Feed(Packet(i),i*20);
        g.Feed(Packet(100,6464),2000);
        Require(g.Angle==-2&&g.Fresh(2199)&&!g.Fresh(2200)&&!g.Ready,"invert and expiry");
        g.Feed([1],2300);
        Require(!g.Fresh(2300),"malformed");
        var map=MatrixHub.Assign(DeviceMap.Default);
        var legacy=DeviceMap.Default.Register([new Port("matrix","MatrixGyro",new Descriptor(1,"MatrixGyro",[new Axis("Turn",-90,90,0)],[]))])
            .Route(Role.Steering,new Binding(Role.Steering,"MatrixGyro","Turn",0,Reverse:true,Degrees:540));
        var upgraded=MatrixHub.Upgrade(legacy);
        Require(upgraded.Valid && MatrixHub.Selected(upgraded) is {Input:"Z",Reverse:true,Degrees:540},
            "legacy Turn keeps direction, range and default Z axis");
        var changed=MatrixHub.Steer(upgraded,"X");
        Require(changed.Valid && MatrixHub.Selected(changed) is {Input:"X",Reverse:true,Degrees:540},"switch physical axis");
        g.Begin(2,false);
        for(uint i=0;i<100;i++)g.Feed(Packet(i),i*20);
        g.Feed(Packet(100,6464,3136,-1600),2000);
        Require(g.Snapshot().SequenceEqual([1d,-.5d,2d]) && g.Preview(1,true)==.5,"independent XYZ angles");
        g.Zero();
        Require(g.Snapshot().All(a=>a==0),"zero all axes");
        SteeringAxis Learn(short x,short y,short z)
        {
            var gyro=new Gyro();
            uint index=0;
            void Rotate(int frames,int direction)
            {
                for(int i=0;i<frames;i++,index++)
                    gyro.Feed(Packet(index,(short)(64+direction*z*64),(short)(-64+direction*x*64),
                        (short)(direction*y*64)),index*20);
            }
            gyro.Begin(2,false);
            Rotate(100,0);
            var sweep=new MountCalibration(gyro,gyro.Last);
            Rotate(45,1);Rotate(15,0);
            sweep.Update(gyro,gyro.Last);
            Require(sweep.Returning && sweep.Result==null,"stop at right before returning");
            Rotate(45,-1);Rotate(15,0);
            sweep.Update(gyro,gyro.Last);
            var axis=sweep.Result;
            Require(axis is {Valid:true},"learn rigid rotation axis");
            gyro.Zero();
            Rotate(45,1);
            Require(Math.Abs(gyro.Mixed(axis)-45)<.001,"tilted mount +45 degrees");
            Rotate(90,-1);
            Require(Math.Abs(gyro.Mixed(axis)+45)<.001,"tilted mount -45 degrees");
            Require(gyro.Center(gyro.Last,true)=="ready" && gyro.Mixed(axis)==0,"zero without waiting for rest");
            Rotate(15,0);
            Require(gyro.Center(gyro.Last,true)=="ready" && gyro.Snapshot(axis).All(v=>v==0),
                "manual zero clears the chosen and mixed angle without changing bias");
            return axis;
        }
        var xy=Learn(30,40,0);
        Require(Math.Abs(xy.X-.6)<.0001 && Math.Abs(xy.Y-.8)<.0001 &&
            Math.Abs(xy.Project(new(-40,30,0)))<.001,"XY projection excludes perpendicular motion");
        var tilted=Learn(24,32,-30);
        Require(Math.Abs(tilted.Z+.6)<.0001,"full 3D tilt");
        bool rejected=false;
        try { SteeringAxis.Fit(new(30,30,0),60); } catch(InvalidOperationException) { rejected=true; }
        Require(rejected,"reject a bent or wandering calibration path");
        var mixedMap=MatrixHub.CalibrateMount(map,tilted);
        var savedMix=System.Text.Json.JsonSerializer.Deserialize<DeviceMap>(System.Text.Json.JsonSerializer.Serialize(mixedMap));
        Require(savedMix.Valid && MatrixHub.Mount(savedMix)==tilted &&
            MatrixHub.Selected(savedMix).Input==MatrixHub.Mixed && savedMix.Pedals==Source.Pad && savedMix.Buttons==Source.Pad,
            "persisted steering axis preserves pedal and button assignments");
        Require(RoutingDraft.Pins(savedMix).Contains(RoutingDraft.Pin.Mixed) &&
            !RoutingDraft.Pin.Mixed.Supports(map,Role.Steering),"mixed pin requires learned orientation");
        var corruptMount=savedMix.Register([MatrixHub.Endpoint with {Mount=new(0,0,0)}]);
        Require(!corruptMount.Valid,"reject invalid axis");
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
        MatrixHub.Feed(Packet(100,6464,3136,-1600));
        await Task.Delay(40);
        Require(mixer.Read(Stopwatch.GetTimestamp(),out _,out _)&&Math.Abs(bus.Steering.Degrees-4)<1e-8,"turn routed");
        foreach(var (axis,expected) in new[]{("X",2d),("Y",-1d),("Z",4d)})
        {
            var selection=MatrixHub.Steer(copy,axis);
            using var selected=new ExtensionBus(selection.Hardware,null);
            selected.Open(default);
            var now=Stopwatch.GetTimestamp();
            Pad reading=default;
            bool ambiguous=false;
            while(!selected.Apply(Stopwatch.GetTimestamp(),ref reading,ref ambiguous) &&
                Stopwatch.GetElapsedTime(now).TotalMilliseconds<60) await Task.Delay(2);
            Require(Math.Abs(selected.Steering.Degrees-expected)<1e-8,"mapped "+axis+" to vJoy steering");
        }
        await Task.Delay(230);
        Require(!mixer.Read(Stopwatch.GetTimestamp(),out _,out _)&&!MatrixHub.Sensor.Ready,"stale bus");
        session.Lost("test");
        Require(!session.MaySend(true,default),"center required");
        MatrixHub.Feed(Packet(101));
        Require(!mixer.Read(Stopwatch.GetTimestamp(),out _,out _),"cannot revive");
        using(var live=new ExtensionBus(savedMix.Hardware,null))
        {
            MatrixHub.Sensor.Begin(1,false);
            for(uint i=0;i<100;i++)MatrixHub.Feed(Packet(i));
            live.Open(default);
            var drive=new DriveSession(false,true,live.CenterMatrix);
            async Task Sample()
            {
                await Task.Delay(25);
                Pad reading=default;
                bool conflict=false;
                Require(live.Apply(Stopwatch.GetTimestamp(),ref reading,ref conflict),"valid Matrix input");
                live.Steering.Drain(f=>drive.AcceptAbsolute(f,live.Steering.Degrees));
            }
            await Sample();
            for(uint i=100;i<145;i++)MatrixHub.Feed(Packet(i,64-30*64,-64+24*64,32*64));
            await Sample();
            Require(Math.Abs(drive.Preview.Value-90)<.01 && drive.Center(true,new Pad{Throttle=40}) && drive.Angle==0,
                "reset 90 degrees immediately under load");
            Require(!drive.MaySend(true,new Pad{Throttle=40}),"reset does not bypass the output gate");
            for(uint i=145;i<160;i++)MatrixHub.Feed(Packet(i));
            await Sample();
            Require(!drive.Center(false,default) && drive.Center(true,new Pad{Throttle=40}) &&
                drive.Center(true,new Pad{Buttons=1}) && drive.CenterGate(true,default)=="ready","buttons and pedals do not prevent zero");
            long pending=Stopwatch.GetTimestamp();
            Require(drive.Center(true,default) && drive.Stage==4 && drive.Angle==0 &&
                !drive.AcceptAbsolute(new Frame(pending,default,default),90),"accept far-from-zero, exclude queued old frame");
            MatrixHub.Feed(Packet(160));
            await Sample();
            Require(drive.Angle==0,"no jump on next sensor frame");
            for(uint i=161;i<191;i++)MatrixHub.Feed(Packet(i,64+30*64,-64-24*64,-32*64));
            for(uint i=191;i<206;i++)MatrixHub.Feed(Packet(i));
            await Sample();
            Require(Math.Abs(drive.Angle+60)<.01 && drive.Center(true,default) && drive.Angle==0,
                "repeat reset during driving");
            var fixedAxis=new DriveSession(false,true);
            fixedAxis.AcceptAbsolute(new Frame(Stopwatch.GetTimestamp(),default,default),10);
            Require(!fixedAxis.Center(true,default),"keep ordinary absolute axis center guard");
        }
        Console.WriteLine("PASS: XY, tilted XYZ, persistence, direction, drift reset, stale frame and output guards.");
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
        Console.WriteLine("PASS Matrix USB framing/CRC, BLE, dual transport, handover, calibration, steering, timeout, port and firmware hashes");
    }
}
