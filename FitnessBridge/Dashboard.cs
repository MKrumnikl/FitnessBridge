using System.Drawing.Drawing2D;

namespace FitnessBridge;

public partial class MainForm
{
    static readonly Color Ink = Color.FromArgb(22,42,62);
    static readonly Color Muted = Color.FromArgb(77,99,118);
    static readonly Color Canvas = Color.FromArgb(232,239,244);
    static readonly Color Accent = Color.FromArgb(0,111,107);
    static readonly Color Mint = Color.FromArgb(222,246,241);
    static readonly Color Light = Color.FromArgb(235,241,247);

    void ConfigureWindow()
    {
        Text = "FitnessBridge   /   BLE to VR";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new(1240,880);
        MinimumSize = new(640,500);
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Canvas;
        ForeColor = Ink;
        DoubleBuffered = true;
        speed.Font = new Font("Segoe UI", 27, FontStyle.Bold);
        speed.ForeColor = Color.Teal;
        simulation.ForeColor = Color.FromArgb(158,75,0);
        simulation.Text = "Simulation";
        details.ForeColor = Muted;
        foreach (var label in new[] {speed,details,state,network,csvStatus,venuName,berryName,venuValue,berryValue})
            label.Margin = new Padding(3,1,3,2);
        foreach (var label in new[] {venuName,berryName,state})
            label.ForeColor = Muted;
        foreach (var field in new[] {port,vrPort,hallInput,hallOutput,wheel,pulseMin,pulseMax,pulseOutput,input,output,target})
        {
            field.Width = 78;
            field.TextAlign = HorizontalAlignment.Right;
            field.ThousandsSeparator = false;
        }
    }

