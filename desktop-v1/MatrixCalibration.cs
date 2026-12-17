using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using G7Pro.Extensions;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private string zeroNotice;
    private long zeroNoticeUntil;

    // Capture the exact origin at click time, independently of the output gate.
    private string ManualCenter(bool boardOnly = false)
    {
        bool board = MatrixHub.Steering(Map);
        if (!boardOnly && !board)
        {
            engine.Request("center");
            return "正在检查回中条件…";
        }
        var g = MatrixHub.Sensor;
        lock (g)
        {
            bool fresh = g.Center(Environment.TickCount64, true) == "ready";
            if (board && engine.Busy) engine.Request("center", System.Diagnostics.Stopwatch.GetTimestamp());
            zeroNotice = fresh ? "已将当前位置设为 0°。" : "已重置零点，恢复连接后从首帧开始计算。";
        }
        zeroNoticeUntil = Environment.TickCount64 + 3000;
        return zeroNotice;
    }

    private void LearnMount()
    {
        if (engine.Busy) StopDialog(exit: false);
        if (engine.Busy) return;
        if (Locked || showSample) { Banner("请先关闭手机配对，再学习转轴。"); return; }
        if (!matrix.State.Ready) { Banner("请先连接开发板，收到数据即可学习转轴。"); return; }
        var g = MatrixHub.Sensor;
        bool staged = page == "devices" || draft?.Dirty == true;
        var window = Dialog("学习转轴  /  三轴合成", 650, 390);
        var host = (Canvas)window.Content;
        Add(host, Text("按平时的角度握住手柄或方向盘。开发板可以斜装或贴在轮缘，学习过程中请保持固定。", 16, colors.Muted), 25, 74, 600, 62);
        var instruction = Text("1   放在实际正中，停稳后点「开始学习」。", 19, strong: true);
        var progress = Text("学习转轴只改变开发板转向，不修改油刹和按键。", 15, colors.Muted);
        Add(host, instruction, 25, 150, 596, 80);
        Add(host, progress, 25, 236, 600, 65);
        MountCalibration sweep = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        PitAction(host, "取消", window.Close, 25, 317, 110, 45);
        var start = PitAction(host, "开始学习", () => { }, 276, 317, 137, 45);
        var save = PitAction(host, staged ? "应用到草稿" : "保存并使用三轴合成", () => { }, 424, 317, 201, 45, true);
        Identify(start,"mount-start");
        Identify(save,"mount-apply");
        save.IsEnabled = false;
        void Fail(string problem)
        {
            timer.Stop();
            sweep = null;
            save.IsEnabled = false;
            instruction.Text = problem;
            progress.Text = "原有分配保持不变。回到正中，停稳后可以重试。";
            start.Content = "重新学习";
        }
        void Update()
        {
            lock (g) sweep.Update(g, Environment.TickCount64);
            save.IsEnabled = sweep.Result != null;
            instruction.Text = sweep.Result != null ? "3   已识别转轴。保持正中，确认使用三轴合成。" :
                sweep.Returning ? "2   向左转回刚才的正中位置，停稳。" :
                "1   缓慢向右转约 45° 并停稳，等提示后再转回。";
            progress.Text = sweep.Result is { } n
                ? $"转轴方向    X {n.X:F3}     Y {n.Y:F3}     Z {n.Z:F3}     ·     向右为正"
                : $"相对起点转动约 {sweep.Distance:F1}°    ·    请只做转向动作，避免同时抬头或侧摆。";
        }
        start.Click += (_,_) =>
        {
            try
            {
                lock (g) sweep = new MountCalibration(g, Environment.TickCount64);
                start.Content = "重新学习";
                Update();
                timer.Start();
            }
            catch (InvalidOperationException e) { Fail(e.Message); }
        };
        timer.Tick += (_,_) =>
        {
            try { Update(); }
            catch (InvalidOperationException e) { Fail(e.Message); }
        };
        save.Click += (_,_) =>
        {
            try
            {
                SteeringAxis result;
                lock (g)
                {
                    sweep.Update(g, Environment.TickCount64);
                    result = sweep.Result ?? throw new InvalidOperationException("请回到正中并保持静止。");
                    g.Zero();
                }
                var next = MatrixHub.CalibrateMount(Work, result);
                if (staged)
                {
                    if (page != "devices") Navigate("devices");
                    focusRole = Role.Steering;
                    Stage(next);
                    historyCue = "已学习转轴，请保存分配";
                }
                else SaveMap(next);
                window.Close();
            }
            catch (Exception e) { Fail(e.Message); }
        };
        try { window.ShowDialog(); }
        finally { timer.Stop(); }
    }
}
