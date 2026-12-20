using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FitnessBridge;

public record VrMessage(string Sender, string Raw, bool Valid, double? Angle = null,
    string? Timestamp = null, string? Sensor = null, string? Rate = null, string? Pulses = null,
    string? Signal = null, string? Strength = null)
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
                Field("pulse_rate"), Field("total_pulses"),Field("has_signal"),Field("signal_strength"));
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
    const string Header = "time_utc,source,device,vr_sender,setAngle,timestamp,sensor_id,pulse_rate,total_pulses,vrSpeed,speed_kmh,cadence_rpm,distance_m,power_w,incline_pct,heart_bpm,spo2_pct,pleth,avg_speed_kmh,avg_cadence_rpm,avg_power_w,energy_kcal,kcal_per_hour,kcal_per_min,elapsed_s,remaining_s,met,elevation_gain_m,elevation_loss_m,force_n,has_signal,signal_strength,vr_raw,vr_packets,vr_invalid,angle_samples,setAngle_mean,setAngle_min,setAngle_max";
    readonly BlockingCollection<string> rows = new(4096);
    readonly Task writing;
    long written, packets, invalid;
    string? error;
    int stopped;
    public string? Error => Volatile.Read(ref error);
    public long Written => Interlocked.Read(ref written);
    public long Packets => Interlocked.Read(ref packets);
    public long Invalid => Interlocked.Read(ref invalid);
    public string? LastAngle => Volatile.Read(ref angle);
    string? angle;

    public CsvLog(string path)
    {
        var output = new StreamWriter(path, false, new UTF8Encoding(true));
        writing = Task.Run(() => WriteRows(output));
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

    internal void CountFeedback(VrMessage vr)
    {
        if (!vr.Valid) Interlocked.Increment(ref invalid);
        if (vr.Angle.HasValue) Volatile.Write(ref angle,vr.Angle.Value.ToString(CultureInfo.InvariantCulture));
        Interlocked.Increment(ref packets);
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
        Pulse? pulse = null, int? speed = null, VrWindow? window = null, VrMessage? hall = null)
    {
        if (Error != null) return;
        var vr = hall ?? window?.Last;
        object?[] fields = [
            time.UtcDateTime.ToString("O",CultureInfo.InvariantCulture), source, device, vr?.Sender,
            vr?.Angle, vr?.Timestamp, vr?.Sensor, vr?.Rate, vr?.Pulses, speed,
            data?.Speed, data?.Rpm, data?.Meters, data?.Watts, data?.Grade, pulse?.Bpm ?? data?.Heart,
            pulse?.Spo2, pulse?.Pleth, data?.AverageSpeed, data?.AverageRpm, data?.AveragePower,
            data?.Energy, data?.EnergyHour, data?.EnergyMinute, data?.Elapsed, data?.Remaining,
            data?.Met, data?.Ascent, data?.Descent, data?.Force, vr?.Signal, int.TryParse(vr?.Strength,NumberStyles.Integer,CultureInfo.InvariantCulture,out int strength) ? strength : vr?.Strength, vr?.Raw,
            window?.Count, window?.Invalid, window?.Samples, window?.Mean, window?.Min, window?.Max
        ];
        if (!rows.TryAdd(string.Join(",",fields.Select(Cell)))) Fail("CSV queue full. Recording interrupted.");
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref stopped,1)!=0) return;
        rows.CompleteAdding();
        writing.GetAwaiter().GetResult();
        rows.Dispose();
    }
}
