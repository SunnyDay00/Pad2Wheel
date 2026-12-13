using System.Text.Json.Serialization;

namespace G7Pro;

// Source endpoints, not claims about stable device identity. G7 motion comes from the
// service; XInput cannot distinguish a G7 from another model in the same slot.
[Flags]
internal enum Source { None = 0, G7 = 1, Pad = 2, Phone = 4 }
internal enum Role { Steering, Pedals, Buttons, Dashboard }

internal sealed record DeviceMap(
    [property: JsonRequired] int Version,
    [property: JsonRequired] Source Devices,
    [property: JsonRequired] Source Steering,
    [property: JsonRequired] Source Pedals,
    [property: JsonRequired] Source Buttons,
    [property: JsonRequired] Source Dashboard)
{
    internal static readonly Source[] Supported = [Source.G7, Source.Pad, Source.Phone];
    internal static readonly Role[] Roles = Enum.GetValues<Role>();
    internal static readonly DeviceMap Empty = new(1, 0, 0, 0, 0, 0);
    internal static readonly DeviceMap Default = new(1, Source.G7 | Source.Pad, Source.G7, Source.Pad, Source.Pad, 0);
    internal bool UsesPhone => Steering == Source.Phone || Dashboard == Source.Phone;
    internal bool Valid => Version == 1 && (Devices & ~(Source.G7 | Source.Pad | Source.Phone)) == 0 &&
        Roles.All(role => this[role] == Source.None || Has(this[role]) && Can(this[role], role));
    internal bool CanStart => Valid && Steering != Source.None;
    internal bool Has(Source s) => Supported.Contains(s) && Devices.HasFlag(s);
    internal static bool Can(Source s, Role role) => role switch
    {
        Role.Steering => s is Source.G7 or Source.Phone,
        Role.Pedals or Role.Buttons => s == Source.Pad,
        Role.Dashboard => s == Source.Phone,
        _ => false
    };
    internal Source this[Role role] => role switch
    {
        Role.Steering => Steering, Role.Pedals => Pedals, Role.Buttons => Buttons, Role.Dashboard => Dashboard,
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };
    internal DeviceMap Assign(Role role, Source s)
    {
        if (s != Source.None && (!Has(s) || !Can(s, role))) throw new InvalidOperationException("此设备无法提供这个通道。");
        return role switch
        {
            Role.Steering => this with { Steering = s }, Role.Pedals => this with { Pedals = s },
            Role.Buttons => this with { Buttons = s }, Role.Dashboard => this with { Dashboard = s },
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
    }
    internal DeviceMap Add(Source s)
    {
        if (!Supported.Contains(s) || Has(s)) throw new InvalidOperationException("设备已存在或不受支持。");
        return this with { Devices = Devices | s };
    }
    internal DeviceMap Remove(Source s)
    {
        if (!Has(s)) throw new InvalidOperationException("设备不存在。");
        var next = this with { Devices = Devices & ~s };
        foreach (var role in Roles.Where(r => this[r] == s)) next = next.Assign(role, Source.None);
        return next;
    }
    internal ChannelSetup Bind(PhoneInput phone)
    {
        if (!CanStart) throw new InvalidOperationException("请在「设备与通道」指定转向来源。");
        if (Steering == Source.Phone && phone == null) throw new InvalidOperationException("请先在首页连接手机。");
        return new(Steering == Source.Phone ? ChannelSetup.PhoneMotion : ChannelSetup.G7ProMotion,
            Pedals == Source.Pad ? ChannelSetup.XInputTriggers : ChannelSetup.Off,
            Buttons == Source.Pad ? ChannelSetup.XInputButtons : ChannelSetup.Off,
            Dashboard == Source.Phone, Steering == Source.Phone ? phone : null);
    }
}
