using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace G7Pro;

internal static partial class Verification
{
    private static void TestRace()
    {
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
        Console.WriteLine("PASS: FH4 loopback, 323/324, unit conversion, bad fields, exclusive bind, reordering, pause/stale and recovery");
    }
}
