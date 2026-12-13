using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private const string VJoyRelease = "https://github.com/BrunnerInnovation/vJoy/releases/tag/v2.2.2.0";

    internal void FirstRun()
    {
        if (store.Skipped == 0 && !store.InvalidDevices && !File.Exists(Path.Combine(store.Root,"settings.json")) &&
            !File.Exists(Path.Combine(store.Root,"devices.json")) && store.Games.Count == 2 &&
            store.Games.SequenceEqual(new[] { Profiles.Forza, Profiles.Truck }))
            SetupChecklist(true);
    }

    private void SetupChecklist(bool first = false)
    {
        if (engine.Busy) { Banner("请先安全停止，再检查驱动。"); return; }
        var dialog = Dialog(first ? "欢迎使用 Pad2Wheel  /  先检查这台电脑" : "Windows 环境与安装指引", 745, 596);
        var body = (Canvas)dialog.Content;
        void Link(string title,string url,int y) => Add(body,Action(title,() =>
            Process.Start(new ProcessStartInfo(url) {UseShellExecute=true}),tip:url),523,y,195,38);
        Add(body,Text("只读检查，不接管设备、不安装驱动、不改游戏文件。",15,colors.Muted),24,64,690);
        Add(body,Text("1    vJoy 设备 1    /    必需",18,strong:true),24,105,480);
        Link("打开官方 vJoy 发布页",VJoyRelease,99);
        var vjoy = Text("正在检测…",15,colors.Accent);
        Add(body,vjoy,24,147,693,50);
        Add(body,Text("使用官方 2.2.2.0 默认安装路径。打开 Configure vJoy，核对设备 1 的 X、Y、Z 轴和至少 14 键（建议 16）。勿重置已有设备。被占用时先退出占用程序。",14,colors.Muted),24,197,690,56);
        Add(body,Text("2    HidHide 防抢    /    可跳过",18,strong:true),24,261,491);
        Link("打开官方 HidHide 发布页",InputIsolation.DownloadPage,254);
        var hide = Text("",14,colors.Muted);
        Add(body,hide,24,302,693,57);
        Add(body,Text("3    连接与驾驶",18,strong:true),24,367,690);
        Add(body,Text("设备页分配来源 → 底座连接、校准与回中 → 游戏页核对绑定。只有白名单游戏在前台才输出。换设备前先停止；仅改软件映射无需重配驱动。",14,colors.Muted),24,403,689,56);
        Add(body,Text("安装前核对官方来源和数字签名；仅在需要时授权 UAC。按安装提示重启并重新打开本程序，不要关闭系统安全功能。",14,colors.Warm),24,465,691,52);
        Button rescan = null;
        rescan = Action("重新检测",()=>_ = Check());
        Add(body,rescan,365,533,140,40);
        Add(body,Action(first ? "完成指引" : "返回",()=>
        {
            if (first && !File.Exists(Path.Combine(store.Root,"settings.json"))) store.Save(store.Settings);
            dialog.Close();
        },true),517,533,199,40);
        Add(body,Text("全局设置 → 环境与安装指引 可再次查看",13,colors.Muted),24,545,329);
        async Task Check()
        {
            rescan.IsEnabled=false;
            try
            {
                var result=await Task.Run(EnvironmentCheck.Run);
                bool ready=result.Axes.StartsWith("●");
                Set(vjoy, ready ? "可用 · 设备 1 空闲 · 驱动与接口 0x0222 匹配 · X / Y / Z · " + result.Axes : result.Axes,
                    ready ? colors.Good : colors.Warm);
                string version = Registry.GetValue(@"HKEY_CLASSES_ROOT\Installer\Dependencies\NSS.Drivers.HidHide.x64","Version",null)?.ToString();
                Set(hide,(version == null ? "未查到安装记录" : "安装记录 " + version) + "。只有实体和虚拟设备同时响应时才考虑。内置规则仅支持单只 G7 Pro 2.4G 接收器；已有外部规则请用原工具管理。");
            }
            catch (Exception ex)
            {
                if (vjoy.Text == "正在检测…") Set(vjoy, "vJoy 检查未完成。", colors.Warm);
                Set(hide,"检查未完成：" + ConfigError(ex),colors.Warm);
            }
            finally { rescan.IsEnabled=true; }
        }
        dialog.Loaded += (_,_)=>_ = Check();
        dialog.ShowDialog();
    }
}
