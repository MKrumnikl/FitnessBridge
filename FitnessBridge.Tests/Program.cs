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
Console.WriteLine($"{checks} checks passed, including UDP loopback");


