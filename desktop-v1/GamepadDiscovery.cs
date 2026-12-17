using G7Pro.Extensions;
using Windows.Devices.Enumeration;

namespace G7Pro;

internal static class GamepadDiscovery
{
    private const string HidInterfaces = "System.Devices.InterfaceClassGuid:=\"{4D1E55B2-F16F-11CF-88CB-001111000030}\" " +
        "AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True";

    internal static async Task<(GamepadDevice[] Pads, (Port Port, string Label)[] Hid)> ScanAsync()
    {
        // Readable slots and known game HID layouts determine availability.
        // Paired-but-offline Bluetooth devices are never added by name alone.
        var pads = GamepadDevice.Scan(GamepadDevice.Detect);
        var hid = GenericHIDProvider.Discover().ToArray();
        if (pads.Length == 0 && hid.Length == 0) return (pads, hid);
        try
        {
            var interfaces = await DeviceInformation.FindAllAsync(HidInterfaces).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            for (int i = 0; i < pads.Length; ++i)
            {
                var pad = pads[i];
                if (pad.Vendor == 0) continue;
                var names = interfaces.Where(d => d.Id.Contains(pad.Model, StringComparison.OrdinalIgnoreCase))
                    .Select(d => d.Name?.Trim()).Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
                if (names.Length != 1) continue;
                var named = pad with { Name = names[0] };
                if (named.Valid) pads[i] = named;
            }
            if (hid.Length > 0)
            {
                var names = interfaces.ToLookup(d => WindowsPorts.HidKey(d.Id), d => d.Name);
                for (int i = 0; i < hid.Length; ++i)
                    if (names[hid[i].Port.Address].FirstOrDefault() is { Length: > 0 } name)
                        hid[i].Label = name;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Diagnostics.Write($"Gamepad names unavailable (0x{error.HResult:X8})");
        }
        return (pads, hid);
    }
}
