using System.Globalization;
using System.Text;

namespace FitnessBridge;

public enum PulseDevice { Venu, BerryMed }

public record Pulse(int Bpm, int? Spo2 = null, int? Pleth = null)
{
    public byte[] Packet(DateTimeOffset timestamp)
    {
        // Match datetime.datetime.now() in the two Python bridges.
        var local = timestamp.LocalDateTime;
        string time = local.ToString(local.Ticks % TimeSpan.TicksPerSecond < 10
            ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture);
        string body = Spo2.HasValue
            ? FormattableString.Invariant($"\"sensor_id\":\"BM1000C\",\"signal_strength\":\"1\",\"has_signal\":true,\"spo2\":{Spo2},\"pleth\":{Pleth},\"pulse_rate\":{Bpm},\"bargraph\":{Pleth}")
            : FormattableString.Invariant($"\"sensor_id\":\"VENU3\",\"signal_strength\":\"1\",\"has_signal\":true,\"pulse_rate\":{Bpm}");
        return Encoding.UTF8.GetBytes(body + ",\"timestamp\":\"" + time + "\"");
    }
}

public sealed class PulseDecoder(PulseDevice kind)
{
    public string SensorId => kind == PulseDevice.Venu ? "VENU3" : "BM1000C";
    readonly byte[] frame = new byte[5];
    int used;
    public bool Matches(Guid service, Guid characteristic) => kind == PulseDevice.Venu
        ? service == Protocols.Sig(0x180d) && characteristic == Protocols.Sig(0x2a37)
        : service == new Guid("49535343-fe7d-4ae5-8fa9-9fafd205e455")
          && characteristic == new Guid("49535343-1e4d-4bd9-ba61-23c647249616");

    public void Reset() => used = 0;

    // A null reading clears the display. An incomplete UART frame waits for more bytes.
    public IEnumerable<Pulse?> Feed(byte[] data)
    {
        if (kind == PulseDevice.Venu)
        {
            yield return HeartRate(data);
            yield break;
        }
        foreach (byte value in data)
        {
            if ((value & 128) != 0) used = 0;
            else if (used == 0) continue;
            frame[used++] = value;
            if (used != frame.Length) continue;
            used = 0;
            int bpm = frame[3] | ((frame[2] & 64) << 1);
            bool finger = (frame[2] & 16) == 0;
            yield return finger && bpm is > 0 and < 255 && frame[4] <= 100
                ? new Pulse(bpm, frame[4], frame[1]) : null;
        }
    }

    static Pulse? HeartRate(byte[] data)
    {
        if (data.Length < 2) return null;
        int flags = data[0];
        bool wide = (flags & 1) != 0;
        int size = (wide ? 3 : 2) + ((flags & 8) != 0 ? 2 : 0);
        int extra = data.Length - size;
        if ((flags & 6) == 4 || (flags & 224) != 0) return null;
        if ((flags & 16) == 0 ? extra != 0 : extra < 2 || extra % 2 != 0) return null;
        int bpm = wide ? data[1] | (data[2] << 8) : data[1];
        return bpm > 0 ? new Pulse(bpm) : null;
    }
}

sealed class PulseConnection : IDisposable
{
    readonly Bluetooth link;
    readonly PulseDevice kind;
    readonly Action<string> note;
    readonly Func<bool> retry;
    Device? device;
    long reconnectAt;
    int session;
    string status = "Disconnected";
    DateTimeOffset received;
    Pulse? reading;
    public PulseSource Snapshot => new(link.Connected, reading?.Bpm, received);
    public ulong? Address => device?.Address;
    public string DeviceLabel => device == null ? "" : $"{device.Name}  {device.Address:X12}";
    public string Display(DateTimeOffset now)
    {
        if (reading == null) return status;
        if ((now - received).TotalSeconds >= 3) return "Stale";
        return reading.Spo2 is int oxygen
            ? $"{reading.Bpm} bpm    SpO₂ {oxygen}%    Pleth {reading.Pleth}"
            : $"{reading.Bpm} bpm";
    }

    public PulseConnection(PulseDevice kind, Action<Action> post, Action<Entry> log,
        Action<string> note, Func<bool> retry, Action<Pulse,DateTimeOffset> send)
    {
        this.kind = kind;
        this.note = note;
        this.retry = retry;
        link = new Bluetooth(post, log, new PulseDecoder(kind));
        link.Lost += () => Disconnect(true);
        link.Measurement += (value,time) =>
        {
            if (device == null || !link.Connected || DateTimeOffset.Now-time >= TimeSpan.FromSeconds(3)) return;
            reading = value;
            received = time;
            status = value == null ? "No valid signal" : "Receiving";
            if (value != null) send(value,time);
        };
    }

    public async Task Connect(Device target)
    {
        Disconnect();
        device = target;
        int id = session;
        status = "Connecting…";
        note($"{kind} connecting to {target}");
        try
        {
            await link.Connect(target, 0);
            if (session != id) return;
            if (status == "Connecting…") status = "Waiting for signal";
            note($"{kind} connected to {target}");
        }
        catch (Exception ex)
        {
            if (session != id) return;
            note($"{kind}: {ex.Message}");
            Disconnect(ex is not NotSupportedException);
        }
    }

    public void Tick(long now)
    {
        if (reconnectAt == 0 || device == null) return;
        if (!retry()) Disconnect();
        else if (now >= reconnectAt) _ = Connect(device);
    }

    public void Disconnect(bool lost = false)
    {
        session++;
        reading = null;
        reconnectAt = lost && retry() ? Environment.TickCount64 + 5000 : 0;
        status = reconnectAt == 0 ? "Disconnected" : "Reconnecting…";
        if (device != null) note($"{kind} {status}");
        if (reconnectAt == 0) device = null;
        link.Disconnect();
    }

    public void Dispose()
    {
        session++;
        link.Dispose();
    }
}
