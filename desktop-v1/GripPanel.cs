using System.Windows.Controls;
using System.Windows.Threading;
using G7Probe;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private Button grip;
    private void GripPanel()
    {
        if (engine.Race.Armed) { engine.Race.Disarm(); return; }
        if (!engine.Busy || !engine.State.Fresh || !engine.State.PadReady)
        { Banner("请先启动底座，确认手柄与转向数据正常。"); return; }
        int slot = Pad.Single(Pad.ReadSlot, out _);
        if (slot < 0) { Banner("请只连接要震动的那一只 Xbox 兼容手柄。"); return; }
        var dialog = Dialog("地平线 4  /  左握把短震", 580, 321);
        var body = (Canvas)dialog.Content;
        Add(body, Text($"本次启动 · XInput #{slot + 1} · 换挡和打滑短震，不是力反馈。\n请关闭独立试验，在游戏打开数据输出 127.0.0.1:31364。\n请只保留目标手柄，XInput 无法核实型号。", 16), 24, 72, 535, 100);
        var instruction = Text("", 19, colors.Ready);
        Add(body, instruction, 24, 183, 535, 61);
        Add(body, Action("取消", dialog.Close), 421, 251, 133, 43);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int phase = 0;
        timer.Tick += (_, _) =>
        {
            if (!dialog.IsActive) { phase = 0; return; }
            Pad pad;
            int actual;
            try { actual = Pad.Single(Pad.ReadSlot, out pad); }
            catch (UserIssue error) { dialog.Close(); Banner(error.Message); return; }
            if (watch.Elapsed.TotalSeconds > 30 || !engine.Busy || !engine.State.Fresh || actual != slot)
            { dialog.Close(); Banner("确认超时或连接改变，未开启震动。"); return; }
            if (pad.Buttons == 0 && phase is 0 or 2 or 4) phase++;
            else if (phase == 1 && pad.Buttons == 1) phase++;
            else if (phase == 3 && pad.Buttons == 2) phase++;
            else if (pad.Buttons != 0 && !(phase == 2 && pad.Buttons == 1 || phase == 4 && pad.Buttons == 2)) phase = 0;
            instruction.Text = phase switch { 1 => "在目标手柄按一下 A，再松开。", 3 => "按一下 B 并松开，确认开启短震。", _ => "请松开按键。" };
            if (phase == 5) { engine.Race.Arm(slot); dialog.Close(); }
        };
        dialog.Closed += (_, _) => timer.Stop();
        dialog.Loaded += (_, _) => timer.Start();
        dialog.ShowDialog();
    }
}
