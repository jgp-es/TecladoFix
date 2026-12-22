using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace TecladoFix
{
    static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            try { SetProcessDPIAware(); } catch { }

            bool createdNew;
            using (var mutex = new System.Threading.Mutex(true, "TecladoFix_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("TecladoFix ya está ejecutándose en la bandeja del sistema (icono TF).", "TecladoFix", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayAppContext());
            }
        }
    }

    class AppConfig
    {
        public bool Enabled = true;
        public bool TripleTapEnabled = true;
        public bool AutoCorrectEnabled = true;
        public string MissingLetters = "rtfgvb";
        public List<KeyValuePair<char, char>> TripleMappings = new List<KeyValuePair<char, char>>
        {
            new KeyValuePair<char, char>('3', '4'),
            new KeyValuePair<char, char>('6', '5'),
            new KeyValuePair<char, char>('e', 'r'),
            new KeyValuePair<char, char>('y', 't'),
            new KeyValuePair<char, char>('d', 'f'),
            new KeyValuePair<char, char>('h', 'g'),
            new KeyValuePair<char, char>('c', 'v'),
            new KeyValuePair<char, char>('n', 'b')
        };

        public static AppConfig Load(string path)
        {
            var cfg = new AppConfig();
            if (!File.Exists(path)) return cfg;

            try
            {
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || !line.Contains("=")) continue;
                    int eq = line.IndexOf('=');
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string val = line.Substring(eq + 1).Trim();

                    if (key == "enabled") bool.TryParse(val, out cfg.Enabled);
                    else if (key == "triple") bool.TryParse(val, out cfg.TripleTapEnabled);
                    else if (key == "autocorrect") bool.TryParse(val, out cfg.AutoCorrectEnabled);
                    else if (key == "missing") cfg.MissingLetters = val.ToLowerInvariant();
                    else if (key == "map")
                    {
                        var list = new List<KeyValuePair<char, char>>();
                        foreach (string pair in val.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            int colon = pair.IndexOf(':');
                            if (colon == 1 && pair.Length >= 3)
                            {
                                list.Add(new KeyValuePair<char, char>(pair[0], pair[2]));
                            }
                        }
                        if (list.Count > 0) cfg.TripleMappings = list;
                    }
                }
            }
            catch { }
            return cfg;
        }

        public void Save(string path)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("enabled=" + Enabled);
                sb.AppendLine("triple=" + TripleTapEnabled);
                sb.AppendLine("autocorrect=" + AutoCorrectEnabled);
                sb.AppendLine("missing=" + MissingLetters);

                var pairs = new List<string>();
                foreach (var kv in TripleMappings)
                    pairs.Add(kv.Key + ":" + kv.Value);
                sb.AppendLine("map=" + string.Join(",", pairs.ToArray()));

                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    class TrayAppContext : ApplicationContext
    {
        private NotifyIcon trayIcon;
        private ToolStripMenuItem openItem;
        private ToolStripMenuItem enabledItem;
        private ToolStripMenuItem tripleTapItem;
        private ToolStripMenuItem autoCorrectItem;
        private ToolStripMenuItem statusItem;

        private KeyboardFixer fixer;
        private AppConfig config;
        private string configPath;
        private string customWordsPath;
        private ConfigForm configForm;
        private Timer watchdogTimer;

        public TrayAppContext()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string dictPath = Path.Combine(baseDir, "es_50k.txt");
            configPath = Path.Combine(baseDir, "config.txt");
            customWordsPath = Path.Combine(baseDir, "palabras_ignorar.txt");

            config = AppConfig.Load(configPath);
            fixer = new KeyboardFixer(dictPath, config);
            fixer.OnStatusChanged += UpdateStatus;

            openItem = new ToolStripMenuItem("Abrir configuración", null, (s, e) => ShowConfigWindow());
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            enabledItem = new ToolStripMenuItem("Activado", null, (s, e) => ToggleEnabled()) { Checked = config.Enabled };
            tripleTapItem = new ToolStripMenuItem("Triple pulsación", null, (s, e) => ToggleTripleTap()) { Checked = config.TripleTapEnabled };
            autoCorrectItem = new ToolStripMenuItem("Autocompletar palabras", null, (s, e) => ToggleAutoCorrect()) { Checked = config.AutoCorrectEnabled };
            statusItem = new ToolStripMenuItem("Listo (" + fixer.WordCount + " palabras)") { Enabled = false };
            var exitItem = new ToolStripMenuItem("Salir", null, (s, e) => ExitApp());

            var menu = new ContextMenuStrip();
            menu.Items.Add(openItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(enabledItem);
            menu.Items.Add(tripleTapItem);
            menu.Items.Add(autoCorrectItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(statusItem);
            menu.Items.Add(exitItem);

            trayIcon = new NotifyIcon
            {
                Icon = CreateAppIcon(config.Enabled),
                Text = config.Enabled ? "TecladoFix - Activo" : "TecladoFix - Pausado",
                ContextMenuStrip = menu,
                Visible = true
            };
            trayIcon.DoubleClick += (s, e) => ShowConfigWindow();

            fixer.InstallHook();

            // Watchdog timer: keeps hook alive after sleep/idle and saves learned words off-hook
            watchdogTimer = new Timer { Interval = 5000 };
            watchdogTimer.Tick += (s, e) =>
            {
                fixer.EnsureHookAlive();
                fixer.FlushUserDataIfNeeded();
            };
            watchdogTimer.Start();

            ShowConfigWindow();
        }

        private void ShowConfigWindow()
        {
            if (configForm == null || configForm.IsDisposed)
            {
                configForm = new ConfigForm(config, fixer, configPath, customWordsPath, SyncMenuState);
            }
            configForm.Show();
            if (configForm.WindowState == FormWindowState.Minimized)
                configForm.WindowState = FormWindowState.Normal;
            configForm.Activate();
        }

        private void SyncMenuState()
        {
            enabledItem.Checked = config.Enabled;
            tripleTapItem.Checked = config.TripleTapEnabled;
            autoCorrectItem.Checked = config.AutoCorrectEnabled;
            trayIcon.Icon = CreateAppIcon(config.Enabled);
            trayIcon.Text = config.Enabled ? "TecladoFix - Activo" : "TecladoFix - Pausado";
        }

        private void ToggleEnabled()
        {
            config.Enabled = !config.Enabled;
            fixer.ApplyConfig(config, false);
            config.Save(configPath);
            SyncMenuState();
            if (configForm != null && !configForm.IsDisposed) configForm.RefreshFromConfig();
        }

        private void ToggleTripleTap()
        {
            config.TripleTapEnabled = !config.TripleTapEnabled;
            fixer.ApplyConfig(config, false);
            config.Save(configPath);
            SyncMenuState();
            if (configForm != null && !configForm.IsDisposed) configForm.RefreshFromConfig();
        }

        private void ToggleAutoCorrect()
        {
            config.AutoCorrectEnabled = !config.AutoCorrectEnabled;
            fixer.ApplyConfig(config, false);
            config.Save(configPath);
            SyncMenuState();
            if (configForm != null && !configForm.IsDisposed) configForm.RefreshFromConfig();
        }

        private void UpdateStatus(string text)
        {
            if (statusItem != null) statusItem.Text = text;
            if (configForm != null && !configForm.IsDisposed) configForm.SetStatus(text);
        }

        private void ExitApp()
        {
            if (watchdogTimer != null) watchdogTimer.Stop();
            fixer.UninstallHook();
            fixer.SaveUserData();
            config.Save(configPath);
            trayIcon.Visible = false;
            trayIcon.Dispose();
            Application.Exit();
        }

        public static Icon CreateAppIcon(bool active)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                g.Clear(active ? Color.FromArgb(0, 120, 215) : Color.FromArgb(120, 120, 120));
                using (var font = new Font("Segoe UI", 18f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var brush = new SolidBrush(Color.White))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString("TF", font, brush, new RectangleF(0, 0, 32, 32), sf);
                }
                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (watchdogTimer != null) watchdogTimer.Dispose();
                if (fixer != null) fixer.UninstallHook();
                if (trayIcon != null) trayIcon.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    class ConfigForm : Form
    {
        private AppConfig config;
        private KeyboardFixer fixer;
        private string configPath;
        private string customWordsPath;
        private Action onApplied;

        private CheckBox chkEnabled;
        private CheckBox chkAutoCorrect;
        private CheckBox chkTripleTap;
        private TextBox txtMissing;
        private DataGridView gridMappings;
        private TextBox txtIgnored;
        private Label lblStatus;

        public ConfigForm(AppConfig config, KeyboardFixer fixer, string configPath, string customWordsPath, Action onApplied)
        {
            this.config = config;
            this.fixer = fixer;
            this.configPath = configPath;
            this.customWordsPath = customWordsPath;
            this.onApplied = onApplied;

            InitializeUI();
            RefreshFromConfig();
        }

        private void InitializeUI()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "TecladoFix - Configuración";
            Icon = TrayAppContext.CreateAppIcon(true);
            ClientSize = new Size(720, 560);
            MinimumSize = new Size(640, 480);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);
            BackColor = Color.FromArgb(248, 249, 250);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 1,
                RowCount = 4
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 1. General group
            var grpGeneral = new GroupBox
            {
                Text = "General",
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 8)
            };
            var generalLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                RowCount = 2
            };
            generalLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            generalLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            generalLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var chkFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                Margin = new Padding(0)
            };
            chkEnabled = new CheckBox { Text = "TecladoFix Activado", AutoSize = true, Margin = new Padding(0, 4, 24, 4) };
            chkAutoCorrect = new CheckBox { Text = "Autocompletar palabras", AutoSize = true, Margin = new Padding(0, 4, 24, 4) };
            chkTripleTap = new CheckBox { Text = "Triple pulsación (333→4...)", AutoSize = true, Margin = new Padding(0, 4, 8, 4) };
            chkFlow.Controls.AddRange(new Control[] { chkEnabled, chkAutoCorrect, chkTripleTap });

            var lblHint = new Label
            {
                Text = "Atajos: Retroceso deshace la última corrección | F8 cambia entre palabras candidatas",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(0, 4, 0, 0)
            };
            generalLayout.Controls.Add(chkFlow, 0, 0);
            generalLayout.Controls.Add(lblHint, 0, 1);
            grpGeneral.Controls.Add(generalLayout);

            // 2. Broken keys group
            var grpMissing = new GroupBox
            {
                Text = "Teclas no funcionales (para autocompletar)",
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 8, 10, 10),
                Margin = new Padding(0, 0, 0, 8)
            };
            var missingLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 1
            };
            missingLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            missingLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            missingLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lblMissing = new Label
            {
                Text = "Letras que faltan:",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 12, 0)
            };
            txtMissing = new TextBox
            {
                Dock = DockStyle.Fill,
                Anchor = AnchorStyles.Left | AnchorStyles.Right
            };
            missingLayout.Controls.Add(lblMissing, 0, 0);
            missingLayout.Controls.Add(txtMissing, 1, 0);
            grpMissing.Controls.Add(missingLayout);

            // 3. Center split (Triple tap + Ignored words)
            var centerSplit = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 8)
            };
            centerSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));
            centerSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));
            centerSplit.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var grpTriple = new GroupBox
            {
                Text = "Triple pulsación (3x → tecla)",
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 8, 10, 10),
                Margin = new Padding(0, 0, 6, 0)
            };
            var tripleLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2
            };
            tripleLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            tripleLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            tripleLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            gridMappings = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
                BorderStyle = BorderStyle.FixedSingle,
                BackgroundColor = Color.White,
                Margin = new Padding(0, 4, 0, 8)
            };
            gridMappings.Columns.Add("Trigger", "Tecla (3x)");
            gridMappings.Columns.Add("Result", "Resultado");

            var tripleBtnFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = new Padding(0)
            };
            var btnAddRow = new Button
            {
                Text = "+ Añadir",
                AutoSize = true,
                Padding = new Padding(8, 3, 8, 3),
                Margin = new Padding(0, 0, 8, 0)
            };
            btnAddRow.Click += (s, e) => gridMappings.Rows.Add("", "");

            var btnDelRow = new Button
            {
                Text = "Eliminar",
                AutoSize = true,
                Padding = new Padding(8, 3, 8, 3),
                Margin = new Padding(0)
            };
            btnDelRow.Click += (s, e) =>
            {
                if (gridMappings.SelectedRows.Count > 0)
                    gridMappings.Rows.RemoveAt(gridMappings.SelectedRows[0].Index);
            };
            tripleBtnFlow.Controls.AddRange(new Control[] { btnAddRow, btnDelRow });
            tripleLayout.Controls.Add(gridMappings, 0, 0);
            tripleLayout.Controls.Add(tripleBtnFlow, 0, 1);
            grpTriple.Controls.Add(tripleLayout);

            var grpIgnored = new GroupBox
            {
                Text = "Palabras ignoradas",
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 8, 10, 10),
                Margin = new Padding(6, 0, 0, 0)
            };
            var ignoredLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2
            };
            ignoredLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            ignoredLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            ignoredLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            txtIgnored = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Margin = new Padding(0, 4, 0, 8)
            };
            var lblIgnoredNote = new Label
            {
                Text = "Una por línea (además de ns, pq, xq, tb...)",
                AutoSize = true,
                ForeColor = Color.DimGray
            };
            ignoredLayout.Controls.Add(txtIgnored, 0, 0);
            ignoredLayout.Controls.Add(lblIgnoredNote, 0, 1);
            grpIgnored.Controls.Add(ignoredLayout);

            centerSplit.Controls.Add(grpTriple, 0, 0);
            centerSplit.Controls.Add(grpIgnored, 1, 0);

            // 4. Bottom bar
            var bottomBar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0)
            };
            bottomBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            bottomBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottomBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            lblStatus = new Label
            {
                Text = "Listo (" + fixer.WordCount + " palabras)",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = Color.FromArgb(60, 60, 60)
            };

            var bottomBtns = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0)
            };
            var btnSave = new Button
            {
                Text = "Guardar y Aplicar",
                AutoSize = true,
                Padding = new Padding(12, 5, 12, 5),
                BackColor = Color.FromArgb(0, 120, 215),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 8, 0)
            };
            btnSave.Click += (s, e) => SaveAndApply();

            var btnMinimize = new Button
            {
                Text = "Minimizar a bandeja",
                AutoSize = true,
                Padding = new Padding(12, 5, 12, 5),
                Margin = new Padding(0)
            };
            btnMinimize.Click += (s, e) => Hide();

            bottomBtns.Controls.AddRange(new Control[] { btnSave, btnMinimize });
            bottomBar.Controls.Add(lblStatus, 0, 0);
            bottomBar.Controls.Add(bottomBtns, 1, 0);

            root.Controls.Add(grpGeneral, 0, 0);
            root.Controls.Add(grpMissing, 0, 1);
            root.Controls.Add(centerSplit, 0, 2);
            root.Controls.Add(bottomBar, 0, 3);

            Controls.Add(root);

            FormClosing += (s, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                }
            };

            ResumeLayout(false);
            PerformLayout();
        }

        public void RefreshFromConfig()
        {
            chkEnabled.Checked = config.Enabled;
            chkAutoCorrect.Checked = config.AutoCorrectEnabled;
            chkTripleTap.Checked = config.TripleTapEnabled;
            txtMissing.Text = config.MissingLetters;

            gridMappings.Rows.Clear();
            foreach (var kv in config.TripleMappings)
                gridMappings.Rows.Add(kv.Key.ToString(), kv.Value.ToString());
            if (gridMappings.Rows.Count > 0)
            {
                gridMappings.ClearSelection();
                gridMappings.FirstDisplayedScrollingRowIndex = 0;
            }

            if (File.Exists(customWordsPath))
                txtIgnored.Text = File.ReadAllText(customWordsPath, Encoding.UTF8);
        }

        private void SaveAndApply()
        {
            config.Enabled = chkEnabled.Checked;
            config.AutoCorrectEnabled = chkAutoCorrect.Checked;
            config.TripleTapEnabled = chkTripleTap.Checked;

            // Parse broken letters
            var sbMissing = new StringBuilder();
            foreach (char c in txtMissing.Text.ToLowerInvariant())
            {
                if (char.IsLetter(c) && sbMissing.ToString().IndexOf(c) < 0)
                    sbMissing.Append(c);
            }
            config.MissingLetters = sbMissing.ToString();
            txtMissing.Text = config.MissingLetters;

            // Parse mappings
            var newMappings = new List<KeyValuePair<char, char>>();
            foreach (DataGridViewRow row in gridMappings.Rows)
            {
                string t = (row.Cells[0].Value ?? "").ToString().Trim();
                string r = (row.Cells[1].Value ?? "").ToString().Trim();
                if (t.Length == 1 && r.Length == 1)
                {
                    newMappings.Add(new KeyValuePair<char, char>(t[0], r[0]));
                }
            }
            config.TripleMappings = newMappings;

            // Save custom ignored words
            try
            {
                File.WriteAllText(customWordsPath, txtIgnored.Text, Encoding.UTF8);
            }
            catch { }

            config.Save(configPath);
            fixer.ApplyConfig(config, true);
            if (onApplied != null) onApplied();
            SetStatus("Configuración guardada y aplicada (" + fixer.WordCount + " palabras).");
        }

        public void SetStatus(string text)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(SetStatus), text);
                return;
            }
            lblStatus.Text = text;
        }
    }

    class KeyboardFixer
    {
        public bool Enabled { get; set; }
        public bool TripleTapEnabled { get; set; }
        public bool AutoCorrectEnabled { get; set; }
        public int WordCount { get { return validWords.Count; } }

        public event Action<string> OnStatusChanged;

        private static readonly IntPtr MAGIC_EXTRA_INFO = new IntPtr(0x54454346);
        private readonly HashSet<char> missingLetters = new HashSet<char>();
        private readonly Dictionary<char, char> tripleTapMap = new Dictionary<char, char>();

        private readonly HashSet<string> validWords = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> validWordsNoAccent = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> protectedWords = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> baseFreq = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> baseFreqNoAccent = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> userFreq = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> skeletonMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> normSkeletonMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        private string dictPath;
        private string userFreqPath;
        private int unsavedLearnCount = 0;

        private static readonly string[] BuiltInContractions = new[]
        {
            "ns", "pq", "xq", "tb", "tmb", "bn", "ntp", "ntc", "vdd", "vrdd", "nd",
            "tp", "tpc", "vl", "grax", "grc", "mb", "cm", "cn", "pf", "pls", "plis",
            "tqm", "tkm", "tk", "cdo", "cnd", "dnd", "aunq", "kiero", "kieres",
            "nuse", "nsq", "dms", "msj", "toy", "sta", "ola", "hla", "pa", "xd", "xdd",
            "ok", "oki", "okis", "sip", "nop", "sep", "noup", "gg", "wp", "gl", "hf",
            "omg", "wtf", "idk", "lol", "brb", "afk", "dm", "md", "ig", "fb", "yt",
            "wsp", "wap", "rt", "fav", "uds", "hrs", "min", "seg", "sr", "sra", "srta",
            "dr", "dra", "etc", "bd", "bt", "gn", "gm", "sg", "avn", "bss", "bs"
        };

        private char lastTripleChar = '\0';
        private int tripleCount = 0;
        private IntPtr lastForegroundWindow = IntPtr.Zero;
        private DateTime lastHookEventTime = DateTime.UtcNow;

        private readonly StringBuilder wordBuffer = new StringBuilder();

        private struct TripleUndo
        {
            public string TriggerText;
            public char ReplacedChar;
        }

        private struct AutoUndo
        {
            public string OriginalWord;
            public string CorrectedWord;
            public List<string> Candidates;
            public int CandidateIndex;
            public char BoundaryChar;
            public uint BoundaryVk;
        }

        private TripleUndo? pendingTripleUndo = null;
        private AutoUndo? pendingAutoUndo = null;

        private IntPtr hookId = IntPtr.Zero;
        private LowLevelKeyboardProc hookProc;

        public KeyboardFixer(string dictPath, AppConfig config)
        {
            this.dictPath = dictPath;
            hookProc = HookCallback;
            ApplyConfig(config, true);
        }

        public void ApplyConfig(AppConfig config, bool reloadDictionary)
        {
            Enabled = config.Enabled;
            TripleTapEnabled = config.TripleTapEnabled;
            AutoCorrectEnabled = config.AutoCorrectEnabled;

            missingLetters.Clear();
            foreach (char c in config.MissingLetters.ToLowerInvariant())
            {
                if (char.IsLetter(c)) missingLetters.Add(c);
            }

            tripleTapMap.Clear();
            foreach (var kv in config.TripleMappings)
            {
                tripleTapMap[kv.Key] = kv.Value;
                if (char.IsLetter(kv.Key) && char.IsLetter(kv.Value))
                {
                    tripleTapMap[char.ToUpperInvariant(kv.Key)] = char.ToUpperInvariant(kv.Value);
                }
            }

            if (reloadDictionary)
            {
                LoadDictionary();
            }
            ResetAllState();
        }

        private void LoadDictionary()
        {
            validWords.Clear();
            validWordsNoAccent.Clear();
            protectedWords.Clear();
            baseFreq.Clear();
            baseFreqNoAccent.Clear();
            skeletonMap.Clear();
            normSkeletonMap.Clear();

            string baseDir = Path.GetDirectoryName(dictPath) ?? "";
            userFreqPath = Path.Combine(baseDir, "user_freq.txt");

            foreach (string c in BuiltInContractions)
            {
                validWords.Add(c);
                validWordsNoAccent.Add(c);
                protectedWords.Add(c);
            }

            string customPath = Path.Combine(baseDir, "palabras_ignorar.txt");
            if (File.Exists(customPath))
            {
                foreach (string line in File.ReadLines(customPath, Encoding.UTF8))
                {
                    string w = line.Trim().ToLowerInvariant();
                    if (w.Length > 0)
                    {
                        string noAcc = RemoveAccents(w);
                        validWords.Add(w);
                        validWordsNoAccent.Add(noAcc);
                        protectedWords.Add(noAcc);
                    }
                }
            }

            if (File.Exists(dictPath))
            {
                foreach (string rawLine in File.ReadLines(dictPath, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(rawLine)) continue;
                    int spaceIdx = rawLine.IndexOf(' ');
                    string word = (spaceIdx > 0 ? rawLine.Substring(0, spaceIdx) : rawLine).Trim().ToLowerInvariant();
                    if (word.Length == 0) continue;

                    long freq = 1;
                    if (spaceIdx > 0)
                    {
                        long parsed;
                        if (long.TryParse(rawLine.Substring(spaceIdx + 1).Trim(), out parsed))
                            freq = parsed;
                    }

                    RegisterWord(word, freq);
                }
            }

            if (File.Exists(userFreqPath))
            {
                foreach (string rawLine in File.ReadLines(userFreqPath, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(rawLine)) continue;
                    int spaceIdx = rawLine.LastIndexOf(' ');
                    if (spaceIdx <= 0) continue;
                    string word = rawLine.Substring(0, spaceIdx).Trim().ToLowerInvariant();
                    int count;
                    if (word.Length > 0 && int.TryParse(rawLine.Substring(spaceIdx + 1).Trim(), out count))
                    {
                        userFreq[word] = count;
                        if (!validWords.Contains(word))
                            RegisterWord(word, 100);
                    }
                }
            }
        }

        private void RegisterWord(string word, long freq)
        {
            if (!baseFreq.ContainsKey(word))
                baseFreq[word] = freq;

            string noAcc = RemoveAccents(word);
            long existingNoAcc;
            if (!baseFreqNoAccent.TryGetValue(noAcc, out existingNoAcc) || freq > existingNoAcc)
                baseFreqNoAccent[noAcc] = freq;

            bool isNew = validWords.Add(word);
            validWordsNoAccent.Add(noAcc);
            if (!isNew) return;

            string skel = MakeSkeleton(word);
            if (skel.Length >= 1)
            {
                List<string> list;
                if (!skeletonMap.TryGetValue(skel, out list))
                {
                    list = new List<string>();
                    skeletonMap[skel] = list;
                }
                list.Add(word);
            }

            string normSkel = RemoveAccents(skel);
            if (normSkel.Length >= 1)
            {
                List<string> normList;
                if (!normSkeletonMap.TryGetValue(normSkel, out normList))
                {
                    normList = new List<string>();
                    normSkeletonMap[normSkel] = normList;
                }
                normList.Add(word);
            }
        }

        public void FlushUserDataIfNeeded()
        {
            if (unsavedLearnCount >= 5)
                SaveUserData();
        }

        public void SaveUserData()
        {
            if (string.IsNullOrEmpty(userFreqPath) || userFreq.Count == 0) return;
            try
            {
                var lines = new List<string>(userFreq.Count);
                foreach (var kv in userFreq)
                    lines.Add(kv.Key + " " + kv.Value);
                File.WriteAllLines(userFreqPath, lines, Encoding.UTF8);
                unsavedLearnCount = 0;
            }
            catch { }
        }

        private void LearnWord(string word)
        {
            if (string.IsNullOrEmpty(word) || word.Length < 2) return;
            string lower = word.ToLowerInvariant();

            int current;
            userFreq.TryGetValue(lower, out current);
            userFreq[lower] = current + 1;

            if (!validWords.Contains(lower))
                RegisterWord(lower, 100);

            unsavedLearnCount++;
        }

        private void PenalizeWord(string word)
        {
            if (string.IsNullOrEmpty(word)) return;
            string lower = word.ToLowerInvariant();
            int current;
            userFreq.TryGetValue(lower, out current);
            userFreq[lower] = Math.Max(-5, current - 1);
            unsavedLearnCount++;
        }

        private void BoostWord(string word, int delta)
        {
            if (string.IsNullOrEmpty(word) || word.Length < 2) return;
            string lower = word.ToLowerInvariant();
            int current;
            userFreq.TryGetValue(lower, out current);
            userFreq[lower] = current + delta;
            unsavedLearnCount++;
        }

        private string MakeSkeleton(string word)
        {
            var sb = new StringBuilder(word.Length);
            foreach (char c in word)
            {
                if (!missingLetters.Contains(c))
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private static string RemoveAccents(string text)
        {
            string normalized = text.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(normalized.Length);
            foreach (char c in normalized)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                    sb.Append(c);
            }
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }

        public void InstallHook()
        {
            if (hookId != IntPtr.Zero) return;
            using (Process curProcess = Process.GetCurrentProcess())
            using (ProcessModule curModule = curProcess.MainModule)
            {
                hookId = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, GetModuleHandle(curModule.ModuleName), 0);
            }
        }

        public void UninstallHook()
        {
            if (hookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(hookId);
                hookId = IntPtr.Zero;
            }
        }

        public void EnsureHookAlive()
        {
            // Re-install hook periodically if idle for > 30s so Windows never drops it
            if (hookId == IntPtr.Zero || (DateTime.UtcNow - lastHookEventTime).TotalSeconds > 30)
            {
                UninstallHook();
                InstallHook();
                lastHookEventTime = DateTime.UtcNow;
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            lastHookEventTime = DateTime.UtcNow;

            if (nCode >= 0 && Enabled && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
            {
                var hookStruct = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));

                if ((hookStruct.flags & LLKHF_INJECTED) != 0 || hookStruct.dwExtraInfo == MAGIC_EXTRA_INFO)
                    return CallNextHookEx(hookId, nCode, wParam, lParam);

                uint vk = hookStruct.vkCode;
                if (IsModifierKey(vk))
                    return CallNextHookEx(hookId, nCode, wParam, lParam);

                IntPtr fgWin = GetForegroundWindow();
                if (fgWin != lastForegroundWindow)
                {
                    lastForegroundWindow = fgWin;
                    ResetAllState();
                }

                bool ctrl = (GetKeyState(VK_CONTROL) & 0x8000) != 0;
                bool alt = (GetKeyState(VK_MENU) & 0x8000) != 0;
                bool win = (GetKeyState(VK_LWIN) & 0x8000) != 0 || (GetKeyState(VK_RWIN) & 0x8000) != 0;

                if (ctrl || alt || win)
                {
                    ResetAllState();
                    return CallNextHookEx(hookId, nCode, wParam, lParam);
                }

                if (vk == VK_BACK)
                {
                    if (pendingTripleUndo.HasValue)
                    {
                        var undo = pendingTripleUndo.Value;
                        pendingTripleUndo = null;
                        pendingAutoUndo = null;
                        lastTripleChar = '\0';
                        tripleCount = 0;

                        if (wordBuffer.Length > 0 && wordBuffer[wordBuffer.Length - 1] == undo.ReplacedChar)
                            wordBuffer.Length--;
                        if (char.IsLetter(undo.TriggerText[0]))
                            wordBuffer.Append(undo.TriggerText);

                        SendBackspacesAndText(1, undo.TriggerText);
                        NotifyStatus("Deshecho: " + undo.ReplacedChar + " → " + undo.TriggerText);
                        return (IntPtr)1;
                    }

                    if (pendingAutoUndo.HasValue)
                    {
                        var undo = pendingAutoUndo.Value;
                        pendingAutoUndo = null;

                        PenalizeWord(undo.CorrectedWord);
                        string origLower = undo.OriginalWord.ToLowerInvariant();
                        if (validWords.Contains(origLower) || validWordsNoAccent.Contains(RemoveAccents(origLower)))
                        {
                            BoostWord(origLower, 2);
                        }
                        int deleteCount = undo.CorrectedWord.Length + 1;
                        SendBackspacesAndTextAndBoundary(deleteCount, undo.OriginalWord, undo.BoundaryChar, undo.BoundaryVk);
                        NotifyStatus("Deshecho: " + undo.CorrectedWord + " → " + undo.OriginalWord);
                        return (IntPtr)1;
                    }

                    lastTripleChar = '\0';
                    tripleCount = 0;
                    if (wordBuffer.Length > 0)
                        wordBuffer.Length--;
                    return CallNextHookEx(hookId, nCode, wParam, lParam);
                }

                if (vk == VK_F8 && pendingAutoUndo.HasValue)
                {
                    var undo = pendingAutoUndo.Value;
                    if (undo.Candidates != null && undo.Candidates.Count > 1)
                    {
                        PenalizeWord(undo.CorrectedWord);
                        int nextIdx = (undo.CandidateIndex + 1) % undo.Candidates.Count;
                        string nextFormatted = ApplyCasing(undo.OriginalWord, undo.Candidates[nextIdx]);
                        int deleteCount = undo.CorrectedWord.Length + 1;

                        undo.CorrectedWord = nextFormatted;
                        undo.CandidateIndex = nextIdx;
                        pendingAutoUndo = undo;

                        SendBackspacesAndTextAndBoundary(deleteCount, nextFormatted, undo.BoundaryChar, undo.BoundaryVk);
                        NotifyStatus("Opción " + (nextIdx + 1) + "/" + undo.Candidates.Count + ": " + nextFormatted);
                    }
                    return (IntPtr)1;
                }

                if (pendingAutoUndo.HasValue)
                {
                    LearnWord(pendingAutoUndo.Value.CorrectedWord);
                }

                pendingTripleUndo = null;
                pendingAutoUndo = null;

                if (IsNavigationKey(vk))
                {
                    ResetAllState();
                    return CallNextHookEx(hookId, nCode, wParam, lParam);
                }

                char ch = GetCharFromVk(vk, fgWin);

                char replacement;
                if (TripleTapEnabled && ch != '\0' && tripleTapMap.TryGetValue(ch, out replacement))
                {
                    if (ch == lastTripleChar)
                        tripleCount++;
                    else
                    {
                        lastTripleChar = ch;
                        tripleCount = 1;
                    }

                    if (tripleCount == 3)
                    {
                        string trigger = new string(ch, 3);
                        lastTripleChar = '\0';
                        tripleCount = 0;

                        if (wordBuffer.Length >= 2) wordBuffer.Length -= 2;
                        else wordBuffer.Clear();

                        if (char.IsLetter(replacement))
                            wordBuffer.Append(replacement);
                        else
                            wordBuffer.Clear();

                        pendingTripleUndo = new TripleUndo
                        {
                            TriggerText = trigger,
                            ReplacedChar = replacement
                        };

                        SendBackspacesAndText(2, replacement.ToString());
                        NotifyStatus("Triple: " + trigger + " → " + replacement);
                        return (IntPtr)1;
                    }
                }
                else
                {
                    lastTripleChar = '\0';
                    tripleCount = 0;
                }

                if (ch != '\0' && char.IsLetter(ch))
                {
                    wordBuffer.Append(ch);
                    return CallNextHookEx(hookId, nCode, wParam, lParam);
                }

                if (IsWordBoundary(vk, ch))
                {
                    if (AutoCorrectEnabled && wordBuffer.Length >= 2)
                    {
                        string original = wordBuffer.ToString();
                        wordBuffer.Clear();

                        string lower = original.ToLowerInvariant();
                        string lowerNoAccent = RemoveAccents(lower);
                        if (!protectedWords.Contains(lowerNoAccent) && !IsLaugh(lowerNoAccent))
                        {
                            bool isValid = validWords.Contains(lower) || validWordsNoAccent.Contains(lowerNoAccent);
                            List<string> candidates = FindCandidates(lower);

                            if (isValid)
                            {
                                // Never "correct" an unaccented valid word just to add an accent (e.g. cabia -> cabía)
                                candidates.RemoveAll(c => RemoveAccents(c) == lowerNoAccent);
                            }

                            bool shouldReplace = false;
                            if (candidates.Count > 0 && candidates[0] != lower)
                            {
                                if (!isValid)
                                {
                                    shouldReplace = true;
                                }
                                else
                                {
                                    long typedScore = GetTypedWordScore(lower, lowerNoAccent);
                                    long bestCandScore = GetWordScore(candidates[0]);
                                    if (typedScore < 50000L && bestCandScore >= typedScore * 10L)
                                    {
                                        shouldReplace = true;
                                    }
                                }
                            }

                            if (shouldReplace)
                            {
                                string formatted = ApplyCasing(original, candidates[0]);
                                pendingAutoUndo = new AutoUndo
                                {
                                    OriginalWord = original,
                                    CorrectedWord = formatted,
                                    Candidates = candidates,
                                    CandidateIndex = 0,
                                    BoundaryChar = ch,
                                    BoundaryVk = vk
                                };

                                SendBackspacesAndTextAndBoundary(original.Length, formatted, ch, vk);
                                NotifyStatus("Corregido: " + original + " → " + formatted);
                                return (IntPtr)1;
                            }
                            else if (isValid && (ContainsMissingLetter(lower) || GetTypedWordScore(lower, lowerNoAccent) >= 50000L))
                            {
                                LearnWord(lower);
                            }
                        }
                    }
                    else
                    {
                        wordBuffer.Clear();
                    }

                    return CallNextHookEx(hookId, nCode, wParam, lParam);
                }

                wordBuffer.Clear();
            }

            return CallNextHookEx(hookId, nCode, wParam, lParam);
        }

        private List<string> FindCandidates(string lowerWord)
        {
            var results = new List<string>();
            string skel = MakeSkeleton(lowerWord);
            if (skel.Length == 0) return results;

            string normTyped = RemoveAccents(lowerWord);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            List<string> rawList;
            if (skeletonMap.TryGetValue(skel, out rawList))
            {
                foreach (string w in rawList)
                {
                    if (IsSubsequence(normTyped, RemoveAccents(w)) && seen.Add(w))
                        results.Add(w);
                }
            }

            string normSkel = RemoveAccents(skel);
            List<string> normList;
            if (normSkeletonMap.TryGetValue(normSkel, out normList))
            {
                foreach (string w in normList)
                {
                    if (IsSubsequence(normTyped, RemoveAccents(w)) && seen.Add(w))
                        results.Add(w);
                }
            }

            results.Sort((a, b) => GetWordScore(b).CompareTo(GetWordScore(a)));
            return results;
        }

        private long GetWordScore(string word)
        {
            long baseScore = 0;
            baseFreq.TryGetValue(word, out baseScore);
            int uFreq = 0;
            userFreq.TryGetValue(word, out uFreq);
            return baseScore + (uFreq * 25000L);
        }

        private long GetTypedWordScore(string lower, string lowerNoAccent)
        {
            long baseScore = 0;
            if (!baseFreq.TryGetValue(lower, out baseScore))
                baseFreqNoAccent.TryGetValue(lowerNoAccent, out baseScore);
            int uFreq = 0;
            userFreq.TryGetValue(lower, out uFreq);
            return baseScore + (uFreq * 25000L);
        }

        private static bool IsSubsequence(string shorter, string longer)
        {
            if (shorter.Length > longer.Length) return false;
            int i = 0;
            for (int j = 0; j < longer.Length && i < shorter.Length; j++)
            {
                if (shorter[i] == longer[j])
                    i++;
            }
            return i == shorter.Length;
        }

        private bool ContainsMissingLetter(string word)
        {
            foreach (char c in word)
            {
                if (missingLetters.Contains(c)) return true;
            }
            return false;
        }

        private static bool IsLaugh(string lowerNoAccent)
        {
            if (lowerNoAccent.Length < 4 || lowerNoAccent[0] != 'j') return false;
            foreach (char c in lowerNoAccent)
            {
                if (c != 'j' && c != 'a' && c != 'e' && c != 'i' && c != 'o')
                    return false;
            }
            return true;
        }

        private void NotifyStatus(string text)
        {
            var handler = OnStatusChanged;
            if (handler != null) handler(text);
        }

        private static string ApplyCasing(string original, string replacement)
        {
            if (original.Length > 1 && original == original.ToUpperInvariant())
                return replacement.ToUpperInvariant();

            if (char.IsUpper(original[0]))
                return char.ToUpperInvariant(replacement[0]) + replacement.Substring(1);

            return replacement;
        }

        private void ResetAllState()
        {
            lastTripleChar = '\0';
            tripleCount = 0;
            wordBuffer.Clear();
            pendingTripleUndo = null;
            pendingAutoUndo = null;
        }

        private static bool IsModifierKey(uint vk)
        {
            return vk == VK_SHIFT || vk == VK_LSHIFT || vk == VK_RSHIFT ||
                   vk == VK_CONTROL || vk == VK_LCONTROL || vk == VK_RCONTROL ||
                   vk == VK_MENU || vk == VK_LMENU || vk == VK_RMENU ||
                   vk == VK_LWIN || vk == VK_RWIN || vk == VK_CAPITAL;
        }

        private static bool IsNavigationKey(uint vk)
        {
            return vk == VK_LEFT || vk == VK_RIGHT || vk == VK_UP || vk == VK_DOWN ||
                   vk == VK_HOME || vk == VK_END || vk == VK_PRIOR || vk == VK_NEXT ||
                   vk == VK_DELETE || vk == VK_ESCAPE || vk == VK_INSERT;
        }

        private static bool IsWordBoundary(uint vk, char ch)
        {
            if (vk == VK_SPACE || vk == VK_RETURN || vk == VK_TAB)
                return true;

            if (ch != '\0' && (ch == '.' || ch == ',' || ch == ';' || ch == ':' || ch == '?' || ch == '!' || ch == ')' || ch == '"' || ch == '-'))
                return true;

            return false;
        }

        private static char GetCharFromVk(uint vk, IntPtr fgWin)
        {
            bool shift = (GetKeyState(VK_SHIFT) & 0x8000) != 0;
            bool caps = (GetKeyState(VK_CAPITAL) & 0x0001) != 0;

            if (vk >= 0x41 && vk <= 0x5A)
            {
                bool upper = shift ^ caps;
                char baseChar = (char)('a' + (vk - 0x41));
                return upper ? char.ToUpperInvariant(baseChar) : baseChar;
            }

            if (vk >= 0x30 && vk <= 0x39)
            {
                if (!shift) return (char)('0' + (vk - 0x30));
                return '\0';
            }

            uint threadId = GetWindowThreadProcessId(fgWin, IntPtr.Zero);
            IntPtr hkl = GetKeyboardLayout(threadId);
            uint mapped = MapVirtualKeyEx(vk, 2, hkl);

            if ((mapped & 0x80000000) != 0 || mapped == 0)
                return '\0';

            char c = (char)(mapped & 0xFFFF);
            if (char.IsLetter(c))
            {
                bool upper = shift ^ caps;
                return upper ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c);
            }

            if (!shift && (c == '.' || c == ',' || c == '-'))
                return c;

            return '\0';
        }

        private static void SendBackspacesAndText(int backspaces, string text)
        {
            var inputs = new List<INPUT>();
            AddBackspaces(inputs, backspaces);
            AddUnicodeString(inputs, text);
            SendInputList(inputs);
        }

        private static void SendBackspacesAndTextAndBoundary(int backspaces, string text, char boundaryChar, uint boundaryVk)
        {
            var inputs = new List<INPUT>();
            AddBackspaces(inputs, backspaces);
            AddUnicodeString(inputs, text);

            if (boundaryVk == VK_RETURN || boundaryVk == VK_TAB || boundaryVk == VK_SPACE)
                AddVkPress(inputs, (ushort)boundaryVk);
            else if (boundaryChar != '\0')
                AddUnicodeString(inputs, boundaryChar.ToString());
            else
                AddVkPress(inputs, (ushort)boundaryVk);

            SendInputList(inputs);
        }

        private static void AddBackspaces(List<INPUT> inputs, int count)
        {
            for (int i = 0; i < count; i++)
                AddVkPress(inputs, (ushort)VK_BACK);
        }

        private static void AddVkPress(List<INPUT> inputs, ushort vk)
        {
            inputs.Add(new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = 0, dwExtraInfo = MAGIC_EXTRA_INFO } }
            });
            inputs.Add(new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = KEYEVENTF_KEYUP, dwExtraInfo = MAGIC_EXTRA_INFO } }
            });
        }

        private static void AddUnicodeString(List<INPUT> inputs, string text)
        {
            foreach (char c in text)
            {
                inputs.Add(new INPUT
                {
                    type = INPUT_KEYBOARD,
                    U = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = KEYEVENTF_UNICODE, dwExtraInfo = MAGIC_EXTRA_INFO } }
                });
                inputs.Add(new INPUT
                {
                    type = INPUT_KEYBOARD,
                    U = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP, dwExtraInfo = MAGIC_EXTRA_INFO } }
                });
            }
        }

        private static void SendInputList(List<INPUT> inputs)
        {
            if (inputs.Count == 0) return;
            INPUT[] arr = inputs.ToArray();
            SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(INPUT)));
        }

        #region Win32 Interop
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const uint LLKHF_INJECTED = 0x10;

        private const int INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;

        private const uint VK_BACK = 0x08;
        private const uint VK_TAB = 0x09;
        private const uint VK_RETURN = 0x0D;
        private const uint VK_SHIFT = 0x10;
        private const uint VK_CONTROL = 0x11;
        private const uint VK_MENU = 0x12;
        private const uint VK_CAPITAL = 0x14;
        private const uint VK_ESCAPE = 0x1B;
        private const uint VK_SPACE = 0x20;
        private const uint VK_PRIOR = 0x21;
        private const uint VK_NEXT = 0x22;
        private const uint VK_END = 0x23;
        private const uint VK_HOME = 0x24;
        private const uint VK_LEFT = 0x25;
        private const uint VK_UP = 0x26;
        private const uint VK_RIGHT = 0x27;
        private const uint VK_DOWN = 0x28;
        private const uint VK_INSERT = 0x2D;
        private const uint VK_DELETE = 0x2E;
        private const uint VK_LWIN = 0x5B;
        private const uint VK_RWIN = 0x5C;
        private const uint VK_F8 = 0x77;
        private const uint VK_LSHIFT = 0xA0;
        private const uint VK_RSHIFT = 0xA1;
        private const uint VK_LCONTROL = 0xA2;
        private const uint VK_RCONTROL = 0xA3;
        private const uint VK_LMENU = 0xA4;
        private const uint VK_RMENU = 0xA5;

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public int type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx, dy;
            public uint mouseData, dwFlags, time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL, wParamH;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(uint nVirtKey);

        [DllImport("user32.dll")]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr ProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKeyEx(uint uCode, uint uMapType, IntPtr dwhkl);
        #endregion
    }
}