    static Button Style(Button button, Color? background = null, Color? foreground = null)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = background ?? Light;
        button.ForeColor = foreground ?? Ink;
        button.UseVisualStyleBackColor = false;
        button.Cursor = Cursors.Hand;
        button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        button.MinimumSize = new Size(68,29);
        button.Padding = new Padding(8,1,8,1);
        button.Margin = new Padding(3,2,3,2);
        return button;
    }

    static Button Primary(Button button) => Style(button,Accent,Color.White);

    static Label Title(string text) => new() {
        Text = text, AutoSize = true, Font = new Font("Segoe UI",11,FontStyle.Bold),
        Margin = new Padding(3,2,3,5), ForeColor = Ink
    };

    static Label Hint(string text)
    {
        var label = Caption(text);
        label.ForeColor = Muted;
        return label;
    }

    static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = Padding.Empty, WrapContents = true
        };
        row.Controls.AddRange(controls);
        return row;
    }

    static TableLayoutPanel Stack(params Control[] children)
    {
        var stack = new TableLayoutPanel {
            ColumnCount = 1, RowCount = children.Length, Dock = DockStyle.Fill,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty
        };
        stack.ColumnStyles.Add(new(SizeType.Percent,100));
        for (int i=0; i<children.Length; i++)
        {
            stack.RowStyles.Add(new(SizeType.AutoSize));
            stack.Controls.Add(children[i],0,i);
        }
        return stack;
    }

    static Control Section(string name, params Control[] children)
    {
        var panel = Stack([Title(name), ..children]);
        panel.Padding = new Padding(12,7,12,8);
        panel.Margin = new Padding(5);
        panel.BackColor = Color.White;
        return panel;
    }

    static Control DeviceRow(Button attach, Button detach, Label value, Label? address = null)
    {
        Style(attach, Mint, Accent);
        attach.MinimumSize = new(155,29);
        Style(detach);
        if (address != null)
        {
            address.Visible = address.Text.Length > 0;
            address.TextChanged += (_,_) => address.Visible = address.Text.Length > 0;
        }
        var status = address == null ? Stack(value) : Stack(value,address);
        status.Margin = new Padding(7,3,0,2);
        var line = new TableLayoutPanel {
            ColumnCount = 3, RowCount = 1, AutoSize = true, Dock = DockStyle.Top, Margin = Padding.Empty
        };
        line.ColumnStyles.Add(new(SizeType.AutoSize));
        line.ColumnStyles.Add(new(SizeType.AutoSize));
        line.ColumnStyles.Add(new(SizeType.Percent,100));
        line.Controls.Add(attach,0,0);
        line.Controls.Add(detach,1,0);
        line.Controls.Add(status,2,0);
        return line;
    }

    Control Banner(Button focus)
    {
        var mark = new Panel { Width=42, Height=37, Margin=new Padding(8,0,0,0) };
        mark.Paint += (_,e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.ScaleTransform(mark.Width/42f,mark.Height/37f);
            using var pen = new Pen(Color.FromArgb(65,223,191),3) { LineJoin = LineJoin.Round };
            e.Graphics.DrawLines(pen,new Point[]{new(2,20),new(10,20),new(15,7),new(22,30),new(28,15),new(32,20),new(39,20)});
        };
        var brand = Title("FitnessBridge");
        brand.ForeColor = Color.White;
        brand.Font = new Font("Segoe UI",15,FontStyle.Bold);
        var subtitle = Hint("BLE   /   VR");
        subtitle.Margin = new Padding(10,10,0,0);
        subtitle.ForeColor = Color.FromArgb(163,196,211);
        var bar = new TableLayoutPanel { Dock=DockStyle.Top, AutoSize=true, BackColor=Ink,
            ColumnCount=3, RowCount=1, Padding=new Padding(7,6,12,5) };
        bar.ColumnStyles.Add(new(SizeType.Percent,100));
        bar.ColumnStyles.Add(new(SizeType.AutoSize));
        bar.ColumnStyles.Add(new(SizeType.AutoSize));
        bar.Controls.Add(Row(mark,brand,subtitle),0,0);
        var dark = Color.FromArgb(43,66,87);
        bar.Controls.Add(Style(focus,dark,Color.White),1,0);
        bar.Controls.Add(Style(ActionButton("About",ShowAbout),dark,Color.White),2,0);
        return bar;
    }

    static Control ConsolePane(string title, string hint, ListBox list, params Button[] tools)
    {
        var panel = new TableLayoutPanel {
            Dock=DockStyle.Fill, ColumnCount=1, RowCount=2, BackColor=Color.White,
            Margin=new Padding(5), Padding=new Padding(8,3,8,7)
        };
        panel.ColumnStyles.Add(new(SizeType.Percent,100));
        panel.RowStyles.Add(new(SizeType.AutoSize));
        panel.RowStyles.Add(new(SizeType.Percent,100));
        var heading = Title(title);
        heading.Margin = new Padding(4,5,4,0);
        var line = Row(heading,Hint(hint));
        foreach (var tool in tools) line.Controls.Add(Style(tool));
        panel.Controls.Add(line,0,0);
        list.IntegralHeight = false;
        list.Font = new Font("Consolas",9.5f);
        list.BorderStyle = BorderStyle.None;
        list.BackColor = Color.FromArgb(244,248,251);
        list.ForeColor = Ink;
        panel.Controls.Add(list,0,1);
        return panel;
    }

    Control MappingPanel()
    {
        var grid = new TableLayoutPanel {
            ColumnCount=7, RowCount=3, Dock=DockStyle.Top, AutoSize=true, Margin=Padding.Empty
        };
        var zero = Hint("0");
        zero.Anchor = AnchorStyles.Right;
        Control[] fields = [
            Hint("Speed"),zero,Hint("–"),input,Hint("km/h   →   0 –"),output,Hint("VR units"),
            Hint("Pulse"),pulseMin,Hint("–"),pulseMax,Hint("bpm   →   0 –"),pulseOutput,Hint("VR units"),
            Hint("Hall"),new Label { Text="0",AutoSize=true,Anchor=AnchorStyles.Right,ForeColor=Muted },Hint("–"),hallInput,Hint("rpm   →   0 –"),hallOutput,Hint("VR units")
        ];
        for (int i=0;i<fields.Length;i++) grid.Controls.Add(fields[i],i%7,i/7);
        return Section("VR speed mapping", grid,
            Hint("Pulse mapping requires one sensor, no trainer and Hall mode off."),
            Row(Hint("CSC wheel circumference"),wheel,Hint("mm")));
    }

    void BuildDashboard(Button start)
    {
        SuspendLayout();
        connect.Text = "Connect trainer";
        devices.Width = 300;
        devices.DropDownWidth = 520;
        foreach (var label in new[] {state,venuName,berryName,details,network,csvStatus})
            label.UseMnemonic = false;
        var live = Section("Live telemetry",speed,details);
        live.BackColor = Mint;
        var devicesPanel = Section("Bluetooth LE",
            Row(devices,Primary(scan),retry),
            DeviceRow(connect,ActionButton("Disconnect",()=>Drop(false)),state),
            SensorRow("Venu",venu,venuValue,venuName),
            SensorRow("BerryMed",berry,berryValue,berryName));
        var simulatorPanel = Section("Speed simulator",
            Row(simulation,Hint("Target"),target,Hint("km/h"),ramp,
                Style(ActionButton("Stop motion",()=>{target.Value=0; simulator.Step(0,0,false);}))));
        var outputPanel = Section("UDP output",
            Row(Hint("IPv4 / host"),host,Hint("Port"),port,Style(test)),
            Row(Primary(start),Style(ActionButton("Stop UDP",Stop)),Hint("Speed every 500 ms   •   Pulse sent separately")),
            network);
        var mapping = MappingPanel();
        listen.Text = "Log VR";
        hallStatus.Margin = new Padding(3,1,3,2);
        var logging = Section("UDP input && CSV recording",
            Row(Hint("Port"),vrPort,hallEnabled,listen,Primary(record)),hallStatus,csvStatus);

        var dashboard = new TableLayoutPanel {
            Dock=DockStyle.Top, AutoSize=true, Margin=Padding.Empty, ColumnCount=2, RowCount=6
        };
        Control[] sections = [live,outputPanel,devicesPanel,mapping,simulatorPanel,logging];
        for (int i=0;i<sections.Length;i++)
            dashboard.Controls.Add(sections[i],i%2,i/2);

        var gatt = ConsolePane("GATT","Service / characteristic",channels,
            ActionButton("Read",()=>Inspect(false)),ActionButton("Toggle subscription",()=>Inspect(true)));
        var log = ConsolePane("Event log","Latest 500",events,
            ActionButton("Clear",()=>{history.Clear();events.Items.Clear();}),ActionButton("Export JSON",Export));
        events.BackColor = Ink;
        events.ForeColor = Color.FromArgb(218,239,245);

        var workspace = new TableLayoutPanel {
            ColumnCount=1, RowCount=3, Padding=new Padding(8)
        };
        workspace.ColumnStyles.Add(new(SizeType.Percent,100));
        workspace.RowStyles.Add(new(SizeType.AutoSize));
        workspace.RowStyles.Add(new(SizeType.Percent,43));
        workspace.RowStyles.Add(new(SizeType.Percent,57));
        workspace.Controls.Add(dashboard,0,0);
        workspace.Controls.Add(gatt,0,1);
        workspace.Controls.Add(log,0,2);
        var viewport = new Panel { Dock=DockStyle.Fill, AutoScroll=true };
        viewport.Controls.Add(workspace);
        bool initialized = false;
        bool? singleColumn = null;
        void SizeWorkspace()
        {
            var bounds = viewport.ClientSize;
            bool narrow = initialized && viewport.Width < LogicalToDeviceUnits(1200);
            if (singleColumn != narrow)
            {
                dashboard.SuspendLayout();
                singleColumn = narrow;
                dashboard.RowStyles.Clear();
                dashboard.ColumnStyles.Clear();
                // Keep controls parented so Windows does not scale them again on resize.
                dashboard.ColumnStyles.Add(new(SizeType.Percent,narrow ? 100 : 51));
                dashboard.ColumnStyles.Add(new(SizeType.Percent,narrow ? 0 : 49));
                int[] heights = narrow ? [158,255,115,158,240,153] : [158,255,153,0,0,0];
                foreach (var height in heights)
                    dashboard.RowStyles.Add(new(SizeType.Absolute,initialized ? LogicalToDeviceUnits(height) : height));
                for(int i=0;i<sections.Length;i++)
                    dashboard.SetCellPosition(sections[i],narrow ? new(0,i/2 + 3*(i%2)) : new(i%2,i/2));
                dashboard.ResumeLayout(true);
            }
            int minHeight = !dashboard.Visible ? 300 : narrow ? 1345 : 820;
            int minWidth = !dashboard.Visible ? 560 : narrow ? 610 : 1170;
            workspace.Size = new Size(Math.Max(LogicalToDeviceUnits(minWidth),bounds.Width),
                Math.Max(LogicalToDeviceUnits(minHeight),bounds.Height));
        }
        Shown += (_,_) =>
        {
            initialized = true;
            viewport.Resize += (_,_) => SizeWorkspace();
            SizeWorkspace();
            devices.Select();
        };
        var focus = ButtonFor("Expand diagnostics");
        focus.Click += (_,_) =>
        {
            dashboard.Visible = !dashboard.Visible;
            focus.Text = dashboard.Visible ? "Expand diagnostics" : "Show dashboard";
            SizeWorkspace();
            viewport.AutoScrollPosition = Point.Empty;
        };
        SizeWorkspace();
        Controls.Add(viewport);
        Controls.Add(Banner(focus));
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96,96);
        ResumeLayout(true);
    }
}
