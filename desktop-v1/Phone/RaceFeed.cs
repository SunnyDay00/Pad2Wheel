using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace G7Pro;

// Optional display-only FH4 Data Out. No control-thread reads, no vibration and no forwarding.
internal sealed record RaceStatus(string State, int? Kmh = null, int? Rpm = null, int? Limit = null, int? Gear = null);
internal readonly record struct RacePacket(uint Timestamp, RaceStatus Status)
{
    internal static bool TryRead(ReadOnlySpan<byte> data, out RacePacket value)
    {
        value = default;
        // Same Horizon-specific lengths and offsets as FH4-震动试验-Xbox/Trial.cs.
        // RPM uses the common Data Out header. Do not treat other layouts as Horizon 4.
        if (data.Length is not (323 or 324)) return false;
        int driving = BinaryPrimitives.ReadInt32LittleEndian(data);
        uint timestamp = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        if (driving == 0) { value = new(timestamp, new("paused")); return true; }
        if (driving != 1) return false;
        float limit = BinaryPrimitives.ReadSingleLittleEndian(data[8..]);
        float rpm = BinaryPrimitives.ReadSingleLittleEndian(data[16..]);
        float speed = BinaryPrimitives.ReadSingleLittleEndian(data[256..]);
        int gear = data[319];
        if (!float.IsFinite(speed) || speed is < 0 or > 180 || gear > 11 ||
            !float.IsFinite(limit) || limit is < 1 or > 50000 ||
            !float.IsFinite(rpm) || rpm is < 0 or > 50000 || rpm > limit * 1.3f) return false;
        value = new(timestamp, new RaceStatus("live", (int)Math.Round(speed * 3.6),
            (int)Math.Round(rpm), (int)Math.Round(limit), gear));
        return true;
    }
}

// Owned and disposed by one authenticated dashboard session, polled at the display cadence.
// Busy or malformed telemetry is never a reason to interrupt steering.
internal sealed class RaceFeed(int port = RaceFeed.Port) : IDisposable
{
    internal const int Port = 31364;
    private readonly byte[] buffer = new byte[1024];
    private Socket receiver;
    private static readonly RaceStatus Waiting = new("waiting");
    private RaceStatus current = Waiting;
    private long receivedAt, lastPoll, retryAfter;
    private uint? timestamp;
    internal IPEndPoint Endpoint => receiver?.LocalEndPoint as IPEndPoint;
    private static bool Expired(long now, long before) => now - before >= Stopwatch.Frequency / 4;
    internal RaceStatus Poll(Telemetry view, bool enabled, long now)
    {
        if (!enabled || !view.Running || view.Game != "fh4" ||
            !string.Equals(view.Foreground, "ForzaHorizon4.exe", StringComparison.OrdinalIgnoreCase))
        {
            Dispose();
            return enabled ? Waiting : new("off");
        }
        if (now < retryAfter) return new("busy");
        try
        {
            if (receiver != null && Expired(now, lastPoll)) Dispose(); // never drain a suspended application's backlog
            if (receiver == null)
            {
                receiver = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                receiver.ExclusiveAddressUse = true;
                receiver.Blocking = false;
                receiver.Bind(new IPEndPoint(IPAddress.Loopback, port));
            }
            lastPoll = now;
            int count = 0;
            while (receiver.Poll(0, SelectMode.SelectRead))
            {
                if (++count > 24) { Dispose(); return new("stale"); }
                int size = receiver.Receive(buffer);
                if (!RacePacket.TryRead(buffer.AsSpan(0, size), out var packet)) continue;
                if (packet.Status.State == "paused")
                {
                    current = packet.Status;
                    timestamp = packet.Timestamp;
                    receivedAt = now;
                    continue;
                }
                // A replay does not extend freshness. Signed deltas allow uint wrap.
                if (timestamp is { } prior && unchecked((int)(packet.Timestamp - prior)) <= 0) continue;
                current = packet.Status;
                timestamp = packet.Timestamp;
                receivedAt = now;
            }
            if (timestamp.HasValue && Expired(now, receivedAt))
            {
                current = new("stale");
                if (now - receivedAt >= 2 * Stopwatch.Frequency) Dispose(); // allow a restarted game clock
            }
            return current;
        }
        catch (Exception e) when (e is SocketException or InvalidOperationException or NotSupportedException)
        {
            Dispose();
            retryAfter = now + 3 * Stopwatch.Frequency;
            return new("busy");
        }
    }
    public void Dispose()
    {
        receiver?.Dispose();
        receiver = null;
        timestamp = null;
        retryAfter = receivedAt = lastPoll = 0;
        current = Waiting;
    }
}
