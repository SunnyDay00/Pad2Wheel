using System.IO;
using System.Security.Cryptography;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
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
    int previewAxis;
    bool previewReverse;
    static Gyro G=>MatrixHub.Sensor;
    internal ulong? ConnectedAddress { get; private set; }
    internal static string Key(ulong address) => Convert.ToHexString(SHA256.HashData(BitConverter.GetBytes(address)));
    // A board can stop advertising when Windows already holds a BLE connection.
    // An OS connection alone does not imply a valid subscription or calibration.
    internal static async Task<ulong[]> WindowsConnected()
    {
        const string key="System.Devices.Aep.DeviceAddress";
        try
        {
            var selector=BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            var devices=await DeviceInformation.FindAllAsync(selector, new[]{key}, DeviceInformationKind.AssociationEndpoint)
                .AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            HashSet<ulong> addresses=[];
            foreach(var entry in devices)
                if(string.Equals(entry.Name,"MatrixGyro",StringComparison.OrdinalIgnoreCase) &&
                    entry.Properties.TryGetValue(key,out var value) && value is string address &&
                    ulong.TryParse(address.Replace(":","").Replace("-",""), System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture,out var number) && number is >0 and <=0xffffffffffff)
                    addresses.Add(number);
            return addresses.ToArray();
        }
        catch(Exception error) when(error is not OutOfMemoryException)
        {
            Diagnostics.Write($"Connected BLE devices unavailable (0x{error.HResult:X8})");
            return [];
        }
    }
    // Discovery never subscribes. Share one short scan across the windows.
    private Task scanning;
    internal ulong[] Seen { get; private set; } = [];
    internal bool WindowsLinked { get; private set; }
    internal string SearchStatus { get; private set; } = "正在检测蓝牙";
    internal Task Scan() => scanning is { IsCompleted: false } ? scanning : scanning = Discover();

    private async Task Discover()
    {
        var connected=WindowsConnected();
        HashSet<ulong> seen=[];
        bool failed=false;
        try
        {
            var watcher=new BluetoothLEAdvertisementWatcher{ScanningMode=BluetoothLEScanningMode.Active};
            watcher.Received+=(_,e)=>{
                if(e.Advertisement.LocalName=="MatrixGyro"||e.Advertisement.ServiceUuids.Contains(Service))
                    lock(seen) seen.Add(e.BluetoothAddress);
            };
            watcher.Start();
            try
            {
                await Task.Delay(5000);
                failed=watcher.Status==BluetoothLEAdvertisementWatcherStatus.Aborted;
            }
            finally{watcher.Stop();}
        }
        catch(Exception error) when(error is not OutOfMemoryException)
        {
            failed=true;
            Diagnostics.Write($"Matrix BLE scan unavailable (0x{error.HResult:X8})");
        }
        var existing=await connected;
        WindowsLinked=existing.Length>0;
        lock(seen) Seen=existing.Union(seen).ToArray();
        SearchStatus=WindowsLinked ? "蓝牙已连接 · 待订阅" : Seen.Length>0 ? "已发现 · 待连接" :
            failed ? "蓝牙扫描不可用" : "未发现广播";
    }
    internal async Task Connect(ulong address,int axis,bool reverse)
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
            lock(G)
            {
                if (device.ConnectionStatus != BluetoothConnectionStatus.Connected)
                    throw new IOException("开发板已断开，请重新连接。");
                ConnectedAddress=address;
                previewAxis=axis;
                previewReverse=reverse;
            }
        }
        catch{Dispose();throw;}
    }
    void Changed(BluetoothLEDevice sender,object args)
    {
        lock(G) if(sender==device&&sender.ConnectionStatus==BluetoothConnectionStatus.Disconnected)
        {ConnectedAddress=null; MatrixHub.Disconnect(MatrixPath.Bluetooth,"蓝牙中断 · 请重连");}
    }
    void Receive(GattCharacteristic sender,GattValueChangedEventArgs e)
    {
        lock(G)
        {
            if(sender!=characteristic || !ConnectedAddress.HasValue)return;
            try
            {
                if(e.CharacteristicValue.Length!=14 || (DateTimeOffset.UtcNow-e.Timestamp).TotalMilliseconds>=200)
                {MatrixHub.Disconnect(MatrixPath.Bluetooth,"过期或不兼容的数据");return;}
                using var reader=DataReader.FromBuffer(e.CharacteristicValue);
                byte[] packet=new byte[14];
                reader.ReadBytes(packet);
                MatrixHub.Receive(MatrixPath.Bluetooth,packet,previewAxis,previewReverse);
            }
            catch{MatrixHub.Disconnect(MatrixPath.Bluetooth,"通知读取失败");}
        }
    }
    public void Dispose()
    {
        var old=characteristic;
        var dev=device;
        lock(G){ConnectedAddress=null;characteristic=null;device=null;MatrixHub.Disconnect(MatrixPath.Bluetooth,"蓝牙已断开");}
        Seen=[];WindowsLinked=false;SearchStatus="未连接";
        if(old!=null) old.ValueChanged-=Receive;
        if(dev!=null) dev.ConnectionStatusChanged-=Changed;
        service?.Dispose();service=null;dev?.Dispose();
    }
}
