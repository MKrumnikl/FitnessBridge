using System.Net;
using System.Text.Json;

namespace FitnessBridge;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

public class MainForm : Form
{
    readonly Bluetooth ble;
    readonly UdpSender udp = new();
    readonly Simulator simulator = new();
    readonly System.Windows.Forms.Timer timer = new(){Interval=100};
    readonly ComboBox devices = new(){Width=350,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly ListBox channels = new(){Dock=DockStyle.Fill,HorizontalScrollbar=true};
    readonly ListBox events = new(){Dock=DockStyle.Fill,HorizontalScrollbar=true};
    readonly Queue<Entry> history = new();
    readonly Label state = Caption("Disconnected"), speed = Caption("— km/h"), details = Caption("Waiting"), network = Caption("UDP off");
    readonly Button scan = ButtonFor("Scan"), connect = ButtonFor("Connect"), test = ButtonFor("Test zero");
    readonly CheckBox retry = Option("Auto reconnect"), simulation = Option("SIMULATION"), ramp = Option("Ramp 2 km/h per second");
    readonly TextBox host = new(){Width=160};
    readonly NumericUpDown port = Number(1,65535), input = Number(.01m,1000,2), output = Number(1,100000),
        wheel = Number(1,10000), target = Number(0,200,2);
    Device? selected;
    Channel? source;
    Sample? sample, cadence;
    Telemetry metrics = new();
    bool scanning,busy,sending,wasLive,manual;
    long reconnectAt,nextSend,lastTick=Environment.TickCount64,count;
    int session,run;
    int? last;
    IPEndPoint? endpoint;

    static Label Caption(string text) => new(){Text=text,AutoSize=true,Margin=new Padding(5,7,5,4)};
    static Button ButtonFor(string text) => new(){Text=text,AutoSize=true};
    static CheckBox Option(string text) => new(){Text=text,AutoSize=true,Margin=new Padding(6,7,5,3)};
    static NumericUpDown Number(decimal min,decimal max,int places=0) =>
        new(){Width=85,DecimalPlaces=places,Maximum=max,Minimum=min,Increment=places==0?1:.1m};
    static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel {AutoSize=true,WrapContents=false,Margin=Padding.Empty};
        row.Controls.AddRange(controls);
        return row;
    }
    Button ActionButton(string name, Action action)
    {
        var b = ButtonFor(name);
        b.Click += (_,_)=>Guard(action);
        return b;
    }
    void Guard(Action action)
    {
        try { action(); } catch(Exception ex) { Note(ex.Message); }
    }
    void Note(string message) => Log(new(DateTimeOffset.Now,message));
    void Log(Entry entry)
    {
        if (history.Count>=50000) history.Dequeue();
        history.Enqueue(entry);
        if (events.Items.Count>=500) events.Items.RemoveAt(0);
        events.Items.Add(entry.ToString());
        events.TopIndex=events.Items.Count-1;
    }
    Settings Config => new(host.Text,(int)port.Value,input.Value,(int)output.Value,(int)wheel.Value,retry.Checked);

