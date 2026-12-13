using System.Windows.Controls;
using System.Windows.Threading;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private void ShowOutputs()
    {
        var dialog = Dialog("虚拟方向盘  /  vJoy 设备 1", 700, 605);
        var host = (Canvas)dialog.Content;
        var status = Text("", 15, colors.Accent);
        Add(host, status, 24, 55, 650);
        Add(host, Text("输出             当前来源（辅助分配替代同号主按键）                                    数值",14,colors.Muted),24,89,655);
        var labels = LogicalOutput.Table(Map).Select((slot,index) =>
        {
            int y = 119 + index*26;
            Add(host, Text(slot.Label,14,strong:true),24,y,72);
            var origin = Text(Short(slot.Origin ?? "未分配",39),14,slot.Auxiliary ? colors.Accent : colors.Muted);
            origin.ToolTip = slot.Origin;
            Add(host, origin, 109,y,440,25);
            var value = Text("",14);
            Add(host, value, 567,y,103,25);
            return (slot,value);
        }).ToArray();
        void Refresh()
        {
            var s = Snapshot;
            Set(status, s.Live ? "正在输出 · " + s.Game : s.Fresh ? "输入预览 · 未输出，X 显示转角，不代表游戏收到信号" :
                s.ExternalIssue ?? (s.Running ? "等待已分配的输入 · 暂停输出" : "未启动 · 仅显示分配关系"));
            foreach (var (slot,label) in labels) Set(label,slot.Value(s));
        }
        var timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(80) };
        timer.Tick += (_,_)=>Refresh();
        dialog.Closed += (_,_)=>timer.Stop();
        Refresh();
        timer.Start();
        dialog.ShowDialog();
    }
}
