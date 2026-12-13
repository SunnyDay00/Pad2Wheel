using G7Probe;

namespace G7Pro;

// A manual press belongs to one authenticated socket and expires even if the control
// worker stalls. Never infer successful centering from Stage == 4 (it may already be 4).
internal sealed class RemoteCenter(long id, long pressedAt, CancellationToken connection, int? issuedEpoch = null)
{
    internal long Id => id;
    private volatile string state = "queued";
    internal string State => state;
    // Bind at receipt, not the first control tick after a possible interruption.
    private int? epoch = issuedEpoch;
    private double? origin;
    private readonly object sync = new();

    internal void Cancel(string reason = "cancelled")
    {
        lock (sync) if (state == "queued") state = reason;
    }

    internal void Process(DriveSession session, long now, bool fresh, Pad pad)
    {
        lock (sync)
        {
            if (state != "queued") return;
            if (connection.IsCancellationRequested || (epoch ??= session.CenterEpoch) != session.CenterEpoch)
            { state = "cancelled"; return; }
            if (Frame.Seconds(now, pressedAt) >= .75) { state = "expired"; return; }
            string gate = session.CenterGate(fresh, pad);
            if ((gate is "moving" or "ready") && session.PhoneAngle is double angle)
            {
                origin ??= angle;
                if (Math.Abs(angle - origin.Value) > 2 || session.Latest.Gyro.Length > 30)
                { state = "moving"; return; }
                // A tap can shake the mounted phone. While waiting for initial center only,
                // allow the normal 300 ms stability test to complete. Never arm on a turn.
                if (gate == "moving" && session.Stage == 3) return;
            }
            if (gate != "ready") { state = gate; return; }
            state = session.Center(fresh, pad) ? "accepted" : "moving";
        }
    }
}

// The desktop engine and the loopback verification harness consume this same mailbox.
// At most one explicit press can be pending; UI commands take precedence.
internal sealed class CenterMailbox
{
    private RemoteCenter current;
    internal void Submit(RemoteCenter press) => Interlocked.Exchange(ref current, press)?.Cancel();
    internal void Cancel(string reason = "cancelled") => Interlocked.Exchange(ref current, null)?.Cancel(reason);
    internal void Process(DriveSession session, long now, bool fresh, Pad pad)
    {
        var press = Volatile.Read(ref current);
        if (press == null) return;
        press.Process(session, now, fresh, pad);
        if (press.State != "queued") Interlocked.CompareExchange(ref current, null, press);
    }
}
