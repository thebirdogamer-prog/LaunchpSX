using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Psx
{
    internal static class WinVer
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Info
        {
            public uint Size;
            public uint Major;
            public uint Minor;
            public uint Build;
            public uint Platform;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string ServicePack;
            public ushort SpMajor;
            public ushort SpMinor;
            public ushort Suite;
            public byte Type;
            public byte Reserved;
        }

        [DllImport("ntdll.dll")]
        private static extern int RtlGetVersion(ref Info ver);

        internal static Version Read()
        {
            try
            {
                var info = new Info();
                info.Size = (uint)Marshal.SizeOf(typeof(Info));
                if (RtlGetVersion(ref info) == 0)
                    return new Version((int)info.Major, (int)info.Minor, (int)info.Build, 0);
            }
            catch
            {
            }

            return Environment.OSVersion.Version;
        }

        internal static string BaseDir()
        {
            Version ver = Read();
            if (ver.Major >= 6)
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (!string.IsNullOrEmpty(appData) && Directory.Exists(appData))
                    return Path.Combine(appData, "Temp");
            }

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home) && Directory.Exists(home))
                return home;

            string envHome = Environment.GetEnvironmentVariable("USERPROFILE");
            if (!string.IsNullOrEmpty(envHome))
                return envHome;

            return Path.GetTempPath();
        }
    }

    internal static class Program
    {
        internal static string Home { get; private set; }

        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Home = Zip.Unpack("main.zip", Path.Combine(WinVer.BaseDir(), "psx"));
            Application.Run(new MainForm(Home));
        }

        private static class Zip
        {
            internal static string Unpack(string resourceSuffix, string dir)
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string res = null;
                foreach (string name in asm.GetManifestResourceNames())
                {
                    if (name.EndsWith(resourceSuffix, StringComparison.OrdinalIgnoreCase))
                    {
                        res = name;
                        break;
                    }
                }

                if (res == null)
                {
                    Directory.CreateDirectory(dir);
                    return dir;
                }

                string done = Path.Combine(dir, ".done");
                if (File.Exists(done))
                    return dir;

                Directory.CreateDirectory(dir);
                string zipFile = Path.Combine(Path.GetDirectoryName(dir), "psx.zip");

                using (Stream src = asm.GetManifestResourceStream(res))
                using (var dst = new FileStream(zipFile, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    src.CopyTo(dst);
                }

                try
                {
                    ShellCopy(zipFile, dir);
                    File.WriteAllText(done, "1");
                }
                finally
                {
                    if (File.Exists(zipFile))
                        File.Delete(zipFile);
                }

                return dir;
            }

            private static void ShellCopy(string zipFile, string dir)
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application");
                object shell = Activator.CreateInstance(shellType);
                try
                {
                    object src = shellType.InvokeMember("NameSpace", BindingFlags.InvokeMethod, null, shell, new object[] { zipFile });
                    object dst = shellType.InvokeMember("NameSpace", BindingFlags.InvokeMethod, null, shell, new object[] { dir });
                    object items = src.GetType().InvokeMember("Items", BindingFlags.InvokeMethod, null, src, null);
                    dst.GetType().InvokeMember("CopyHere", BindingFlags.InvokeMethod, null, dst, new object[] { items, 4 | 16 | 512 | 1024 });
                }
                finally
                {
                    if (shell != null && Marshal.IsComObject(shell))
                        Marshal.FinalReleaseComObject(shell);
                }
            }
        }
    }

    public sealed class MainForm : Form
    {
        private sealed class Iso
        {
            public string Name { get; private set; }
            public string Path { get; private set; }

            public Iso(string name, string path)
            {
                Name = name;
                Path = path;
            }

            public override string ToString() { return Name; }
        }

        private sealed class Exe
        {
            public string Name { get; private set; }
            public string Path { get; private set; }

            public Exe(string name, string path)
            {
                Name = name;
                Path = path;
            }

            public override string ToString() { return Name; }
        }

        private static readonly Color Black = Color.Black;
        private static readonly Color Gray = Color.FromArgb(40, 40, 40);
        private static readonly Color DarkGray = Color.FromArgb(34, 34, 34);
        private static readonly Color LineGray = Color.FromArgb(65, 65, 65);
        private static readonly Color Blue = Color.FromArgb(0, 102, 255);

        private readonly string _home;
        private Process _proc;

        private readonly Label _title = MakeLabel("psx", new Point(12, 8), 16f);
        private readonly Label _isosLabel = MakeLabel("Game:", new Point(28, 72), 13f);
        private readonly Label _binsLabel = MakeLabel("Executable:", new Point(28, 565), 13f);
        private readonly Label _padLabel = MakeLabel("Pad mode", new Point(355, 765), 11.5f);
        private readonly Label _ps1CpuLabel = MakeLabel("r3000 CPU mode", new Point(355, 852), 11.5f);
        private readonly Label _ps2CpuLabel = MakeLabel("r5900 CPU mode", new Point(545, 852), 11.5f);

        private readonly ListBox _isos = MakeList(12f, 28);
        private readonly ListBox _bins = MakeList(11.5f, 26);
        private readonly Panel _bar = new Panel { BackColor = Color.White };

        private readonly Button _addDir = new Button
        {
            Text = "+",
            Size = new Size(34, 34),
            BackColor = Gray,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 13f, FontStyle.Bold)
        };

        private readonly Button _go = new Button
        {
            Text = "Launch",
            Size = new Size(148, 44),
            BackColor = Blue,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold)
        };

        private readonly CheckBox _ps2 = MakeCheck("PS2 mode");
        private readonly CheckBox _full = MakeCheck("Fullscreen");
        private readonly CheckBox _noSkip = MakeCheck("Disable frame skipping");
        private readonly CheckBox _d3d = MakeCheck("Use D3D driver");

        private readonly CheckBox _log = MakeCheck("Enable log");
        private readonly CheckBox _brkBoot = MakeCheck("Break before boot");
        private readonly CheckBox _status = MakeCheck("Start with status");
        private readonly CheckBox _resched = MakeCheck("Enable event rescheduling");

        private readonly CheckBox _noPause = MakeCheck("Disable pause");
        private readonly CheckBox _noPad0 = MakeCheck("No pad in port 0");
        private readonly CheckBox _syncCd = MakeCheck("Disable async CD access");
        private readonly CheckBox _hz60 = MakeCheck("Use 60hz");

        private readonly CheckBox _refRast = MakeCheck("Use D3D reference rasterizer");
        private readonly CheckBox _brkVu1 = MakeCheck("Break VU1 at mscal/mscnt");
        private readonly CheckBox _scsi = MakeCheck("Show SCSI drive letter mappings");

        private readonly CheckBox _brkPs2 = MakeCheck("Break r5900 before boot");
        private readonly CheckBox _win = MakeCheck("Windowed");

        private readonly ComboBox _pad = MakeCombo(new[]
        {
            "",
            "0 - SCPH-1010: Normal pad",
            "1 - SCPH-1150: Analog+rumble",
            "2 - SCPH-1200: Dualshock",
            "3 - SCPH-0034: GunCon"
        });

        private readonly ComboBox _ps1Cpu = MakeCombo(new[] { "", "Interpreter (i)", "Recompiler (r)" });
        private readonly ComboBox _ps2Cpu = MakeCombo(new[] { "", "Interpreter (i)", "Recompiler (r)" });

        private readonly HashSet<string> _dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public MainForm() : this(Program.Home)
        {
        }

        public MainForm(string home)
        {
            _home = string.IsNullOrEmpty(home) ? Path.Combine(WinVer.BaseDir(), "psx") : home;

            Text = "Launch pSX";
            ClientSize = new Size(1240, 980);
            MinimumSize = new Size(980, 800);
            BackColor = Black;
            ForeColor = Color.White;
            StartPosition = FormStartPosition.CenterScreen;
            Icon = ReadIcon();

            _addDir.FlatAppearance.BorderColor = LineGray;
            _go.FlatAppearance.BorderSize = 0;

            Controls.AddRange(new Control[]
            {
                _title,
                _isosLabel, _addDir, _isos,
                _binsLabel, _bins,
                _ps2, _full, _noSkip, _d3d,
                _log, _brkBoot, _status, _resched,
                _noPause, _noPad0, _syncCd, _hz60,
                _refRast, _brkVu1, _scsi,
                _brkPs2, _win,
                _bar,
                _padLabel, _pad,
                _ps1CpuLabel, _ps1Cpu,
                _ps2CpuLabel, _ps2Cpu,
                _go
            });

            LayoutUi();
            ScanBins();
            ScanIsos();

            _addDir.Click += delegate { PickDir(); };
            _go.Click += delegate { Run(); };
            _win.CheckedChanged += delegate { if (_win.Checked) _full.Checked = false; };
            _full.CheckedChanged += delegate { if (_full.Checked) _win.Checked = false; };
        }

        private static Icon ReadIcon()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string res = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("ico.ico", StringComparison.OrdinalIgnoreCase));

                if (res != null)
                {
                    using (Stream s = asm.GetManifestResourceStream(res))
                    {
                        if (s != null)
                            return new Icon(s);
                    }
                }

                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ico.ico");
                if (File.Exists(path))
                    return new Icon(path);
            }
            catch
            {
            }

            return null;
        }

        private void LayoutUi()
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;

            const int pad = 28;
            const int gap = 28;
            int leftW = Math.Max(260, Math.Min(340, (int)(w * 0.25)));
            int rightW = Math.Max(480, w - pad * 2 - leftW - gap);

            int leftX = pad;
            int rightX = leftX + leftW + gap;

            _title.Location = new Point(12, 8);

            _isosLabel.Location = new Point(leftX, 68);
            _addDir.Location = new Point(leftX + leftW - _addDir.Width, 64);

            int isoH = Math.Max(240, (int)((h - 140) * 0.54));
            _isos.Location = new Point(leftX, 108);
            _isos.Size = new Size(leftW, isoH);

            int binTop = _isos.Bottom + 28;
            _binsLabel.Location = new Point(leftX, binTop);
            _bins.Location = new Point(leftX, binTop + 36);
            _bins.Size = new Size(leftW, Math.Max(160, h - (binTop + 36) - pad));

            int top = 108;
            const int step = 40;

            Row(rightX, top, _ps2, _full, _noSkip, _d3d);
            Row(rightX, top + step, _log, _brkBoot, _status, _resched);
            Row(rightX, top + step * 2, _noPause, _noPad0, _syncCd, _hz60);
            Row(rightX, top + step * 3, _refRast, _brkVu1, _scsi);
            Row(rightX, top + step * 4, _brkPs2, _win);

            int barTop = top + step * 5 + 18;
            _bar.Location = new Point(rightX, barTop);
            _bar.Size = new Size(Math.Min(rightW, 600), 38);

            int padTop = barTop + 56;
            _padLabel.Location = new Point(rightX, padTop);
            _pad.Location = new Point(rightX, padTop + 32);
            _pad.Size = new Size(Math.Min(rightW, 540), 38);

            int cpuTop = padTop + 96;
            int cpuGap = 18;
            int cpuW = Math.Min(265, (Math.Min(rightW, 600) - cpuGap) / 2);

            _ps1CpuLabel.Location = new Point(rightX, cpuTop);
            _ps1Cpu.Location = new Point(rightX, cpuTop + 32);
            _ps1Cpu.Size = new Size(cpuW, 38);

            _ps2CpuLabel.Location = new Point(rightX + cpuW + cpuGap, cpuTop);
            _ps2Cpu.Location = new Point(rightX + cpuW + cpuGap, cpuTop + 32);
            _ps2Cpu.Size = new Size(cpuW, 38);

            _go.Location = new Point(w - pad - _go.Width, h - pad - _go.Height);
        }

        private static void Row(int x, int y, params CheckBox[] boxes)
        {
            foreach (CheckBox box in boxes)
            {
                box.Location = new Point(x, y);
                x += box.PreferredSize.Width + 24;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (IsHandleCreated)
                LayoutUi();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            Kill();
            base.OnFormClosed(e);
        }

        private void ScanBins()
        {
            _bins.Items.Clear();
            string[] dirs = { "psxfin", "psxrel" };

            var items = new List<Exe>();
            foreach (string dir in dirs)
            {
                string full = Path.Combine(_home, dir);
                if (!Directory.Exists(full))
                    continue;

                foreach (string file in Directory.GetFiles(full, "*.exe", SearchOption.AllDirectories))
                    items.Add(new Exe(Path.GetFileName(file), file));
            }

            foreach (Exe item in items
                         .GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
                         .Select(g => g.First())
                         .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                _bins.Items.Add(item);
            }

            if (_bins.Items.Count > 0)
                _bins.SelectedIndex = 0;
        }

        private void PickDir()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Select a folder containing .bin game files";
                dlg.SelectedPath = _dirs.FirstOrDefault() ?? _home;

                if (dlg.ShowDialog(this) != DialogResult.OK)
                    return;

                _dirs.Add(dlg.SelectedPath);
                ScanIsos();
            }
        }

        private void ScanIsos()
        {
            Iso prev = _isos.SelectedItem as Iso;
            string prevPath = prev != null ? prev.Path : null;

            _isos.BeginUpdate();
            _isos.Items.Clear();
            _isos.Items.Add(new Iso("None", string.Empty));

            var items = new List<Iso>();
            foreach (string dir in _dirs)
            {
                if (!Directory.Exists(dir))
                    continue;

                foreach (string file in Directory.GetFiles(dir, "*.bin", SearchOption.AllDirectories))
                    items.Add(new Iso(Path.GetFileNameWithoutExtension(file), file));
            }

            foreach (Iso item in items
                         .GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
                         .Select(g => g.First())
                         .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                _isos.Items.Add(item);
            }

            int idx = 0;
            if (!string.IsNullOrEmpty(prevPath))
            {
                for (int i = 0; i < _isos.Items.Count; i++)
                {
                    Iso item = _isos.Items[i] as Iso;
                    if (item != null && string.Equals(item.Path, prevPath, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
            }

            _isos.SelectedIndex = idx;
            _isos.EndUpdate();
        }

        private string Args()
        {
            var flags = new List<string>();
            Action<CheckBox, string> add = delegate(CheckBox box, string flag)
            {
                if (box.Checked) flags.Add(flag);
            };

            add(_win, "-w");
            add(_full, "-f");

            if (_ps1Cpu.SelectedIndex == 1) flags.Add("-ci");
            if (_ps1Cpu.SelectedIndex == 2) flags.Add("-cr");

            if (_ps2Cpu.SelectedIndex == 1) flags.Add("-Ci");
            if (_ps2Cpu.SelectedIndex == 2) flags.Add("-Cr");

            add(_resched, "-r");
            add(_noSkip, "-s");
            add(_ps2, "-2");
            add(_status, "-t");
            add(_noPause, "-F");
            add(_noPad0, "-p-");
            add(_syncCd, "-A");
            add(_hz60, "-P");

            if (_pad.SelectedIndex > 0)
                flags.Add("-p" + (_pad.SelectedIndex - 1));

            add(_d3d, "-d");
            add(_refRast, "-R");
            add(_log, "-l");
            add(_brkBoot, "-b");
            add(_brkPs2, "-B");
            add(_brkVu1, "-V");
            add(_scsi, "-x");

            Iso iso = _isos.SelectedItem as Iso;
            if (iso != null && iso.Path.Length > 0)
                flags.Add("\"" + iso.Path + "\"");

            return string.Join(" ", flags.ToArray());
        }

        private void Kill()
        {
            if (_proc == null)
                return;

            try
            {
                if (!_proc.HasExited)
                    _proc.Kill();
            }
            catch
            {
            }
            finally
            {
                _proc.Dispose();
                _proc = null;
            }
        }

        private void Run()
        {
            Exe bin = _bins.SelectedItem as Exe;
            if (bin == null || !File.Exists(bin.Path))
            {
                MessageBox.Show(this, "oh god where's the executable!?", "oh no", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Kill();

            string args = Args();
            string workDir = Path.GetDirectoryName(bin.Path);
            if (string.IsNullOrEmpty(workDir))
                workDir = _home;

            var info = new ProcessStartInfo
            {
                FileName = bin.Path,
                Arguments = args,
                WorkingDirectory = workDir,
                UseShellExecute = true
            };

            try
            {
                _proc = Process.Start(info);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Launch Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static Label MakeLabel(string text, Point loc, float size)
        {
            return new Label
            {
                Text = text,
                Location = loc,
                AutoSize = true,
                ForeColor = Color.White,
                BackColor = Black,
                Font = new Font("Segoe UI", size)
            };
        }

        private static CheckBox MakeCheck(string text)
        {
            return new CheckBox
            {
                Text = text,
                Checked = false,
                AutoSize = true,
                ForeColor = Color.White,
                BackColor = Black,
                Font = new Font("Segoe UI", 11f)
            };
        }

        private static ComboBox MakeCombo(string[] items)
        {
            var box = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = DarkGray,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 11f)
            };
            box.Items.AddRange(items);
            box.SelectedIndex = 0;
            return box;
        }

        private static ListBox MakeList(float fontSize, int itemHeight)
        {
            var box = new ListBox
            {
                BackColor = Gray,
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = itemHeight,
                Font = new Font("Segoe UI", fontSize)
            };

            box.DrawItem += delegate(object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0) return;
                bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
                using (var bg = new SolidBrush(selected ? Blue : Gray))
                {
                    e.Graphics.FillRectangle(bg, e.Bounds);
                }
                TextRenderer.DrawText(
                    e.Graphics,
                    box.Items[e.Index].ToString(),
                    e.Font ?? box.Font,
                    new Point(e.Bounds.X + 6, e.Bounds.Y + 4),
                    Color.White,
                    TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            };

            return box;
        }
    }
}