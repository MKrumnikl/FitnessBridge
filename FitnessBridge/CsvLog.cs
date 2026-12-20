using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace FitnessBridge;

public record VrMessage(string Sender, string Raw, bool Valid, double? Angle = null,
    string? Timestamp = null, string? Sensor = null, string? Rate = null, string? Pulses = null)
{
    public static VrMessage Parse(string sender, string raw)
    {
        string json = raw.Trim().TrimStart('\uFEFF');
        if (!json.StartsWith('{')) json = "{" + json;
        if (!json.EndsWith('}')) json += "}";
        try
        {
            using var doc = JsonDocument.Parse(json);
            string? Field(string key) => doc.RootElement.TryGetProperty(key, out var value) ? value.ToString() : null;
            double? angle = double.TryParse(Field("setAngle"), NumberStyles.Float, CultureInfo.InvariantCulture,
                out var number) && double.IsFinite(number) ? number : null;
            return new(sender, raw, true, angle, Field("timestamp"), Field("sensor_id"),
                Field("pulse_rate"), Field("total_pulses"));
        }
        catch (JsonException) { return new(sender, raw, false); }
    }
}

public sealed class VrWindow
{
    public VrMessage? Last { get; private set; }
    public DateTimeOffset Time { get; private set; }
    public int Count { get; private set; }
    public int Invalid { get; private set; }
    public int Samples { get; private set; }
    public double? Mean { get; private set; }
    public double? Min { get; private set; }
    public double? Max { get; private set; }

    public void Add(DateTimeOffset time, VrMessage message)
    {
        Count++;
        if (!message.Valid) Invalid++;
        // Keep the last valid payload, even when the final frame was malformed.
        if (message.Valid || Last?.Valid != true)
        {
            Last = message;
            Time = time;
        }
        if (message.Angle is not double angle) return;
        Samples++;
        Min = Math.Min(Min ?? angle,angle);
        Max = Math.Max(Max ?? angle,angle);
        Mean = Mean is double previous ? previous + (angle - previous) / Samples : angle;
    }
}

public sealed class CsvLog : IDisposable
{
    const string Header = "time_utc,source,device,vr_sender,setAngle,timestamp,sensor_id,pulse_rate,total_pulses,vrSpeed,speed_kmh,cadence_rpm,distance_m,power_w,incline_pct,heart_bpm,spo2_pct,pleth,avg_speed_kmh,avg_cadence_rpm,avg_power_w,energy_kcal,kcal_per_hour,kcal_per_min,elapsed_s,remaining_s,met,elevation_gain_m,elevation_loss_m,force_n,vr_raw,vr_packets,vr_invalid,angle_samples,setAngle_mean,setAngle_min,setAngle_max";
    readonly BlockingCollection<string> rows = new(4096);
    readonly UdpClient? receiver;
    readonly Task receiving, writing;
    long written, packets, invalid;
    string? error;
    int stopped;
    public string? Error => Volatile.Read(ref error);
    public long Written => Interlocked.Read(ref written);
    public long Packets => Interlocked.Read(ref packets);
    public long Invalid => Interlocked.Read(ref invalid);
    public int Port => (receiver?.Client.LocalEndPoint as IPEndPoint)?.Port ?? 0;
    public string? LastAngle => Volatile.Read(ref angle);
    string? angle;

