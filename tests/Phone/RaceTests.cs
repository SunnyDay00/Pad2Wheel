using System.Buffers.Binary;
using G7Probe;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace G7Pro;

internal static partial class Verification
{
    private static void TestGripPreferences()
    {
        string folder = Path.Combine(Path.GetTempPath(),"p2w-grip-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var settings = Path.Combine(folder,"settings.json");
            File.WriteAllText(settings,"""{"Schema":1,"Preferences":{"Light":true,"Freeze":false,"Hotkey":"H","Selected":"fh4","AutoSwitch":false}}""");
            var previous = Profiles.Json(Profiles.Forza with { Range=540, Deadzone=3.5, Curve="soft" });
            var old = System.Text.Json.Nodes.JsonNode.Parse(previous);
            old["Profile"].AsObject().Remove("GripFeedback");
            string gameFile = Path.Combine(folder,"game-fh4.json");
            File.WriteAllText(gameFile,old.ToJsonString());
            var initial = new Profiles(folder);
            var profile = initial.Games.First(g => g.Id=="fh4");
            Require(initial.Settings.GripFeedback && initial.Settings.Hotkey=="H" && !initial.Settings.AutoSwitch &&
                profile.GripFeedback==null && profile.Range==540 && profile.Curve=="soft" && profile.Deadzone==3.5,
                "legacy defaults and custom fields");
            Require(!File.ReadAllText(gameFile).Contains("GripFeedback") && !File.ReadAllText(settings).Contains("GripFeedback"),
                "no migration writes");
            foreach (var global in new[]{false,true})
            foreach (bool? mode in new bool?[]{null,false,true})
            {
                initial.Save(initial.Settings with { GripFeedback=global });
                initial.Save(profile with { GripFeedback=mode });
                var now = new Profiles(folder);
                var rules = new Routing(now.Games.ToArray(),now.Settings.AutoSwitch,now.Settings.Selected,now.Settings.GripFeedback);
                var match = rules.Match("ForzaHorizon4.exe");
                Require(match == (profile with { GripFeedback=mode }) && rules.WantsGrip(match)==(mode ?? global) &&
                    !rules.WantsGrip(rules.Match("other.exe")) && !rules.WantsGrip(match with {Allowed=false}), "grip override matrix");
            }
        }
        finally { Directory.Delete(folder,true); }
        bool connected = true;
        var fake = new XInputPad(()=>{},(out Pad value,out bool ambiguous)=>{value=default; ambiguous=false; return connected;},()=>2);
        var routed = Channels.Create(ChannelSetup.Default,true,fake).Mixer;
        var unused = Channels.Create(new ChannelSetup(Pedals:ChannelSetup.Off, Buttons:ChannelSetup.Off),true,fake).Mixer;
        Require(routed.GripSlot==-1,"must bind first");
        routed.Pedals.Open(); routed.Buttons.Open();
        Require(routed.GripSlot==2 && unused.GripSlot==-1,"only explicitly routed slot");
        connected=false;
        routed.Read(42,out _,out _);
        connected=true;
        routed.Read(43,out _,out _);
        Require(routed.GripSlot==-1, "lost slot not silently rebound");
        string id=@"HID\VID_045E&PID_02FF&IG_00\A";
        Require(GripTarget.Unique([id])==id && GripTarget.Unique([])==null && GripTarget.Unique([id,id+"2"])==null &&
            GripTarget.UsbChain([@"USB\VID_X",@"USB\ROOT_HUB30"]) && !GripTarget.UsbChain([@"USB\VID_X",@"ROOT\VIRTUAL"]),
            "no missing, ambiguous or virtual USB chain");
        Console.WriteLine("PASS: legacy settings, global default, all game overrides, routing and physical target checks");
    }

