// Build as a .NET Framework Windows application (C# 5). No external dependencies.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class FreefallTamu : Form
{
    const string Title = "Freefall - TAMU Gateway";
    const string KeyName = "TAMU_API_KEY";
    const int ReplyLimit = 8192;
    readonly TextBox key = new TextBox { UseSystemPasswordChar = true, MaxLength = 4096 };
    readonly ComboBox model = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TextBox target = new TextBox { Text = "CalculatorApp", MaxLength = 200 };
    readonly TextBox prompt = new TextBox {
        Text = "What number does Calculator display?", Multiline = true,
        ScrollBars = ScrollBars.Vertical, MaxLength = 4096
    };
    readonly CheckBox background = new CheckBox { AutoSize = true, Text = "Background - allow real actions in this app" };
    readonly Button run = new Button { Text = "Start dry-run", AutoSize = true, Padding = new Padding(10, 3, 10, 3) };
    readonly Label status = new Label { AutoSize = true, Text = "Ready. Dry-run plans without clicking or typing." };
    readonly TextBox reply = new TextBox {
        Multiline = true, ScrollBars = ScrollBars.Vertical, ReadOnly = true, BackColor = SystemColors.Window
    };
    bool busy;

    FreefallTamu()
    {
        Text = Title;
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(660, 602);
        MinimumSize = new Size(590, 540);
        BackColor = SystemColors.Window;
        var grid = new TableLayoutPanel {
            Dock = DockStyle.Fill, Padding = new Padding(20, 14, 20, 14),
            ColumnCount = 2, AutoScroll = true
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(grid);
        var heading = new Label {
            Text = "Freefall   /   TAMU Gateway", Font = new Font(Font.FontFamily, 16, FontStyle.Bold),
            ForeColor = Color.FromArgb(92, 23, 37), AutoSize = true
        };
        Span(grid, heading);
        Span(grid, Note("Connect to Cloudflare One. Use your gateway API key, never your university password. The launcher keeps the key only until you close it."));
        key.Text = Environment.GetEnvironmentVariable(KeyName)
            ?? Environment.GetEnvironmentVariable("TAMUS_AI_FRAMEWORK_API_KEY") ?? "";
        Field(grid, "Gateway key", key);
        model.Items.AddRange(new object[] { "Gemma 4 31B", "Ornith 1.5 397B" });
        model.SelectedIndex = 0;
        Field(grid, "Model", model);
        Field(grid, "Private app", target);
        Span(grid, Note("Open the app first and keep it visible. Enter its process name, for example CalculatorApp or Notepad. All windows of the selected app instance may be shared."));
        Field(grid, "Request", prompt, 68);
        Span(grid, background);
        Span(grid, Note("Even in dry-run, screenshots, app text and your request go to gateway.api.tamu.ai. Review any consent prompt in the console. Press Esc twice to stop."));
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        run.BackColor = Color.FromArgb(92, 23, 37);
        run.ForeColor = Color.White;
        run.FlatStyle = FlatStyle.Flat;
        run.Click += StartRun;
        buttons.Controls.Add(run);
        var clear = new Button { Text = "Clear reply", AutoSize = true, Padding = new Padding(6, 3, 6, 3) };
        clear.Click += delegate { reply.Clear(); };
        buttons.Controls.Add(clear);
        Span(grid, buttons);
        Span(grid, status);
        reply.AccessibleName = "Latest reply";
        reply.Dock = DockStyle.Fill;
        reply.MinimumSize = new Size(0, 75);
        Span(grid, reply, true);
        background.CheckedChanged += delegate {
            run.Text = background.Checked ? "Start Background" : "Start dry-run";
        };
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (busy && e.CloseReason == CloseReason.UserClosing) {
                e.Cancel = true;
                status.Text = "Stop the run first. Press Esc twice or close its console.";
            }
        };
    }

    static Label Note(string text)
    {
        return new Label {
            Text = text, AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.ControlText
        };
    }

    static void Span(TableLayoutPanel grid, Control item, bool expand = false)
    {
        int row = grid.RowCount++;
        grid.RowStyles.Add(expand ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        if (!expand) item.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        item.Margin = new Padding(2, 4, 2, 5);
        grid.Controls.Add(item, 0, row);
        grid.SetColumnSpan(item, 2);
    }

    static void Field(TableLayoutPanel grid, string label, Control input, int height = 0)
    {
        int row = grid.RowCount++;
        grid.RowStyles.Add(height > 0 ? new RowStyle(SizeType.Absolute, height) : new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        input.AccessibleName = label;
        input.Dock = DockStyle.Fill;
        input.Margin = new Padding(12, 4, 2, 4);
        grid.Controls.Add(input, 1, row);
    }

    static string ModelId(int selected)
    {
        if (selected == 0) return "gemma";
        if (selected == 1) return "ornith";
        throw new ArgumentOutOfRangeException("selected");
    }

    static bool ValidTarget(string app)
    {
        if (String.IsNullOrWhiteSpace(app) || app.StartsWith("-") || app.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return false;
        string stem = app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app.Substring(0, app.Length - 4) : app;
        return stem.Trim(' ', '.').Length > 0
            && !stem.Equals("Freefall-TAMU", StringComparison.OrdinalIgnoreCase)
            && !stem.Equals("freefall-windows", StringComparison.OrdinalIgnoreCase)
            && !stem.Equals("WindowsTerminal", StringComparison.OrdinalIgnoreCase)
            && !stem.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase);
    }

    // Windows command-line quoting. Only backslashes before a quote or the
    // closing delimiter are doubled. No command interpreter sees these values.
    static string Quote(string value)
    {
        var result = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in value) {
            if (c == '\\') { slashes++; continue; }
            result.Append('\\', c == '"' ? 2 * slashes + 1 : slashes);
            result.Append(c);
            slashes = 0;
        }
        return result.Append('\\', 2 * slashes).Append('"').ToString();
    }

    static string Arguments(string app, bool act, string text)
    {
        return "--private " + Quote(app) + " --mode " + (act ? "background" : "dry-run") + " --text " + Quote(text);
    }

    async void StartRun(object sender, EventArgs e)
    {
        if (busy) return;
        string app = target.Text.Trim(), text = prompt.Text.Trim(), secret = key.Text.Trim();
        if (secret.Length == 0) { status.Text = "Enter your TAMU Gateway key."; key.Focus(); return; }
        foreach (char c in secret) {
            if (c >= '!' && c <= '~') continue;
            status.Text = "Paste just the gateway key, without spaces or line breaks.";
            key.Focus();
            return;
        }
        if (!ValidTarget(app)) { status.Text = "Enter the process name of one visible app."; target.Focus(); return; }
        if (text.Length == 0) { status.Text = "Type a request before starting."; prompt.Focus(); return; }
        if (secret.Length >= 8 && (text.Contains(secret) || app.Contains(secret))) {
            status.Text = "Remove your gateway key from the app name or request.";
            return;
        }
        string home = AppDomain.CurrentDomain.BaseDirectory;
        string exe = Path.Combine(home, "bin", "freefall-windows.exe");
        if (!File.Exists(exe)) {
            status.Text = "Missing Windows client. Extract the entire Freefall folder and try again.";
            return;
        }
        bool act = background.Checked;
        SetBusy(true);
        reply.Clear();
        status.Text = "Running. Check the console for consent. Press Esc twice to stop.";
        try {
            var start = new ProcessStartInfo(exe, Arguments(app, act, text)) {
                UseShellExecute = false, WorkingDirectory = home, CreateNoWindow = false,
                RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
            };
            var names = new string[start.EnvironmentVariables.Count];
            start.EnvironmentVariables.Keys.CopyTo(names, 0);
            foreach (string name in names)
                if (name.EndsWith("_API_KEY", StringComparison.OrdinalIgnoreCase))
                    start.EnvironmentVariables.Remove(name);
            start.EnvironmentVariables.Remove("FREEFALL_OWNER_TOKEN");
            start.EnvironmentVariables.Remove("FREEFALL_OWNER_BRAIN");
            start.EnvironmentVariables["FREEFALL_WINDOWS_TAMU_MODEL"] = ModelId(model.SelectedIndex);
            start.EnvironmentVariables[KeyName] = secret;
            using (Process child = StartWithConsole(start)) {
                start.EnvironmentVariables.Remove(KeyName);
                string result = await Task.Run(() => ReadResult(child, secret));
                reply.Text = result;
                status.Text = child.ExitCode == 0 ? "Run ended. Background is off."
                    : "Run stopped or failed. Check app visibility, Cloudflare One and your key.";
            }
        } catch (Exception) {
            // A Win32 or child error may contain arguments. Do not log it or the environment.
            status.Text = "Could not run Freefall. Check the extracted folder and console access.";
        } finally {
            background.Checked = false;
            SetBusy(false);
        }
    }

    void SetBusy(bool value)
    {
        busy = value;
        run.Enabled = key.Enabled = model.Enabled = target.Enabled = prompt.Enabled = background.Enabled = !value;
    }

    [DllImport("kernel32.dll")] static extern bool AllocConsole();
    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int id);
    [DllImport("kernel32.dll")] static extern bool GetConsoleMode(IntPtr handle, out uint mode);
    [DllImport("kernel32.dll")] static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);

    static Process StartWithConsole(ProcessStartInfo start)
    {
        // A /target:winexe parent has no usable standard handles by default.
        // Rust checks stdin.is_terminal() and asks on stderr. Only pipe stdout.
        if (!AllocConsole()) throw new IOException();
        try {
            foreach (int id in new[] { -10, -12 }) { // STD_INPUT_HANDLE, STD_ERROR_HANDLE
                uint mode;
                IntPtr handle = GetStdHandle(id);
                if (!GetConsoleMode(handle, out mode) || !SetHandleInformation(handle, 1, 1))
                    throw new IOException();
            }
            return Process.Start(start);
        } finally {
            // The client keeps the console. Closing it stops that run, not the launcher.
            FreeConsole();
        }
    }

    static string ReadResult(Process child, string secret)
    {
        try {
            return Replies(child.StandardOutput, secret);
        } finally {
            child.WaitForExit();
        }
    }

    // Keep only bounded replies from runner.rs, never diagnostic lines, file
    // names or a transcript on disk. Drain stdout even after reaching the limit.
    static string Replies(TextReader reader, string secret)
    {
        var result = new StringBuilder();
        bool stopped = false, truncated = false;
        string line;
        while ((line = reader.ReadLine()) != null) {
            if (line == "stopped: Esc pressed twice") stopped = true;
            if (!line.StartsWith("say: ", StringComparison.Ordinal)) continue;
            string text = line.Substring(5).Replace(secret, "[hidden]");
            int room = ReplyLimit - result.Length;
            if (room > 0) result.AppendLine(text.Substring(0, Math.Min(room, text.Length)));
            if (text.Length > room) truncated = true;
        }
        if (truncated) result.AppendLine("[Reply shortened]");
        if (stopped) result.AppendLine("Stopped with Esc.");
        return result.Length == 0 ? "No text reply. Try asking about something visible in the selected app." : result.ToString();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern IntPtr CommandLineToArgvW(string command, out int count);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);

    // No form, environment lookup, capture, network, client or stored credentials.
    static int SelfTest()
    {
        if (ModelId(0) != "gemma" || ModelId(1) != "ornith") return 10;
        if (!ValidTarget("CalculatorApp") || !ValidTarget("My App.exe") || ValidTarget(" ")
            || ValidTarget("--yes") || ValidTarget("WindowsTerminal.exe") || ValidTarget("Freefall-TAMU")) return 11;
        foreach (bool act in new[] { false, true }) {
            string app = "My App.exe";
            string text = "Show \"x\" & 20% | C:\\a\\\"b \u03bb\r\n--yes \\";
            string[] expected = { "client.exe", "--private", app, "--mode", act ? "background" : "dry-run", "--text", text };
            int count;
            IntPtr argv = CommandLineToArgvW("client.exe " + Arguments(app, act, text), out count);
            if (argv == IntPtr.Zero) return 12;
            try {
                if (count != expected.Length) return 13;
                for (int i = 0; i < count; i++)
                    if (Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) != expected[i]) return 14;
            } finally { LocalFree(argv); }
        }
        string output = Replies(new StringReader("log: discarded\nsay: Hello sample\n"), "sample");
        if (output.Trim() != "Hello [hidden]") return 15;
        output = Replies(new StringReader("say: " + new string('a', ReplyLimit + 1) + "\nlog: discarded\n"), "sample");
        if (output.Length > ReplyLimit + 32 || !output.Contains("[Reply shortened]") || output.Contains("discarded"))
            return 16;
        return 0;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--self-test") return SelfTest();
        if (args.Length != 0) return 2;
        bool first;
        using (var instance = new Mutex(false, @"Local\Freefall-TAMU-Launcher", out first)) {
            if (!first) {
                MessageBox.Show("Freefall is already open. Check the taskbar.", Title);
                return 1;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new FreefallTamu());
        }
        return 0;
    }
}
