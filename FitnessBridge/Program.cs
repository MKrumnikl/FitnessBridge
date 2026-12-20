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

public partial class MainForm : Form
{
    CsvLog? csv;
    UdpInput? incoming;
    readonly CheckBox hallEnabled = Option("Use ESP8266");
    readonly Label hallStatus = Caption("Hall sensor off");
    readonly NumericUpDown hallInput = Number(1,100000), hallOutput = Number(1,100000);
    bool lastHall;
    readonly NumericUpDown vrPort = Number(1,65535);
    readonly CheckBox listen = new(){Text="VR input UDP",Checked=true,AutoSize=true,Margin=new Padding(6,7,5,3)};
    readonly Label csvStatus = Caption("CSV off");
    readonly Button record = ButtonFor("Start CSV");
    readonly Bluetooth ble;
    readonly PulseConnection venu, berry;
    readonly Label venuValue = Caption("Disconnected"), berryValue = Caption("Disconnected");
    readonly Label venuName = Caption(""), berryName = Caption("");
    long lastPulseLog;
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
    readonly NumericUpDown pulseMin = Number(0,299), pulseMax = Number(1,300), pulseOutput = Number(1,100000);
    readonly NumericUpDown port = Number(1,65535), input = Number(.01m,1000,2), output = Number(1,100000),
        wheel = Number(1,10000), target = Number(0,200,2);
    Device? selected;
    Channel? source;
    Sample? sample, cadence;
    Telemetry metrics = new();
    readonly SpeedStream stream = new();
    bool scanning,busy,sending,manual;
    long reconnectAt,nextSend,lastTick=Environment.TickCount64,count;
    int session,run;
    int? last;
    IPEndPoint? endpoint;

