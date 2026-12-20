using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace FitnessBridge;

public record Settings(string Host="127.0.0.1", int Port=3002, decimal Input=15,
    int Output=1200, int Wheel=2100, bool Retry=false)
{
    static string FileName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FitnessBridge","settings.json");
    public static Settings Load() => File.Exists(FileName) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FileName)) ?? new() : new();
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        File.WriteAllText(FileName,JsonSerializer.Serialize(this));
    }
    public int Map(double speed) => (int)Math.Min(int.MaxValue, (decimal)speed*Output/Input);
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
    public static byte[] Packet(int speed, long time, double? rpm=null)
    {
        string extra = rpm is double r ? FormattableString.Invariant($"\"deviceID\":\"FitnessBridge\",\"currentRPM\":{(int)r},") : "";
        return Encoding.ASCII.GetBytes(FormattableString.Invariant(
            $"\"sensor_id\":\"TheraVRBridge\",\"signal_strength\":\"99\",\"has_signal\":true,\"vrSpeed\":{speed},\"pulseRate\":50,{extra}\"timestamp\":{time}"));
    }
    public static async Task<IPEndPoint> Resolve(Settings settings) =>
        new((await Dns.GetHostAddressesAsync(settings.Host.Trim(),AddressFamily.InterNetwork)).First(),settings.Port);
    public async Task Send(IPEndPoint endpoint,int speed,double? rpm=null)
    {
        await client.SendAsync(Packet(speed,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),rpm),endpoint);
    }
    public void Dispose() => client.Dispose();
}

