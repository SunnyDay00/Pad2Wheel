using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private DeviceMap sampleMap;
    private DeviceMap Map => sampleMap ?? store.Devices;
    private bool phoneSteering => Map.Steering == Source.Phone;
    private bool Locked => engine.Busy || changingHost || clearing || phoneHost != null;
    private readonly Dictionary<Source, TextBlock> deviceStates = [];
    private readonly List<Button> editControls = [];

    private static string DeviceName(Source source) => source switch
    {
        Source.G7 => "G7 Pro · 体感",
        Source.Pad => "XInput 手柄",
        Source.Phone => "手机", Source.External => "外设",
        _ => "未分配"
    };
    private static string RoleName(Role role) => role switch
    {
        Role.Steering => "转向", Role.Pedals => "油门 / 刹车", Role.Buttons => "按键", Role.Auxiliary => "换挡与辅助", _ => "仪表盘"
    };
    private static string Capabilities(Source source) => string.Join("  ·  ",
        DeviceMap.Roles.Where(r => DeviceMap.Can(source, r)).Select(RoleName));

    private void SaveMap(DeviceMap next)
    {
        if (Locked) throw new InvalidOperationException("请先在通用体感底座安全停止并关闭配对。");
        store.SaveDevices(next);
        pairingOpen = false;
        Rebuild();
    }

    private void Devices()
    {
        TitleAt("设备与通道", "添加可用设备，为每个通道单独指定来源。连接、校准和回中都在通用体感底座。");
        editControls.Clear();
        deviceStates.Clear();
        Add(canvas, Action("返回通用体感底座  ›", () => Navigate("home")), 1124, 27, 235, 50);
        var rack = Panel(canvas, 25, 101, 1335, 261, true);
        Add(rack, Text("我的设备", 21, strong:true), 24, 20, 295);
        Add(rack, Text("体感与 XInput 接口分开定义。XInput 只支持一只手柄，无法按型号识别。",15,colors.Muted), 190, 27, 900);
        Button Edit(string label, Action handler, bool primary = false)
        {
            var b = Action(label, handler, primary);
            editControls.Add(b);
            return b;
        }
        Add(rack, Edit($"＋ 外设库  ·  {Map.Hardware.Ports.Length}", PortsPanel), 884, 13, 210, 43);
        if (DeviceMap.Supported.Any(s => !Map.Has(s)))
            Add(rack, Edit("＋ 添加设备", AddDevice, true), 1112, 13, 195, 43);
        else Add(rack, Text("内置来源已添加", 15, colors.Good), 1112, 26, 210);
        int i = 0;
        foreach (var device in DeviceMap.Supported.Where(Map.Has))
        {
            var card = Panel(rack, 23 + i++ * 435, 73, 418, 164, darkInset:true);
            Add(card, Text(DeviceName(device), 21, strong:true), 19, 17, 275);
            Add(card, Edit("移除", () => RemoveDevice(device)), 312, 13, 85, 36);
            Add(card, Text("支持  /  " + Capabilities(device), 15, colors.Muted), 19, 62, 380);
            var state = deviceStates[device] = Text("", 17, colors.Ready);
            Add(card, state, 19, 101, 380, 48);
        }
        if (i < 3)
            Add(rack, Edit("＋  添加设备", AddDevice), 23 + i * 435, 73, 418, 164);
        var routes = Panel(canvas, 25, 381, 1335, 538);
        Add(routes, Text("通道分配", 21, strong:true), 24, 21, 300);
        Add(routes, Text("来源", 15, colors.Muted), 220, 28, 300);
        Add(routes, Text("用途", 15, colors.Muted), 553, 28, 246);
        foreach (var role in DeviceMap.Roles)
        {
            int y = 61 + (int)role * 80;
            Source current = Map[role];
            bool required = role == Role.Steering;
            bool aux = role == Role.Dashboard;
            var row = Panel(routes, 22, y, 808, 70, darkInset:true);
            Add(row, Text(RoleName(role), 18, strong:true), 18, 22, 160);
            var choose = Edit((required && current == Source.None ? "请选择转向来源" : Short(Assignment(role),26)) + "     ▾",
                () => SelectSource(role), required && current == Source.None);
            System.Windows.Automation.AutomationProperties.SetName(choose, RoleName(role) + "来源：" + choose.Content);
            Add(row, choose, 190, 11, 295, 48);
            string summary = current == Source.None ? required ? "必选 · 当前不能启动" : aux ? "不发送仪表数据" : "保持中性，不读取" :
                role switch { Role.Steering => phoneSteering ? "手机陀螺仪" : "2.4G 体感", Role.Pedals => "RT 油门  /  LT 刹车",
                    Role.Buttons => "手柄按键", _ => "状态显示与回中" };
            if (role == Role.Auxiliary && current == Source.None) summary = "不额外映射";
            if (current == Source.External)
            {
                var links = Map.Hardware.Routes.Where(r => r.Role == role).ToArray();
                summary = links.Length > 2 ? $"自定义 · {links.Length} 项映射" :
                    string.Join("  ",links.Select(r => Short(r.Input,8) + "→" + Target(role,r.Output)));
            }
            Add(row, Text(summary, 16, current == Source.None ? required ? colors.Warm : colors.Muted : colors.Ready), 510, 15, 282, 49);
            if (!aux) Add(routes, new Border { Background = colors.Edge }, 830, y + 35, 49, 2);
        }
        Add(routes, new Border { Background = colors.Edge }, 878, 96, 2, 320);
        Add(routes, new Border { Background = colors.Accent }, 879, 201, 52, 2);
        Add(routes, Text("›", 36, colors.Accent), 926, 170, 35, 59);
        var output = Panel(routes, 962, 89, 344, 225, true);
        Add(output, new WheelIcon(colors.Accent) { Width=55, Height=55 }, 144, 22, 55, 55);
        Add(output, Text("虚拟方向盘", 22, strong:true, align:TextAlignment.Center), 0, 95, 344);
        Add(output, Text(Map.CanStart ? "vJoy  /  设备 1" : "缺少转向来源", 17, Map.CanStart ? colors.Ready : colors.Warm,
            align:TextAlignment.Center), 0, 145, 344);
        Add(routes, Action("查看三轴与 14 键", ShowOutputs), 962, 327, 344, 43);
        if (Map.UsesPad && Map.Pedals == Source.External)
            Add(routes, Edit("不使用手柄按键和 LT / RT", () => RemoveDevice(Source.Pad)), 962, 382, 344, 43);
        else Add(routes, Text(Map.UsesPad ? "需要一只 XInput 手柄" : "无需 XInput 手柄 · 握把反馈不可用", 15, colors.Muted), 966, 390, 340, 48);
        Add(routes, Text(Locked ? "连接中不能改动来源。请先在首页安全停止并关闭配对。" :
            store.InvalidDevices ? "原设备配置无效，已暂停启动。请重新添加设备并分配来源。" :
            "选中单个通道即可更换来源。分配会自动保存，移除来源不会自动改用别的设备。", 16,
            Locked || store.InvalidDevices ? colors.Warm : colors.Muted), 25, 471, 1250, 56);
    }

    private void AddDevice()
    {
        var dialog = Dialog("添加设备", 530, 344);
        var body = (Canvas)dialog.Content;
        int y = 65;
        foreach (var device in DeviceMap.Supported.Where(d => !Map.Has(d)))
        {
            Add(body, Action("＋ " + DeviceName(device) + "    /    " + Capabilities(device), () =>
            {
                dialog.Close();
                EditDevice(device);
            }), 22, y, 485, 57);
            y += 68;
        }
        Add(body, Text("先添加来源，再选它负责的通道。这里不连接硬件。", 15, colors.Muted), 25, 284, 485, 47);
        dialog.ShowDialog();
    }

    private void EditDevice(Source device)
    {
        var dialog = Dialog("添加 " + DeviceName(device), 530, 326);
        var body = (Canvas)dialog.Content;
        Add(body, Text("选择用途，可多选或暂不分配。勾选将替换原来源。", 15), 23, 75, 481, 44);
        Dictionary<Role, CheckBox> choices = [];
        foreach (var role in DeviceMap.Roles.Where(r => DeviceMap.Can(device, r)))
        {
            var box = new CheckBox { Content = RoleName(role) + "     当前：" + DeviceName(Map[role]),
                Foreground = colors.Ink, FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center };
            Add(body, box, 27, 127 + choices.Count * 49, 470, 40);
            choices.Add(role, box);
        }
        Add(body, Action("取消", dialog.Close), 243, 257, 105, 43);
        Add(body, Action("添加并保存", () =>
        {
            var next = Map.Add(device);
            foreach (var (role, box) in choices)
                if (box.IsChecked == true) next = next.Assign(role, device);
            SaveMap(next);
            dialog.Close();
        }, true), 361, 257, 142, 43);
        dialog.ShowDialog();
    }

    private void RemoveDevice(Source device)
    {
        var dialog = Dialog("移除 " + DeviceName(device), 500, 236);
        var body = (Canvas)dialog.Content;
        string uses = string.Join("、", DeviceMap.Roles.Where(r => Map[r] == device).Select(RoleName));
        if (device == Source.Pad && Map.Hardware.Triggers)
            uses = (uses.Length > 0 ? uses + "、" : "") + "LT / RT 辅助映射";
        Add(body, Text(uses.Length == 0 ? "这只设备未分配用途。确认移除？" : "以下通道会取消分配：" + uses + "。不会替换为其他设备。",16), 24, 75, 450, 70);
        Add(body, Action("取消", dialog.Close), 239, 163, 103, 43);
        Add(body, Action("确认移除", () => { SaveMap(Map.Remove(device)); dialog.Close(); }, true), 354, 163, 122, 43);
        dialog.ShowDialog();
    }

    private void SelectSource(Role role)
    {
        var dialog = Dialog("分配来源  /  " + RoleName(role), 502, 423);
        var body = (Canvas)dialog.Content;
        int y = 69;
        foreach (var source in DeviceMap.Supported.Where(d => DeviceMap.Can(d, role)))
        {
            var device = source;
            var button = Action((Map.Has(device) ? "" : "＋ 添加并分配     ") + DeviceName(device), () =>
            {
                var next = Map.Has(device) ? Map : Map.Add(device);
                SaveMap(next.Assign(role, device));
                dialog.Close();
            }, Map[role] == device);
            Add(body, button, 23, y, 455, 53);
            y += 63;
        }
        if (role != Role.Dashboard)
        {
            Add(body,Action("自定义外设与映射  ›",()=>{dialog.Close(); EditRoutes(role);},Map[role] == Source.External),23,y,455,53);
            y += 63;
        }
        Add(body, Action(role == Role.Steering ? "取消分配（将无法启动）" : role == Role.Auxiliary ? "沿用主按键（取消额外映射）" : "不启用此通道",
            () => { SaveMap(Map.Assign(role, Source.None)); dialog.Close(); }, Map[role] == Source.None), 23, y, 455, 53);
        Add(body, Text(role == Role.Pedals && Map.Hardware.Triggers ? "改回手柄或关闭油刹会移除 LT / RT 辅助映射。" : "先登记外设、在首页识别，再按控件分配。", 15, colors.Muted), 24, 337, 465, 68);
        dialog.ShowDialog();
    }

    private void RefreshDevices(Telemetry view)
    {
        if (page != "devices") return;
        foreach (var b in editControls) b.IsEnabled = !Locked;
        foreach (var (source, label) in deviceStates)
        {
            var roles = DeviceMap.Roles.Where(r => Map[r] == source || source == Source.Pad && r == Role.Auxiliary && Map.Hardware.Triggers)
                .Select(RoleName).ToArray();
            bool active = source switch
            {
                Source.Phone => phoneHost?.Connected == true,
                Source.Pad => view.PadReady && !view.Ambiguous,
                _ => view.MotionReady || view.Fresh
            };
            string state = source == Source.Pad && view.Ambiguous ? "多个手柄 · 已暂停" : active ? "已连接" : "未连接";
            Set(label, roles.Length == 0 ? "尚未分配用途" : state + "  ·  " + string.Join("、", roles),
                roles.Length == 0 ? colors.Muted : active ? colors.Good : colors.Ready);
        }
    }
}
