using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;
using Mode = Windows.Devices.Bluetooth.GenericAttributeProfile.GattClientCharacteristicConfigurationDescriptorValue;
using Flags = Windows.Devices.Bluetooth.GenericAttributeProfile.GattCharacteristicProperties;

namespace FitnessBridge;

record Entry(DateTimeOffset Time,string Message,Guid? Service=null,Guid? Characteristic=null,string? Hex=null)
{
    public override string ToString() => $"{Time:HH:mm:ss.fff}  {Message} {Service} {Characteristic} {Hex}";
}

record Device(ulong Address, BluetoothAddressType Type,string Name,int Rssi)
{
    public override string ToString() => $"{Name}   {Address:X12}   {Rssi} dBm";
}

class Channel(GattCharacteristic value,int wheel)
{
    public GattCharacteristic Value => value;
    public IFitnessProtocolDecoder? Decoder { get; } = Protocols.Create(value.Service.Uuid,value.Uuid,wheel);
    public bool Active;
    public override string ToString() => $"{(Active?"ON":"--")}  {Decoder?.Name}  {value.Service.Uuid} / {value.Uuid}  {value.CharacteristicProperties}";
}

sealed class Bluetooth(Action<Action> post, Action<Entry> log, PulseDecoder? pulse = null) : IDisposable
{
    BluetoothLEAdvertisementWatcher? watcher;
    BluetoothLEDevice? device;
    readonly List<GattDeviceService> services = [];
    readonly List<Channel> channels = [];
    public event Action<Device>? Found;
    public event Action<Channel>? Added;
    public event Action<Channel,Telemetry,DateTimeOffset>? Data;
    public event Action<Pulse?,DateTimeOffset>? Measurement;
    public event Action? Lost;
    public event Action? ScanEnded;
    public bool Connected => device?.ConnectionStatus == BluetoothConnectionStatus.Connected;
    static byte[] Bytes(IBuffer buffer)
    {
        using var reader = DataReader.FromBuffer(buffer);
        byte[] bytes = new byte[buffer.Length];
        reader.ReadBytes(bytes);
        return bytes;
    }
    public void Scan()
    {
        StopScan();
        watcher = new() { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (sender,e) => post(() =>
        {
            if (watcher != sender) return;
            Device found = new(e.BluetoothAddress,e.BluetoothAddressType,e.Advertisement.LocalName.Trim('\0'),e.RawSignalStrengthInDBm);
            Found?.Invoke(found);
            string hex = string.Join(" ",e.Advertisement.DataSections.Select(s=>$"{s.DataType:X2}={Convert.ToHexString(Bytes(s.Data))}"));
            log(new(e.Timestamp,"ADV "+found,Hex:hex));
        });
        watcher.Stopped += (sender,e) => post(() =>
        {
            if (watcher != sender) return;
            watcher = null;
            log(new(DateTimeOffset.Now,"Scan ended "+e.Error));
            ScanEnded?.Invoke();
        });
        watcher.Start();
    }
    public void StopScan()
    {
        var old = watcher;
        watcher = null;
        old?.Stop();
    }
    int generation;
    public async Task Connect(Device target,int wheel)
    {
        int id = generation;
        var current = await BluetoothLEDevice.FromBluetoothAddressAsync(target.Address,target.Type);
        if (id!=generation) { current?.Dispose(); return; }
        device = current ?? throw new IOException("Device unavailable");
        device.ConnectionStatusChanged += Status;
        var result = await current.GetGattServicesAsync(BluetoothCacheMode.Uncached);
        if (id!=generation) { foreach(var s in result.Services) s.Dispose(); return; }
        Check(result.Status);
        services.AddRange(result.Services);
        foreach(var service in services.ToArray())
        {
            if (id!=generation) return;
            log(new(DateTimeOffset.Now,"Service",service.Uuid));
            try
            {
                var list = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
                if (id!=generation) return;
                Check(list.Status);
                foreach(var ch in list.Characteristics)
                {
                    if (id!=generation) return;
                    Channel item = new(ch,wheel);
                    channels.Add(item);
                    Added?.Invoke(item);
                    log(new(DateTimeOffset.Now,ch.CharacteristicProperties.ToString(),service.Uuid,ch.Uuid));
                    if (pulse?.Matches(service.Uuid,ch.Uuid) ?? (item.Decoder != null))
                        try { await Toggle(item); } catch(Exception ex) { log(new(DateTimeOffset.Now,ex.Message)); }
                }
            }
            catch(Exception ex) { log(new(DateTimeOffset.Now,ex.Message)); }
        }
        if (id == generation && !Connected) throw new IOException("Disconnected");
        if (id == generation && pulse != null && !channels.Any(c => c.Active))
            throw new NotSupportedException("No active pulse characteristic. Check device selection and broadcast mode.");
    }
    static void Check(GattCommunicationStatus status)
    {
        if (status != GattCommunicationStatus.Success) throw new IOException("GATT "+status);
    }
    void Status(BluetoothLEDevice sender,object args) => post(() =>
    {
        if (device == sender && !Connected) Lost?.Invoke();
    });
    public async Task Read(Channel item)
    {
        var ch = item.Value;
        if (!ch.CharacteristicProperties.HasFlag(Flags.Read)) throw new IOException("Read unsupported");
        var result = await ch.ReadValueAsync(BluetoothCacheMode.Uncached);
        Check(result.Status);
        if (channels.Contains(item)) log(new(DateTimeOffset.Now,"Read",ch.Service.Uuid,ch.Uuid,Convert.ToHexString(Bytes(result.Value))));
    }
    public async Task Toggle(Channel item)
    {
        var ch = item.Value;
        var props = ch.CharacteristicProperties;
        var mode = item.Active ? Mode.None : props.HasFlag(Flags.Notify) ? Mode.Notify :
            props.HasFlag(Flags.Indicate) ? Mode.Indicate : throw new IOException("No notifications or indications");
        if (!item.Active) ch.ValueChanged += Received;
        try { Check(await ch.WriteClientCharacteristicConfigurationDescriptorAsync(mode)); }
        catch { if (!item.Active && channels.Contains(item)) ch.ValueChanged -= Received; throw; }
        if (!channels.Contains(item)) return;
        item.Active = mode != Mode.None;
        if (!item.Active) ch.ValueChanged -= Received;
        log(new(DateTimeOffset.Now,mode.ToString(),ch.Service.Uuid,ch.Uuid));
    }
    void Received(GattCharacteristic sender,GattValueChangedEventArgs e)
    {
        var bytes = Bytes(e.CharacteristicValue);
        var time = e.Timestamp;
        post(() =>
        {
            var item = channels.Find(x=>x.Value==sender);
            if (item == null) return;
            if (pulse != null)
            {
                log(new(time,pulse.SensorId,sender.Service.Uuid,sender.Uuid,Convert.ToHexString(bytes)));
                foreach (var value in pulse.Feed(bytes)) Measurement?.Invoke(value,time);
                return;
            }
            var data = item.Decoder?.Decode(bytes);
            log(new(time,item.Decoder == null ? "Raw" : item.Decoder.Name+" "+(data?.ToString()??"Invalid"),
                sender.Service.Uuid,sender.Uuid,Convert.ToHexString(bytes)));
            if (data != null) Data?.Invoke(item,data,time);
        });
    }
    public void Disconnect()
    {
        generation++;
        pulse?.Reset();
        if (device != null) device.ConnectionStatusChanged -= Status;
        foreach(var item in channels) item.Value.ValueChanged -= Received;
        channels.Clear();
        foreach(var service in services) service.Dispose();
        services.Clear();
        device?.Dispose();
        device = null;
    }
    public void Dispose() { StopScan(); Disconnect(); }
}
