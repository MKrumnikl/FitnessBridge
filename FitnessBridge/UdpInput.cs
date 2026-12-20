using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace FitnessBridge;

public record HallSample(int Rpm, DateTimeOffset Received, VrMessage Message)
{
    public const string SensorId = "ESP8266RPMHALL";
    public const string DeviceId = "ESP8266RPM";
    public bool Fresh(DateTimeOffset now) => (now-Received).TotalSeconds is >= 0 and < 3;

    public static HallSample? Decode(VrMessage message, DateTimeOffset time)
    {
        if (message.Sensor != SensorId || !message.Valid ||
            !int.TryParse(message.Rate,NumberStyles.None,CultureInfo.InvariantCulture,out int rpm) ||
            message.Signal?.Trim().ToLowerInvariant() is "false" or "0") return null;
        return new(rpm,time,message);
    }
}

// One socket handles both VR feedback and the Wi-Fi Hall sensor.
// The lock also serializes CSV detach with the last incoming frame.
public sealed class UdpInput : IDisposable
{
    readonly UdpClient socket = new(AddressFamily.InterNetwork) { ExclusiveAddressUse = true };
    readonly Task receiving;
    readonly object gate = new();
    readonly Dictionary<(IPAddress, string?), VrWindow> windows = new();
    CsvLog? log;
    bool recordVr;
    volatile bool stopped;
    volatile HallSample? latest;
    volatile string? error;
    long hallPackets, rejected;

    public int Port => ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
    public string? Error => error;
    public HallSample? Latest => latest;
    public long HallPackets => Interlocked.Read(ref hallPackets);
    public long Rejected => Interlocked.Read(ref rejected);

    public UdpInput(int port)
    {
        try
        {
            socket.Client.Bind(new IPEndPoint(IPAddress.Any,port));
            receiving = Task.Run(Receive);
        }
        catch { socket.Dispose(); throw; }
    }

    public void SetLog(CsvLog? target, bool includeVr = true)
    {
        lock (gate)
        {
            Flush();
            log = target;
            recordVr = includeVr;
        }
    }

    void Flush()
    {
        foreach (var window in windows.Values)
            log?.Record(window.Time, window.Last!.Valid ? "VR" : "VR_INVALID", window:window);
        windows.Clear();
    }

    void Handle(UdpReceiveResult packet)
    {
        var time = DateTimeOffset.UtcNow;
        var message = VrMessage.Parse(packet.RemoteEndPoint.ToString(), Encoding.UTF8.GetString(packet.Buffer));
        lock (gate)
        {
            if (message.Sensor == HallSample.SensorId)
            {
                var sample = HallSample.Decode(message,time);
                if (sample == null) Interlocked.Increment(ref rejected);
                log?.Record(time,sample == null ? "ESP8266_INVALID" : HallSample.SensorId,
                    HallSample.DeviceId,data:sample == null ? null : new Telemetry(Rpm:sample.Rpm),hall:message);
                latest = sample;
                Interlocked.Increment(ref hallPackets);
                return;
            }
            if (log == null || !recordVr) return;
            var key = (packet.RemoteEndPoint.Address,message.Sensor);
            if (!windows.TryGetValue(key,out var window)) windows[key] = window = new();
            window.Add(time,message);
            log.CountFeedback(message);
        }
    }

    async Task Receive()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        try
        {
            var tick = timer.WaitForNextTickAsync().AsTask();
            var pending = socket.ReceiveAsync();
            while (true)
            {
                await Task.WhenAny(tick,pending).ConfigureAwait(false);
                if (tick.IsCompleted)
                {
                    lock (gate) Flush();
                    tick = timer.WaitForNextTickAsync().AsTask();
                }
                if (!pending.IsCompleted) continue;
                Handle(await pending.ConfigureAwait(false));
                if (stopped) break;
                pending = socket.ReceiveAsync();
            }
        }
        catch (Exception ex) { if (!stopped) error = ex.Message; }
        finally { lock (gate) Flush(); }
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        socket.Dispose();
        receiving.GetAwaiter().GetResult();
        SetLog(null);
    }
}
