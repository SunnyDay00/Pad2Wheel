using System.IO;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;
using G7Pro.Extensions;

namespace G7Pro;

internal sealed class MatrixBle:IDisposable
{
    static readonly Guid Service=new("c8440200-8bed-4a25-a955-7c5d82553f12");
    static readonly Guid Data=new("c8440201-8bed-4a25-a955-7c5d82553f12");
    BluetoothLEDevice device;
    GattDeviceService service;
    GattCharacteristic characteristic;
    static Gyro G=>MatrixHub.Sensor;
    internal string Label="未连接";
    internal static async Task<ulong[]> Scan()
    {
        var watcher=new BluetoothLEAdvertisementWatcher{ScanningMode=BluetoothLEScanningMode.Active};
        HashSet<ulong> seen=[];
        watcher.Received+=(_,e)=>{
            if(e.Advertisement.LocalName=="MatrixGyro"||e.Advertisement.ServiceUuids.Contains(Service))
                lock(seen) seen.Add(e.BluetoothAddress);
        };
        watcher.Start();
        try{await Task.Delay(5000);}
        finally{watcher.Stop();}
        lock(seen) return seen.ToArray();
    }
    internal async Task Connect(ulong address)
    {
        Dispose();
        try
        {
            device=await BluetoothLEDevice.FromBluetoothAddressAsync(address)??throw new IOException("无法访问蓝牙设备");
            var services=await device.GetGattServicesForUuidAsync(Service,BluetoothCacheMode.Uncached);
            if(services.Status!=GattCommunicationStatus.Success||services.Services.Count!=1) throw new IOException("找不到 MatrixGyro 服务");
            service=services.Services[0];
            var chars=await service.GetCharacteristicsForUuidAsync(Data,BluetoothCacheMode.Uncached);
            if(chars.Status!=GattCommunicationStatus.Success||chars.Characteristics.Count!=1) throw new IOException("未找到通知特征");
            characteristic=chars.Characteristics[0];
            characteristic.ValueChanged+=Receive;
            device.ConnectionStatusChanged+=Changed;
            var result=await characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify);
            if(result!=GattCommunicationStatus.Success) throw new IOException("订阅失败 "+result);
            lock(G) Label=$"已订阅 {address:X12}";
        }
        catch{Dispose();throw;}
    }
    void Changed(BluetoothLEDevice sender,object args)
    {
        lock(G) if(sender==device&&sender.ConnectionStatus==BluetoothConnectionStatus.Disconnected)
        {G.Stop("连接中断 · 请重连"); Label="已断开";}
    }
    void Receive(GattCharacteristic sender,GattValueChangedEventArgs e)
    {
        lock(G)
        {
            if(sender!=characteristic)return;
            try
            {
                if(e.CharacteristicValue.Length!=14 || (DateTimeOffset.UtcNow-e.Timestamp).TotalMilliseconds>=200)
                {G.Stop("过期或不兼容的数据");return;}
                using var reader=DataReader.FromBuffer(e.CharacteristicValue);
                byte[] packet=new byte[14];
                reader.ReadBytes(packet);
                MatrixHub.Feed(packet);
            }
            catch{G.Stop("通知读取失败");}
        }
    }
    public void Dispose()
    {
        var old=characteristic;
        var dev=device;
        lock(G){characteristic=null;device=null;G.Stop("请连接后静止校准");Label="未连接";}
        if(old!=null) old.ValueChanged-=Receive;
        if(dev!=null) dev.ConnectionStatusChanged-=Changed;
        service?.Dispose();service=null;dev?.Dispose();
    }
}
