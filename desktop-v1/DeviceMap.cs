using G7Pro.Extensions;
using System.Text.Json.Serialization;

namespace G7Pro;

// G7 motion comes from the dedicated service. A selected XInput slot cannot
// establish whether a controller provides that separate motion stream.
[Flags]
internal enum Source { None = 0, G7 = 1, Pad = 2, Phone = 4, External = 8 }
internal enum Role { Steering, Pedals, Buttons, Dashboard, Auxiliary }

internal sealed record DeviceMap(
    [property: JsonRequired] int Version,
    [property: JsonRequired] Source Devices,
    [property: JsonRequired] Source Steering,
    [property: JsonRequired] Source Pedals,
    [property: JsonRequired] Source Buttons,
    [property: JsonRequired] Source Dashboard, Rack Rig = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GamepadDevice[] Gamepads = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ActiveSlot = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PhoneAdded = false)
{
    internal static readonly Source[] Supported = [Source.G7, Source.Pad, Source.Phone];
    internal static readonly Role[] Roles = Enum.GetValues<Role>();
    internal static readonly DeviceMap Empty = new(1, 0, 0, 0, 0, 0);
    internal static readonly DeviceMap Default = new(1, Source.G7 | Source.Pad, Source.G7, Source.Pad, Source.Pad, 0);
    internal GamepadDevice[] SavedPads => Gamepads ?? [];
    internal GamepadDevice SelectedPad => SavedPads.FirstOrDefault(p => p.Slot == ActiveSlot);
    internal string PadName => SelectedPad?.Label ?? "XInput 手柄 · 自动";
    internal bool UsesPad => Steering == Source.Pad || Pedals == Source.Pad || Buttons == Source.Pad || Hardware.Triggers;
    internal bool UsesPhone => Steering == Source.Phone || Dashboard == Source.Phone;
    // Older files can contain a phone capability flag without a registration
    // or either phone channel. Never infer an unused device from that flag.
    internal DeviceMap RestorePhone()
    {
        if (!Has(Source.Phone) || PhoneAdded) return this;
        return UsesPhone ? this with { PhoneAdded = true } : this with { Devices = Devices & ~Source.Phone };
    }
    internal Rack Hardware => Rig ?? Rack.Empty;
    internal bool Valid => (Version == 1 && Rig == null && Gamepads == null || Version == 2 && Rig != null && Gamepads == null ||
        Version == 3 && Gamepads is { Length: >= 1 and <= 4 } && Gamepads.All(p => p is { Valid: true }) &&
        Gamepads.DistinctBy(p => p.Slot).Count() == Gamepads.Length) &&
        (ActiveSlot == null || Has(Source.Pad) && SelectedPad != null) &&
        Hardware.Valid(this) && (Devices & ~(Source.G7 | Source.Pad | Source.Phone)) == 0 &&
        Roles.All(role => this[role] == Source.None || this[role] == Source.External && role != Role.Dashboard || Has(this[role]) && Can(this[role], role));
    internal bool CanStart => Valid && Steering != Source.None;
    internal bool Has(Source s) => Supported.Contains(s) && Devices.HasFlag(s);
    internal static bool Can(Source s, Role role) => role switch
    {
        Role.Steering => s is Source.G7 or Source.Phone or Source.Pad,
        Role.Pedals or Role.Buttons => s == Source.Pad,
        Role.Dashboard => s == Source.Phone,
        _ => false
    };
    internal Source this[Role role] => role switch
    {
        Role.Steering => Steering, Role.Pedals => Pedals, Role.Buttons => Buttons, Role.Dashboard => Dashboard,
        Role.Auxiliary => Hardware.Routes.Any(r => r.Role == role) ? Source.External : Source.None,
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };
    internal DeviceMap Assign(Role role, Source s)
    {
        if (s != Source.None && (!Has(s) || !Can(s, role))) throw new InvalidOperationException("此设备无法提供这个通道。");
        var clean = Hardware.Routes.Where(r => r.Role != role && !(role == Role.Pedals && r.Device == Binding.XInput)).ToArray();
        var map = Rig == null ? this : this with { Rig = Rig with { Routes = clean } };
        return role switch
        {
            Role.Steering => map with { Steering = s }, Role.Pedals => map with { Pedals = s },
            Role.Buttons => map with { Buttons = s }, Role.Dashboard => map with { Dashboard = s }, Role.Auxiliary => map,
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
    }
    internal DeviceMap Route(Role role, params Binding[] next)
    {
        if (role == Role.Dashboard || next.Length == 0 || next.Any(x => x.Role != role)) throw new InvalidOperationException();
        var map = this with { Version = Gamepads == null ? 2 : 3, Rig = Hardware with { Routes = [..Hardware.Routes.Where(r => r.Role != role), ..next] } };
        return role switch
        {
            Role.Steering => map with { Steering = Source.External },
            Role.Pedals => map with { Pedals = Source.External },
            Role.Buttons => map with { Buttons = Source.External },
            Role.Auxiliary => map,
            _ => throw new InvalidOperationException()
        };
    }
    internal DeviceMap Register(Port[] ports) => this with { Version = Gamepads == null ? 2 : 3, Rig = Hardware with { Ports = ports } };
    internal DeviceMap SelectPad(GamepadDevice device)
    {
        if (device is not { Valid: true }) throw new InvalidOperationException("手柄信息无效，请重新扫描。");
        var saved = SavedPads.Where(p => p.Slot != device.Slot).Append(device).OrderBy(p => p.Slot).ToArray();
        return this with { Version = 3, Devices = Devices | Source.Pad, Gamepads = saved, ActiveSlot = device.Slot };
    }
    internal DeviceMap ForgetPad(int slot)
    {
        var next = ActiveSlot == slot ? Remove(Source.Pad) : this;
        var saved = SavedPads.Where(p => p.Slot != slot).ToArray();
        return next with { Version = saved.Length > 0 ? 3 : Rig == null ? 1 : 2, Gamepads = saved.Length > 0 ? saved : null };
    }
    internal DeviceMap Add(Source s)
    {
        if (!Supported.Contains(s) || Has(s)) throw new InvalidOperationException("设备已存在或不受支持。");
        return this with { Devices = Devices | s, PhoneAdded = PhoneAdded || s == Source.Phone };
    }
    internal DeviceMap Remove(Source s)
    {
        if (!Has(s)) throw new InvalidOperationException("设备不存在。");
        var next = this with { Devices = Devices & ~s, PhoneAdded = PhoneAdded && s != Source.Phone };
        if (s == Source.Pad) next = next with { ActiveSlot = null };
        foreach (var role in Roles.Where(r => this[r] == s)) next = next.Assign(role, Source.None);
        if (s == Source.Pad && next.Hardware.Triggers)
            next = next with { Rig = next.Rig with { Routes = next.Rig.Routes.Where(r => r.Device != Binding.XInput).ToArray() } };
        return next;
    }
    internal ChannelSetup Bind(PhoneInput phone)
    {
        if (!CanStart) throw new InvalidOperationException("请在「设备与通道」指定转向来源。");
        if (Steering == Source.Phone && phone == null) throw new InvalidOperationException("请先在首页连接手机。");
        return new(Steering switch { Source.Phone => ChannelSetup.PhoneMotion, Source.Pad => ChannelSetup.LeftStick, _ => ChannelSetup.G7ProMotion },
            Pedals == Source.Pad ? ChannelSetup.XInputTriggers : ChannelSetup.Off,
            Buttons == Source.Pad ? ChannelSetup.XInputButtons : ChannelSetup.Off,
            Dashboard == Source.Phone, Steering == Source.Phone ? phone : null, Hardware.Routes.Length == 0 ? null : Rig, SelectedPad);
    }
}
