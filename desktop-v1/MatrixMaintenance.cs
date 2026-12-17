using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using G7Pro.Extensions;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private bool MatrixConfirm(Window owner, string title, string description, string accept, bool destructive = false)
    {
        var dialog = Dialog(title, 570, 266);
        dialog.Owner = owner;
        var host = (Canvas)dialog.Content;
        Add(host, Text(description, 15), 26, 77, 518, 108);
        var cancel = PitAction(host, "取消", dialog.Close, 269, 197, 118);
        cancel.IsDefault = true;
        var confirm = PitAction(host, accept, () => dialog.DialogResult = true, 398, 197, 146, 44, !destructive);
        if (destructive) confirm.Foreground = confirm.BorderBrush = colors.Bad;
        Identify(confirm, "matrix-confirm");
        return dialog.ShowDialog() == true;
    }

    private void MatrixMaintenance(Window owner)
    {
        var win = Dialog("固件维护  /  ESP32-S3-Matrix", 732, 524);
        win.Owner = owner;
        var host = (Canvas)win.Content;
        Add(host, Text("仅适用于微雪 ESP32-S3-Matrix · 4 MB", 18, colors.Warm, strong:true), 26, 77, 676, 31);
        Add(host, Text("请先备份闪存，关闭串口监视器。按住 BOOT，点按 RESET，松开 BOOT，再刷新并选择下载端口。检查板卡后还需确认才会写入。",15,colors.Muted), 26, 118, 678, 55);
        var ports = MatrixPicker(host,"下载端口","请选择下载端口",26,188,383);
        var refresh = PitAction(host,"刷新端口",()=>{},420,188,121,42);
        var check = PitAction(host,"检查板卡",()=>{},552,188,154,42);
        Identify(check,"matrix-flash-check");
        Add(host, Text("操作记录", 15, strong:true),26,254,204,26);
        var log = Text("等待选择下载端口。",14,colors.Muted);
        var scroll = Scroller(log);
        Add(host,new Border{Background=colors.Recess,BorderBrush=colors.Edge,BorderThickness=new Thickness(1),
            Child=scroll,Padding=new Thickness(13,10,8,10),CornerRadius=new CornerRadius(5)},26,287,680,149);
        var back = PitAction(host,"返回设置",win.Close,552,456,154,42);
        Identify(back,"matrix-flash-back");
        bool busy = false;
        void Line(string line)
        {
            log.Text += line + "\n";
            scroll.ScrollToEnd();
        }
        void Update()
        {
            back.IsEnabled = ports.IsEnabled = refresh.IsEnabled = !busy;
            check.Content = busy ? "处理中…" : "检查板卡";
            check.IsEnabled = !busy && !Locked && !showSample && ports.SelectedItem is string;
        }
        void RefreshPorts()
        {
            ports.ItemsSource = WindowsPorts.Com();
            ports.SelectedIndex = -1;
            Update();
        }
        ports.SelectionChanged += (_,_) => Update();
        refresh.Click += (_,_) => RefreshPorts();
        check.Click += async (_,_) =>
        {
            if (busy || Locked || showSample || ports.SelectedItem is not string port) return;
            busy = true;
            log.Text = "";
            log.Foreground = colors.Ink;
            Update();
            try
            {
                bool Confirm(string message) => MatrixConfirm(win,"确认维护操作",message,"继续");
                await FlashMatrix(port, Confirm, message => MatrixConfirm(win,"确认写入固件",message,"确认刷写",true), Line);
            }
            catch(Exception error) { log.Foreground = colors.Bad; Line(error.Message); }
            finally
            {
                busy = false;
                if (log.Text.Length == 0) Line("已取消操作。");
                Update();
            }
        };
        win.Closing += (_,e) => e.Cancel = busy;
        RefreshPorts();
        win.ShowDialog();
    }

    private async Task FlashMatrix(string port, Func<string,bool> Confirm, Func<string,bool> confirmWrite, Action<string> Line)
    {
        if (Locked || showSample || !WindowsPorts.Com().Contains(port))
            throw new IOException("请先安全停止、关闭配对并选择有效的下载端口。");
        var folder=Path.Combine(AppContext.BaseDirectory,"Matrix");
        var exe=MatrixTool.Locate(folder);
        using var fw=File.OpenRead(Path.Combine(folder,"MatrixGyro.bin"));
        MatrixFlash.Check(fw,MatrixFlash.Firmware);
        if(!File.Exists(exe))
        {
            if(!Confirm("固件已内置。首次 USB 刷写需要从 Espressif 官方 GitHub 下载 esptool 4.8.1（约 32 MB），校验后保存在本机。现在下载吗？"))return;
            Line("正在下载并校验 esptool 4.8.1…");
            await MatrixTool.Download(exe);
        }
        using var tool=File.OpenRead(exe);
        MatrixFlash.Check(tool,MatrixFlash.Tool);
        if(!Confirm($"确认 {port} 是自己的微雪 ESP32-S3-Matrix？将断开串口和蓝牙并进入下载模式检查芯片。"))return;
        if(!WindowsPorts.Com().Contains(port))throw new IOException("端口已变化，请刷新并选择 COM 端口");
        await matrix.Usb.CloseAsync();
        matrix.Ble.Dispose();
        Line("工具和镜像 SHA-256 通过，检查 "+port);
        async Task<string> Run(bool write)
        {
            var start=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=folder,
                RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
            foreach(var arg in MatrixFlash.Args(port,write))start.ArgumentList.Add(arg);
            using var p=Process.Start(start)??throw new IOException("无法启动 esptool");
            var output=new StringBuilder();
            async Task Read(StreamReader reader)
            {
                while(await reader.ReadLineAsync() is string line){output.AppendLine(line);Line(line);}
            }
            await Task.WhenAll(Read(p.StandardOutput),Read(p.StandardError),p.WaitForExitAsync());
            if(p.ExitCode!=0)throw new IOException("esptool 失败，请查看日志并检查 BOOT、USB 线和端口占用。");
            return output.ToString();
        }
        if(!MatrixFlash.Matches(await Run(false)))throw new IOException("芯片或容量不匹配，禁止写入。");
        if(!confirmWrite($"{port} 检出 ESP32-S3 / 4 MB。无法自动确认 PCB 型号。请确认是微雪 Matrix、已备份且未启用加密或安全启动。将从 0x0 覆盖程序和部分数据，继续吗？"))return;
        if(!WindowsPorts.Com().Contains(port))throw new IOException("端口已变化，请重新检查");
        var result=await Run(true);
        if(!result.Contains("Hash of data verified"))throw new IOException("未收到写入校验成功信息，请检查日志。");
        Line("刷写校验成功。点按 RESET 后重新扫描。");
    }
}
