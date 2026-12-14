using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using G7Pro.Extensions;

namespace G7Pro;

internal sealed partial class MainWindow
{
    readonly MatrixBle matrix=new();
    void OpenMatrix()
    {
        var win=Dialog("ESP32-S3-Matrix   /   转向与固件",750,636);
        var body=(Canvas)win.Content;
        var g=MatrixHub.Sensor;
        var running=false;
        var scan=new ComboBox();
        var axis=new ComboBox{ItemsSource=new[]{"X 轴","Y 轴","Z 轴"},SelectedIndex=g.Axis};
        var invert=new CheckBox{Content="反向",IsChecked=g.Sign<0,Foreground=colors.Ink};
        var ports=new ComboBox();
        var status=Text("",16,strong:true);
        var data=Text("",16);
        var info=Text("先连接，摆正并保持静止，再校准。更换轴或反向需重新校准。",15,colors.Muted);
        var log=new TextBox{IsReadOnly=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            TextWrapping=TextWrapping.Wrap,FontSize=14,Padding=new Thickness(6)};
        Add(body,scan,24,72,345,43);
        Add(body,status,24,126,702,30);
        Add(body,data,24,161,702,30);
        Add(body,axis,24,206,100,40);
        Add(body,invert,143,215,80,30);
        Add(body,info,24,315,702,60);
        Add(body,Text("USB 刷写   /   仅适用微雪 4 MB 版本，先备份，按住 BOOT 点按 RESET",16,strong:true),24,388,704,33);
        Add(body,ports,24,431,209,43);
        Add(body,log,24,487,702,124);
        bool Confirm(string message)=>MessageBox.Show(win,message,"确认设备与操作",MessageBoxButton.YesNo,
            MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
        void Line(string s){log.AppendText(s+"\n");log.ScrollToEnd();}
        void Button(string title,int x,int y,int w,Func<Task> action,bool primary=false)
        {
            PitAction(body,title,async ()=>{
                if(running)return;
                running=true;ports.IsEnabled=scan.IsEnabled=false;
                try{await action();}
                catch(Exception e){Line(e.Message);info.Text=e.Message;}
                finally{running=false;ports.IsEnabled=scan.IsEnabled=true;}
            },x,y,w,43,primary);
        }
        void Stopped()
        {
            if(Locked||showSample)throw new InvalidOperationException("请先安全停止底座并关闭手机配对。");
        }
        void Refresh(){ports.ItemsSource=WindowsPorts.Com();ports.SelectedIndex=-1;}
        ulong[] found=[];
        Button("扫描",380,72,100,async ()=>{
            Stopped();info.Text="扫描中，请等待 5 秒…";scan.ItemsSource=null;
            found=await MatrixBle.Scan();
            scan.ItemsSource=found.Select(a=>$"MatrixGyro    {a:X12}").ToArray();
            info.Text=found.Length==0?"未找到设备，请确认蓝牙已打开、开发板已启动且未被占用。":"请按地址选择开发板，再点连接。";
        });
        Button("连接",490,72,108,async ()=>{
            Stopped();
            if(scan.SelectedIndex<0)throw new IOException("请扫描并选择设备");
            info.Text="正在订阅 BLE 通知…";
            await matrix.Connect(found[scan.SelectedIndex]);
            info.Text="检查 XYZ 读数，选转动时变化最大的轴，摆正后静止校准。";
        },true);
        Button("断开",608,72,118,()=>{
            matrix.Dispose();info.Text="已断开。重连前请安全停止底座。";return Task.CompletedTask;
        });
        Button("静止校准",227,204,138,()=>{
            Stopped();
            lock(g)
            {
                if(!g.Fresh(Environment.TickCount64))throw new IOException("尚无新鲜数据");
                g.Begin(axis.SelectedIndex,invert.IsChecked==true);
            }
            info.Text="保持静止至 100 帧。校准完成后可分配转向。";
            return Task.CompletedTask;
        },true);
        Button("摆正归零",376,204,135,()=>{
            Stopped();
            lock(g)
            {
                if(!g.Fresh(Environment.TickCount64)||!g.Ready)throw new IOException("请先校准");
                g.Angle=0;
            }
            info.Text="已归零。启动底座后松开输入，点首页「一键回中」。";
            return Task.CompletedTask;
        });
        Button("分配转向 + Xbox",522,204,204,()=>{
            Stopped();
            lock(g) if(!g.Fresh(Environment.TickCount64)||!g.Ready||g.Axis!=axis.SelectedIndex||(g.Sign<0)!=invert.IsChecked)
                throw new IOException("请按当前轴和方向完成校准");
            if(Confirm("将转向改为 MatrixGyro，踏板和按键改为 XInput。原有这些通道的分配将被替换，继续吗？"))
            {
                SaveMap(MatrixHub.Assign(Map));
                info.Text="已保存。关闭面板，启动外设转向，松开输入并一键回中。";
            }
            return Task.CompletedTask;
        },true);
        Add(body,Text("实体 ±90°  →  虚拟 ±180°    ·    游戏配置建议 360°    ·    漂移时安全停止后归零",15,colors.Muted),24,267,702,37);
        Button("刷新 COM",246,431,155,()=>{Refresh();return Task.CompletedTask;});
        Button("检查板卡并刷写固件",414,431,312,async ()=>{
            Stopped();
            if(ports.SelectedItem is not string port||!WindowsPorts.Com().Contains(port))throw new IOException("请刷新并选择 COM 端口");
            if(!Confirm($"确认 {port} 是自己的微雪 ESP32-S3-Matrix？将断开 BLE 并进入下载模式检查芯片。"))return;
            matrix.Dispose();
            var folder=Path.Combine(AppContext.BaseDirectory,"Matrix");
            var exe=Path.Combine(folder,"esptool.exe");
            using var fw=File.OpenRead(Path.Combine(folder,"MatrixGyro.bin"));
            using var tool=File.OpenRead(exe);
            MatrixFlash.Check(fw,MatrixFlash.Firmware);
            MatrixFlash.Check(tool,MatrixFlash.Tool);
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
            if(!Confirm($"{port} 检出 ESP32-S3 / 4 MB。无法自动确认 PCB 型号。请确认是微雪 Matrix、已备份且未启用加密或安全启动。将从 0x0 覆盖程序和部分数据，继续吗？"))return;
            if(!WindowsPorts.Com().Contains(port))throw new IOException("端口已变化，请重新检查");
            var result=await Run(true);
            if(!result.Contains("Hash of data verified"))throw new IOException("未收到写入校验成功信息，请检查日志。");
            Line("刷写校验成功。点按 RESET 后重新扫描。");
        },true);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
        timer.Tick+=(_,_)=>{
            lock(g)
            {
                bool fresh=g.Fresh(Environment.TickCount64);
                status.Text=$"{matrix.Label}    ·    {g.Status}   {g.Count}/100";
                data.Text=fresh?$"X {g.X:F2}    Y {g.Y:F2}    Z {g.Z:F2} °/s      转角 {g.Angle:F1}°    /    {"XYZ"[g.Axis]} 轴":"等待新数据";
            }
        };
        win.Closing+=(_,e)=>e.Cancel=running;
        win.Closed+=(_,_)=>timer.Stop();
        try{Refresh();}catch(Exception e){Line(e.Message);}
        timer.Start();win.ShowDialog();
    }
}
