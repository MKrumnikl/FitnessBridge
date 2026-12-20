namespace FitnessBridge;

public sealed class AboutForm : Form
{
    public AboutForm()
    {
        Text = "About FitnessBridge";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(760, 550);
        MinimumSize = new(620, 480);
        Padding = new Padding(18);
        BackColor = Color.White;
        var title = new Label
        {
            Text = $"FitnessBridge   {typeof(AboutForm).Assembly.GetName().Version?.ToString(3)}",
            Font = new Font("Segoe UI", 19, FontStyle.Bold),
            ForeColor = Color.Teal, Dock = DockStyle.Top, Height = 50
        };
        var credits = new Label
        {
            Dock = DockStyle.Top, Height = 132,
            Text = """
            Copyright © Michal Krumnikl   •   michal.krumnikl@vsb.cz
            Created with the help of GPT 6.3 Astra.

            FitnessBridge is free software. You may redistribute and modify it under the GNU General
            Public License, version 3 or any later version. It comes WITHOUT ANY WARRANTY.
            Bundled components retain their own licenses.
            """
        };
        var tabs = new TabControl { Dock = DockStyle.Fill };
        void Add(string name, string resource)
        {
            using var stream = typeof(AboutForm).Assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidDataException(resource);
            using var reader = new StreamReader(stream);
            var page = new TabPage(name);
            page.Controls.Add(new RichTextBox {
                Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White,
                BorderStyle = BorderStyle.None, Text = reader.ReadToEnd(), DetectUrls = false
            });
            tabs.TabPages.Add(page);
        }
        Add("GNU GPL v3", "GPL");
        Add(".NET runtime", "Runtime");
        Add("Windows Desktop", "Desktop");
        Add("Third-party notices", "Notices");
        Add("Windows SDK", "WindowsSDK");
        var close = new Button { Text = "Close", DialogResult = DialogResult.OK, AutoSize = true };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        footer.Controls.Add(close);
        CancelButton = close;
        Controls.AddRange([tabs, credits, title, footer]);
    }
}
