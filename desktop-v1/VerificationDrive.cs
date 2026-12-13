using System.Diagnostics;
using G7Probe;

namespace G7Pro;

internal static partial class Verification
{
    private static void TestMotion(List<string> proof)
    {
        long start = Stopwatch.GetTimestamp();
        long At(double seconds) => start + (long)(Stopwatch.Frequency * seconds);
        Frame Motion(double seconds, double angle, double speed)
        {
            double r = angle * Math.PI / 180;
            return new Frame(At(seconds), new Vec(4 - 14 * speed, 1, -2), new Vec(7600 * Math.Cos(r), 7600 * Math.Sin(r), 800));
        }
        DriveSession Calibrated()
        {
            var drive = new DriveSession();
            drive.Accept(Motion(0, 0, 0));
            drive.StartCalibration(At(0), true);
            for (int i = 1; i <= 157; i++) Require(drive.Accept(Motion(i / 125.0, 0, 0)), "125 Hz 样本逐帧进入");
            drive.CheckCalibration(At(1.26));
            Require(drive.Stage == 2, "静置阶段");
            for (int i = 158; i <= 410; i++)
            {
                double seconds = i / 125.0;
                double change = Math.Clamp((seconds - 1.26) * 60, 0, 60);
                drive.Accept(Motion(seconds, change, change is > 0 and < 60 ? 60 : 0));
                drive.CheckCalibration(At(seconds));
            }
            Require(drive.Stage == 3, "短转阶段 " + drive.Message);
            drive.Accept(Motion(3.32, 0, 0));
            drive.Center(true, new Pad { Throttle = 8 });
            Require(drive.Stage == 3, "扳机按下时禁止接通");
            drive.Center(true, new Pad());
            Require(drive.Stage == 4 && drive.MaySend(true, new Pad()), "回中与接通");
            return drive;
        }

        var drive = Calibrated();
        Require(drive.UpdateInput(At(3.321), true, false, default), "按键稳定");
        Require(!drive.UpdateInput(At(3.35), false, false, default) && drive.ResumePending &&
            !drive.MaySend(false, default), "短暂按键失联时归中停发");
        drive.Accept(Motion(3.38, 0, 0));
        var pressed = new Pad { Throttle = 20 };
        Require(drive.UpdateInput(At(3.381), true, false, pressed) &&
            !drive.MaySend(true, pressed), "按键恢复时禁止带油门接通");
        Require(drive.UpdateInput(At(3.384), true, false, default) &&
            drive.MaySend(true, default) && !drive.ResumePending, "短暂中断后回到旧中心并松手自动恢复");
        Require(!drive.IsFresh(At(3.631)), "250 毫秒样本超时");
        drive.UpdateInput(At(3.631), true, false, default);
        Require(drive.Stage == 3 && !drive.MaySend(false, new Pad()), "掉线归中与再回中门槛");
        var standby = Calibrated();
        standby.UpdateInput(At(3.321), true, false, default, wasLive: false);
        Require(!standby.UpdateInput(At(3.57), true, false, default, wasLive: false) &&
            standby.ResumePending && !standby.Recenter && !standby.MaySend(false, default), "待机 250 毫秒只停输出");
        standby.Accept(Motion(4.60, 15, 0), wasLive: false);
        Require(standby.UpdateInput(At(4.601), true, false, default, wasLive: false) &&
            !standby.MaySend(true, default), "短断流后手柄偏转禁止输出");
        standby.Accept(Motion(4.62, 0, 0), wasLive: false);
        foreach (var held in new[] { new Pad { Brake = 50 }, new Pad { Throttle = 50 }, new Pad { Buttons = 1 } })
        {
            Require(standby.UpdateInput(At(4.621), true, false, held, wasLive: false) &&
                !standby.MaySend(true, held), "短断流后按键或扳机按住禁止输出");
        }
        Require(standby.UpdateInput(At(4.623), true, false, default, wasLive: false) &&
            standby.MaySend(true, default) && !standby.ResumePending, "1.28 秒后回正松手自动就绪");

        var exact = Calibrated();
        exact.Accept(Motion(4.82, 0, 0), wasLive: false);
        Require(exact.UpdateInput(At(4.821), true, false, default, wasLive: false) &&
            exact.MaySend(true, default), "待机恰好 1.5 秒可复位");

        var longGap = Calibrated();
        longGap.Accept(Motion(4.821, 0, 0), wasLive: false);
        Require(longGap.UpdateInput(At(4.822), true, false, default, wasLive: false) &&
            longGap.Recenter && !longGap.MaySend(true, default), "待机超过 1.5 秒即使新帧到达仍手动回中");

        var live = Calibrated();
        live.Accept(Motion(3.57, 0, 0), wasLive: true);
        Require(live.UpdateInput(At(3.571), true, false, default) && live.Recenter &&
            !live.MaySend(true, default), "输出中 250 毫秒先恢复到新帧也必须手动回中");
        proof.Add("断流对比：输出中 250 毫秒即要求手动回中；待机短暂停发，回正、松开按钮和扳机可续用；超过 1.5 秒需手动回中。");
        proof.Add("控制：125 Hz 模拟时间戳无 60 Hz 丢弃，完整短转校准、带油门禁止接入、250 ms 超时断开通过。");
    }

    private static void TestShutdown(List<string> proof)
    {
        var calls = new List<string>();
        var result = Engine.Shutdown(() => { calls.Add("neutral"); return true; },
            () => calls.Add("service"), () => calls.Add("release"));
        Require(result.Neutral && result.Service && result.Released &&
            calls.SequenceEqual(["neutral", "service", "release"]), "正常退出顺序");
        calls.Clear();
        result = Engine.Shutdown(() => { calls.Add("neutral"); return false; },
            () => { calls.Add("service"); throw new InvalidOperationException("模拟停服务失败"); },
            () => calls.Add("release"));
        Require(!result.Neutral && !result.Service && result.Released &&
            result.Detail.Contains("模拟停服务失败") && calls.SequenceEqual(["neutral", "service", "release"]),
            "停服务失败时仍释放，并如实显示");
        proof.Add("退出：模拟控制链路验证先回中、再停服务、最后释放。回中或停服务失败有独立结果，仍尝试释放。");
    }
}