    public MainForm()
    {
        Text="FitnessBridge   /   BLE to VR";
        ClientSize=new(1020,740);
        MinimumSize=new(740,550);
        AutoScaleMode=AutoScaleMode.Dpi;
        Padding=new Padding(14);
        BackColor=Color.WhiteSmoke;
        speed.Font=new Font("Segoe UI",30,FontStyle.Bold);
        speed.ForeColor=Color.Teal;
        simulation.ForeColor=Color.DarkOrange;
        ble=new(a=>{
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(()=>Guard(a)); }
            catch(InvalidOperationException) {}
        },Log);
        ble.Found+=Found;
        ble.ScanEnded+=()=>SetScan(false);
        ble.Added+=item=>channels.Items.Add(item);
        ble.Lost+=()=>Drop(true);
        ble.Data+=Receive;
        scan.Click+=(_,_)=>Guard(()=>SetScan(!scanning));
        connect.Click+=async (_,_)=>{
            if (devices.SelectedItem is Device d) await Open(d);
            else Note("Scan and select a device first");
        };
        retry.CheckedChanged+=(_,_)=>{ if (!retry.Checked) reconnectAt=0; };
        simulation.CheckedChanged+=(_,_)=>{
            target.Value=0;
            simulator.Step(0,0,false);
            if (simulation.Checked) Drop(false);
            scan.Enabled=connect.Enabled=!simulation.Checked;
            speed.ForeColor=simulation.Checked?Color.DarkOrange:Color.Teal;
            Note(simulation.Checked?"Simulation enabled":"BLE mode");
        };
        test.Click+=async (_,_)=>await Start(true);
        var start=ButtonFor("Start UDP");
        start.Click+=async (_,_)=>await Start(false);
        var top=new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        top.Controls.AddRange([
            Row(Caption("Bluetooth LE"),devices,scan,connect,ActionButton("Disconnect",()=>Drop(false)),retry),
            Row(state,Caption("CSC wheel mm"),wheel),
            Row(speed),Row(details),
            Row(simulation,Caption("Target km/h"),target,ramp,ActionButton("Stop motion",()=>{target.Value=0; simulator.Step(0,0,false);})),
            Row(Caption("UDP • IPv4 / host"),host,Caption("Port"),port,start,ActionButton("Stop UDP",Stop),test),
            Row(Caption("Map 0 –"),input,Caption("km/h to 0 –"),output,Caption("VR units   •   500 ms")),
            Row(network)
        ]);
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,AutoScroll=true};
        layout.ColumnStyles.Add(new(SizeType.Percent,100));
        foreach(float weight in new float[]{0,38,0,62,0})
            layout.RowStyles.Add(weight==0?new(SizeType.AutoSize):new(SizeType.Percent,weight));
        layout.Controls.Add(top);
        layout.Controls.Add(channels);
        layout.Controls.Add(Row(Caption("GATT • service / characteristic"),
            ActionButton("Read",()=>Inspect(false)),ActionButton("Toggle subscription",()=>Inspect(true))));
        layout.Controls.Add(events);
        layout.Controls.Add(Row(Caption("Diagnostics • latest 500"),ActionButton("Clear",()=>{history.Clear();events.Items.Clear();}),
            ActionButton("Export JSON",Export), ActionButton("About",ShowAbout)));
        Controls.Add(layout);
        void Apply(Settings s)
        {
            host.Text=s.Host; port.Value=s.Port; input.Value=s.Input; output.Value=s.Output; wheel.Value=s.Wheel; retry.Checked=s.Retry;
        }
        Apply(new());
        Guard(()=>Apply(Settings.Load()));
        timer.Tick+=async (_,_)=>await TickAsync();
        timer.Start();
        FormClosing+=(_,_)=>{
            timer.Stop(); Stop(); Guard(()=>Config.Save());
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            timer.Dispose();
            ble.Dispose();
            udp.Dispose();
        }
        base.Dispose(disposing);
    }

    void SetScan(bool active)
    {
        if (active) { devices.Items.Clear(); ble.Scan(); } else ble.StopScan();
        scanning=active;
        scan.Text=active?"End scan":"Scan";
    }
    void Found(Device d)
    {
        for(int i=0;i<devices.Items.Count;i++)
        {
            var old=(Device)devices.Items[i]!;
            if (old.Address!=d.Address) continue;
            devices.Items[i]=string.IsNullOrEmpty(d.Name)?d with {Name=old.Name}:d;
            return;
        }
        devices.Items.Add(d);
        if (devices.SelectedIndex<0) devices.SelectedIndex=0;
    }
    void Drop(bool lost)
    {
        session++;
        busy=false;
        SetScan(false);
        channels.Items.Clear();
        source=null; metrics=new(); sample=null; cadence=null;
        connect.Enabled=scan.Enabled=!simulation.Checked;
        wheel.Enabled=true;
        reconnectAt=lost && retry.Checked ? Environment.TickCount64+5000 : 0;
        state.Text=reconnectAt!=0?"Disconnected • retry in 5 s":"Disconnected";
        Note(state.Text);
        Guard(ble.Disconnect);
    }
    async Task Open(Device d)
    {
        Drop(false);
        selected=d;
        int id=session;
        busy=true;
        connect.Enabled=scan.Enabled=wheel.Enabled=false;
        state.Text="Connecting "+d;
        Note(state.Text);
        try
        {
            await ble.Connect(d,(int)wheel.Value);
            if (session!=id) return;
            busy=false;
            channels.Refresh();
            state.Text="Connected "+d+" • "+(source?.Decoder?.Name??"Waiting / diagnostics");
            Note(state.Text);
        }
        catch(Exception ex) { if (session==id) { Note(ex.Message); Drop(true); } }
    }
    async void Inspect(bool toggle)
    {
        if (busy || manual || channels.SelectedItem is not Channel item) return;
        manual=true;
        try
        {
            if (toggle) await ble.Toggle(item); else await ble.Read(item);
            channels.Refresh();
            if (!item.Active && source==item) { sample=null; source=null; metrics=new(); }
        }
        catch(Exception ex) { Note(ex.Message); }
        finally { manual=false; }
    }
    void Receive(Channel item,Telemetry data,DateTimeOffset time)
    {
        if (simulation.Checked) return;
        if (item!=source)
        {
            if (source!=null && (data.Speed==null || (sample?.Fresh(time)==true && (source.Decoder is Ftms || item.Decoder is not Ftms)))) return;
            metrics=new(); cadence=null; source=item;
            state.Text="Connected "+selected+" • "+item.Decoder!.Name;
        }
        if (data.Rpm is double rpm) cadence=new(rpm,time);
        if (data.Speed is double v) sample=new(v,time);
        metrics=new(null,data.Rpm??metrics.Rpm,data.Meters??metrics.Meters,data.Watts??metrics.Watts,
            data.Grade??metrics.Grade,data.Heart??metrics.Heart);
    }
    void ShowAbout()
    {
        using var about = new AboutForm();
        about.ShowDialog(this);
    }

    void Export()
    {
        using SaveFileDialog dialog=new(){Filter="JSON|*.json",FileName="fitness-log.json"};
        if (dialog.ShowDialog()==DialogResult.OK) File.WriteAllText(dialog.FileName,JsonSerializer.Serialize(history));
    }
    void Stop()
    {
        run++; endpoint=null; wasLive=false;
        host.Enabled=port.Enabled=test.Enabled=true;
        network.Text="UDP off";
    }
    async Task Start(bool once)
    {
        if (!test.Enabled || sending) return;
        int id=++run;
        host.Enabled=port.Enabled=test.Enabled=false;
        try
        {
            var dest=await UdpSender.Resolve(Config);
            if (id!=run) return;
            if (once) { await Send(dest,0,null); Stop(); }
            else { endpoint=dest; nextSend=0; Note("UDP started "+dest); }
        }
        catch(Exception ex) { Note(ex.Message); if(id==run) Stop(); }
    }
    async Task Send(IPEndPoint dest,int value,double? rpm)
    {
        sending=true;
        try { await udp.Send(dest,value,rpm); count++; last=value; }
        catch(Exception ex) { Note("UDP "+ex.Message); Stop(); }
        finally { sending=false; }
    }
    async Task TickAsync()
    {
        long tick=Environment.TickCount64;
        double dt=(tick-lastTick)/1000d;
        lastTick=tick;
        if (reconnectAt!=0 && tick>=reconnectAt && selected!=null) _=Open(selected);
        var now=DateTimeOffset.Now;
        bool sim=simulation.Checked;
        bool fresh=sample?.Fresh(now)==true;
        double? v=sim ? simulator.Step((double)target.Value,dt,ramp.Checked) : sample?.Safe(now);
        speed.Text=(sim?"SIMULATION   ":"")+(sim||fresh?$"{v:F2} km/h":sample==null?"— km/h":"STALE");
        details.Text=sim?"Simulated speed":$"Last speed {sample?.Time:HH:mm:ss.fff}   •   {metrics.Rpm} rpm   {metrics.Meters} m   {metrics.Watts} W   {metrics.Grade} %   {metrics.Heart} bpm";
        network.Text=$"{(endpoint==null?"UDP off":"UDP on • "+endpoint)}     Packets {count}     Last vrSpeed {last}     Preview {(v.HasValue?Config.Map(v.Value).ToString():"—")}";
        if (endpoint==null || sending || tick<nextSend) return;
        nextSend=nextSend>tick-500 ? nextSend+500 : tick+500;
        if (!sim && !fresh && !wasLive) return;
        wasLive=sim||fresh;
        await Send(endpoint,Config.Map(v??0),fresh && !sim && cadence?.Fresh(now)==true ? cadence.Speed : null);
    }
}



