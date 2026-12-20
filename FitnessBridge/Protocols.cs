namespace FitnessBridge;

public record Telemetry(double? Speed = null, double? Rpm = null, int? Meters = null,
    int? Watts = null, double? Grade = null, int? Heart = null);

public interface IFitnessProtocolDecoder
{
    string Name { get; }
    Telemetry? Decode(byte[] packet);
}

public static class Protocols
{
    public static Guid Sig(int id) => new($"{id:x8}-0000-1000-8000-00805f9b34fb");
    public static IFitnessProtocolDecoder? Create(Guid service, Guid characteristic, double wheelMm)
    {
        if (service == Sig(0x1816) && characteristic == Sig(0x2a5b)) return new Csc(wheelMm);
        if (service != Sig(0x1826)) return null;
        if (characteristic == Sig(0x2acd)) return new Ftms("Treadmill", [2,3,4,4,1,1,5,1,1,2,2,4]);
        if (characteristic == Sig(0x2ad2)) return new Ftms("Bike", [2,2,2,3,2,2,2,5,1,1,2,2]);
        if (characteristic == Sig(0x2ace)) return new Ftms("Cross", [2,3,4,2,4,4,2,2,2,5,1,1,2,2,0]);
        return null;
    }
}

// Widths correspond to flags 1..n. Bit zero suppresses instantaneous speed.
sealed class Ftms(string type, int[] widths) : IFitnessProtocolDecoder
{
    public string Name => "FTMS " + type;
    public Telemetry? Decode(byte[] p)
    {
        int i = type == "Cross" ? 3 : 2;
        if (p.Length < i) return null;
        int U16(int offset) => p[offset] | p[offset+1] << 8;
        int flags = U16(0) | (i == 3 ? p[2] << 16 : 0);
        if ((flags >> (widths.Length+1)) != 0) return null;
        Telemetry data = new();
        if ((flags & 1) == 0)
        {
            if (i+2 > p.Length) return null;
            data = new(U16(i)/100d);
            i += 2;
        }
        for (int bit=1; bit<=widths.Length; bit++)
        {
            if ((flags & (1<<bit)) == 0) continue;
            int size = widths[bit-1];
            if (i+size > p.Length) return null;
            data = (type,bit) switch
            {
                ("Bike",2) => data with { Rpm = U16(i)/2d },
                ("Bike",4) or ("Treadmill" or "Cross",2) => data with { Meters = U16(i)+(p[i+2]<<16) },
                ("Treadmill",3) or ("Cross",6) => data with { Grade = (short)U16(i)/10d },
                ("Bike",6) or ("Cross",8) => data with { Watts = (short)U16(i) },
                ("Treadmill",12) => data with { Watts = (short)U16(i+2) },
                ("Treadmill",8) or ("Bike",9) or ("Cross",11) => data with { Heart = p[i] },
                _ => data
            };
            i += size;
        }
        return i == p.Length ? data : null;
    }
}

sealed class Csc(double wheelMm) : IFitnessProtocolDecoder
{
    public string Name => "CSC";
    readonly Counter wheel = new(), crank = new();
    class Counter
    {
        (uint Count, ushort Time, long When)? previous;
        public double? Rate(uint count, ushort time, bool isCrank)
        {
            var old = previous;
            long now = Environment.TickCount64;
            if (old is {} last && time == last.Time && count == last.Count) return null;
            previous = (count,time,now);
            if (old is not {} a || now-a.When >= 64000) return null;
            int ticks = (ushort)(time-a.Time);
            long delta = isCrank ? (ushort)(count-a.Count) : (long)count-a.Count;
            return ticks == 0 || delta < 0 ? null : delta*1024d/ticks;
        }
    }
    public Telemetry? Decode(byte[] p)
    {
        if (p.Length == 0 || p[0] is 0 or >3) return null;
        bool w = (p[0]&1)!=0, c = (p[0]&2)!=0;
        int i = w ? 7 : 1;
        if (p.Length != i+(c?4:0)) return null;
        double? speed = w ? wheel.Rate(BitConverter.ToUInt32(p,1),BitConverter.ToUInt16(p,5),false)*wheelMm*.0036 : null;
        double? rpm = c ? crank.Rate(BitConverter.ToUInt16(p,i),BitConverter.ToUInt16(p,i+2),true)*60 : null;
        return new(speed,rpm);
    }
}
