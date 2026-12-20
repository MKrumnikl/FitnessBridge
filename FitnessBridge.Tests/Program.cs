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
Check(Ftms(0x2ad2).Decode([86,0,100,0,0,0,121,0,10,0,0,255,255])==new Telemetry(1,60.5,10,-1),"bike");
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
Console.WriteLine($"{checks} checks passed, including UDP loopback");