    public CsvLog(string path, int? port)
    {
        try
        {
            if (port.HasValue)
            {
                receiver = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = true };
                receiver.Client.Bind(new IPEndPoint(IPAddress.Any,port.Value));
            }
            var output = new StreamWriter(path, false, new UTF8Encoding(true));
            writing = Task.Run(() => WriteRows(output));
            receiving = receiver == null ? Task.CompletedTask : Task.Run(() => Receive(receiver));
        }
        catch { receiver?.Dispose(); throw; }
    }

    void Fail(string message) => Interlocked.CompareExchange(ref error,message,null);

    void WriteRows(StreamWriter output)
    {
        try
        {
            using (output)
            {
                output.WriteLine(Header);
                output.Flush();
                long flushAt = Environment.TickCount64 + 1000;
                while (!rows.IsCompleted)
                {
                    if (rows.TryTake(out var row,250))
                    {
                        output.WriteLine(row);
                        Interlocked.Increment(ref written);
                    }
                    if (Environment.TickCount64 >= flushAt)
                    {
                        output.Flush();
                        flushAt = Environment.TickCount64 + 1000;
                    }
                }
            }
        }
        catch (Exception ex) { Fail(ex.Message); }
    }

    async Task Receive(UdpClient socket)
    {
        // Group by IP and sensor, since senders may open a new socket for every frame.
        var windows = new Dictionary<(IPAddress, string?), VrWindow>();
        void Flush()
        {
            foreach (var window in windows.Values)
                Record(window.Time, window.Last!.Valid ? "VR" : "VR_INVALID", window:window);
            windows.Clear();
        }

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
                    Flush();
                    tick = timer.WaitForNextTickAsync().AsTask();
                }
                if (!pending.IsCompleted) continue;
                var packet = await pending.ConfigureAwait(false);
                var time = DateTimeOffset.UtcNow;
                var vr = VrMessage.Parse(packet.RemoteEndPoint.ToString(), Encoding.UTF8.GetString(packet.Buffer));
                if (!vr.Valid) Interlocked.Increment(ref invalid);
                if (vr.Angle.HasValue) Volatile.Write(ref angle,vr.Angle.Value.ToString(CultureInfo.InvariantCulture));
                var key = (packet.RemoteEndPoint.Address,vr.Sensor);
                if (!windows.TryGetValue(key,out var window)) windows[key] = window = new();
                window.Add(time,vr);
                Interlocked.Increment(ref packets);
                if (Volatile.Read(ref stopped)!=0) break;
                pending = socket.ReceiveAsync();
            }
        }
        catch (Exception ex) { if (Volatile.Read(ref stopped)==0) Fail(ex.Message); }
        finally { Flush(); }
    }

    static string Cell(object? value)
    {
        if (value is not string text) return Convert.ToString(value,CultureInfo.InvariantCulture) ?? "";
        // Keep untrusted UDP text from becoming a spreadsheet formula.
        var trimmed = text.TrimStart();
        if (trimmed.Length > 0 && "=+-@".Contains(trimmed[0])) text = "'" + text;
        return text.IndexOfAny([',','"','\r','\n']) < 0 ? text : "\"" + text.Replace("\"","\"\"") + "\"";
    }

    public void Record(DateTimeOffset time, string source, string? device = null, Telemetry? data = null,
        Pulse? pulse = null, int? speed = null, VrWindow? window = null)
    {
        if (Error != null) return;
        var vr = window?.Last;
        object?[] fields = [
            time.UtcDateTime.ToString("O",CultureInfo.InvariantCulture), source, device, vr?.Sender,
            vr?.Angle, vr?.Timestamp, vr?.Sensor, vr?.Rate, vr?.Pulses, speed,
            data?.Speed, data?.Rpm, data?.Meters, data?.Watts, data?.Grade, pulse?.Bpm ?? data?.Heart,
            pulse?.Spo2, pulse?.Pleth, data?.AverageSpeed, data?.AverageRpm, data?.AveragePower,
            data?.Energy, data?.EnergyHour, data?.EnergyMinute, data?.Elapsed, data?.Remaining,
            data?.Met, data?.Ascent, data?.Descent, data?.Force, vr?.Raw,
            window?.Count, window?.Invalid, window?.Samples, window?.Mean, window?.Min, window?.Max
        ];
        if (!rows.TryAdd(string.Join(",",fields.Select(Cell)))) Fail("CSV queue full. Recording interrupted.");
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref stopped,1)!=0) return;
        receiver?.Dispose();
        receiving.GetAwaiter().GetResult();
        rows.CompleteAdding();
        writing.GetAwaiter().GetResult();
        rows.Dispose();
    }
}
