using System.Runtime.InteropServices;
using System.Text;

namespace G7Pro;

// Capability selection is independent of both user preferences and dashboard demand.
// XInput exposes neither a physical serial number nor another process's motor commands.
internal static class GripTarget
{
    internal static bool Supports(string game) => game == "fh4";
    internal static bool Eligible(Telemetry view) => view.GripEnabled && Supports(view.Game) &&
        string.Equals(view.Foreground, "ForzaHorizon4.exe", StringComparison.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Explicit, Size=20)]
    private struct Capabilities
    {
        [FieldOffset(0)] public byte Type;
        [FieldOffset(2)] public ushort Flags;
        [FieldOffset(16)] public ushort Left;
    }
    [DllImport("xinput1_4.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint XInputGetCapabilities(uint slot, uint flags, out Capabilities caps);
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    private static extern int CM_Get_Device_ID_List_Size(out uint length, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    private static extern int CM_Get_Device_ID_List(string filter, [Out] char[] data, uint length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    private static extern int CM_Locate_DevNode(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint child, uint flags);
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    private static extern int CM_Get_Device_ID(uint node, StringBuilder id, uint length, uint flags);

    // Fail closed for multiple IG_ collections, missing PnP ancestry or emulated buses.
    // Keep the identifier in memory only. Never persist PnP paths in logs or profiles.
    internal static string Unique(string[] nodes)
    {
        var candidates = nodes.Where(n => n.StartsWith(@"HID\VID_", StringComparison.OrdinalIgnoreCase) &&
            n.Contains("&IG_", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }
    internal static bool UsbChain(IEnumerable<string> ids)
    {
        bool usb = false;
        foreach (var id in ids)
        {
            if (id.StartsWith(@"USB\ROOT_HUB", StringComparison.OrdinalIgnoreCase)) return usb;
            if (id.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase)) usb = true;
            if (id.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) || id.StartsWith(@"SWD\",StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return false;
    }
    internal static string Signature(int slot)
    {
        const uint filter = 0x100 | 1; // PRESENT | ENUMERATOR
        if (slot is < 0 or > 3 || XInputGetCapabilities((uint)slot, 0, out var caps) != 0 ||
            caps.Type != 1 || (caps.Flags & 1) == 0 && caps.Left == 0 ||
            CM_Get_Device_ID_List_Size(out uint size, "HID", filter) != 0 || size is < 2 or > 1048576) return null;
        var data = new char[size];
        if (CM_Get_Device_ID_List("HID", data, size, filter) != 0) return null;
        string id = Unique(new string(data).Split('\0',StringSplitOptions.RemoveEmptyEntries));
        if (id == null || CM_Locate_DevNode(out uint node,id,0) != 0) return null;
        List<string> chain = [];
        for (int i=0; i<12 && CM_Get_Parent(out uint parent,node,0) == 0; i++)
        {
            var name = new StringBuilder(256);
            if (CM_Get_Device_ID(parent,name,256,0) != 0) return null;
            chain.Add(name.ToString());
            node = parent;
            if (name.ToString().StartsWith(@"USB\ROOT_HUB",StringComparison.OrdinalIgnoreCase)) break;
        }
        return UsbChain(chain) ? id + "|" + string.Join('|',chain) : null;
    }
}
