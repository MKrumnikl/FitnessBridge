using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace FitnessBridge;

public record Settings(string Host="127.0.0.1", int Port=3002, decimal Input=15,
    int Output=1200, int Wheel=2100, bool Retry=false,
    int PulseMin=0, int PulseMax=180, int PulseOutput=1200, int VrPort=3001,
    int HallInput=100, int HallOutput=1200)
{
    static string FileName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FitnessBridge","settings.json");
    public static Settings Load() => File.Exists(FileName) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FileName)) ?? new() : new();
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        File.WriteAllText(FileName,JsonSerializer.Serialize(this));
    }
    public int MapHall(int rpm) => (int)Math.Min(int.MaxValue,(long)rpm*HallOutput/HallInput);

    public int MapPulse(int bpm) => (int)Math.Min(int.MaxValue,
        (decimal)Math.Max(0, bpm - PulseMin) * PulseOutput / (PulseMax - PulseMin));

    public int Map(double speed) => (int)Math.Min(int.MaxValue, (decimal)speed*Output/Input);
}

public record PulseSource(bool Connected, int? Bpm, DateTimeOffset Received)
{
    public static int? Select(bool simulation, bool trainer, PulseSource venu, PulseSource berry, DateTimeOffset now)
    {
        if (simulation || trainer || venu.Connected == berry.Connected) return null;
        var source = venu.Connected ? venu : berry;
        return (now - source.Received).TotalSeconds is >= 0 and < 3 ? source.Bpm : null;
    }
}

// Emit a single stop when the active source becomes unavailable.
public sealed class SpeedStream
{
    bool live;
    public int? Next(int? mapped)
    {
        int? result = mapped ?? (live ? 0 : null);
        live = mapped.HasValue;
        return result;
    }
    public void Reset() => live = false;
}

public class Simulator
{
    public double Speed { get; private set; }
    public double Step(double target, double seconds, bool ramp)
    {
        double limit = 2*seconds;
        return Speed = ramp ? Speed+Math.Clamp(target-Speed,-limit,limit) : target;
    }
}

public record Sample(double Speed, DateTimeOffset Time)
{
    public bool Fresh(DateTimeOffset now) => (now-Time).TotalSeconds is >=0 and <3;
    public double Safe(DateTimeOffset now) => Fresh(now) ? Speed : 0;
}

public sealed class UdpSender : IDisposable
{
    readonly UdpClient client = new(AddressFamily.InterNetwork);
    public static byte[] Packet(int speed, long time, double? rpm=null, bool hall=false)
    {
        string extra = rpm is double r ? FormattableString.Invariant($"\"deviceID\":\"{(hall ? HallSample.DeviceId : "FitnessBridge")}\",\"currentRPM\":{(int)r},") : "";
        return Encoding.ASCII.GetBytes(FormattableString.Invariant(
            $"\"sensor_id\":\"TheraVRBridge\",\"signal_strength\":\"99\",\"has_signal\":true,\"vrSpeed\":{speed},\"pulseRate\":50,{extra}\"timestamp\":{time}"));
    }
    public static async Task<IPEndPoint> Resolve(Settings settings) =>
        new((await Dns.GetHostAddressesAsync(settings.Host.Trim(),AddressFamily.InterNetwork)).First(),settings.Port);
    public async Task Send(IPEndPoint endpoint,int speed,double? rpm=null,bool hall=false)
    {
        await client.SendAsync(Packet(speed,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),rpm,hall),endpoint);
    }
    public async Task SendPulse(IPEndPoint endpoint, Pulse pulse, DateTimeOffset time)
    {
        await client.SendAsync(pulse.Packet(time), endpoint);
    }
    public void Dispose() => client.Dispose();
}
