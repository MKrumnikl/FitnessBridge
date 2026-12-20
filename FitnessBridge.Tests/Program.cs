using FitnessBridge;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Globalization;

CultureInfo.CurrentCulture = new("cs-CZ");
int checks=0;
void Check(bool ok,string name)
{
    if (!ok) throw new Exception(name);
    checks++;
}
IFitnessProtocolDecoder Ftms(int id)=>Protocols.Create(Protocols.Sig(0x1826),Protocols.Sig(id),2100)!;
Exception? uiError=null;
var ui=new Thread(()=>{
    try
    {
        using var form=new MainForm();
        _=form.Handle;
        form.PerformLayout();
        using var about = new AboutForm();
        _ = about.Handle;
    }
    catch(Exception ex) { uiError=ex; }
});
ui.SetApartmentState(ApartmentState.STA);
ui.Start();
ui.Join();
if (uiError!=null) throw uiError;
Check(true,"form");
var treadmill=Ftms(0x2acd);
byte[] frame=[12,0,30,2,1,2,3,246,255,0,0];
Check(treadmill.Decode(frame)==new Telemetry(5.42,null,197121,null,-1),"treadmill");
for(int i=0;i<frame.Length;i++) Check(treadmill.Decode(frame[..i])==null,"truncated "+i);
Check(treadmill.Decode([1,1,82])==new Telemetry(Heart:82),"continuation");
Check(treadmill.Decode([0,128,0,0])==null,"reserved");
Check(treadmill.Decode([0,0,0,0,0])==null,"extra");
Check(treadmill.Decode([0,0,0,0])?.Speed==0,"zero");
Check(Ftms(0x2ad2).Decode([86,0,100,0,0,0,121,0,10,0,0,255,255])==new Telemetry(1,60.5,10,-1,AverageSpeed:0),"bike");
Check(Ftms(0x2ace).Decode([8,1,0,200,0,1,2,3,4,50,0])==new Telemetry(2,Watts:50),"cross");
Check(Protocols.Create(Guid.Empty,Protocols.Sig(0x2acd),0)==null,"unknown");
var csc=Protocols.Create(Protocols.Sig(0x1816),Protocols.Sig(0x2a5b),2000)!;
Check(csc.Decode([1,1,0,0,0,0,252])?.Speed==null,"baseline");
Check(csc.Decode([1,2,0,0,0,0,0])?.Speed==7.2,"wrap");
Check(csc.Decode([1,2,0,0,0,0,0])?.Speed==null,"duplicate");
var sim=new Simulator();
Check(sim.Step(10,1,true)==2 && sim.Step(0,.5,true)==1 && sim.Step(0,0,false)==0,"simulation");
var time=DateTimeOffset.Now;
var sample=new Sample(5,time);
Check(sample.Safe(time)==5 && sample.Safe(time.AddSeconds(3))==0,"stale");
Check(new Settings().Map(5.42)==433,"truncate");
Check(new Settings().Map(0)==0 && new Settings().Map(15)==1200,"default scale");
Check(new Settings(Input:50,Output:200).Map(5.42)==21,"custom scale");
const string prefix="\"sensor_id\":\"TheraVRBridge\",\"signal_strength\":\"99\",\"has_signal\":true,\"vrSpeed\":21,\"pulseRate\":50,";
Check(Encoding.ASCII.GetString(UdpSender.Packet(21,123,60.5))==prefix+"\"deviceID\":\"FitnessBridge\",\"currentRPM\":60,\"timestamp\":123","RPM");
using var rx=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
using var sender=new UdpSender();
var dest=await UdpSender.Resolve(new Settings("localhost",((IPEndPoint)rx.Client.LocalEndPoint!).Port));
await sender.Send(dest,21);
var raw=(await rx.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(3))).Buffer;
string text=Encoding.ASCII.GetString(raw);
Check(text.StartsWith(prefix+"\"timestamp\":") && text.Length==prefix.Length+22 && long.TryParse(text[^10..],out _),"loopback");
var hr = new PulseDecoder(PulseDevice.Venu);
Check(hr.Matches(Protocols.Sig(0x180d), Protocols.Sig(0x2a37)), "HRS UUIDs");
Check(hr.Feed([0,72]).Single() == new Pulse(72), "Venu");
Check(hr.Feed([1,1,1]).Single() == new Pulse(257), "16-bit");
Check(hr.Feed([22,91,1,2]).Single() == new Pulse(91), "RR interval");
Check(hr.Feed([1,1]).Single() == null && hr.Feed([4,80]).Single() == null, "truncated / no contact");
var ox = new PulseDecoder(PulseDevice.BerryMed);
Check(ox.Matches(new("49535343-fe7d-4ae5-8fa9-9fafd205e455"),new("49535343-1e4d-4bd9-ba61-23c647249616")), "UART UUIDs");
Check(!ox.Feed([2,4,128,50]).Any(), "fragment");
Check(ox.Feed([64,12,98,128,42,0,72,97]).SequenceEqual(new Pulse?[]{new(140,98,50),new(72,97,42)}),"fragment and batch");
Check(ox.Feed([128,1,128,20,0,80,99]).Single()==new Pulse(80,99,20),"resync");
Check(ox.Feed([128,0,0,70,127,128,0,64,127,98,128,1,16,70,97]).All(x=>x==null),"invalid values");
Check(!ox.Matches(Protocols.Sig(0x180d),Protocols.Sig(0x2a37)), "wrong service");
Check(!ox.Feed([128,30,0]).Any(), "partial UART before disconnect");
ox.Reset();
Check(!ox.Feed([85,98]).Any(), "partial UART discarded on reconnect");
Check(hr.Feed([8,92,0,1]).Single() == new Pulse(92), "energy expended");
Check(hr.Feed([16,92,1]).Single() == null, "truncated RR");
var stamp = new DateTimeOffset(new DateTime(2026,1,15,12,34,56,DateTimeKind.Local)).AddTicks(1234560);
async Task VerifyPulse(Pulse pulse,string fields)
{
    await sender.SendPulse(dest,pulse,stamp);
    var result = await rx.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(3));
    Check(Encoding.UTF8.GetString(result.Buffer)==fields+",\"timestamp\":\"2026-01-15 12:34:56.123456\"","pulse UDP");
}
await VerifyPulse(hr.Feed([0,72]).Single()!,""" "sensor_id":"VENU3","signal_strength":"1","has_signal":true,"pulse_rate":72""".TrimStart());
await VerifyPulse(ox.Feed([128,50,64,12,98]).Single()!,""" "sensor_id":"BM1000C","signal_strength":"1","has_signal":true,"spo2":98,"pleth":50,"pulse_rate":140,"bargraph":50""".TrimStart());
var legacy = System.Text.Json.JsonSerializer.Deserialize<Settings>("{}")!;
Check(legacy.MapPulse(90)==600 && legacy.MapPulse(180)==1200,"legacy pulse settings");
var scale = new Settings(PulseMin:60,PulseMax:150,PulseOutput:1000);
Check(scale.MapPulse(55)==0 && scale.MapPulse(60)==0 && scale.MapPulse(100)==444 && scale.MapPulse(150)==1000,"pulse scale");
var off = new PulseSource(false,null,stamp);
var live = new PulseSource(true,90,stamp);
Check(PulseSource.Select(false,false,live,off,stamp)==90,"Venu only");
Check(PulseSource.Select(false,false,off,live,stamp)==90,"BerryMed only");
Check(PulseSource.Select(false,false,live,live,stamp)==null,"both sensors");
Check(PulseSource.Select(false,false,off,off,stamp)==null,"no sensors");
Check(PulseSource.Select(false,true,live,off,stamp)==null,"trainer takes priority");
Check(PulseSource.Select(true,false,off,live,stamp)==null,"simulation takes priority");
Check(PulseSource.Select(false,false,live,off,stamp.AddSeconds(3))==null,"stale pulse");
Check(PulseSource.Select(false,false,live with {Bpm=null},off,stamp)==null,"invalid signal");
var stream = new SpeedStream();
Check(stream.Next(null)==null && stream.Next(600)==600 && stream.Next(null)==0 && stream.Next(null)==null,"one stop after pulse loss");
Check(stream.Next(0)==0 && stream.Next(0)==0,"keep measured zero");
stream.Reset();
Check(stream.Next(null)==null,"no stop before first measurement");
var selectedPulse = PulseSource.Select(false,false,off,live,stamp);
await sender.Send(dest,legacy.MapPulse(selectedPulse!.Value));
var mappedPacket = await rx.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(3));
Check(Encoding.ASCII.GetString(mappedPacket.Buffer).StartsWith(prefix.Replace("21","600")),"pulse vrSpeed UDP");
var workout = treadmill.Decode([130,30,30,2,244,1,25,0,120,0,2,35,60,0,30,0,246,255,90,0]);
Check(workout == new Telemetry(5.42, Watts:90, AverageSpeed:5, Energy:25, EnergyHour:120,
    EnergyMinute:2, Met:3.5, Elapsed:60, Remaining:30, Force:-10),"extended treadmill");
