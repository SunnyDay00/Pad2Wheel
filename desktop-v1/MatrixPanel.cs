using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using G7Pro.Extensions;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private ComboBox MatrixPicker(Canvas host, string label, string placeholder, int x, int y, int width)
    {
        var picker = new ComboBox
        {
            Template=(ControlTemplate)Templates["MatrixPicker"], Tag=placeholder,
            Background=colors.Recess, BorderBrush=colors.Edge, Foreground=colors.Ink,
            FontSize=15, MaxDropDownHeight=216, Cursor=System.Windows.Input.Cursors.Hand
        };
        picker.Resources["PitAccent"]=colors.Accent;
        picker.Resources["MatrixMuted"]=colors.Muted;
        picker.Resources["MatrixPopup"]=colors.Panel;
        picker.Resources["MatrixEdge"]=colors.Edge;
        picker.Resources["MatrixHover"]=colors.Recess;
        var item = new Style(typeof(ComboBoxItem));
        item.Setters.Add(new Setter(TemplateProperty,(ControlTemplate)Templates["MatrixPickerItem"]));
        item.Setters.Add(new Setter(ForegroundProperty,colors.Ink));
        picker.ItemContainerStyle=item;
        AutomationProperties.SetName(picker,label);
        Add(host,picker,x,y,width,42);
        return picker;
    }

    private void OpenMatrix()
    {
        var win = Dialog("ESP32-S3-Matrix  /  开发板设置",864,706);
        var body = (Canvas)win.Content;
        body.Background = colors.Canvas;
        var gyro = MatrixHub.Sensor;
        var binding = MatrixHub.Selected(Work);
        var mount = MatrixHub.Mount(Work);
        string selected = binding?.Input ?? (mount == null ? "XYZ"[gyro.Axis].ToString() : MatrixHub.Mixed);
        bool reverse = binding?.Reverse ?? gyro.Sign < 0;
        bool staging = page == "devices" || draft?.Dirty == true;
        bool learn = false, busy = false;
        string operation = "", notice = "";
        Brush noticeBrush = colors.Muted;
        long noticeUntil = 0;
        ulong[] addresses = [];
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        int PreviewIndex() => MatrixHub.PreviewIndex(selected);
        bool CanEdit() => !busy && !Locked && !showSample;
        void Section(Canvas area, string number, string title)
        {
            Add(area,Text(number,18,colors.Accent,true,true),24,18,34,28);
            Add(area,Text(title,18,strong:true),60,16,245,31);
        }
        void Feedback(string text, Brush color, int duration=4200)
        {
            notice=text;
            noticeBrush=color;
            noticeUntil=Environment.TickCount64+duration;
        }
        void Transport(Canvas area,string title,string path,int y)
        {
            Add(area,LineIcon(path,colors.Muted),25,y+10,22,22);
            Add(area,Text(title,15,strong:true),59,y+9,108,28);
        }
        // The two links can run simultaneously. The action on each row always
        // represents the next operation on that link, independent of the other.
        var links = Panel(body,24,72,816,190);
        Section(links,"01","设备连接");
        var summary=Text("",14,colors.Muted,align:TextAlignment.Right);
        Add(links,summary,260,19,394,26);
        var refresh=PitAction(links,"扫描设备",()=>{},670,11,122,36);
        Identify(refresh,"matrix-scan");
        Transport(links,"USB 串口","M12 20V4 M9 7L12 3L15 7 M12 16L6 11V8 M12 13L18 9V6 M4 5H8V9H4Z M16 3H20V7H16Z M10 20A2 2 0 1 0 14 20A2 2 0 1 0 10 20",60);
        Transport(links,"蓝牙 BLE","M5 6L18 17L12 22V2L18 7L5 18",123);
        Add(links,new Border{Background=colors.Edge},24,112,768,1);
        var usb=MatrixPicker(links,"USB 串口","未找到串口",166,60,313);
        var ble=MatrixPicker(links,"蓝牙开发板","请先扫描蓝牙设备",166,123,313);
        Identify(usb,"matrix-usb-port");
        Identify(ble,"matrix-ble-board");
        var usbStatus=Text("",14,colors.Muted);
        var bleStatus=Text("",14,colors.Muted);
        Add(links,usbStatus,504,70,148,27);
        Add(links,bleStatus,504,133,148,27);
        var usbAction=PitAction(links,"连接串口",()=>{},660,60,132,42);
        var bleAction=PitAction(links,"扫描蓝牙",()=>{},660,123,132,42);
        Identify(usbAction,"matrix-usb-action");
        Identify(bleAction,"matrix-ble-action");

        var tuning = Panel(body,24,278,816,286);
        Section(tuning,"02","转向与预览");
        var mode=Text("",14,colors.Muted);
        Add(tuning,mode,204,20,414,27);
        var zero=PitAction(tuning,"当前位置归零",()=>{},635,12,157,38);
        Identify(zero,"matrix-zero");
        zero.Foreground=zero.BorderBrush=colors.Accent;
        var meters=new Canvas();
        Add(tuning,new Border { Background=colors.Recess,CornerRadius=new CornerRadius(5),Child=meters },24,65,768,84);
        var readings=new TextBlock[4];
        for(int i=0;i<4;i++)
        {
            int x=i*192;
            if(i>0) Add(meters,new Border{Background=colors.Edge},x,13,1,58);
            Add(meters,Text(i==3?"转向角度":$"{"XYZ"[i]} 轴  ·  °/s",13,colors.Muted,align:TextAlignment.Center),x+4,10,184,23);
            readings[i]=Text("—",27,i==3?colors.Accent:colors.Ink,true,true,TextAlignment.Center);
            Add(meters,readings[i],x+4,37,184,39);
        }
        Add(tuning,Text("输入轴",15,strong:true),24,178,89,27);
        var axisButtons=new Dictionary<string,Button>();
        int pos=122;
        foreach (var axis in new[]{"X","Y","Z",MatrixHub.Mixed})
        {
            int width=axis==MatrixHub.Mixed ? 122 : 76;
            var choice=PitAction(tuning,MatrixHub.AxisName(axis),()=>{},pos,168,width,41);
            Identify(choice,"matrix-select-"+axis);
            axisButtons.Add(axis,choice);
            pos+=width+8;
        }
        Add(tuning,Text("转向反向",15,strong:true),638,178,85,27);
        var invert=PitAction(tuning,"",()=>{},728,170,64,36);
        invert.Background=invert.BorderBrush=Brushes.Transparent;
        Identify(invert,"matrix-reverse");
        bool? paintedReverse=null;
        Add(tuning,Text("斜装",15,strong:true),24,236,89,28);
        var learnButton=PitAction(tuning,mount==null?"学习转轴":"重新学习",()=>{learn=true;win.Close();},122,225,133,41);
        Identify(learnButton,"matrix-learn");
        Add(tuning,Text(mount==null?"安装角度倾斜时，可按实际转动方向合成三轴。":"已保存转轴方向。更换安装位置或角度后可重新学习。",14,colors.Muted),273,236,512,30);

        var info=Text("",14,colors.Muted);
        info.VerticalAlignment=VerticalAlignment.Center;
        Add(body,info,34,579,796,42);
        Add(body,new Border{Background=colors.Panel,BorderBrush=colors.Edge,BorderThickness=new Thickness(0,1,0,0)},0,627,864,79);
        var firmware=PitAction(body,"固件维护  ›",()=>{},24,645,128,43);
        Identify(firmware,"matrix-maintenance");
        firmware.Background=firmware.BorderBrush=Brushes.Transparent;
        firmware.Foreground=colors.Muted;
        bool alreadyPad=Work.Pedals==Source.Pad && Work.Buttons==Source.Pad;
        var withPad=new CheckBox
        {
            Content="同时分配手柄油刹和按键",FontSize=14,Foreground=colors.Ink,
            VerticalContentAlignment=VerticalAlignment.Center,Template=ChecklistFrame,
            Background=colors.Recess,BorderBrush=colors.Muted
        };
        Identify(withPad,"matrix-include-pad");
        Add(body,withPad,213,647,303,40);
        var retained=Text("保留现有手柄油刹和按键",14,colors.Muted,align:TextAlignment.Right);
        Add(body,retained,180,656,340,26);
        withPad.Visibility=alreadyPad ? Visibility.Collapsed : Visibility.Visible;
        retained.Visibility=alreadyPad ? Visibility.Visible : Visibility.Collapsed;
        var cancel=PitAction(body,"取消",win.Close,542,645,111,43);
        var apply=PitAction(body,"保存设置",()=>{},665,645,174,43,true);
        Identify(apply,"matrix-steering-only");
        foreach(var (axis,choice) in axisButtons)
            choice.Click+=(_,_)=>{
                if(axis==MatrixHub.Mixed && mount==null)
                {
                    if (matrix.State.Ready) {learn=true;win.Close();}
                    else Feedback("请先连接开发板，再学习实际转轴。",colors.Warm);
                    return;
                }
                selected=axis;
                if(axis==MatrixHub.Mixed && binding?.Input!=axis)reverse=false;
                noticeUntil=0;
                Update();
            };
        invert.Click+=(_,_)=>{ reverse=!reverse; noticeUntil=0; Update(); };
        bool Changed() => binding==null || binding.Input!=selected || binding.Reverse!=reverse || withPad.IsChecked==true;

        void RefreshPorts()
        {
            string last=usb.SelectedItem as string;
            matrix.RefreshPorts();
            var all=WindowsPorts.Com();
            string active=matrix.Usb.Port;
            if(active!=null&&!all.Contains(active))all=[active,..all];
            usb.ItemsSource=all;
            usb.Tag=all.Length==0?"未发现串口":"选择 USB 串口";
            usb.SelectedItem=active??(all.Contains(last)?last:all.Contains(store.Settings.MatrixSerialPort)?store.Settings.MatrixSerialPort:
                matrix.UsbCandidates.Length==1?matrix.UsbCandidates[0]:all.Length==1?all[0]:null);
        }
        void RefreshBoards()
        {
            var current=matrix.Ble.ConnectedAddress;
            ulong? previous=ble.SelectedIndex>=0&&ble.SelectedIndex<addresses.Length?addresses[ble.SelectedIndex]:null;
            addresses=current is ulong address ? matrix.Ble.Seen.Prepend(address).Distinct().ToArray() : matrix.Ble.Seen;
            ble.ItemsSource=addresses.Select(a=>$"MatrixGyro   ·   {a:X12}").ToArray();
            ble.Tag=addresses.Length==0?"尚未发现蓝牙设备":"选择蓝牙开发板";
            ble.SelectedIndex=current.HasValue||addresses.Length==1 ? 0 : previous.HasValue?Array.IndexOf(addresses,previous.Value):-1;
        }
        async Task Run(string text,Func<Task> task)
        {
            if(busy)return;
            busy=true;
            operation=text;
            Update();
            try { await task(); }
            catch (Exception e) { Feedback(e.Message,colors.Bad,9000); }
            finally { busy=false; operation=""; Update(); }
        }
        void EnsureBoard()
        {
            if(!MatrixHub.Registered(Work))AddMatrixToDraft();
        }
        usbAction.Click+=async (_,_)=>{
            bool close=matrix.Usb.Port!=null;
            await Run(close?"正在断开串口…":"正在接收串口数据…",async ()=>{
                if(close)
                {
                    usbPaused=true;
                    await matrix.Usb.CloseAsync();
                    Feedback("串口已断开。",colors.Muted);
                }
                else
                {
                    if(usb.SelectedItem is not string port)throw new IOException("请选择 USB 串口。");
                    await ConnectUsb(port,PreviewIndex(),reverse);
                    EnsureBoard();
                    Feedback(port+" 已连接，正在接收转向数据。",colors.Good);
                }
                RefreshPorts();
            });
        };
        bleAction.Click+=async (_,_)=>{
            bool close=matrix.Ble.ConnectedAddress.HasValue;
            bool search=!close&&addresses.Length==0;
            await Run(close?"正在断开蓝牙…":search?"正在扫描蓝牙设备…":"正在连接蓝牙…",async ()=>{
                if(close)
                {
                    blePaused=true;
                    matrix.Ble.Dispose();
                    Feedback("蓝牙已断开。",colors.Muted);
                }
                else if(search)
                {
                    await matrix.Ble.Scan();
                    Feedback(matrix.Ble.Seen.Length>0?"已发现开发板，选择后点「连接蓝牙」。":"没有发现蓝牙广播，请检查供电和蓝牙。",colors.Muted);
                }
                else
                {
                    if(ble.SelectedIndex<0)throw new IOException("请选择蓝牙开发板。");
                    await ConnectBle(addresses[ble.SelectedIndex],PreviewIndex(),reverse);
                    EnsureBoard();
                    Feedback("蓝牙已连接。",colors.Good);
                }
                RefreshBoards();
            });
        };
        refresh.Click+=async (_,_)=>await Run("正在扫描设备…",async ()=>{
            await ScanInputs(true,true);
            RefreshPorts();
            RefreshBoards();
            Feedback(ScanCaption(matrix.InputStatus),scanFailed?colors.Bad:colors.Muted);
        });
        zero.Click+=(_,_)=>{ Feedback(ManualCenter(true),colors.Good); Update(); };
        firmware.Click+=(_,_)=>{
            MatrixMaintenance(win);
            RefreshPorts();
            RefreshBoards();
            Update();
        };
        withPad.Click+=(_,_)=>{noticeUntil=0;Update();};
        apply.Click+=(_,_)=>{
            if(!Changed()){win.Close();return;}
            try
            {
                var next=withPad.IsChecked==true ? MatrixHub.Assign(Work,selected,reverse) : MatrixHub.Steer(Work,selected,reverse);
                bool replacing=Work.Steering!=Source.None && !MatrixHub.Steering(Work) ||
                    withPad.IsChecked==true && (Work.Pedals==Source.External || Work.Buttons==Source.External || Work.Hardware.Triggers);
                bool draftMode=staging||page=="devices"||draft?.Dirty==true;
                if(replacing && !MatrixConfirm(win,"替换现有分配",withPad.IsChecked==true ?
                    "将转向交给开发板，油刹和按键交给手柄。对应的原有分配和冲突的辅助映射会被替换。" :
                    "将转向交给开发板，保留当前油刹和按键。",draftMode?"加入草稿":"确认保存"))return;
                if(draftMode)
                {
                    if(page!="devices")Navigate("devices");
                    focusRole=Role.Steering;
                    Stage(next);
                    historyCue="已更新开发板转向，请保存分配";
                }
                else SaveMap(next);
                win.Close();
            }
            catch(Exception e){Feedback(e.Message,colors.Bad,9000);}
        };
        void Update()
        {
            bool editable=CanEdit();
            bool serial=matrix.Usb.Port!=null;
            bool radio=matrix.Ble.ConnectedAddress.HasValue;
            bool opening=matrix.Usb.Busy&&!serial;
            bool ready=matrix.State.Ready;
            bool change=Changed();
            bool toDraft=staging||page=="devices"||draft?.Dirty==true;
            refresh.IsEnabled=editable&&!opening;
            usb.IsEnabled=editable&&!serial&&!opening&&usb.Items.Count>0;
            ble.IsEnabled=editable&&!radio&&ble.Items.Count>0;
            usbAction.Content=serial?"断开串口":opening?"连接中…":"连接串口";
            usbAction.IsEnabled=editable&&!opening&&(serial||usb.SelectedIndex>=0);
            bleAction.Content=radio?"断开蓝牙":addresses.Length==0?"扫描蓝牙":"连接蓝牙";
            bleAction.IsEnabled=editable&&(radio||addresses.Length==0||ble.SelectedIndex>=0);
            Set(usbStatus,serial?"●  已连接":opening?"●  连接中":usb.Items.Count==0?"○  离线":"○  未连接",serial?colors.Good:colors.Muted);
            Set(bleStatus,radio?"●  已连接":addresses.Length>0?"○  待连接":"○  未连接",radio?colors.Good:colors.Muted);
            Set(summary,matrix.Attached?matrix.InputStatus:"",ready?colors.Good:colors.Warm);
            foreach(var (key,button) in axisButtons)
            {
                bool active=selected==key;
                button.IsEnabled=editable;
                button.Foreground=active?colors.Accent:key==MatrixHub.Mixed&&mount==null?colors.Muted:colors.Ink;
                button.BorderBrush=active?colors.Accent:colors.Edge;
                button.Background=active?colors.Recess:colors.Panel;
                AutomationProperties.SetName(button,MatrixHub.AxisName(key)+(active?"，已选":""));
            }
            if(paintedReverse!=reverse)
            {
                invert.Content=SwitchTrack(reverse);
                AutomationProperties.SetName(invert,reverse?"转向反向，已开启":"转向反向，已关闭");
                paintedReverse=reverse;
            }
            invert.IsEnabled=withPad.IsEnabled=editable;
            learnButton.IsEnabled=editable&&ready;
            zero.IsEnabled=!showSample;
            firmware.IsEnabled=editable&&!opening;
            cancel.IsEnabled=!busy;
            cancel.Visibility=change ? Visibility.Visible : Visibility.Hidden;
            apply.IsEnabled=!busy&&(!change||editable);
            apply.Content=change?(toDraft?"加入草稿":"保存设置"):"完成";
            Set(mode,MatrixHub.AxisName(selected)+(reverse?"  ·  反向":"")+"    →    vJoy X"+(change?"    ·    预览":""),colors.Muted);
            lock(gyro)
            {
                bool live=matrix.Attached&&gyro.Fresh(Environment.TickCount64);
                double degrees=selected==MatrixHub.Mixed ? gyro.Mixed(mount)*(reverse?-1:1) : gyro.Preview(PreviewIndex(),reverse);
                for(int i=0;i<3;i++)Set(readings[i],live?gyro.Rates[i].ToString("+0.00;-0.00;0.00"):"—");
                Set(readings[3],live?degrees.ToString("+0.0°;-0.0°;0.0°"):"—");
            }
            bool recent=Environment.TickCount64<noticeUntil;
            string hint=busy?operation:recent?notice:Locked?"底座运行或配对中。可实时查看和归零，修改设置前请先安全停止并关闭配对。":
                change?(withPad.IsChecked==true?"将同时更新转向、油刹和按键。":"仅更新转向设置，保留原有油刹和按键。"):
                ready?"点击「当前位置归零」立即将当前姿势设为正中。":matrix.Attached?"连接已建立，等待开发板发送有效数据。":
                "选择 USB 串口或扫描蓝牙即可连接。离线时仍可保存转向设置。";
            Set(info,hint,busy?colors.Ready:recent?noticeBrush:Locked?colors.Warm:colors.Muted);
            info.ToolTip=hint;
        }
        win.Closing+=(_,args)=>args.Cancel=busy;
        timer.Tick+=(_,_)=>Update();
        try{RefreshPorts();RefreshBoards();}
        catch(Exception error){Feedback(error.Message,colors.Bad);}
        boardDialog=true;
        try { Update(); timer.Start(); win.ShowDialog(); }
        finally { timer.Stop(); boardDialog=false; }
        if(learn) LearnMount();
        else if(page=="devices")Rebuild();
    }
}
