using G7Probe;
using G7Pro.Extensions;

namespace G7Pro;

internal static partial class Verification
{
    private static void TestGamepads()
    {
        var first = new GamepadDevice(0, 0x045e, 0x0b13, "Xbox Wireless Controller");
        var second = new GamepadDevice(2, 0x045e, 0x0b13, first.Name);
        GamepadDevice Detect(int slot) => slot switch { 0 => first, 2 => second, _ => null };
        Require(GamepadDevice.Scan(_ => null).Length == 0 &&
            GamepadDevice.Scan(Detect).SequenceEqual([first, second]), "only populated slots, including duplicate names");
        var single = RoutingDraft.Preset(DeviceMap.Empty.SelectPad(first), Source.Pad, true);
        TestLiveSources(single.Add(Source.Phone).Add(Source.G7), first, second);
        var draft = new RoutingDraft(single);
        draft.Stage(single.SelectPad(first));
        Require(!draft.Dirty, "reselecting the same gamepad is a no-op");
        draft.Stage(single.SelectPad(second));
        var map = draft.Value;
        Require(draft.Dirty && map.Valid && map.UsesPad && map.SavedPads.Length == 2 &&
            map.SelectedPad == second && RoutingDraft.Sockets.Count(s => s.Changed(single, map)) == 4 &&
            RoutingDraft.Changes(single, map).Any(x => x.Contains(second.Label)), "switch without rewiring");
        draft.Undo();
        Require(!draft.Dirty && draft.Value.SelectedPad == first, "undo selected controller");
        draft.Redo();
        Require(draft.Value.SelectedPad == second && map.ForgetPad(0).SelectedPad == second &&
            !map.ForgetPad(2).CanStart && !map.ForgetPad(2).UsesPad, "removal does not bind another player");
        Require(!(map with { ActiveSlot = 3 }).Valid && !(map with { Gamepads = [second, second] }).Valid &&
            !(map with { Gamepads = [second with { Slot = 4 }] }).Valid, "reject invalid gamepad settings");
        var folder = Directory.CreateTempSubdirectory("pad2wheel-input-");
        try
        {
            new Profiles(folder.FullName).SaveDevices(map);
            var saved = new Profiles(folder.FullName).Devices;
            Require(saved.Valid && saved.SelectedPad == second && saved.SavedPads.SequenceEqual(map.SavedPads) &&
                saved.Bind(null).Steering == ChannelSetup.LeftStick, "named gamepads survive reload");
            var prefs = new Profiles(folder.FullName);
            prefs.SaveDevices(map with { Devices = map.Devices | Source.Phone });
            Require(!new Profiles(folder.FullName).Devices.Has(Source.Phone), "legacy idle phone bit does not invent a device");
            prefs.SaveDevices(map.Add(Source.Phone));
            Require(new Profiles(folder.FullName).Devices.Has(Source.Phone), "explicit offline phone registration is retained");
            prefs.SaveDevices(map with { Devices = map.Devices | Source.Phone, Dashboard = Source.Phone });
            Require(new Profiles(folder.FullName).Devices.UsesPhone,"legacy phone assignments are preserved");
            var matrix = MatrixHub.Assign(saved);
            Require(matrix.Valid && matrix.Bind(null).Gamepad == second && matrix.Steering == Source.External,
                "external steering keeps the selected gamepad");
        }
        finally { folder.Delete(true); }

        short x = -2034;
        bool connected = true;
        int reads = 0;
        Pad? Read(uint slot)
        {
            Require(slot == second.Slot, "do not read the other gamepad");
            reads++;
            return connected ? new Pad { LeftX = x, Throttle = 123, Brake = 42, Buttons = 5 } : null;
        }
        bool refused = false;
        try { second.CreateInput(_ => second with { Product = 1 }, Read).Open(); }
        catch (UserIssue) { refused = true; }
        Require(refused, "reject another model in the saved slot");
        var input = second.CreateInput(Detect, Read);
        var (motion, mixer) = Channels.Create(map.Bind(null), true, input);
        motion.Open(default);
        mixer.Pedals.Open();
        mixer.Buttons.Open();
        var axis = (AbsoluteSource)motion;
        Require(mixer.GripSlot == 2 && mixer.Read(1, out var pad, out var conflict) && !conflict &&
            reads == 1 && pad.Throttle == 123 && pad.Brake == 42 && pad.Buttons == 5 && axis.Degrees == 0,
            "one snapshot, idle drift suppressed");
        x = short.MinValue;
        Require(mixer.Read(2, out _, out _) && axis.Degrees == -450, "left lock");
        x = short.MaxValue;
        Require(mixer.Read(3, out _, out _) && axis.Degrees == 450, "right lock");
        var shortRange = Profiles.Forza with { Range = 360 };
        var rules = new Routing([shortRange], true, shortRange.Id);
        Require(axis.Degrees * rules.StickScale(null) == 180 && axis.Degrees * rules.StickScale(Profiles.Truck) == 450,
            "stick follows preview and active game ranges");
        connected = false;
        Require(!mixer.Read(4, out var empty, out _) && empty.Buttons == 0 && empty.Throttle == 0 &&
            mixer.PadLost && mixer.GripSlot == -1, "disconnect disarms all channels");
        connected = true;
        Require(!mixer.Read(5, out _, out _) && reads == 4, "slot reuse needs an explicit restart");
        var stickOnly = map.Assign(Role.Pedals, Source.None).Assign(Role.Buttons, Source.None);
        var (steering, controls) = Channels.Create(stickOnly.Bind(null), true, second.CreateInput(Detect, Read));
        steering.Open(default);
        Require(stickOnly.UsesPad && controls.Read(6, out var neutral, out _) && neutral.Buttons == 0 &&
            neutral.Throttle == 0 && ((AbsoluteSource)steering).Degrees == 450, "stick can be routed independently");
        Console.WriteLine("PASS: gamepad discovery, selection, persistence, stick steering and disconnect.");
    }

