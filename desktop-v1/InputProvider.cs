#nullable enable
using System.Collections.Frozen;
using G7Probe;

namespace G7Pro.Extensions;

// Reserved contracts only. Nothing here is registered with Channels, DeviceMap or vJoy.
// Names are scoped to the bound provider, e.g. "LT", "RT" or "handbrake".
internal enum SourceHealth { Offline, Ready, Stale, Ambiguous, Fault }
internal readonly record struct SampleClock(long ReceivedAt, long Sequence, double? DeviceMilliseconds);
internal readonly record struct RawMotion(Frame SixAxes, double? CumulativeDegrees);

internal sealed class ProviderSample
{
    internal SampleClock Clock { get; }
    internal SourceHealth Health { get; }
    internal FrozenDictionary<string, double> Axes { get; }
    internal FrozenDictionary<string, byte> Buttons { get; }
    internal RawMotion? Motion { get; }

    internal ProviderSample(SampleClock clock, SourceHealth health, IReadOnlyDictionary<string, double> axes,
        IReadOnlyDictionary<string, byte> buttons, RawMotion? motion = null)
    {
        Clock = clock;
        Health = health;
        Motion = motion;
        Axes = axes.ToFrozenDictionary(StringComparer.Ordinal);
        Buttons = buttons.ToFrozenDictionary(StringComparer.Ordinal);
        if (Axes.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || !double.IsFinite(pair.Value) || Math.Abs(pair.Value) > 1))
            throw new ArgumentOutOfRangeException(nameof(axes));
        if (Buttons.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value > 1))
            throw new ArgumentOutOfRangeException(nameof(buttons));
    }
}

internal abstract class InputProvider : IDisposable
{
    internal abstract string DeviceId { get; }
    internal abstract void Open(CancellationToken token);
    // Read latest without blocking. ReceivedAt uses the host Stopwatch clock, never device time.
    internal abstract ProviderSample Read(long now);
    public abstract void Dispose();
}

// Future serial JSON devices and USB HID peripherals respectively. No transports opened.
internal abstract class SerialProtocolProvider : InputProvider { }
internal abstract class GenericHIDProvider : InputProvider { }

internal enum AuxiliarySource { FollowMainController = 0, ExplicitDevice }
internal readonly record struct ShifterHandbrakeBinding(AuxiliarySource Source, string? DeviceId);

// Future stage: after channel merging, before final safety gate and vJoy write.
// A mapping must never create input from a stale/disconnected provider or latch across resets.
internal readonly record struct AxisButtonRule(string DeviceId, string Axis, string Button, double Press, double Release);
internal interface IAxisButtonMapper
{
    ProviderSample Apply(ProviderSample merged, IReadOnlyList<AxisButtonRule> rules);
    void Reset();
}
