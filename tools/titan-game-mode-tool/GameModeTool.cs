// TITAN Game Mode Tool 1.0.0 - part of ClipGuard Media Player (GPL v3, see LICENSE).
// Game mode on the XGIMI TITAN gives full 4:4:4 chroma but has its own picture values and its own timing. This small program
// copies the film picture's values into the Game picture, sends Original frame rate (24p) in Game mode, and can put the Game
// picture back as it was:
//   - Game mode off: the film picture's values are read and kept (GameModeTool.ini beside the program).
//   - Game mode on, "Copy": the Game picture's own values are kept first (once), then every value that differs is written and all
//     are read back; with a 24 / 48 Hz signal coming in the two timing commands follow.
//   - "Original frame rate": the two timing commands (setsoctiming 11, vrr 1).
//   - "Put back": the kept Game picture values are written and read back.
// The call numbers were read from, and the commands tested on, stock firmware V1.3.38. The program sends on any firmware.
// It runs when asked; nothing stays in the background. Each command is its own adb run (adb.exe beside the program or in an
// "adb" folder beside it). Everything sent and answered goes to GameModeTool-log.txt.
// Build: csc /target:winexe /main:ClipGuardGameTool.Program /r:System.Windows.Forms.dll /r:System.Drawing.dll GameModeTool.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace ClipGuardGameTool
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ToolForm());
        }
    }

    static class Titan
    {
        const string Svc = "xgimi.hardware.gmpf.IGmTvManager/default", Dm = "xgimi.hardware.gmpf.IDisplayManager/default";
        // name, service (g IGmTvManager / d IDisplayManager), the read, the write up to its value
        static readonly string[][] Items = {
            new[] { "Brightness", "g", "8 i32 0", "7 i32 0 i32 " }, new[] { "Contrast", "g", "6 i32 0", "5 i32 0 i32 " },
            new[] { "Saturation", "g", "10 i32 0", "9 i32 0 i32 " }, new[] { "Sharpness", "g", "12 i32 0", "11 i32 0 i32 " },
            new[] { "Hue", "g", "14 i32 0", "13 i32 0 i32 " },
            new[] { "Colour temperature", "d", "5", "4 i32 " }, new[] { "Colour space", "d", "103 i32 0 i32 0", "102 i32 " },
            new[] { "Red gain", "g", "18 i32 0", "17 i32 0 i32 " }, new[] { "Green gain", "g", "20 i32 0", "19 i32 0 i32 " }, new[] { "Blue gain", "g", "22 i32 0", "21 i32 0 i32 " },
            new[] { "Red offset", "g", "24 i32 0", "23 i32 0 i32 " }, new[] { "Green offset", "g", "26 i32 0", "25 i32 0 i32 " }, new[] { "Blue offset", "g", "28 i32 0", "27 i32 0 i32 " },
            new[] { "Gamma", "g", "116 i32 0", "115 i32 0 i32 " }, new[] { "Colour optimisation", "g", "112 i32 0", "119 i32 0 i32 " },
            new[] { "Noise reduction", "g", "30 i32 0", "29 i32 0 i32 " }, new[] { "Dynamic contrast", "g", "114 i32 0", "113 i32 0 i32 " },
            new[] { "AI contrast", "g", "157 i32 0", "156 i32 0 i32 " }, new[] { "AI contrast level", "g", "159 i32 0", "158 i32 0 i32 " },
            new[] { "Super resolution level", "g", "108", "107 i32 " }, new[] { "Super resolution type", "g", "121", "120 i32 " },
        };
        public static string Adb = "", Dev = "", LogFile = "";
        static readonly object logGate = new object();

        public static void Log(string s)
        {
            try { lock (logGate) File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + s + "\r\n"); }
            catch (Exception) { }
        }

        public static string Run(string args, int ms)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Adb, args);
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    System.Threading.Tasks.Task<string> o = p.StandardOutput.ReadToEndAsync();
                    System.Threading.Tasks.Task<string> e = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(ms)) { try { p.Kill(); } catch (Exception) { } Log("adb " + args + "  -> no answer in " + ms + " ms"); return null; }
                    string r = (o.Result + e.Result).Trim();
                    Log("adb " + args + "  -> " + r);
                    return r;
                }
            }
            catch (Exception ex) { Log("adb " + args + "  -> could not run: " + ex.Message); return null; }
        }

        // One shell line on the projector; null when there was no answer or adb reported an error
        static string Shell(string cmd, int ms)
        {
            string r = Run("-s " + Dev + " shell \"" + cmd + "\"", ms);
            if (r == null || r.StartsWith("error:", StringComparison.OrdinalIgnoreCase) || r.StartsWith("adb:", StringComparison.OrdinalIgnoreCase)) return null;
            return r;
        }

        // Null when connected to an XGIMI projector, else why not
        public static string Connect(string ip)
        {
            if (!File.Exists(Adb)) return "adb.exe is missing (it belongs beside this program)";
            string d = ip + ":5555";
            string c = Run("connect " + d, 8000) ?? "";
            if (c.IndexOf("connected", StringComparison.OrdinalIgnoreCase) < 0) return "No answer at " + ip + ". Is the projector on, and is ADB debugging on in its settings?";
            string model = Run("-s " + d + " shell getprop ro.product.model", 6000) ?? "";
            if (model.IndexOf("unauthorized", StringComparison.OrdinalIgnoreCase) >= 0) return "Allow the connection on the projector's screen, then press Connect again";
            if (model.IndexOf("XGIMI", StringComparison.OrdinalIgnoreCase) < 0) return "The device at " + ip + " is not an XGIMI projector" + (model.Length > 0 && model.Length < 60 ? " (it says: " + model + ")" : "");
            Dev = d;
            Log("connected: " + model);
            return null;
        }

        static int ParcelWord(string r)
        {
            if (r == null) return -1;
            Match m = Regex.Match(r, @"Parcel\(\s*([0-9a-fA-F]{8})\s+([0-9a-fA-F]{8})");
            return m.Success && m.Groups[1].Value == "00000000" ? Convert.ToInt32(m.Groups[2].Value, 16) : -1;
        }
        static string ParcelText(string r)
        {
            if (r == null) return "";
            StringBuilder b = new StringBuilder();
            foreach (Match m in Regex.Matches(r, "'([^']*)'")) b.Append(m.Groups[1].Value);
            return b.ToString().Replace(".", "");
        }

        // 1 on, 0 off, -1 not read: IDisplayManager 148, its 5th word (0 with Game mode on, 1 off)
        public static int Game()
        {
            string r = Shell("service call " + Dm + " 148", 6000);
            if (r == null) return -1;
            MatchCollection w = Regex.Matches(Regex.Replace(r, "'[^']*'", ""), @"(?<![0-9a-fx])([0-9a-f]{8})(?![0-9a-f:])");
            if (w.Count < 5 || w[0].Value != "00000000") return -1;
            return w[4].Value == "00000000" ? 1 : w[4].Value == "00000001" ? 0 : -1;
        }

        // every value in one shell line; null when an answer is missing
        public static int[] Read()
        {
            StringBuilder c = new StringBuilder();
            foreach (string[] it in Items) c.Append(c.Length > 0 ? "; " : "").Append("service call ").Append(it[1] == "g" ? Svc : Dm).Append(' ').Append(it[2]);
            string r = Shell(c.ToString(), 25000);
            if (r == null) return null;
            string[] p = r.Split(new[] { "Result:" }, StringSplitOptions.None);
            if (p.Length != Items.Length + 1) { Log("read gave " + (p.Length - 1) + " answers, not " + Items.Length); return null; }
            int[] v = new int[Items.Length];
            for (int i = 0; i < v.Length; i++) v[i] = ParcelWord(p[i + 1]);
            return v;
        }
        public static string Pack(int[] v) { StringBuilder b = new StringBuilder(); for (int i = 0; i < v.Length; i++) b.Append(Items[i][0]).Append('=').Append(v[i].ToString(CultureInfo.InvariantCulture)).Append(';'); return b.ToString(); }
        static int Want(string kept, string name) { Match m = Regex.Match(kept, "(?:^|;)" + Regex.Escape(name) + @"=(-?\d+);"); return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1; }

        // the signal coming in is a film rate (23.976 / 24 / 47.952 / 48): the projector's own answer in mHz
        static bool FilmRate(out int f)
        {
            Match m = Regex.Match(ParcelText(Shell("service call " + Dm + " 39 s16 getInputSourceFreq s16 0 s16 0 s16 0", 6000)), @"freq:(\d+)");
            f = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            return (f >= 23900 && f <= 24100) || (f >= 47800 && f <= 48100);
        }
        static bool Timing(string why, int f)
        {
            string a = Shell("service call " + Dm + " 39 s16 setsoctiming s16 11 s16 0 s16 0", 8000);
            Thread.Sleep(2000);
            string b = Shell("service call " + Dm + " 39 s16 vrr s16 1 s16 0 s16 0", 12000);
            Log("Original frame rate sent (" + why + ", signal " + (f / 1000.0).ToString("0.000", CultureInfo.InvariantCulture) + " Hz): setsoctiming 11 -> " + (a == null ? "no answer" : "answered") + ", vrr 1 -> " + (b == null ? "no answer" : "answered"));
            return a != null && b != null;
        }

        // Writes every value of "kept" that differs, reads all back. changed / known out; the values that did not take in bad.
        static string Write(string kept, string what, out int known, out int changed, List<string> bad, out int[] before)
        {
            known = 0; changed = 0;
            before = Read();
            if (before == null) return "No answer from the projector";
            for (int i = 0; i < Items.Length; i++)
            {
                int want = Want(kept, Items[i][0]);
                if (want < 0 || before[i] < 0) continue;
                known++;
                if (want == before[i]) continue;
                string r = Shell("service call " + (Items[i][1] == "g" ? Svc : Dm) + " " + Items[i][3] + want.ToString(CultureInfo.InvariantCulture), 12000);
                Log(what + ": " + Items[i][0] + " " + before[i] + " -> " + want + "  -> " + (r ?? "(no answer)"));
                changed++;
                Thread.Sleep(Items[i][1] == "d" ? 2500 : 300);
            }
            if (changed > 0) Thread.Sleep(500);
            int[] now = Read();
            if (now == null) return "Sent, but the read-back got no answer";
            for (int i = 0; i < Items.Length; i++)
            {
                int want = Want(kept, Items[i][0]);
                if (want >= 0 && now[i] >= 0 && now[i] != want) bad.Add(Items[i][0] + " reads " + now[i] + ", wanted " + want);
            }
            Log(what + ": now " + Pack(now));
            return null;
        }

        const string First = "Turn Game mode on with the projector's remote first";

        // film: the film picture's values; stock: the Game picture's own ("" = none kept yet; set here before the first write)
        public static string Copy(string film, ref string stock)
        {
            int g = Game();
            if (g < 0) return "No answer from the projector";
            if (g != 1) return First;
            if (film.Length == 0) return "Your picture settings have not been read yet: turn Game mode off, wait for this window to say they were read, then turn it on again";
            if (stock.Length == 0)
            {
                int[] cur = Read();
                if (cur == null) return "No answer from the projector";
                stock = Pack(cur);
                Log("copy: the Game picture's own values kept first: " + stock);
            }
            int known, changed; int[] before; List<string> bad = new List<string>();
            string e = Write(film, "copy", out known, out changed, bad, out before);
            if (e != null) return e;
            int f; bool rate = FilmRate(out f), sent = rate && Timing("copy", f);
            string msg = bad.Count > 0 ? "Not all copied: " + string.Join("; ", bad.ToArray())
                : "Copied: " + known + " settings match (" + changed + " changed)" + (sent ? ". Original frame rate sent." : rate ? ". Original frame rate: no answer." : ". No 24 or 48 Hz signal now: press Original frame rate when a film plays.");
            Log("copy: " + msg);
            return msg;
        }

        public static string Restore(string stock)
        {
            int g = Game();
            if (g < 0) return "No answer from the projector";
            if (g != 1) return First;
            if (stock.Length == 0) return "Nothing to put back: no copy was made with this program";
            int known, changed; int[] before; List<string> bad = new List<string>();
            string e = Write(stock, "put back", out known, out changed, bad, out before);
            if (e != null) return e;
            string msg = bad.Count > 0 ? "Not all put back: " + string.Join("; ", bad.ToArray()) : "Put back: " + known + " settings are stock again (" + changed + " changed)";
            Log("put back: " + msg);
            return msg;
        }

        public static string FrameRate()
        {
            int g = Game();
            if (g < 0) return "No answer from the projector";
            if (g != 1) return First;
            int f;
            if (!FilmRate(out f)) return f > 0 ? "The signal coming in is " + (f / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + " Hz, not 24 or 48 Hz: start a film first" : "No film signal coming in: start a film first";
            return Timing("button", f) ? "Original frame rate sent (signal " + (f / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + " Hz)" : "Original frame rate: no answer from the projector";
        }
    }

    class ToolForm : Form
    {
        readonly TextBox ip = new TextBox();
        readonly Button connect = new Button(), copy = new Button(), fps = new Button(), back = new Button();
        readonly Label conn = new Label(), game = new Label(), read = new Label(), last = new Label(), todo = new Label();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly string iniFile;
        string film = "", stock = "";
        bool copied, running;                             // copied: the copy is the Game picture's present state (kept in the ini)
        volatile bool connected, closing;
        int busy, gameWas = -1, misses;
        DateTime filmNext = DateTime.MinValue;

        public ToolForm()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            iniFile = Path.Combine(dir, "GameModeTool.ini");
            Titan.LogFile = Path.Combine(dir, "GameModeTool-log.txt");
            Titan.Adb = File.Exists(Path.Combine(dir, "adb.exe")) ? Path.Combine(dir, "adb.exe") : Path.Combine(dir, "adb", "adb.exe");

            Text = "TITAN Game Mode Tool";
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 512);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            Label l = new Label { Text = "Projector address", Location = new Point(20, 24), AutoSize = true };
            ip.SetBounds(140, 20, 210, 26);
            connect.Text = "Connect"; connect.SetBounds(362, 18, 138, 30);
            // the next step, always on top
            Panel tp = new Panel { BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(255, 247, 214) };
            tp.SetBounds(20, 60, 480, 80);
            Label tt = new Label { Text = "WHAT TO DO NOW", ForeColor = Color.FromArgb(120, 90, 0), AutoSize = true, Location = new Point(10, 6), Font = new Font("Segoe UI", 8.25f, FontStyle.Bold) };
            todo.SetBounds(10, 26, 460, 48); todo.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            tp.Controls.Add(tt); tp.Controls.Add(todo);
            Panel st = new Panel { BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White };
            st.SetBounds(20, 154, 480, 64);
            conn.SetBounds(10, 8, 220, 22); game.SetBounds(232, 8, 240, 22); read.SetBounds(10, 34, 462, 22);
            read.ForeColor = Color.FromArgb(90, 100, 117);
            st.Controls.Add(conn); st.Controls.Add(game); st.Controls.Add(read);
            copy.Text = "Copy my picture settings into Game mode"; copy.SetBounds(20, 234, 480, 52);
            fps.Text = "Original frame rate (24p) in Game mode"; fps.SetBounds(20, 296, 480, 52);
            back.Text = "Put Game mode back to stock"; back.SetBounds(20, 358, 480, 52);
            foreach (Button b in new[] { copy, fps, back }) b.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            Panel lp = new Panel { BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White };
            lp.SetBounds(20, 426, 480, 68);
            Label lt = new Label { Text = "Last action", ForeColor = Color.FromArgb(90, 100, 117), AutoSize = true, Location = new Point(10, 6) };
            last.SetBounds(10, 26, 462, 38);
            lp.Controls.Add(lt); lp.Controls.Add(last);
            Controls.AddRange(new Control[] { l, ip, connect, tp, st, copy, fps, back, lp });
            AcceptButton = connect;

            Load_();
            connect.Click += delegate { DoConnect(); };
            copy.Click += delegate { Do("Copying...", delegate { string s = stock; string m = Titan.Copy(film, ref s); bool ok = m.StartsWith("Copied"); if (s != stock || ok != copied) { stock = s; copied = ok; Save(); } return m; }); };
            fps.Click += delegate { Do("Sending...", delegate { return Titan.FrameRate(); }); };
            back.Click += delegate { Do("Putting back...", delegate { string m = Titan.Restore(stock); if (m.StartsWith("Put back") && copied) { copied = false; Save(); } return m; }); };
            timer.Interval = 5000;
            timer.Tick += delegate { if (connected && Interlocked.CompareExchange(ref busy, 1, 0) == 0) ThreadPool.QueueUserWorkItem(delegate { try { Poll(); } finally { Interlocked.Exchange(ref busy, 0); } }); };
            timer.Start();
            FormClosing += delegate { closing = true; timer.Stop(); };
            Show_();
        }

        void Load_()
        {
            try
            {
                if (!File.Exists(iniFile)) return;
                foreach (string line in File.ReadAllLines(iniFile))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    if (k == "Address") ip.Text = v; else if (k == "Film") film = v; else if (k == "Stock") stock = v; else if (k == "Copied") copied = v == "1";
                }
            }
            catch (Exception) { }
        }
        void Save()
        {
            string a = ""; try { a = (string)Invoke(new Func<string>(delegate { return ip.Text.Trim(); })); } catch (Exception) { }
            try { File.WriteAllLines(iniFile, new[] { "Address=" + a, "Film=" + film, "Stock=" + stock, "Copied=" + (copied ? "1" : "0") }); }
            catch (Exception ex) { Titan.Log("could not save " + iniFile + ": " + ex.Message); }
        }

        void Ui(Action a) { if (closing) return; try { BeginInvoke(a); } catch (Exception) { } }
        void Show_()
        {
            conn.Text = connected ? "\u25CF  Connected" : "\u25CB  Not connected";
            conn.ForeColor = connected ? Color.FromArgb(30, 140, 80) : Color.FromArgb(90, 100, 117);
            game.Text = !connected ? "" : "Game mode on the projector: " + (gameWas == 1 ? "On" : gameWas == 0 ? "Off" : "not read");
            read.Text = film.Length > 0 ? "Your picture settings were read while Game mode was off." + (stock.Length > 0 ? " Stock Game picture kept." : "")
                : connected && gameWas == 1 ? "Your picture settings are not read yet: turn Game mode off for a moment."
                : connected ? "Reading your picture settings..." : "Your picture settings are not read yet.";
            todo.Text = running ? "Wait..."
                : !connected ? "Step 1:  Type the projector's address above and press Connect."
                : gameWas < 0 ? "Wait: asking the projector..."
                : copied && gameWas == 1 ? "Done. Game mode now uses your picture settings. If no film was playing during the copy: start one, then press Original frame rate."
                : copied ? "Your settings are in the Game picture. Turn Game mode ON with the projector's remote to use them."
                : film.Length == 0 && gameWas == 1 ? "Step 2:  Turn Game mode OFF with the projector's remote, so your picture settings can be read. Then wait here."
                : film.Length == 0 ? "Step 2:  Reading your picture settings. Wait a moment..."
                : gameWas == 0 ? "Step 3:  Turn Game mode ON with the projector's remote."
                : "Step 4:  Press \"Copy my picture settings into Game mode\".";
            copy.Enabled = fps.Enabled = back.Enabled = connected && !running;
            connect.Enabled = !running;
        }

        void DoConnect()
        {
            string a = ip.Text.Trim();
            System.Net.IPAddress chk;
            if (!System.Net.IPAddress.TryParse(a, out chk) || a.Split('.').Length != 4) { last.Text = "Type the projector's address first, like 192.168.0.50 (the projector shows it in its network settings)"; return; }
            Do("Connecting...", delegate
            {
                string e = Titan.Connect(a);
                connected = e == null;
                if (e != null) return e;
                gameWas = -1; misses = 0; filmNext = DateTime.MinValue;
                Save();
                Poll();
                return "Connected to " + a;
            }, true);
        }

        // a button's work, off the window's thread; the 5 s reading waits meanwhile
        void Do(string doing, Func<string> work, bool evenIfNot = false)
        {
            if (!connected && !evenIfNot) return;
            running = true; last.Text = doing; Show_();
            ThreadPool.QueueUserWorkItem(delegate
            {
                Stopwatch w = Stopwatch.StartNew();
                while (Interlocked.CompareExchange(ref busy, 1, 0) != 0 && w.ElapsedMilliseconds < 40000) Thread.Sleep(100);
                string m;
                try { m = work(); } catch (Exception ex) { m = ex.Message; }
                finally { Interlocked.Exchange(ref busy, 0); }
                Titan.Log(doing + " " + m);
                Ui(delegate { running = false; last.Text = m; Show_(); });
            });
        }

        // every 5 s while connected: Game mode's state; with it off, the film picture's values (at most once a minute; 10 s after it
        // went off, the projector settles first)
        void Poll()
        {
            int g = Titan.Game();
            if (g < 0)
            {
                if (++misses >= 3) { connected = false; Ui(delegate { last.Text = "The projector stopped answering. Press Connect again."; Show_(); }); }
                return;
            }
            misses = 0;
            if (g != gameWas) { if (g == 0 && gameWas == 1) filmNext = DateTime.Now.AddSeconds(10); gameWas = g; }
            if (g == 0 && DateTime.Now >= filmNext)
            {
                filmNext = DateTime.Now.AddSeconds(60);
                int[] v = Titan.Read();
                if (v != null && Titan.Game() == 0)
                {
                    string s = Titan.Pack(v);
                    if (s != film) { film = s; Titan.Log("film picture values kept: " + s); Save(); }
                }
            }
            Ui(Show_);
        }
    }
}