    private static void TestLiveSources(DeviceMap map, GamepadDevice xbox, GamepadDevice other)
    {
        var online = GamepadDevice.OnlineSources(map, [xbox], false, false);
        Require(online == Source.Pad && RoutingDraft.Pins(DeviceMap.Empty, online, false, [xbox]).Single().Controller == xbox,
            "only the real Xbox is offered before adding any device");
        var savedPins = RoutingDraft.Pins(map, online, false).ToArray();
        Require(savedPins.Length == 3 && savedPins.Any(p => p.Kind == Source.Phone) && savedPins.Any(p => p.Kind == Source.G7),
            "saved sources stay in the editor even when offline");
        Require(GamepadDevice.OnlineSources(map, [other], false, false) == Source.None &&
            RoutingDraft.Pins(map, Source.None, false).SequenceEqual(savedPins), "offline status does not filter saved devices");
        var combined = RoutingDraft.Pins(map, online, false, [xbox, other]).Where(p => p.Kind == Source.Pad).ToArray();
        Require(combined.Length == 2 && combined.Count(p => p.Controller == other) == 1, "merge live and saved slots without duplicates");
        var switched = new RoutingDraft(map).Connect(combined.Single(p => p.Controller == other), Role.Buttons);
        Require(switched.SelectedPad == other && switched.SavedPads.Length == 2, "select a second controller from the diagram");
        var disconnected = RoutingDraft.Pins(switched, Source.None).Single(p => p.Controller == xbox);
        Require(new RoutingDraft(switched).Connect(disconnected, Role.Pedals).SelectedPad == xbox,
            "inactive saved controller is selectable while offline");
        Require(GamepadDevice.OnlineSources(map, [xbox], true, true) == (Source.Pad | Source.Phone),
            "a different Xbox plus a receiver does not imply G7 motion");
        var receiverPad = xbox with { Product = 0x02ff };
        Require(GamepadDevice.OnlineSources(DeviceMap.Default, [receiverPad], true, false).HasFlag(Source.G7) &&
            !GamepadDevice.OnlineSources(DeviceMap.Default, [receiverPad], false, false).HasFlag(Source.G7),
            "generic Xbox interface alone cannot identify the receiver");
        var draft = new RoutingDraft(map);
        var axes = RoutingDraft.Pins(map, online, true).Where(p => p.IsMatrix).ToArray();
        Require(axes.Select(p => p.Input).SequenceEqual(["X","Y","Z"]), "three physical gyro inputs");
        var board = axes.Single(p => p.Input == "Y");
        var port = new Port("com", "COM15", new Descriptor(1, "other", [new Axis("slider", 0, 1)], []));
        var registered = map.Register([port]);
        Require(RoutingDraft.Pins(registered, Source.None).Single(p => p.Kind == Source.External).Device == "other",
            "offline port retains its confirmed controls, independent of BLE");
        var unassigned = MatrixHub.Register(map);
        Require(!MatrixHub.Steering(unassigned) && MatrixHub.Register(unassigned) == unassigned &&
            RoutingDraft.Pins(unassigned, Source.None, false).Where(p => p.IsMatrix).SequenceEqual(axes),
            "manual board registration does not change existing steering");
        Require(!draft.Dirty && !MatrixHub.Registered(map) && board.Supports(map, Role.Steering) &&
            !board.Supports(map, Role.Buttons) && !board.Supports(map, Role.Pedals), "live board is steering only");
        draft.Stage(draft.Connect(board, Role.Steering));
        var next = draft.Value;
        Require(next.Valid && MatrixHub.Steering(next) && next.Hardware.Routes.Single().Degrees == 360 &&
            next.SelectedPad == xbox && next.Pedals == Source.Pad && next.Buttons == Source.Pad &&
            RoutingDraft.Replaced(map, next).Length == 1, "replace only steering, retain RT/LT and keys");
        Require(RoutingDraft.Pins(next, online, true).Count(p => p.IsMatrix) == 3 &&
            RoutingDraft.Pins(next, online, false).Where(p => p.IsMatrix).SequenceEqual(axes) && MatrixHub.Selected(next).Input == "Y",
            "no duplicate or disappearing board on reconnect");
        var saved = System.Text.Json.JsonSerializer.Deserialize<DeviceMap>(System.Text.Json.JsonSerializer.Serialize(unassigned));
        var restored = new RoutingDraft(saved);
        restored.Stage(restored.Connect(RoutingDraft.Pins(saved, Source.None, false).Single(p => p.IsMatrix && p.Input == "X"), Role.Steering));
        Require(restored.Value.Valid && restored.Value.SelectedPad == xbox && MatrixHub.Steering(restored.Value) &&
            restored.Value.Pedals == Source.Pad && restored.Value.Buttons == Source.Pad, "offline wiring works after reload");
        draft.Undo();
        Require(!draft.Dirty && draft.Value == map, "undo registration and steering together");
        draft.Redo();
        Require(ReferenceEquals(draft.Connect(board, Role.Steering), next), "reselect is a no-op");
        var custom = next.Route(Role.Steering, next.Hardware.Routes.Single() with { Degrees = 540, Reverse = true });
        var relink = new RoutingDraft(custom);
        relink.Stage(custom.Assign(Role.Steering, Source.Pad));
        relink.Stage(relink.Connect(board, Role.Steering));
        Require(!relink.Dirty, "switching back preserves custom steering range and direction");
        var independent = MatrixHub.Steer(map.Assign(Role.Pedals, Source.None).Assign(Role.Buttons, Source.None));
        Require(!independent.UsesPad && independent.CanStart, "steering does not silently assign gamepad channels");
        Console.WriteLine("PASS: online choices, MatrixGyro direct steering, gamepad preservation and disconnect.");
    }
}
