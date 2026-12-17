using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using G7Probe;

namespace G7Pro;

// A Windows player slot is a routing choice, not a serial number. The model
// check catches a different product taking that slot after a reconnect.
internal sealed record GamepadDevice([property: JsonRequired] int Slot, [property: JsonRequired] ushort Vendor,
    [property: JsonRequired] ushort Product, [property: JsonRequired] string Name)
{
    internal bool Valid => Slot is >= 0 and < 4 && Name is { Length: > 0 and <= 80 } &&
        !string.IsNullOrWhiteSpace(Name) && !Name.Any(char.IsControl);
    internal string Label => $"{Name} · {Slot + 1}";
    internal string Model => Vendor == 0 ? "" : $"VID_{Vendor:X4}&PID_{Product:X4}";
    internal bool Matches(GamepadDevice other) => other != null && Slot == other.Slot &&
        Vendor == other.Vendor && Product == other.Product;

    // XInput 1.4's optional extended capabilities are only used for model
    // information. A missing export must never hide a readable XInput slot.
    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct Capabilities
    {
        [FieldOffset(20)] public ushort Vendor;
        [FieldOffset(22)] public ushort Product;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "#108")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint XInputGetCapabilitiesEx(uint reserved, uint index, uint flags, out Capabilities caps);

    internal static GamepadDevice Detect(int slot)
    {
        if (Pad.ReadSlot((uint)slot) == null) return null;
        Capabilities model = default;
        try
        {
            if (XInputGetCapabilitiesEx(1, (uint)slot, 0, out model) != 0) model = default;
        }
        catch (EntryPointNotFoundException) { }
        return new(slot, model.Vendor, model.Product, "XInput 手柄");
    }

    internal static GamepadDevice[] Scan(Func<int, GamepadDevice> detect) =>
        Enumerable.Range(0, 4).Select(detect).OfType<GamepadDevice>().ToArray();

    internal static Source OnlineSources(DeviceMap map, GamepadDevice[] pads, bool receiver, bool phone)
    {
        Source online = phone ? Source.Phone : Source.None;
        if (map.SelectedPad is { } selected ? pads.Any(selected.Matches) : pads.Length > 0)
            online |= Source.Pad;
        if (pads.Any(p => p.Vendor == 0x3537 && p.Product == 0x1004 ||
            receiver && p.Vendor == 0x045e && p.Product == 0x02ff))
            online |= Source.G7;
        return online;
    }

    internal XInputPad CreateInput(Func<int, GamepadDevice> detect, Func<uint, Pad?> read)
    {
        bool disconnected = false;
        void Bind()
        {
            if (!Matches(detect(Slot)))
                throw new UserIssue($"未找到 {Label}，请在「添加设备」重新扫描并选择手柄。");
        }
        bool Read(out Pad pad, out bool ambiguous)
        {
            // Never fall back to a different controller or resume from a reused slot.
            var value = disconnected ? null : read((uint)Slot);
            disconnected = !value.HasValue;
            ambiguous = false;
            pad = value.GetValueOrDefault();
            return !disconnected;
        }
        return new XInputPad(Bind, Read, () => Slot);
    }
}
