using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using G7Pro.Extensions;
using Link = G7Pro.Extensions.Binding;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private static string Short(string value, int n = 18) => value.Length <= n ? value : value[..(n - 5)] + "…" + value[^4..];
    private static string PortName(Port p) => p.Type switch
    {
        "com" => p.Address, "hid" => "HID " + p.Address[..6], _ => "本机桥接 " + Short(p.Address)
    };
    private string Assignment(Role role)
    {
        if (Map[role] == Source.External)
            return string.Join(" + ", Map.Hardware.Routes.Where(r => r.Role == role)
                .Select(r => r.Device == Link.XInput ? "手柄扳机" : Short(r.Device, 14)).Distinct());
        if (role == Role.Auxiliary) return "沿用主按键";
        return Map[role] == Source.None && role != Role.Steering ? "关闭" : DeviceName(Map[role]);
    }
    private static string Target(Role role, int output) => role switch
    {
        Role.Steering => "转向", Role.Pedals => output == 1 ? "油门" : "刹车", _ => "vJoy 键 " + output
    };
    private ComboBox Choices(string[] names, int index = 0)
    {
        var combo = new ComboBox { ItemsSource = names, SelectedIndex = index, FontSize = 14,
            Foreground = System.Windows.Media.Brushes.Black, VerticalContentAlignment = VerticalAlignment.Center };
        return combo;
    }

    // Registration never opens a serial stream. The Home probe is the explicit
    // trust step, displaying an identity and live values before binding it.
    private void PortsPanel()
    {
        var window = Dialog("外设库  /  添加与移除", 748, 530);
        var body = (Canvas)window.Content;
        Add(body, Text("登记地址 → 首页「外设连接」读取能力 → 回到通道分配。最多登记 8 个。", 15, colors.Muted), 22, 69, 710, 44);
        var options = WindowsPorts.Com().Select(c => (Port:new Port("com",c), Label:"USB 串口 · " + c))
            .Concat(GenericHIDProvider.Discover().Select(x => (Port:x.Port, Label:"游戏 HID · " + x.Label))).ToArray();
        var selector = Choices(["本机桥接 · P2W", ..options.Select(x => x.Label)]);
        var address = Input("", "本机桥接名称", 40);
        selector.SelectionChanged += (_, _) => address.IsEnabled = selector.SelectedIndex == 0;
        Add(body, selector, 24, 112, 337, 40);
        Add(body, address, 371, 112, 195, 40);
        Add(body, Action("登记", () =>
        {
            var port = selector.SelectedIndex == 0 ? new Port("pipe", address.Text.Trim()) : options[selector.SelectedIndex-1].Port;
            var next = Map.Register([..Map.Hardware.Ports, port]);
            if (!next.Valid) { Banner("请检查名称、重复地址或数量。桥接名称只用英文字母、数字、点、短横线与下划线。"); return; }
            SaveMap(next);
            window.Close();
        }, true), 580, 112, 145, 40);
        Add(body, Text("桥接填名称，不填路径。仅选择信任的设备；不自动扫描串口内容。", 14, colors.Muted), 24, 166, 700, 38);
        var stack = new StackPanel();
        Add(body, new ScrollViewer { Content=stack, VerticalScrollBarVisibility=ScrollBarVisibility.Auto }, 22, 206, 704, 246);
        foreach (var p in Map.Hardware.Ports)
        {
            var row = new Canvas { Width=675, Height=59 };
            stack.Children.Add(row);
            var d = p.Identity;
            string uses = string.Join("、", Map.Hardware.Routes.Where(r => r.Device == d?.Id).Select(r => RoleName(r.Role)).Distinct());
            Add(row, Text(PortName(p) + "   ·   " + (d == null ? "待首页识别" : Short(d.Id) + $"   /   {d.Axes.Length} 轴 · {d.Buttons.Length} 键"), 15), 4, 4, 540, 25);
            Add(row, Text(uses.Length > 0 ? uses : "未分配", 13, colors.Muted), 4, 28, 532, 22);
            Add(row, Action("移除", () =>
            {
                if (uses.Length != 0) { Banner("请先修改或取消以下通道的绑定：" + uses); return; }
                SaveMap(Map.Register(Map.Hardware.Ports.Where(x => x != p).ToArray()));
                window.Close();
            }), 551, 5, 111, 38);
        }
        Add(body, Action("去首页连接  ›", () => { window.Close(); Navigate("home"); }), 523, 465, 201, 42);
        window.ShowDialog();
    }

    private void ProbePorts()
    {
        if (engine.Busy && engine.State.ExternalIssue is string issue)
        {
            var confirm = Dialog("外设连接",535,241);
            var hold = (Canvas)confirm.Content;
            Add(hold,Text(issue + "。只重连断流的外设，手机基准不变。恢复后需摆正并手动回中。",16),24,75,483,90);
            Add(hold,Action("取消",confirm.Close),240,171,110,42);
            Add(hold,Action("重连外设",()=>{engine.Request("retry-external"); confirm.Close();},true),363,171,146,42);
            confirm.ShowDialog();
            return;
        }
        if (Locked)
        {
            Banner(engine.State.ExternalIssue ?? (engine.State.Fresh ? "已分配外设的输入正常。校准前请先停止底座、关闭配对。" : "请先停止底座并关闭手机配对，再单独读取和校准外设。"));
            return;
        }
        var window = Dialog("外设连接与行程校准", 746, 495);
        var body = (Canvas)window.Content;
        var ports = Map.Hardware.Ports;
        var select = Choices(ports.Select(p => PortName(p) + "  ·  " + (p.Identity == null ? "尚未识别" : Short(p.Identity.Id))).ToArray());
        Add(body,select,24,75,465,42);
        var status = Text("选择后点连接。仅预览，不向游戏发送输入。", 16, colors.Ready);
        Add(body,status,24,137,699,55);
        var monitor = Text("", 14, colors.Ink);
        Add(body,new ScrollViewer { Content=monitor, VerticalScrollBarVisibility=ScrollBarVisibility.Auto },24,195,690,126);
        LiveProvider active = null;
        Dictionary<string,(double Min,double Max)> range = new();
        bool collect = false;
        var timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(40) };
        Add(body, Action("连接并读取", () =>
        {
            active?.Dispose();
            active = ports[select.SelectedIndex].Create();
            select.IsEnabled = false;
            collect = false;
            active.Open(default);
            timer.Start();
        },true),506,75,216,42);
        timer.Tick += (_,_) =>
        {
            var sample = active.Read(Stopwatch.GetTimestamp());
            var d = active.Identity;
            status.Text = active.Status + (d == null ? "" : "  ·  " + d.Id + $"  /  {d.Axes.Length} 轴  {d.Buttons.Length} 键");
            if (sample == null) { monitor.Text = ""; return; }
            var rows = new List<string>();
            foreach (var axis in d.Axes)
            {
                double pos = sample.Axes[axis.Key];
                if (axis.Center != null) pos = (pos + 1) / 2;
                if (collect)
                {
                    var prior = range.GetValueOrDefault(axis.Key, (pos,pos));
                    range[axis.Key] = (Math.Min(prior.Item1,pos),Math.Max(prior.Item2,pos));
                }
                rows.Add(axis.Key + $"    {pos:P1}" + (collect ? $"      采集范围 {range[axis.Key].Min:P1} – {range[axis.Key].Max:P1}" : ""));
            }
            rows.Add("按下：" + string.Join("  ", sample.Buttons.Where(k => k.Value==1).Select(k=>k.Key)));
            monitor.Text = string.Join("\n",rows);
        };
        var hint = Text("默认使用设备声明的全量程。已绑定轴可选采集：从最小到最大缓慢走完行程。",14,colors.Muted);
        Add(body,hint,24,339,690,57);
        Add(body,Action("采集已绑定轴", () =>
        {
            if (active?.Read(Stopwatch.GetTimestamp()) == null) return;
            range.Clear();
            collect = true;
            hint.Text = "采集中：只更新行程达到 5% 的已绑定轴。转向请转到左右极限，确保物理中点对称。";
        }),24,421,182,45);
        Add(body,Action("取消",window.Close),397,421,119,45);
        Add(body,Action("确认身份并保存", () =>
        {
            if (active?.Read(Stopwatch.GetTimestamp()) == null) { Banner("尚未收到有效数据。"); return; }
            var next = Map.Register(ports.Select((p,i)=>i==select.SelectedIndex?p with { Identity=active.Identity }:p).ToArray());
            if (collect)
            {
                var routes = next.Rig.Routes.Select(r => r.Device == active.DeviceId && range.TryGetValue(r.Input, out var span) &&
                    span.Max-span.Min >= .05 ? r with { Low = span.Min, High = span.Max } : r).ToArray();
                next = next with { Rig = next.Rig with { Routes = routes } };
            }
            if (!next.Valid) { Banner("此身份已登记或能力无效。"); return; }
            SaveMap(next);
            window.Close();
        },true),529,421,191,45);
        window.Closed += (_,_) => { timer.Stop(); active?.Dispose(); };
        window.ShowDialog();
    }

    private void EditRoutes(Role role)
    {
        var inputs = new List<(string Device,string Key,bool Axis)>();
        foreach (var d in Map.Hardware.Ports.Select(p => p.Identity).OfType<Descriptor>())
        {
            inputs.AddRange(d.Axes.Select(a => (d.Id,a.Key,true)));
            if (role is Role.Buttons or Role.Auxiliary) inputs.AddRange(d.Buttons.Select(k => (d.Id,k,false)));
        }
        if (role == Role.Auxiliary && Map.Has(Source.Pad) && Map.Pedals == Source.External)
            inputs.AddRange([(Link.XInput,"LT",true),(Link.XInput,"RT",true)]);
        if (inputs.Count == 0) { Banner("先在外设库登记，再到首页连接并保存设备身份。LT / RT 映射需要已分配外设踏板和 XInput 手柄。"); return; }
        var dialog = Dialog("自定义  /  " + RoleName(role), 822, 541);
        var body = (Canvas)dialog.Content;
        bool keys = role is Role.Buttons or Role.Auxiliary;
        var names = inputs.Select(c => (c.Device == Link.XInput ? "XInput" : Short(c.Device,16)) + "  /  " + c.Key + (c.Axis ? " · 轴" : " · 键")).ToArray();
        string help = keys ? "轴转按键：按下阈值 > 释放阈值。辅助键替代同编号的主键，请在游戏中绑定对应功能。" :
            role == Role.Steering ? "绝对轴：填机械总行程（度），中心默认是轴中点。连接和校准在首页。" :
            "油门和刹车可来自不同设备。松开应为 0%，方向相反时勾反向。";
        Add(body,Text(help,15,colors.Muted),23,68,780,49);
        Add(body,Text("输出                    输入设备 / 控件",15),25,120,430,31);
        Add(body,Text("反向     " + (keys ? "按下 %       释放 %" : role == Role.Steering ? "总行程 °" : ""),15),515,120,279,31);
        var stack = new StackPanel();
        Add(body,new ScrollViewer { Content=stack, VerticalScrollBarVisibility=ScrollBarVisibility.Auto },22,155,775,280);
        List<Func<Link>> readers = [];
        foreach (int target in role == Role.Steering ? new[]{0} : Enumerable.Range(1, keys ? 14 : 2))
        {
            var old = Map.Hardware.Routes.FirstOrDefault(r => r.Role == role && r.Output == target);
            var row = new Canvas { Height=53, Width=750 };
            stack.Children.Add(row);
            Add(row,Text(Target(role,target),15),3,10,103,34);
            var pick = Choices(["不映射",..names],1 + inputs.FindIndex(i => i.Device == old?.Device && i.Key == old?.Input));
            Add(row,pick,112,3,360,38);
            var rev = new CheckBox { IsChecked=old?.Reverse == true,VerticalAlignment=VerticalAlignment.Center };
            Add(row,rev,501,15,23,21);
            var press = Input(keys ? ((old?.Press ?? .65)*100).ToString("F0") : (old?.Degrees ?? 900).ToString(), "按下百分比或转向总行程",4);
            var release = Input(((old?.Release ?? .35)*100).ToString("F0"), "释放百分比",3);
            if (keys || role == Role.Steering) Add(row,press,555,3,82,38);
            if (keys) Add(row,release,653,3,82,38);
            void Update()
            {
                bool axis = pick.SelectedIndex > 0 && inputs[pick.SelectedIndex-1].Axis;
                rev.IsEnabled = axis && inputs[pick.SelectedIndex-1].Device != Link.XInput;
                if (!rev.IsEnabled) rev.IsChecked = false;
                press.IsEnabled = release.IsEnabled = axis;
            }
            pick.SelectionChanged += (_,_)=>Update();
            Update();
            readers.Add(() =>
            {
                if (pick.SelectedIndex <= 0) return null;
                var src = inputs[pick.SelectedIndex - 1];
                var basis = old?.Device == src.Device && old.Input == src.Key ? old : new Link(role,src.Device,src.Key,target);
                if (!src.Axis) return basis;
                int Parse(TextBox t) => int.TryParse(t.Text, NumberStyles.None, CultureInfo.InvariantCulture,out int n) ? n :
                    throw new InvalidOperationException("请输入有效整数。");
                return basis with { Reverse = rev.IsChecked == true, Degrees = role == Role.Steering ? Parse(press) : 900,
                    Press = keys ? Parse(press)/100d : .65, Release = keys ? Parse(release)/100d : .35 };
            });
        }
        Add(body,Text(keys ? "LT / RT 需先把油刹交给外设。每个控件只用一次。" : "行程采集可在首页完成。",14,colors.Muted),23,456,464,57);
        Add(body,Action("取消",dialog.Close),492,461,112,47);
        Add(body,Action("保存分配",() =>
        {
            var routes = readers.Select(f => f()).OfType<Link>().ToArray();
            if (routes.Length == 0) { Banner("请至少选择一个输入，或返回后取消分配。"); return; }
            var next = Map.Route(role,routes);
            if (!next.Valid) { Banner("请检查重复绑定、缺失油刹、转向行程（90–2160°）和阈值（0–100%，按下高于释放）。"); return; }
            SaveMap(next);
            dialog.Close();
        },true),619,461,174,47);
        dialog.ShowDialog();
    }
}
