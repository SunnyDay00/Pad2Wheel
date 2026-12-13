namespace G7Pro;

// Distinct WPF frame callbacks, not sensor rate or an estimate of monitor scan-out.
internal sealed class PresentationMeter
{
    private long since, lastStamp, lastPose;
    private int frames, skipped;
    internal double Fps { get; private set; }
    internal double ReceiveToFrameMs { get; private set; } = -1;
    internal int Skipped { get; private set; }
    internal bool Tick(long now, long stamp, long poseAt, double ticksPerSecond)
    {
        if (stamp == lastStamp && since != 0) return false;
        lastStamp = stamp;
        if (since == 0) since = now;
        else frames++;
        if (poseAt > 0 && now >= poseAt)
        {
            if (poseAt == lastPose) skipped++;
            else ReceiveToFrameMs = (now - poseAt) * 1000.0 / ticksPerSecond;
        }
        else ReceiveToFrameMs = -1;
        lastPose = poseAt;
        if (now - since >= ticksPerSecond)
        {
            Fps = frames * ticksPerSecond / (now - since);
            Skipped = skipped;
            frames = skipped = 0;
            since = now;
        }
        return true;
    }
}