Check(Ftms(0x2ad2).Decode([137,0,121,0,250,0]) == new Telemetry(AverageRpm:60.5,AveragePower:250),"bike averages");
Check(VrMessage.Parse("local","{\"setAngle\":-2.5}").Angle==-2.5,"VR object");
Check(VrMessage.Parse("local","\"setAngle\":\"1.25\",\"timestamp\":42").Angle==1.25,"VR fragment");
var window = new VrWindow();
for (int i=0;i<10;i++) window.Add(stamp.AddMilliseconds(i*10),new VrMessage("local","{}",true,i-5));
window.Add(stamp.AddMilliseconds(99), VrMessage.Parse("local","bad"));
Check(window.Count==11 && window.Invalid==1 && window.Samples==10,"VR frame counts");
Check(window.Min==-5 && window.Max==4 && window.Mean==-0.5,"VR angle statistics");
Check(window.Last?.Angle==4 && window.Time==stamp.AddMilliseconds(90),"last valid VR frame");
string path = Path.GetTempFileName();
try
{
    const string fragment = "\"setAngle\":-12.5,\"timestamp\":123,\"other\":\"a,b\"";
    using (var log = new CsvLog(path))
    {
        using var listener = new UdpInput(0);
        listener.SetLog(log);
        log.Record(stamp,"FTMS Treadmill","ABC",workout);
        log.Record(stamp,"VENU3",pulse:new Pulse(88));
        log.Record(stamp,"BM1000C",pulse:new Pulse(91,98,33));
        log.Record(stamp,"UDP_OUT","VENU3",speed:600);
        using var vr = new UdpClient(AddressFamily.InterNetwork);
        var local = new IPEndPoint(IPAddress.Loopback,listener.Port);
        foreach (var msg in new[]{"not json",fragment,"{\"sensor_id\":\"=cmd\",\"total_pulses\":42}"})
            await vr.SendAsync(Encoding.UTF8.GetBytes(msg),local);
        Check(SpinWait.SpinUntil(()=>log.Packets==3,3000),"VR UDP loopback");
        Check(log.Invalid==1 && log.LastAngle=="-12.5","bad datagram recovery");
    }
    using (var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(path))
    {
        parser.SetDelimiters(",");
        var header=parser.ReadFields()!;
        var records = new List<Dictionary<string,string>>();
        while(!parser.EndOfData)
        {
            var fields=parser.ReadFields()!;
            Check(fields.Length==header.Length,"CSV field count");
            records.Add(header.Zip(fields).ToDictionary(x=>x.First,x=>x.Second));
        }
        var feedback = records.Where(r=>r["source"].StartsWith("VR")).ToList();
        Check(feedback.Sum(r=>int.Parse(r["vr_packets"]))==3,"CSV close flush");
        Check(feedback.Sum(r=>int.Parse(r["vr_invalid"]))==1,"CSV invalid count");
        Check(feedback.Single(r=>r["angle_samples"]=="1")["setAngle_mean"]=="-12.5","CSV angle mean");
        Check(records[0]["speed_kmh"]=="5.42" && records[0]["energy_kcal"]=="25","CSV invariant");
        Check(records[1]["heart_bpm"]=="88" && records[2]["spo2_pct"]=="98","CSV sensors");
        Check(records[3]["vrSpeed"]=="600","CSV output");
        Check(records.Any(x=>x["vr_raw"]==fragment && x["setAngle"]=="-12.5" && x["timestamp"]=="123"),"CSV quoted JSON");
        Check(records.Any(x=>x["sensor_id"]=="'=cmd" && x["total_pulses"]=="42"),"CSV text safety");
    }
    using (var fast = new CsvLog(path))
    {
        using var listener = new UdpInput(0);
        listener.SetLog(fast);
        using var vr = new UdpClient(AddressFamily.InterNetwork);
        var local = new IPEndPoint(IPAddress.Loopback,listener.Port);
        var payload = Encoding.UTF8.GetBytes(fragment);
        for (int i=0;i<60;i++)
        {
            await vr.SendAsync(payload,local);
            await Task.Delay(5);
        }
        Check(SpinWait.SpinUntil(()=>fast.Packets==60 && fast.Written>=2,3000),"VR periodic flush");
        Check(fast.Written<30,"VR downsampling");
        Check(SpinWait.SpinUntil(()=>fast.Written>0,1000),"VR active recording");
    }
    var frames = File.ReadLines(path).Skip(1).ToArray();
    Check(frames.Sum(line=>int.Parse(line.Split(',')[^6]))==60,"all VR packets accounted for");
    const string hallFrame = "\"sensor_id\":\"ESP8266RPMHALL\",\"pulse_rate\":75,\"timestamp\":123,\"total_pulses\":456,\"signal_strength\":-60,\"has_signal\":true";
    var frameData = VrMessage.Parse("local",hallFrame);
    var hall = HallSample.Decode(frameData,stamp)!;
    Check(hall.Rpm==75 && hall.Fresh(stamp) && !hall.Fresh(stamp.AddSeconds(3)),"Hall freshness");
    Check(HallSample.Decode(frameData with {Rate="0"},stamp)?.Rpm==0,"Hall zero");
    Check(HallSample.Decode(frameData with {Signal="False"},stamp)==null &&
        HallSample.Decode(frameData with {Rate="-1"},stamp)==null &&
        HallSample.Decode(frameData with {Sensor="VENU3"},stamp)==null,"Hall rejects invalid values");
    Check(legacy.MapHall(75)==900 && new Settings(HallInput:50,HallOutput:200).MapHall(25)==100,"Hall calibration");
    using (var listener = new UdpInput(0))
    using (var esp = new UdpClient(AddressFamily.InterNetwork))
    {
        var local = new IPEndPoint(IPAddress.Loopback,listener.Port);
        async Task Emit(string text) => await esp.SendAsync(Encoding.UTF8.GetBytes(text),local);
        await Emit(hallFrame);
        Check(SpinWait.SpinUntil(()=>listener.Latest?.Rpm==75,3000),"Hall without CSV");
        using (var session = new CsvLog(path))
        {
            listener.SetLog(session);
            await Emit(hallFrame);
            await Emit(fragment);
            await Emit("{"+hallFrame+"}");
            await Emit("{\"sensor_id\":\"ESP8266RPMHALL\"}");
            Check(SpinWait.SpinUntil(()=>listener.HallPackets==4 && session.Packets==1,3000),"shared UDP");
            Check(listener.Rejected==1 && listener.Latest==null,"invalid Hall clears speed");
            listener.SetLog(null);
        }
        await Emit(hallFrame);
        Check(SpinWait.SpinUntil(()=>listener.Latest?.Rpm==75,3000),"Hall after CSV stop");
        await sender.Send(dest,legacy.MapHall(hall.Rpm),hall.Rpm,true);
        var sent = await rx.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(3));
        Check(Encoding.ASCII.GetString(sent.Buffer).StartsWith(prefix.Replace("21","900")+
            "\"deviceID\":\"ESP8266RPM\",\"currentRPM\":75,\"timestamp\":"),"original ESP8266 output");
    }
    using (var reader = new Microsoft.VisualBasic.FileIO.TextFieldParser(path))
    {
        reader.SetDelimiters(",");
        var header=reader.ReadFields()!;
        var rows=new List<Dictionary<string,string>>();
        while(!reader.EndOfData) rows.Add(header.Zip(reader.ReadFields()!).ToDictionary(x=>x.First,x=>x.Second));
        Check(rows.Count==4 && rows.Count(r=>r["source"]=="ESP8266RPMHALL")==2,"Hall not aggregated");
        Check(rows[0]["timestamp"]=="123" && rows[0]["total_pulses"]=="456" && rows[0]["cadence_rpm"]=="75" &&
              rows[0]["heart_bpm"]=="" && rows[0]["signal_strength"]=="-60" && rows[0]["vr_raw"]==hallFrame,"Hall CSV");
    }
    using (var offline = new CsvLog(path))
    {
        for(int i=0;i<1000;i++) offline.Record(stamp,"BM1000C",pulse:new Pulse(70,98,i%100));
    }
    Check(File.ReadLines(path).Count()==1001,"CSV burst without VR");
}
finally { File.Delete(path); }
Console.WriteLine($"{checks} checks passed, including UDP loopback");