    private static void TestRace()
    {
        TestGripPreferences();
        var data = new byte[324];
        void Write(int offset, float value) => BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(offset), value);
        void Stamp(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), value);
        data[0] = 1;
        Stamp(123);
        Write(8, 7800);
        Write(12, 750);
        Write(16, 6800);
        Write(256, 50);
        data[319] = 4;
        Require(RacePacket.TryRead(data, out var packet) && packet.Timestamp == 123 &&
            packet.Status == new RaceStatus("live", 180, 6800, 7800, 4), "FH4 dashboard offsets, units and RPM");
        Require(RacePacket.TryRead(data.AsSpan(0, 323), out _) &&
            !RacePacket.TryRead(data.AsSpan(0, 311), out _), "reject foreign telemetry");
        data[319] = 12;
        Require(!RacePacket.TryRead(data, out _), "invalid gear");
        data[319] = 4;
        foreach (int offset in new[] { 8, 16, 256 })
        {
            var before = BitConverter.ToSingle(data, offset);
            foreach (var value in new[] { float.NaN, float.PositiveInfinity, -1, 99999 })
            {
                Write(offset, value);
                Require(!RacePacket.TryRead(data, out _), "reject invalid float");
            }
            Write(offset, before);
        }
        var game = new Telemetry("fixture", Running:true, Game:"fh4", Foreground:"ForzaHorizon4.exe");
        var other = game with { Foreground = "eurotrucks2.exe" };
        long now = Stopwatch.GetTimestamp();
        long At(int ms) => now + ms * Stopwatch.Frequency / 1000;
        using var feed = new RaceFeed(0);
        using var sender = new UdpClient(AddressFamily.InterNetwork);
        Require(feed.Poll(game, false, now).State == "off" && feed.Endpoint == null &&
            feed.Poll(other, true, now).State == "waiting" && feed.Endpoint == null, "no unrelated listener");
        Require(feed.Poll(game, true, now).State == "waiting" && feed.Endpoint.Address.Equals(IPAddress.Loopback), "bind only loopback");
        using var duplicate = new RaceFeed(feed.Endpoint.Port);
        Require(duplicate.Poll(game, true, now).State == "busy", "do not share with vibration pilot");
        void Send() => sender.Send(data, data.Length, feed.Endpoint);
        Send();
        Require(SpinWait.SpinUntil(() => feed.Poll(game, true, At(10)).Gear == 4, 1000), "receive live telemetry");
        data[319] = 1;
        Stamp(122); Send();
        Require(feed.Poll(game, true, At(100)).Gear == 4, "no late packet rollback");
        Stamp(123); Send();
        feed.Poll(game, true, At(200));
        Require(feed.Poll(game, true, At(261)).State == "stale" && feed.Poll(game, true, At(262)).Kmh == null, "expiry despite duplicate");
        Stamp(124); data[0] = 0; Send();
        Require(SpinWait.SpinUntil(() => feed.Poll(game, true, At(300)).State == "paused", 1000), "pause blanks data");
        data[0] = 1; Stamp(125); Send();
        Require(SpinWait.SpinUntil(() => feed.Poll(game, true, At(350)).State == "live", 1000), "fresh recovery");
        Require(feed.Poll(other, true, At(380)).Kmh == null && feed.Endpoint == null, "release when game loses focus");
        foreach (int offset in new[] { 180, 184, 188, 192 })
        {
            Write(offset, float.NaN);
            Require(!RacePacket.TryRead(data, out _), "invalid wheel slip");
            Write(offset, -1.25f);
            Require(RacePacket.TryRead(data, out var wheel) && wheel.Slip == 1.25f, "wheel slip offset");
            Write(offset, 0);
        }
        var writes = new List<double>();
        var effects = new RumbleEffects((l, r) => { Require(r == 0 && l is >= 0 and <= .20, "grip bounds"); writes.Add(l); });
        effects.Feed(packet, 0);
        var shift = packet with { Timestamp = 124, Status = packet.Status with { Gear = 5 } };
        effects.Feed(shift, 40);
        effects.Tick(129);
        Require(writes.SequenceEqual([.16]), "90ms shift");
        effects.Tick(130);
        effects.Feed(shift with { Timestamp = 125, Slip = 1.2f }, 145);
        effects.Tick(265);
        Require(writes.SequenceEqual([.16, 0, .20, 0]), "shift and slip stop");
        effects.Feed(shift with { Timestamp = 126, Slip = 1.2f }, 275);
        Require(writes.Count == 4, "no repeated sustained slip");
        effects.Reset();
        effects.Feed(shift with { Timestamp = 127, Slip = 1.2f }, 720);
        effects.Reset();
        Require(writes.Count == 6 && writes[^1] == 0, "cut pulse on loss");
        var valid = game with { Stage = 4, Live = true, Fresh = true, FrameAt = now, PadReady = true, GripEnabled = true };
        Require(RaceHub.Safe(valid, now) && !RaceHub.Safe(valid, At(200)) &&
            !RaceHub.Safe(valid with { Live = false }, now) && !RaceHub.Safe(valid with { PadReady = false }, now) &&
            !RaceHub.Safe(valid with { Foreground = "other" }, now) && !RaceHub.Safe(valid with { GripEnabled=false },now) &&
            !RaceHub.Safe(valid with { Game="ets2" },now) && !RaceHub.Safe(valid with { Stage=3 },now), "no rumble outside live control");
        // Exercise the real single-owner background pump with a local sender and fake motors.
        int slot = 2, level = 0;
        var hub = new RaceHub(0, () => Volatile.Read(ref slot), (index,left) =>
        {
            Require(index == 2, "rumble slot");
            Volatile.Write(ref level,left);
            return 0;
        }, _ => "usb-A");
        var current = valid with {GripEnabled=false};
        using var display = hub.Dashboard();
        display.Read(true);
        static void WaitFor(Func<bool> check,string message) => Require(SpinWait.SpinUntil(check,1500),message);
        using (hub.Run(() => Volatile.Read(ref current) with { FrameAt = Stopwatch.GetTimestamp() },default,2))
        {
            WaitFor(() => hub.Endpoint != null,"dashboard demand opens port");
            var endpoint = hub.Endpoint;
            void Packet(int gear, uint time, bool driving = true)
            {
                data[0] = (byte)(driving ? 1 : 0);
                data[319] = (byte)gear;
                Stamp(time);
                sender.Send(data,data.Length,hub.Endpoint);
            }
            Packet(1,200);
            WaitFor(() => display.Read(true).Gear == 1, "dashboard live");
            Require(level == 0, "dashboard alone without motor");
            Volatile.Write(ref current,valid);
            Thread.Sleep(45);
            Packet(2,201);
            WaitFor(() => display.Read(true).Gear == 2, "shared dashboard");
            Packet(3,202);
            WaitFor(() => Volatile.Read(ref level)>0,"motor receives shift on same receiver");
            Require(hub.Endpoint.Equals(endpoint), "no repeated bind");
            Packet(3,203,false);
            WaitFor(() => Volatile.Read(ref level)==0 && display.Read(true).State=="paused", "pause stops motor");
            Thread.Sleep(215);
            Packet(2,204);
            WaitFor(() => display.Read(true).Gear == 2, "resume");
            Packet(3,205);
            WaitFor(() => Volatile.Read(ref level)>0,"second shift");
            Volatile.Write(ref current,other);
            WaitFor(() => Volatile.Read(ref level)==0 && hub.Endpoint == null, "foreground loss");
            Volatile.Write(ref slot,-1);
            Volatile.Write(ref current,valid);
            WaitFor(() => !hub.Armed, "revoke on disconnect");
        }
        Require(level == 0 && !hub.Armed,"stop at exit");
        foreach (var test in new[]{(bound:-1,actual:2,identity:"usb-A"),(bound:2,actual:-2,identity:"usb-A"),
            (bound:2,actual:1,identity:"usb-A"),(bound:2,actual:2,identity:(string)null)})
        {
            var isolated = new RaceHub(0,()=>test.actual,(_,_)=>{Interlocked.Increment(ref level);return 0;},_=>test.identity);
            using var run = isolated.Run(()=>valid with { FrameAt=Stopwatch.GetTimestamp() },default,test.bound);
            WaitFor(()=>!isolated.Armed,"untrusted target disarmed");
            Require(isolated.Endpoint==null && level==0,"no unsolicited receiver/rumble");
        }
        string signature = "A";
        var swap = new RaceHub(0,()=>2,(_,strength)=>{ if (strength>0) Interlocked.Increment(ref level); return 0; },_=>Volatile.Read(ref signature));
        var selected = valid;
        using (swap.Run(()=>Volatile.Read(ref selected) with { FrameAt=Stopwatch.GetTimestamp() },default,2))
        {
            WaitFor(()=>swap.Endpoint!=null,"motor-only receiver, no phone");
            Volatile.Write(ref selected,valid with {GripEnabled=false});
            WaitFor(()=>swap.Endpoint==null,"disabling grip closes motor-only receiver");
            Volatile.Write(ref selected,valid);
            WaitFor(()=>swap.Endpoint!=null,"override enables motor-only receiver");
            Volatile.Write(ref signature,"B");
            Write(180,1.3f); data[0]=1; Stamp(300);
            sender.Send(data,data.Length,swap.Endpoint);
            WaitFor(()=>!swap.Armed,"replacement in same slot must not rumble");
            Require(level==0,"no nonzero write to replacement");
        }
        Console.WriteLine("PASS: no-phone feedback, disable/re-enable, same-slot replacement guard");
        Console.WriteLine("PASS: shared real UDP pump, fake XInput, pause/focus/device loss and exit");
        Console.WriteLine("PASS: routed grip shifts, slip, stop, bounds and focus gate");
        Console.WriteLine("PASS: FH4 loopback, 323/324, unit conversion, bad fields, exclusive bind, reordering, pause/stale and recovery");
    }
}
