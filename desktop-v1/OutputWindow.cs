using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private Window outputWindow;

    private void ShowOutputs()
    {
        if (outputWindow is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        var dialog = Dialog("虚拟方向盘  /  vJoy 设备 1", 700, 605);
        // The read-only monitor can stay visible while the main window is minimized or in front.
        dialog.Owner = null;
        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var host = (Canvas)dialog.Content;
        var palette = colors;
        var status = Text("", 15, colors.Accent);
        Add(host, status, 24, 55, 650);
        Add(host, Text("输出             当前来源（辅助分配替代同号主按键）                                    数值",14,colors.Muted),24,89,655);
        var displayed = Map;
        var slots = LogicalOutput.Table(displayed);
        void ShowSource(TextBlock origin, LogicalOutput slot)
        {
            Set(origin, Short(slot.Origin ?? "未分配",39), slot.Auxiliary ? palette.Accent : palette.Muted);
            origin.ToolTip = slot.Origin;
        }
        var labels = slots.Select((slot,index) =>
        {
            int y = 119 + index*26;
            Add(host, Text(slot.Label,14,strong:true),24,y,72);
            var origin = Text("",14);
            ShowSource(origin, slot);
            Add(host, origin, 109,y,440,25);
            var value = Text("",14);
            Add(host, value, 567,y,103,25);
            return (origin,value);
        }).ToArray();
        void Refresh()
        {
            if (dialog.WindowState == WindowState.Minimized) return;
            if (!ReferenceEquals(displayed, Map))
            {
                displayed = Map;
                slots = LogicalOutput.Table(displayed);
                for (int i = 0; i < slots.Length; i++) ShowSource(labels[i].origin, slots[i]);
            }
            var s = Snapshot;
            Set(status, s.Live ? "正在输出 · " + s.Game : s.Fresh ? "输入预览 · 未输出，X 显示转角，不代表游戏收到信号" :
                s.ExternalIssue ?? (s.Running ? "等待已分配的输入 · 暂停输出" : "未启动 · 仅显示分配关系"));
            for (int i = 0; i < slots.Length; i++) Set(labels[i].value, slots[i].Value(s));
        }
        var timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(80) };
        timer.Tick += (_,_)=>Refresh();
        dialog.Closed += (_, _) => { timer.Stop(); outputWindow = null; };
        Refresh();
        dialog.Show();
        outputWindow = dialog;
        timer.Start();
    }
}