    static Label Caption(string text) => new(){Text=text,AutoSize=true,Margin=new Padding(5,7,5,4)};
    static Button ButtonFor(string text) => new(){Text=text,AutoSize=true};
    static CheckBox Option(string text) => new(){Text=text,AutoSize=true,Margin=new Padding(6,7,5,3)};
    static NumericUpDown Number(decimal min,decimal max,int places=0) =>
        new(){Width=85,DecimalPlaces=places,Maximum=max,Minimum=min,Increment=places==0?1:.1m};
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
        // Keep full-rate frames for export without repainting the list at 100 Hz.
        if (entry.Message == "BM1000C")
        {
            long tick = Environment.TickCount64;
            if (tick - lastPulseLog < 250) return;
            lastPulseLog = tick;
        }
        if (events.Items.Count>=500) events.Items.RemoveAt(0);
        events.Items.Add(entry.ToString());
        events.TopIndex=events.Items.Count-1;
    }
    Settings Config => new(host.Text,(int)port.Value,input.Value,(int)output.Value,(int)wheel.Value,retry.Checked,
        (int)pulseMin.Value,(int)pulseMax.Value,(int)pulseOutput.Value,(int)vrPort.Value,(int)hallInput.Value,(int)hallOutput.Value);

    public MainForm()
    {
        ConfigureWindow();
        void Post(Action a) {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(()=>Guard(a)); }
            catch(InvalidOperationException) {}
        }
        ble = new(Post,Log);
        venu = new(PulseDevice.Venu,Post,Log,Note,()=>retry.Checked,SendPulse);
        berry = new(PulseDevice.BerryMed,Post,Log,Note,()=>retry.Checked,SendPulse);
        ble.Found+=Found;
        ble.ScanEnded+=()=>SetScan(false);
        ble.Added+=item=>channels.Items.Add(item);
        ble.Lost+=()=>Drop(true);
        ble.Data+=Receive;
        scan.Click+=(_,_)=>Guard(()=>SetScan(!scanning));
        connect.Click+=async (_,_)=>{
            if (devices.SelectedItem is Device d)
            {
                if (d.Address == venu.Address || d.Address == berry.Address) Note("Device already assigned to a pulse sensor");
                else await Open(d);
            }
            else Note("Scan and select a device first");
        };
        retry.CheckedChanged+=(_,_)=>{ if (!retry.Checked) reconnectAt=0; };
        simulation.CheckedChanged+=(_,_)=>{
            target.Value=0;
            simulator.Step(0,0,false);
            if (simulation.Checked) Drop(false);
            connect.Enabled=!simulation.Checked;
            speed.ForeColor=simulation.Checked?Color.DarkOrange:Color.Teal;
            Note(simulation.Checked?"Simulation enabled":"BLE mode");
        };
        test.Click+=async (_,_)=>await Start(true);
        var start=ButtonFor("Start UDP");
        start.Click+=async (_,_)=>await Start(false);
        BuildDashboard(start);
        record.Click += (_,_) => Guard(ToggleCsv);
        hallEnabled.CheckedChanged += (_,_) =>
        {
            try
            {
                if (hallEnabled.Checked) EnsureInput();
                else ReleaseInput();
                Note(hallEnabled.Checked ? $"ESP8266 listening on UDP {vrPort.Value}" : "ESP8266 speed off");
            }
            catch (Exception ex)
            {
                hallEnabled.Checked = false;
                Note("Cannot start ESP8266: " + ex.Message);
            }
        };
        void Apply(Settings s)
        {
            host.Text=s.Host; port.Value=s.Port; input.Value=s.Input; output.Value=s.Output; wheel.Value=s.Wheel; retry.Checked=s.Retry;
            pulseMax.Value=s.PulseMax;
            pulseMin.Value=s.PulseMin;
            pulseOutput.Value=s.PulseOutput;
            vrPort.Value=s.VrPort;
            hallInput.Value=s.HallInput;
            hallOutput.Value=s.HallOutput;
        }
        pulseMax.ValueChanged += (_,_) => pulseMin.Maximum = pulseMax.Value - 1;
        Apply(new());
        Guard(()=>Apply(Settings.Load()));
        timer.Tick+=async (_,_)=>await TickAsync();
        timer.Start();
        FormClosing+=(_,_)=>{
            timer.Stop(); StopCsv(); Stop(); Guard(()=>Config.Save());
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            timer.Dispose();
            incoming?.Dispose();
            csv?.Dispose();
            venu.Dispose();
            berry.Dispose();
            ble.Dispose();
            udp.Dispose();
        }
        base.Dispose(disposing);
    }

    Control SensorRow(string name, PulseConnection sensor, Label value, Label address)
    {
        value.Font = new Font(Font,FontStyle.Bold);
        value.ForeColor = Color.Teal;
        var attach = ButtonFor("Connect " + name);
        attach.Click += (_,_) => Guard(() =>
        {
            if (devices.SelectedItem is not Device d) { Note("Scan and select a device first"); return; }
            if (venu.Address == d.Address || berry.Address == d.Address ||
                ((busy || ble.Connected || reconnectAt != 0) && selected?.Address == d.Address))
            {
                Note("Device already assigned. Disconnect it first.");
                return;
            }
            SetScan(false);
            _ = sensor.Connect(d);
        });
        return DeviceRow(attach,ActionButton("Disconnect",()=>sensor.Disconnect()),value,address);
    }

    void EnsureInput()
    {
        if (incoming != null) return;
        incoming = new UdpInput((int)vrPort.Value);
        incoming.SetLog(csv,listen.Checked);
        vrPort.Enabled = false;
    }

    void ReleaseInput()
    {
        if (hallEnabled.Checked || (csv != null && listen.Checked)) return;
        incoming?.Dispose();
        incoming = null;
        vrPort.Enabled = csv == null;
    }

    void ToggleCsv()
    {
        if (csv != null) { StopCsv(); return; }
        using SaveFileDialog dialog = new() {
            Filter="CSV (*.csv)|*.csv", FileName=$"FitnessBridge-{DateTime.Now:yyyyMMdd-HHmmss}.csv"
        };
        if (dialog.ShowDialog(this)!=DialogResult.OK) return;
        try
        {
            if (listen.Checked) EnsureInput();
            csv = new CsvLog(dialog.FileName);
            incoming?.SetLog(csv,listen.Checked);
            record.Text = "Stop CSV";
            listen.Enabled = vrPort.Enabled = false;
            Note("Recording " + dialog.FileName);
        }
        catch (Exception ex)
        {
            ReleaseInput();
            csvStatus.Text = "CSV not started";
            Note("CSV: " + ex.Message);
            MessageBox.Show(this,ex.Message,"Cannot start CSV",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }

    void StopCsv()
    {
        if (csv is not {} log) return;
        csv = null;
        incoming?.SetLog(null);
        ReleaseInput();
        log.Dispose();
        record.Text = "Start CSV";
        listen.Enabled = true;
        vrPort.Enabled = incoming == null;
        csvStatus.Text = log.Error == null ? $"Saved {log.Written} rows" : "CSV error • see diagnostics";
        Note(log.Error ?? csvStatus.Text);
    }

    async void SendPulse(Pulse pulse, DateTimeOffset time)
    {
        bool ox = pulse.Spo2.HasValue;
        csv?.Record(time,ox ? "BM1000C" : "VENU3", (ox ? berry : venu).Address?.ToString("X12"),pulse:pulse);
        if (endpoint is not {} dest) return;
        int id = run;
        try { await udp.SendPulse(dest,pulse,time); count++; }
        catch (Exception ex)
        {
            if (id == run) { Note("Pulse UDP " + ex.Message); Stop(); }
        }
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
        connect.Enabled=!simulation.Checked;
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
        connect.Enabled=wheel.Enabled=false;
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
        csv?.Record(time,item.Decoder!.Name,selected?.Address.ToString("X12"),data);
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
        run++; endpoint=null; stream.Reset(); lastHall=false;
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
            if (once) { await Send(dest,0,null,"Test"); Stop(); }
            else { endpoint=dest; nextSend=0; Note("UDP started "+dest); }
        }
        catch(Exception ex) { Note(ex.Message); if(id==run) Stop(); }
    }
    async Task Send(IPEndPoint dest,int value,double? rpm,string origin)
    {
        sending=true;
        var log = csv;
        var time = DateTimeOffset.UtcNow;
        try
        {
            await udp.Send(dest,value,rpm,origin == HallSample.DeviceId);
            count++; last=value;
            if (log == csv) log?.Record(time,"UDP_OUT",origin,speed:value);
        }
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
        if (incoming?.Error is string error)
        {
            Note("UDP input failed: " + error);
            StopCsv();
            hallEnabled.Checked = false;
            ReleaseInput();
        }
        var hall = hallEnabled.Checked ? incoming?.Latest : null;
        bool hallFresh = hall?.Fresh(now) == true;
        hallStatus.Text = !hallEnabled.Checked ? "Hall sensor off" : hall == null
            ? $"Waiting for ESP8266RPMHALL   •   Invalid {incoming?.Rejected}"
            : $"{(hallFresh ? $"{hall.Rpm} rpm" : "STALE")}   •   Pulses {hall.Message.Pulses ?? "—"}   •   Timestamp {hall.Message.Timestamp ?? "—"}   •   {hall.Message.Sender}";
        if (csv is {} log)
        {
            if (log.Error != null) StopCsv();
            else csvStatus.Text = $"Recording • {log.Written} rows" + (listen.Checked
                ? $"   VR {log.Packets}   Invalid {log.Invalid}   Last angle {log.LastAngle ?? "—"}" : "");
        }
        venu.Tick(tick);
        berry.Tick(tick);
        venuValue.Text = venu.Display(now);
        berryValue.Text = berry.Display(now);
        venuName.Text = venu.DeviceLabel;
        berryName.Text = berry.DeviceLabel;
        bool sim=simulation.Checked;
        bool fresh=sample?.Fresh(now)==true;
        double? v=sim ? simulator.Step((double)target.Value,dt,ramp.Checked) : sample?.Safe(now);
        string headline=(sim?"SIMULATION   ":"")+(sim||fresh?$"{v:F2} km/h":sample==null?"— km/h":"STALE");
        string description=sim ? "Simulated speed" :
            $"Last speed {sample?.Time.ToString("HH:mm:ss.fff") ?? "—"}   •   {metrics.Rpm?.ToString() ?? "—"} rpm   " +
            $"{metrics.Meters?.ToString() ?? "—"} m   {metrics.Watts?.ToString() ?? "—"} W   " +
            $"{metrics.Grade?.ToString() ?? "—"} %   {metrics.Heart?.ToString() ?? "—"} bpm";
        var watch = venu.Snapshot;
        var oximeter = berry.Snapshot;
        bool trainer = ble.Connected;
        bool useHall = hallEnabled.Checked && !sim && !trainer;
        int? bpm = PulseSource.Select(sim,trainer || useHall,watch,oximeter,now);
        int? mapped = sim || (trainer && fresh) ? Config.Map(v!.Value) : null;
        if (useHall)
        {
            mapped = hallFresh ? Config.MapHall(hall!.Rpm) : null;
            headline = hallFresh ? $"{hall!.Rpm} rpm   →   {mapped} VR" : hall == null ? "— rpm" : "STALE";
            description = $"ESP8266 Hall sensor   •   UDP {vrPort.Value}   •   Packets {incoming?.HallPackets}   •   Invalid {incoming?.Rejected}";
        }
        else if (bpm is int pulse)
        {
            mapped = Config.MapPulse(pulse);
            headline = $"{pulse} bpm   →   {mapped} VR";
            description = $"Speed from {(watch.Connected ? "Venu" : "BerryMed")} • pulse mapping";
        }
        else if (!sim && !trainer && (watch.Connected || oximeter.Connected))
        {
            description = watch.Connected && oximeter.Connected
                ? "Pulse mapping paused • disconnect one sensor to use pulse for speed"
                : "Pulse mapping • waiting for a fresh reading";
        }
        // Commit only the final text so AutoSize never sees a temporary km/h label.
        if (speed.Text != headline) speed.Text = headline;
        if (details.Text != description) details.Text = description;
        network.Text=$"{(endpoint==null?"UDP off":"UDP on • "+endpoint)}     Packets {count}     Last vrSpeed {last?.ToString() ?? "—"}     Preview {mapped?.ToString() ?? "—"}";
        if (sim) csv?.Record(now,"Simulation",data:new Telemetry(v));
        if (endpoint==null || sending || tick<nextSend) return;
        nextSend=nextSend>tick-500 ? nextSend+500 : tick+500;
        if (stream.Next(mapped) is not int value) return;
        string origin = mapped == null ? "Signal lost" : sim ? "Simulation" : trainer ? source?.Decoder?.Name ?? "Trainer"
            : useHall ? HallSample.DeviceId : watch.Connected ? "VENU3" : "BM1000C";
        bool sendHall = mapped.HasValue ? useHall : lastHall;
        lastHall = mapped.HasValue && useHall;
        double? rpm = sendHall ? (mapped.HasValue ? hall!.Rpm : 0)
            : trainer && fresh && !sim && cadence?.Fresh(now)==true ? cadence.Speed : null;
        await Send(endpoint,value,rpm,sendHall ? HallSample.DeviceId : origin);
    }
}
