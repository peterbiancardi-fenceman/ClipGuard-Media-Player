// ClipGuard Media Player (2.52.0, ClipGuard Test package only).
//
// Browses the Plex libraries (all servers of the account, or one) and plays a
// film in Unplugged (with ClipGuard) through the Plex server: direct play of the
// original file, no transcoding (2.52.1; 2.52.0 read it from a network share). Chosen in the F7 menu
// (Source: Media Player). Keyboard: arrows, Enter, Esc / Backspace back, letters
// jump in Movies; F4 steps out (film -> library -> Video Processor).
//
// - Sign-in: a Plex PIN (the short code at plex.tv/link, or the QR code with the
//   long one); the token goes into clipguard.ini next to ClipGuard.exe
//   ([MediaPlayer]) and nowhere else.
// - Playing: Unplugged is closed, switched to Media Player mode (its
//   app_config.json) and started on the server's file (2.52.2: the new Unplugged
//   takes only the file; no resume point, audio delay or position from outside yet). Its position goes back to Plex
//   every 10 s; at 90% or more the film is marked watched. Back to Video
//   Processor: Unplugged's own settings are put back and it starts as usual.
//
// C# 5 (the packages are built with the .NET Framework 4 compiler).

#if TEST
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ClipGuard
{
    sealed class Server
    {
        public string Name = "", Id = "", Uri = "", Token = "";
        public bool Owned;
        public bool Down;   // 2.244.7: didn't answer last time: remembered, its films not asked for, tried again every 2 minutes
    }

    // 2.55.0: one version of a film (Plex keeps each copy as its own Media).
    // 2.57.0: a sound or subtitle stream as Plex lists it (Index: its place in the file).
    sealed class PStream
    {
        public long Id, Index = -1;
        public string Name = "";
        public bool Selected, External;
        public string Key = "", Codec = "";   // 1.4.0: a separate file's download path and format
    }

    // 2.57.0: a chapter (times in ms).
    sealed class Chap
    {
        public string Title = "", Thumb = "";
        public long Start, End;
    }

    sealed class Ver
    {
        public string Res = "", Hdr = "", Audio = "", PartKey = "", File = "";
        public long Size, PartId;
        // 2.86.0: for the banner's FILE column
        public string Container = "", VCodec = "", VProfile = "", Dovi = "";
        public long Bitrate, VBitrate, BitDepth;
        public bool Indexes;   // 2.57.0: Plex has preview thumbnails for it
        public double Aspect;  // 2.105.0: the film's aspect from Plex (2.35, 1.78...), 0 = not given
        public double Fps;     // 2.139.0: the video's frame rate from Plex, 0 = not given
        public List<PStream> Audios = new List<PStream>(), Subs = new List<PStream>();
        public string Label()
        {
            List<string> p = new List<string>();
            string v = (Res + " " + (Hdr == "SDR" ? "" : Hdr)).Trim();
            if (v.Length > 0) p.Add(v);
            if (Audio.Length > 0) p.Add(Audio);
            if (Size > 0) p.Add((Size / 1073741824.0).ToString(Size >= 10737418240L ? "0" : "0.0", CultureInfo.InvariantCulture) + " GB");
            return p.Count > 0 ? string.Join("  \u00b7  ", p.ToArray()) : "Version";
        }
    }

    // 2.98.0: details screen: a cast member and a rating (Rotten Tomatoes critics / audience, IMDb, TMDB)
    sealed class CastM { public string Name = "", Role = "", Thumb = ""; }
    sealed class Score { public string Kind = "", Text = ""; public bool Good; }

    sealed class Movie
    {
        public Server Srv;
        public List<Ver> Versions = new List<Ver>();
        public int VerIdx;
        public string Key = "", Title = "", Thumb = "", Art = "", Summary = "", Rating = "", File = "", PartKey = "", Res = "";
        public string Hdr = "", Audio = "", Edition = "";
        public double Fps;     // 2.139.0: frame rate (HFR label above 30)
        public string Dovi = "", DvEl = "";   // 2.89.0: Dolby Vision profile ("7.6"), enhancement layer ("FEL" / "MEL", once played)
        public int Year;
        public long Duration, Offset, AddedAt;
        public int ViewCount;
        public bool Detailed;
        public List<Chap> Chapters = new List<Chap>();   // 2.57.0
        public string Logo = "";                          // 2.57.0: Plex's clear logo, when it has one
        // 2.98.0: details screen: director, writers, cast and ratings
        public bool Info;
        public string Directors = "", Writers = "", Genres = "", Studio = "";   // 2.99.0: genres, studio
        public List<Movie> Similar;                                              // 2.99.0: More like this
        public List<CastM> Cast = new List<CastM>();
        public List<Score> Scores = new List<Score>();
        // 2.68.0: TV: the item's type (movie, show, season, episode) and where it sits.
        public string Type = "movie", ShowTitle = "", ShowKey = "", SeasonKey = "", ShowThumb = "";
        public int SeasonNum, EpNum, LeafCount, ViewedLeafCount;
        public string Lib = "";   // 1.17.0: the name of the Plex library it is in (Movies / TV Shows can show one library at a time)
        public string Poster { get { return Type == "episode" && ShowThumb.Length > 0 ? ShowThumb : Thumb; } }
        public string Code { get { return "S" + SeasonNum.ToString(CultureInfo.InvariantCulture) + " E" + EpNum.ToString(CultureInfo.InvariantCulture); } }
    }

#if PLAYER
    // 2.86.1: menu sounds through waveOut: a stream of silence (44.1 kHz, 16-bit mono, four
    // 30 ms buffers) with the tones mixed in, so the receiver's audio link stays awake.
    sealed class MenuAudio
    {
        [StructLayout(LayoutKind.Sequential)]
        struct WaveFormat { public short tag, channels; public int rate, avgBytes; public short align, bits, extra; }
        [StructLayout(LayoutKind.Sequential)]
        struct WaveHdr { public IntPtr data; public uint length, recorded; public IntPtr user; public uint flags, loops; public IntPtr next, reserved; }
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, uint dev, ref WaveFormat f, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);

        const int Rate = 44100, BufSamples = 1323, NBuf = 4;
        readonly object gate = new object();
        Thread thread;
        volatile bool run;
        short[] pending;
        int pendingPos;

        public void Start()
        {
            lock (gate)
            {
                if (run) return;
                run = true;
                thread = new Thread(Loop);
                thread.IsBackground = true;
                thread.Start();
            }
        }

        public void Stop()
        {
            Thread t;
            lock (gate) { if (!run) return; run = false; t = thread; thread = null; }
            if (t != null) t.Join(1000);
        }

        // A 16-bit mono WAV made by Tone(): its samples are mixed into the stream.
        public void Play(byte[] wav)
        {
            int n = (wav.Length - 44) / 2;
            if (n <= 0) return;
            short[] smp = new short[n];
            Buffer.BlockCopy(wav, 44, smp, 0, n * 2);
            lock (gate) { pending = smp; pendingPos = 0; }
        }

        void Loop()
        {
            IntPtr h = IntPtr.Zero;
            IntPtr[] hdrs = new IntPtr[NBuf], datas = new IntPtr[NBuf];
            int hs = Marshal.SizeOf(typeof(WaveHdr));
            int flagsOff = (int)Marshal.OffsetOf(typeof(WaveHdr), "flags");
            try
            {
                WaveFormat f = new WaveFormat { tag = 1, channels = 1, rate = Rate, avgBytes = Rate * 2, align = 2, bits = 16, extra = 0 };
                if (waveOutOpen(out h, 0xFFFFFFFF, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) { h = IntPtr.Zero; return; }
                short[] buf = new short[BufSamples];
                for (int i = 0; i < NBuf; i++)
                {
                    datas[i] = Marshal.AllocHGlobal(BufSamples * 2);
                    hdrs[i] = Marshal.AllocHGlobal(hs);
                    WaveHdr wh = new WaveHdr { data = datas[i], length = (uint)(BufSamples * 2) };
                    Marshal.StructureToPtr(wh, hdrs[i], false);
                    waveOutPrepareHeader(h, hdrs[i], (uint)hs);
                    Fill(buf, datas[i]);
                    waveOutWrite(h, hdrs[i], (uint)hs);
                }
                while (run)
                {
                    for (int i = 0; i < NBuf; i++)
                    {
                        if ((Marshal.ReadInt32(hdrs[i], flagsOff) & 1) == 0) continue;   // WHDR_DONE
                        Fill(buf, datas[i]);
                        waveOutWrite(h, hdrs[i], (uint)hs);
                    }
                    Thread.Sleep(5);
                }
            }
            catch (Exception) { }
            finally
            {
                if (h != IntPtr.Zero)
                {
                    try { waveOutReset(h); } catch (Exception) { }
                    for (int i = 0; i < NBuf; i++) if (hdrs[i] != IntPtr.Zero) try { waveOutUnprepareHeader(h, hdrs[i], (uint)hs); } catch (Exception) { }
                    try { waveOutClose(h); } catch (Exception) { }
                }
                for (int i = 0; i < NBuf; i++)
                {
                    if (hdrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(hdrs[i]);
                    if (datas[i] != IntPtr.Zero) Marshal.FreeHGlobal(datas[i]);
                }
            }
        }

        void Fill(short[] buf, IntPtr dst)
        {
            Array.Clear(buf, 0, buf.Length);
            lock (gate)
            {
                if (pending != null)
                {
                    int n = Math.Min(buf.Length, pending.Length - pendingPos);
                    Array.Copy(pending, pendingPos, buf, 0, n);
                    pendingPos += n;
                    if (pendingPos >= pending.Length) pending = null;
                }
            }
            Marshal.Copy(buf, 0, dst, buf.Length);
        }
    }
#endif

    static class Plex
    {
        public const string Product = "ClipGuard Media Player";

        public static string ClientId = "";

        static Plex()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (Exception) { }   // TLS 1.2
        }

        public static string Http(string method, string url, string token, int timeoutMs)
        {
            HttpWebRequest rq = (HttpWebRequest)WebRequest.Create(url);
            rq.Method = method;
            rq.Timeout = timeoutMs;
            rq.ReadWriteTimeout = timeoutMs;
            rq.Accept = "application/json";
            rq.Headers["X-Plex-Product"] = Product;
#if STANDALONE
            rq.Headers["X-Plex-Version"] = PlayerProgram.MediaPlayerVersion;
#else
            rq.Headers["X-Plex-Version"] = "2.52.0";
#endif
            rq.Headers["X-Plex-Client-Identifier"] = ClientId;
            rq.Headers["X-Plex-Platform"] = "Windows";
            rq.Headers["X-Plex-Device"] = "HTPC";
            rq.Headers["X-Plex-Device-Name"] = "ClipGuard";
            if (!string.IsNullOrEmpty(token)) rq.Headers["X-Plex-Token"] = token;
            if (method == "POST" || method == "PUT") rq.ContentLength = 0;
            using (HttpWebResponse r = (HttpWebResponse)rq.GetResponse())
            using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        public static byte[] Bytes(string url, int timeoutMs)
        {
            HttpWebRequest rq = (HttpWebRequest)WebRequest.Create(url);
            rq.Timeout = timeoutMs;
            rq.ReadWriteTimeout = timeoutMs;
            rq.Headers["X-Plex-Client-Identifier"] = ClientId;
            using (HttpWebResponse r = (HttpWebResponse)rq.GetResponse())
            using (Stream s = r.GetResponseStream())
            using (MemoryStream ms = new MemoryStream())
            {
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        public static object Json(string s)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            return js.DeserializeObject(s);
        }

        public static object Get(object o, string key)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        public static string Str(object o, string key)
        {
            object v = Get(o, key);
            return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static long Num(object o, string key)
        {
            object v = Get(o, key);
            if (v == null) return 0;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); } catch (Exception) { return 0; }
        }

        public static double Dbl(object o, string key)
        {
            object v = Get(o, key);
            if (v == null) return 0;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch (Exception) { return 0; }
        }

        public static bool Bool(object o, string key)
        {
            object v = Get(o, key);
            if (v is bool) return (bool)v;
            return v != null && (Convert.ToString(v, CultureInfo.InvariantCulture) == "1" || string.Equals(Convert.ToString(v, CultureInfo.InvariantCulture), "true", StringComparison.OrdinalIgnoreCase));
        }

        public static object[] Arr(object o, string key)
        {
            object v = Get(o, key);
            object[] a = v as object[];
            if (a != null) return a;
            System.Collections.ArrayList l = v as System.Collections.ArrayList;
            return l != null ? l.ToArray() : new object[0];
        }

        public static Movie ToMovie(object m)
        {
            Movie mv = new Movie();
            mv.Key = Str(m, "ratingKey");
            mv.Title = Str(m, "title");
            mv.Edition = Str(m, "editionTitle");   // 2.86.0
            mv.Year = (int)Num(m, "year");
            mv.Thumb = Str(m, "thumb");
            mv.Art = Str(m, "art");
            mv.Summary = Str(m, "summary");
            mv.Rating = Str(m, "contentRating");
            mv.Duration = Num(m, "duration");
            mv.Offset = Num(m, "viewOffset");
            mv.ViewCount = (int)Num(m, "viewCount");
            mv.AddedAt = Num(m, "addedAt");
            // 2.68.0: TV
            string ty = Str(m, "type");
            if (ty.Length > 0) mv.Type = ty;
            mv.ShowTitle = Str(m, "grandparentTitle");
            mv.ShowKey = Str(m, "grandparentRatingKey");
            mv.SeasonKey = Str(m, "parentRatingKey");
            mv.ShowThumb = Str(m, "grandparentThumb");
            mv.SeasonNum = (int)Num(m, ty == "season" ? "index" : "parentIndex");
            mv.EpNum = (int)Num(m, "index");
            mv.LeafCount = (int)Num(m, "leafCount");
            mv.ViewedLeafCount = (int)Num(m, "viewedLeafCount");
            FillMedia(mv, m);
            return mv;
        }

        public static void FillMedia(Movie mv, object m)
        {
            object[] media = Arr(m, "Media");
            if (media.Length == 0) return;
            List<Ver> vs = new List<Ver>();
            bool streams = false;
            foreach (object md in media)
            {
                Ver v = new Ver();
                string res = Str(md, "videoResolution");
                v.Res = res == "4k" ? "4K" : (res.Length > 0 && char.IsDigit(res[0]) ? res + "p" : res.ToUpperInvariant());
                v.Container = Str(md, "container");
                v.Aspect = Dbl(md, "aspectRatio");   // 2.105.0
                v.Bitrate = Num(md, "bitrate");
                v.VCodec = Str(md, "videoCodec");
                v.VProfile = Str(md, "videoProfile");
                v.Fps = FpsOf(Str(md, "videoFrameRate"));   // 2.139.0: "24p", "60p", "NTSC", "PAL" (the stream's exact rate below wins)
                object[] parts = Arr(md, "Part");
                if (parts.Length > 0)
                {
                    v.File = Str(parts[0], "file");
                    v.PartKey = Str(parts[0], "key");
                    v.Size = Num(parts[0], "size");
                    v.PartId = Num(parts[0], "id");
                    v.Indexes = Str(parts[0], "indexes").IndexOf("sd", StringComparison.OrdinalIgnoreCase) >= 0;
                    string audio = "", audioAny = "";
                    foreach (object st in Arr(parts[0], "Stream"))
                    {
                        streams = true;
                        long type = Num(st, "streamType");
                        if (type == 1 && v.VBitrate == 0)
                        {
                            v.VBitrate = Num(st, "bitrate");
                            v.BitDepth = Num(st, "bitDepth");
                            if (Dbl(st, "frameRate") > 1.0) v.Fps = Dbl(st, "frameRate");   // 2.139.0
                            if (Get(st, "DOVIProfile") != null)
                                v.Dovi = Num(st, "DOVIProfile").ToString(CultureInfo.InvariantCulture) + (Get(st, "DOVIBLCompatID") != null ? "." + Num(st, "DOVIBLCompatID").ToString(CultureInfo.InvariantCulture) : "");
                        }
                        if (type == 1 && v.Hdr.Length == 0)
                        {
                            if (Bool(st, "DOVIPresent")) v.Hdr = "Dolby Vision";
                            else if (Str(st, "colorTrc") == "smpte2084") v.Hdr = "HDR10";
                            else if (Str(st, "colorTrc") == "arib-std-b67") v.Hdr = "HLG";
                            else v.Hdr = "SDR";
                        }
                        else if (type == 2)
                        {
                            string t = AudioName(st);
                            if (audioAny.Length == 0) audioAny = t;
                            if (Bool(st, "selected") && audio.Length == 0) audio = t;
                            string lang = Str(st, "language");
                            v.Audios.Add(new PStream { Id = Num(st, "id"), Index = Get(st, "index") != null ? Num(st, "index") : -1,
                                Name = (lang.Length > 0 ? lang + "  \u00b7  " : "") + t + (Str(st, "title").Length > 0 ? "  \u00b7  " + Str(st, "title") : ""),
                                Selected = Bool(st, "selected") });
                        }
                        else if (type == 3)
                        {
                            string n = Str(st, "extendedDisplayTitle");
                            if (n.Length == 0) n = Str(st, "displayTitle");
                            if (n.Length == 0) n = Str(st, "language");
                            v.Subs.Add(new PStream { Id = Num(st, "id"), Index = Get(st, "index") != null ? Num(st, "index") : -1,
                                Name = n, Selected = Bool(st, "selected"), External = Get(st, "key") != null || Get(st, "index") == null,
                                Key = Str(st, "key"), Codec = Str(st, "codec").ToLowerInvariant() });
                        }
                    }
                    v.Audio = audio.Length > 0 ? audio : audioAny;
                }
                vs.Add(v);
            }
            int keep = mv.Versions.Count == vs.Count ? mv.VerIdx : LastVer(mv, vs);   // 2.92.0: else the version played last
            mv.Versions = vs;
            mv.VerIdx = Math.Max(0, Math.Min(vs.Count - 1, keep));
            if (streams) mv.Detailed = true;
            Use(mv);
        }

        // 2.57.0: chapters and the clear logo, from /library/metadata/<key>?includeChapters=1.
        public static void FillExtras(Movie mv, object m)
        {
            List<Chap> cs = new List<Chap>();
            foreach (object c in Arr(m, "Chapter"))
                cs.Add(new Chap { Title = Str(c, "tag"), Thumb = Str(c, "thumb"), Start = Num(c, "startTimeOffset"), End = Num(c, "endTimeOffset") });
            cs.Sort(delegate(Chap a, Chap b) { return a.Start.CompareTo(b.Start); });
            mv.Chapters = cs;
            foreach (object im in Arr(m, "Image"))
                if (Str(im, "type") == "clearLogo" && Str(im, "url").Length > 0) { mv.Logo = Str(im, "url"); break; }
        }

        // 2.98.0: the details screen's director, writers, cast, ratings and clear logo.
        public static void FillInfo(Movie mv, object m)
        {
            mv.Directors = Tags(m, "Director", 2);
            mv.Writers = Tags(m, "Writer", 3);
            mv.Genres = Tags(m, "Genre", 3).Replace(", ", "  \u00b7  ");
            mv.Studio = Str(m, "studio");
            List<CastM> cast = new List<CastM>();
            foreach (object r in Arr(m, "Role"))
            {
                if (cast.Count >= 8) break;
                string n = Str(r, "tag");
                if (n.Length > 0) cast.Add(new CastM { Name = n, Role = Str(r, "role"), Thumb = Str(r, "thumb") });
            }
            mv.Cast = cast;
            List<Score> sc = new List<Score>();
            foreach (object r in Arr(m, "Rating")) AddScore(sc, Str(r, "image"), Dbl(r, "value"));
            AddScore(sc, Str(m, "ratingImage"), Dbl(m, "rating"));
            AddScore(sc, Str(m, "audienceRatingImage"), Dbl(m, "audienceRating"));
            string[] order = { "rt", "rta", "imdb", "tmdb" };
            sc.Sort(delegate(Score a, Score b) { return Array.IndexOf(order, a.Kind).CompareTo(Array.IndexOf(order, b.Kind)); });
            mv.Scores = sc;
            if (mv.Logo.Length == 0)
                foreach (object im in Arr(m, "Image"))
                    if (Str(im, "type") == "clearLogo" && Str(im, "url").Length > 0) { mv.Logo = Str(im, "url"); break; }
            mv.Info = true;
        }
        static string Tags(object m, string key, int max)
        {
            List<string> l = new List<string>();
            foreach (object t in Arr(m, key)) { string n = Str(t, "tag"); if (n.Length > 0 && !l.Contains(n) && l.Count < max) l.Add(n); }
            return string.Join(", ", l.ToArray());
        }
        static void AddScore(List<Score> sc, string img, double v)
        {
            if (img.Length == 0 || v <= 0) return;
            Score s = new Score();
            string pct = Math.Round(v * 10).ToString(CultureInfo.InvariantCulture) + "%";
            if (img.StartsWith("rottentomatoes://", StringComparison.OrdinalIgnoreCase))
            {
                if (img.IndexOf("ripe", StringComparison.OrdinalIgnoreCase) >= 0 || img.IndexOf("rotten", StringComparison.OrdinalIgnoreCase) >= 0)
                { s.Kind = "rt"; s.Good = img.IndexOf("ripe", StringComparison.OrdinalIgnoreCase) >= 0; }
                else if (img.IndexOf("upright", StringComparison.OrdinalIgnoreCase) >= 0 || img.IndexOf("spilled", StringComparison.OrdinalIgnoreCase) >= 0)
                { s.Kind = "rta"; s.Good = img.IndexOf("upright", StringComparison.OrdinalIgnoreCase) >= 0; }
                else return;
                s.Text = pct;
            }
            else if (img.StartsWith("imdb://", StringComparison.OrdinalIgnoreCase)) { s.Kind = "imdb"; s.Text = v.ToString("0.0", CultureInfo.InvariantCulture); s.Good = true; }
            else if (img.StartsWith("themoviedb://", StringComparison.OrdinalIgnoreCase)) { s.Kind = "tmdb"; s.Text = pct; s.Good = true; }
            else return;
            foreach (Score o in sc) if (o.Kind == s.Kind) return;
            sc.Add(s);
        }

        // 2.92.0: the version of a film played last (by its file's part key), so a film with
        // more than one version opens and resumes on that one. Kept in lastver.txt.
        static Dictionary<string, string> lastVer;
        static string LastVerPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "MediaPlayer", "lastver.txt"); } }
        static void LoadLastVer()
        {
            if (lastVer != null) return;
            lastVer = new Dictionary<string, string>();
            try { foreach (string l in File.ReadAllLines(LastVerPath)) { string[] f = l.Split('\t'); if (f.Length == 2) lastVer[f[0]] = f[1]; } } catch (Exception) { }
        }
        static int LastVer(Movie mv, List<Ver> vs)
        {
            if (vs.Count < 2 || mv.Srv == null) return 0;
            string pk;
            lock (typeof(Plex))
            {
                LoadLastVer();
                if (!lastVer.TryGetValue(mv.Srv.Id + ":" + mv.Key, out pk)) return 0;
            }
            for (int i = 0; i < vs.Count; i++) if (vs[i].PartKey == pk) return i;
            return 0;   // that version is gone: the first
        }
        public static void RememberVer(Movie mv, Ver v)
        {
            if (mv == null || v == null || mv.Srv == null || mv.Versions.Count < 2 || v.PartKey.Length == 0) return;
            lock (typeof(Plex))
            {
                LoadLastVer();
                string k = mv.Srv.Id + ":" + mv.Key, old;
                if (lastVer.TryGetValue(k, out old) && old == v.PartKey) return;
                lastVer[k] = v.PartKey;
                try
                {
                    List<string> lines = new List<string>();
                    foreach (KeyValuePair<string, string> kv in lastVer) lines.Add(kv.Key + "\t" + kv.Value);
                    File.WriteAllLines(LastVerPath, lines.ToArray());
                }
                catch (Exception) { }
            }
        }

        // The chosen version's badges and file.
        public static void Use(Movie mv)
        {
            if (mv.Versions.Count == 0) return;
            Ver v = mv.Versions[mv.VerIdx];
            mv.Res = v.Res; mv.Hdr = v.Hdr; mv.Audio = v.Audio; mv.PartKey = v.PartKey; mv.File = v.File;
            mv.Dovi = v.Dovi;
            mv.Fps = v.Fps;   // 2.139.0
        }

        // 2.139.0: Plex's Media videoFrameRate as a number (0 = not known)
        public static double FpsOf(string t)
        {
            if (string.IsNullOrEmpty(t)) return 0;
            if (t == "NTSC") return 29.97;
            if (t == "PAL") return 25;
            string n = t.TrimEnd('p', 'P', 'i', 'I');
            double d;
            return double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
        }

        // 2.52.1: the format, e.g. "TrueHD Atmos 7.1" (displayTitle is often just the language).
        static string AudioName(object st)
        {
            string codec = Str(st, "codec").ToLowerInvariant(), prof = Str(st, "profile").ToLowerInvariant();
            string all = Str(st, "displayTitle") + " " + Str(st, "extendedDisplayTitle") + " " + Str(st, "title");
            string n;
            if (codec == "truehd") n = "TrueHD";
            else if (codec == "eac3") n = "Dolby Digital+";
            else if (codec == "ac3") n = "Dolby Digital";
            else if (codec == "dca" || codec == "dts") n = prof.Contains("ma") ? "DTS-HD MA" : (prof.Contains("hra") ? "DTS-HD HRA" : "DTS");
            else if (codec == "flac") n = "FLAC";
            else if (codec == "aac") n = "AAC";
            else if (codec.StartsWith("pcm", StringComparison.Ordinal)) n = "PCM";
            else n = codec.ToUpperInvariant();
            if (all.IndexOf("DTS:X", StringComparison.OrdinalIgnoreCase) >= 0 || all.IndexOf("DTS-X", StringComparison.OrdinalIgnoreCase) >= 0) n = "DTS:X";
            else if (all.IndexOf("Atmos", StringComparison.OrdinalIgnoreCase) >= 0) n += " Atmos";
            string lay = Str(st, "audioChannelLayout");
            int p = lay.IndexOf('(');
            if (p > 0) lay = lay.Substring(0, p);
            if (lay.Length == 0 || !char.IsDigit(lay[0]))
            {
                long ch = Num(st, "channels");
                lay = ch == 8 ? "7.1" : ch == 6 ? "5.1" : ch == 2 ? "2.0" : ch == 1 ? "1.0" : "";
            }
            return (n + " " + lay).Trim();
        }
    }

    // 2.123.0: the graphics card's temperature and fan speed for the Info card, read every
    // 2 s on a timer thread through NVIDIA's management library (nvml.dll, installed with the
    // driver). Read-only: nothing here changes the card. No NVIDIA card or no nvml.dll: no row.
    static class GpuTemp
    {
        [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] static extern int nvmlInit();
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] static extern int nvmlDeviceGetHandleByIndex(uint index, out IntPtr device);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint temp);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint speed);

        static System.Threading.Timer timer;
        static IntPtr dev = IntPtr.Zero;
        static volatile int state;                 // 0 not started, 1 running, 2 unavailable
        static volatile int tempC = -1, fanPct = -1;
        static readonly object gate = new object();

        static void Poll(object o)
        {
            lock (gate) PollLocked();
        }

        static void PollLocked()
        {
            if (state == 2) return;
            try
            {
                if (dev == IntPtr.Zero)
                {
                    if (nvmlInit() != 0 || nvmlDeviceGetHandleByIndex(0, out dev) != 0 || dev == IntPtr.Zero) { dev = IntPtr.Zero; Stop(); return; }
                }
                uint t, f;
                tempC = nvmlDeviceGetTemperature(dev, 0, out t) == 0 ? (int)t : -1;   // 0 = NVML_TEMPERATURE_GPU
                fanPct = nvmlDeviceGetFanSpeed(dev, out f) == 0 ? (int)f : -1;
            }
            catch (Exception) { Stop(); }
        }

        static void Stop()
        {
            state = 2; tempC = -1; fanPct = -1;
            if (timer != null) { timer.Dispose(); timer = null; }   // called with gate held
        }

        // 2.123.0: a fresh reading now (for the F11 log), whatever the Info card has done.
        public static string ReadNow()
        {
            lock (gate) PollLocked();
            return Text();
        }

        // "62 °C, fan 35%", or "" when there is nothing to show.
        public static string Text()
        {
            if (state == 0)
                lock (gate)
                    if (state == 0) { state = 1; timer = new System.Threading.Timer(Poll, null, 0, 2000); }
            int t = tempC, f = fanPct;
            if (t < 0) return "";
            return t.ToString(CultureInfo.InvariantCulture) + " \u00B0C" + (f >= 0 ? ", fan " + f.ToString(CultureInfo.InvariantCulture) + "%" : "");
        }
    }

    sealed class MediaPlayer : Form
    {
        // ---- what the host (ClipGuard's control form) gives us ----------------------
        public interface IHost
        {
            int LookAheadFrames();
            void MediaClosed();
        }
#if PLAYER
        // 2.64.1: the player's ClipGuard tab, source and FSRCNNX.
        public interface IPlayerHost
        {
            void SetPlayerSource(int src);   // 0 none, 1 Media Player, 2 Video Processor
            void SetCaptureFiles(bool on);   // public 1.14.0: Capture sound This PC: capture works like files
            int TabRowCount();
            string TabRowName(int i);
            string TabRowValue(int i);
            void TabRowStep(int i, int dir);
            int NeuralUpscaler();             // 2.85.0: 0 none, 1 FSRCNNX, 2 ArtCNN C4F32
            void SetNeuralUpscaler(int v);
            bool Ssr();                       // 2.85.0: SSimSuperRes
            void SetSsr(bool on);
            int OutGamma();                   // 2.88.1: 0 = 2.2, 1 = 2.4, 2 = BT.1886
            void SetOutGamma(int v);
            int DepthLevel();                 // 2.94.0: Depth 0-100 (0 off)
            void SetDepthLevel(int v);
            void SetProjector(int v);
            int DbleStrength();               // 2.101.0: Titan DBLE High / Low strength 0-100 (-1 in Universal)
            void SetDbleStrength(int v);
            int ProjectorMode();              // 2.101.0: 0 Universal, 1 Titan DBLE High, 3 Titan DBLE Low         // 2.100.0: the startup greeting (0 Universal, 1 Titan DBLE High)
            bool Fel();                       // 2.87.0 (Test only): Dolby Vision P7 FEL
            int DoviEl();                     // 2.89.0 (Test only): the playing file's Dolby Vision EL, 1 MEL, 2 FEL
            void SetFel(bool on);
            bool ClipGuardBanner();           // 2.87.1: is the top banner up
            void SendLog();                   // 2.267.0: save and send a log, as F11 (for the tablet app)
            void ToggleClipGuardBanner();     // 2.83.0: F6, from the Home button
        }
        IPlayerHost PHost { get { return host as IPlayerHost; } }
#endif

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mod, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);   // 2.144.0
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        const int WM_HOTKEY = 0x0312;
        const uint MOD_NOREPEAT = 0x4000;
        const int HK_F4 = 101, HK_L = 102, HK_R = 103, HK_ENTER = 104, HK_ESC = 105;

        // 2.75.0: the colours come from the theme (Settings > Theme). "Yellow" is the theme's
        // highlight; focus always has a white outline as well.
        static Color Bg = Color.FromArgb(14, 15, 18), Grey = Color.FromArgb(167, 171, 179), Card = Color.FromArgb(34, 37, 43),
            Yellow = Color.FromArgb(255, 212, 0), Dim = Color.FromArgb(42, 45, 51);
        static readonly string[] ThemeNames = { "Midnight", "Cinema", "Ocean", "Graphite", "High Contrast", "Slate" };   // 2.173.0: + Slate (the new look)
        static readonly Color[][] Themes = {
            // background, card, dim, grey text, highlight
            new[] { Color.FromArgb(14, 15, 18), Color.FromArgb(34, 37, 43), Color.FromArgb(42, 45, 51), Color.FromArgb(167, 171, 179), Color.FromArgb(255, 212, 0) },
            new[] { Color.FromArgb(10, 6, 6), Color.FromArgb(72, 18, 22), Color.FromArgb(52, 22, 24), Color.FromArgb(196, 172, 172), Color.FromArgb(255, 212, 0) },
            new[] { Color.FromArgb(6, 12, 24), Color.FromArgb(22, 44, 82), Color.FromArgb(28, 40, 64), Color.FromArgb(168, 184, 208), Color.FromArgb(240, 244, 255) },
            new[] { Color.FromArgb(12, 12, 12), Color.FromArgb(40, 40, 40), Color.FromArgb(50, 50, 50), Color.FromArgb(160, 160, 160), Color.FromArgb(236, 236, 236) },
            new[] { Color.FromArgb(0, 0, 0), Color.FromArgb(22, 22, 22), Color.FromArgb(70, 70, 70), Color.FromArgb(220, 220, 220), Color.FromArgb(255, 220, 0) },
            new[] { Color.FromArgb(13, 16, 22), Color.FromArgb(21, 26, 34), Color.FromArgb(30, 38, 51), Color.FromArgb(169, 178, 192), Color.FromArgb(90, 169, 255) } };
        static int themeIdx;
        static void ApplyTheme(int i)
        {
            themeIdx = Math.Max(0, Math.Min(Themes.Length - 1, i));
            Color[] t = Themes[themeIdx];
            Bg = t[0]; Card = t[1]; Dim = t[2]; Grey = t[3]; Yellow = t[4];
        }
        static readonly Color[] Tones = { Color.FromArgb(43, 58, 85), Color.FromArgb(74, 46, 46), Color.FromArgb(46, 74, 58), Color.FromArgb(74, 65, 48), Color.FromArgb(58, 46, 74), Color.FromArgb(46, 63, 74) };
        const int WebPort = 13579;

        readonly IHost host;
        readonly string appDir, seedIni, workRoot, cacheDir;
        string token = "", choice = "all";        // choice: "all" or a server's id
        List<Server> servers = new List<Server>();
        int unpluggedDelay = 100;
#if PLAYER
        // 2.56.0: the player's own lip-sync delay (its picture latency is not Unplugged's).
        const string DelayKey = "PlayerDelay";
        const int DelayMin = -500, DelayDefault = 0;
#else
        const string DelayKey = "UnpluggedDelay";
        const int DelayMin = 0, DelayDefault = 100;
#endif
        static int ClampDelay(int d) { return Math.Max(DelayMin, Math.Min(1000, d)); }

        enum Screen2 { Busy, SignIn, Home, Movies, Details, Settings, VP, Picture, ClipGuard, Shows, Show, Starting, Power }
#if STANDALONE
        const string AppName = "ClipGuard Media Player";
#else
        const string AppName = "ClipGuard+ Media Player";
#endif
        // 2.64.0: the Player has Video Processor (capture) and Picture (its own settings) tabs.
#if PLAYER
        // 2.73.0: Power, the only way to close the player (or shut the PC down).
        // 2.183.0: Picture and Settings are one tab, named Settings: the page with the sections on the left (Screen2.Picture);
        // the old Settings rows are sections of it (Sound, Plex, Remote & Receiver, Player, Video Processor)
        const int TabTV = 2, TabVP = 3, TabPicture = 4, TabClipGuard = -1, TabSettings = 4, TabPower = 5, TabCount = 6;   // 2.174.0: ClipGuard is two sections of Picture now, not a tab
        static readonly string[] TabNames = { "Home", "Movies", "TV Shows", "Video Processor", "Settings", "Power" };
#else
        const int TabTV = -1, TabVP = -1, TabPicture = -1, TabClipGuard = -1, TabSettings = 2, TabPower = -1, TabCount = 3;
        static readonly string[] TabNames = { "Home", "Movies", "Settings" };
#endif
        Screen2 TabScreen(int t)
        {
            if (t == 0) return Screen2.Home;
            if (t == 1) return Screen2.Movies;
            if (t == TabTV) return Screen2.Shows;
            if (t == TabVP) return Screen2.VP;
            if (t == TabPicture) return Screen2.Picture;
            if (t == TabClipGuard) return Screen2.ClipGuard;
            if (t == TabPower) return Screen2.Power;
            return Screen2.Settings;
        }
        Screen2 scr = Screen2.Busy;
        // 2.183.0: where "Settings" is: the Player's page with the sections (the old Picture tab), else the plain list
#if PLAYER
        static Screen2 SetScreen { get { return Screen2.Picture; } }
#else
        static Screen2 SetScreen { get { return Screen2.Settings; } }
#endif
        Screen2 detailsFrom = Screen2.Home;
        string busyText = "Starting the Media Player...";
        string message = "";
        // 2.63.0: Learn remote
        string[] remote;                 // learned buttons ([Remote] in clipguard.ini)
        bool learning;
        int learnIdx;
        string[] learnMap;
        string learnNote = "";
        DateTime learnDeadline;
        System.Windows.Forms.Timer learnTimer;
        const int LearnSkipMs = 8000;
        int tab = 0;               // 0 Home, 1 Movies, 2 Settings
        bool navFocus = false;
        int homeRow = 0;
        int[] homeCol = new int[4], homeScroll = new int[4];   // 2.71.0: four rows (Next Up, Recently Added TV)
        int gridIdx = 0, gridScroll = 0;
        int detBtn = 0;
        int setIdx = 0;
        Movie det;

        List<Movie> movies = new List<Movie>(), cont = new List<Movie>(), recent = new List<Movie>();
        List<Movie> shows = new List<Movie>();   // 2.68.0: TV shows
        List<Movie> nextUp = new List<Movie>(), recentTv = new List<Movie>();   // 2.71.0: Home's TV rows
        Screen2 showFrom = Screen2.Shows;
        int showIdx = 0, showScroll = 0;

        // Sign-in
        string pinCode = "";
        long pinId;
        bool[,] qr;
        System.Windows.Forms.Timer pinTimer;

        // Images
        readonly Dictionary<string, Image> imgs = new Dictionary<string, Image>();
        readonly LinkedList<string> imgOrder = new LinkedList<string>();
        readonly Stack<string> imgWant = new Stack<string>();
        readonly HashSet<string> imgPending = new HashSet<string>();
        readonly Dictionary<string, Server> imgSrv = new Dictionary<string, Server>();
        readonly object imgLock = new object();
        Thread imgThread;
        volatile bool closing;

        // Playing
        Process player;
        Movie playing;
        volatile int tabSt, tabWhy, tabCur, tabTemp;   // 2.266.0: the laser loop's DBLE+ state, for the tablet app (as ViewShared.dpOn / dpWhy / dpCur / dpTemp)
        DateTime playStarted = DateTime.MinValue;   // 2.89.0
        bool lipSync;
        const double ValAfterMs = -33;   // 2.244.17: the Valerion's (metered, LALD-DESIGN 11)
        double DpAfter() { return LaserDevice() == 1 ? ValAfterMs : DpAfterMs; }
        const double DpAfterMs = -5;   // 2.244.9: DBLE+'s level is due this long after its frame's refresh (first value, from one phone video: not final)
        volatile bool laserGrey;   // 2.244.8 (private): the grey laser test plays (ViewShared.dpTest)
        volatile int dpTestMs;   // 2.244.13: the grey laser test's own ms on top of DpAfterMs (Up / Down); films never use it
        int lipDelta;
        long lastPos = -1, lastDur;
        int lastState = -1;
        DateTime nextTimeline = DateTime.MinValue;
        System.Windows.Forms.Timer playTimer;
        volatile bool polling;

        public MediaPlayer(IHost host, string appDir, string seedIni, string workRoot)
        {
            this.host = host;
            this.appDir = appDir;
            this.seedIni = seedIni;
            this.workRoot = workRoot;
            cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "PlexCache");
            try { Directory.CreateDirectory(cacheDir); } catch (Exception) { }

            int th;
            if (Ini("ThemeLook", "") != "2") { SetIni("Theme", "5"); SetIni("ThemeLook", "2"); }   // 2.173.0: the new look once (Slate); Settings > Theme still changes it
            ApplyTheme(int.TryParse(Ini("Theme", "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out th) ? th : 0);   // 2.75.0
#if PLAYER && PUBLIC
            CarryFrom1x();   // public 2.0.0
#endif
#if PLAYER && TEST
            ApplyDvTunnel();   // 2.122.0
#endif
#if PLAYER && TEST
            ApplyLowLatency();   // 2.126.0
#endif
            BackColor = Bg;
            Plex.ClientId = Ini("PlexClientId", "");
            if (Plex.ClientId.Length < 8) { Plex.ClientId = Guid.NewGuid().ToString(); SetIni("PlexClientId", Plex.ClientId); }
            token = Ini("PlexToken", "");
            choice = Ini("PlexServerChoice", "all");
            if (choice.Length == 0) choice = "all";
            int d;
            unpluggedDelay = DelayDefault;
            if (int.TryParse(Ini(DelayKey, DelayDefault.ToString(CultureInfo.InvariantCulture)), NumberStyles.Integer, CultureInfo.InvariantCulture, out d)) unpluggedDelay = ClampDelay(d);
            remote = Remote.Load(seedIni);

            Text = "ClipGuard Media Player";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = UnpluggedScreen().Bounds;   // real pixels: ClipGuard is DPI aware in the Test build (2.52.1)
            BackColor = Bg;
            TopMost = true;
            WindowStyle(this);   // 1.4.0: full screen, or a normal window (Settings > Windowed)
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

            playTimer = new System.Windows.Forms.Timer();
            playTimer.Interval = 1000;
            playTimer.Tick += delegate { PlayTick(); FileInfoTick(); };
#if PLAYER
            playTimer.Tick += delegate { if (paused && playing != null && DateTime.Now < pausedRedrawUntil) UnpluggedSettings.Redraw(); };   // 2.102.0
#endif
#if PLAYER
            UnpluggedSettings.ExpertOn = () => Ini("MenuExpert", "0") == "1";   // 2.190.0
            if (PHost != null) { IPlayerHost ph = PHost; UnpluggedSettings.GetFsr = ph.NeuralUpscaler; UnpluggedSettings.SetFsr = ph.SetNeuralUpscaler; }
#if PLAYER
            UnpluggedSettings.GetCg = ChromaCg;   // 2.111.0
            UnpluggedSettings.GetSsim = SsimDown;   // 2.114.0
            UnpluggedSettings.SetSsim = delegate(int v) { SetIni("SsimDown", v == 1 ? "1" : "0"); PublishView(); };
            UnpluggedSettings.SetCg = delegate(int v) { SetIni("ChromaGuided", Math.Max(0, Math.Min(2, v)).ToString(CultureInfo.InvariantCulture)); PublishView(); };
#endif
            // 2.66.0: the LUT moved from ClipGuard's LUT row to Picture > Calibration LUT; the
            // Titan / Valerion LUT that was chosen there is chosen here, once.
            try
            {
                if (Ini("LutMoved", "0") != "1")
                {
                    SetIni("LutMoved", "1");
                    string cg = Native.ReadIni(seedIni, "ClipGuard", "Lut", "0").Trim();
                    string want = cg == "1" ? "titan.cube" : (cg == "2" ? "valerion.cube" : "");
                    if (want.Length > 0 && UnpluggedSettings.LutFile().Length == 0)
                    {
                        string f = LutChoices().Find(delegate(string x) { return string.Equals(Path.GetFileName(x), want, StringComparison.OrdinalIgnoreCase); });
                        if (f != null) UnpluggedSettings.SetLut(f);
                    }
                }
            }
            catch (Exception) { }
#if STANDALONE
            // 2.67.0: a Titan / Valerion LUT chosen from ClipGuard's old folders is used from the
            // Calibration folder (the first start copied it there), so nothing outside is needed.
            try
            {
                string cur = UnpluggedSettings.LutFile();
                if (cur.Length > 0 && !string.Equals(Path.GetDirectoryName(cur), CalDir, StringComparison.OrdinalIgnoreCase))
                {
                    string mine = Path.Combine(CalDir, Path.GetFileName(cur));
                    if (!File.Exists(mine) && File.Exists(cur)) File.Copy(cur, mine);
                    if (File.Exists(mine)) UnpluggedSettings.SetLut(mine);
                }
            }
            catch (Exception) { }
#endif
            // 2.63.6: the player keeps the keyboard. When another program's window takes it
            // while the player covers the screen, it comes back (not while a panel is open).
            focusTimer = new System.Windows.Forms.Timer();
            focusTimer.Interval = 300;
            focusTimer.Tick += delegate { SignInTop(); KeepFocus(); MenuAudioTick(); T48Tick(); LibraryWatchTick(); };   // 2.86.1: menu sound stream; 2.129.0: the 48 Hz test; 2.152.0: new films
            focusTimer.Start();
#endif

            imgThread = new Thread(ImgLoop);
            imgThread.IsBackground = true;
            imgThread.Start();
        }

        System.Windows.Forms.Timer focusTimer;
        bool panelOpen;
#if PLAYER

        // 2.0.2 (an AVS report on 1.20.0): on the Plex sign-in screen the player is not always on top and doesn't take the keyboard
        // back, so a browser on the same PC can be used to sign in. As before on every other screen.
        void SignInTop() { bool want = !Windowed() && scr != Screen2.SignIn; if (TopMost != want) TopMost = want; }

        void KeepFocus()
        {
            if (panelOpen || scr == Screen2.SignIn) return;   // 2.0.2: not on the Plex sign-in screen (a browser on this PC signs in)
            Form want = (video != null && video.Visible) ? (Form)video : (Visible ? (Form)this : null);
            if (want == null || !want.IsHandleCreated) return;
            IntPtr fg = GetForegroundWindow();
            uint pid = 0;
            if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out pid);
            bool overlayHasIt = ovl != null && ovl.IsHandleCreated && fg == ovl.Handle;
            if (!overlayHasIt && fg != IntPtr.Zero && pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) return;
            if (overlayHasIt) { SetForegroundWindow(want.Handle); want.Activate(); return; }
            // 2.144.0: Windows refuses SetForegroundWindow from a program that isn't in front, so
            // join the front window's input for the call and tap Alt first (both usual ways past it).
            uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out pid) : 0, me = GetCurrentThreadId();
            bool joined = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
            try
            {
                keybd_event(0x12, 0, 0, UIntPtr.Zero);       // Alt down
                keybd_event(0x12, 0, 2, UIntPtr.Zero);       // Alt up
                BringWindowToTop(want.Handle);
                SetForegroundWindow(want.Handle);
                want.Activate();
            }
            finally { if (joined) AttachThreadInput(me, fgThread, false); }
            IntPtr now = GetForegroundWindow();
            uint nowPid = 0;
            if (now != IntPtr.Zero) GetWindowThreadProcessId(now, out nowPid);
            bool ok = now == want.Handle || nowPid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            string who = "";
            if (!ok) { try { who = nowPid != 0 ? System.Diagnostics.Process.GetProcessById((int)nowPid).ProcessName : "no window"; } catch (Exception) { who = "pid " + nowPid; } }
            if (ok) { if (focusMissWho != null) { PlayerLog.Write("[FOCUS] got it back from " + focusMissWho); focusMissWho = null; } }
            else if (who != focusMissWho) { PlayerLog.Write("[FOCUS] couldn't take the focus: " + who + " has it"); focusMissWho = who; }
        }
        string focusMissWho;
#endif

        // The settings panel owned by this window (a visible top-level window it owns).
        static IntPtr OwnedPanel(IntPtr owner)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (IsWindowVisible(h) && GetWindow(h, 4 /* GW_OWNER */) == owner) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // ---- settings in clipguard.ini next to ClipGuard.exe ([MediaPlayer]) --------
        string Ini(string key, string def) { return Native.ReadIni(seedIni, "MediaPlayer", key, def).Trim(); }

        // 2.163.0: the TITAN laser test row (TitanLaser, below)
        volatile string laserState = "";
        volatile bool laserBusy;
        int TitanTestMethod() { int v; return int.TryParse(Ini("TitanTestMethod", "0"), out v) && v >= 0 && v < TitanLaser.MethodNames.Length ? v : 0; }   // 2.164.1
        void LaserAdbKey()
        {
            int method = TitanTestMethod();
            if (laserBusy) return;
            laserBusy = true;
            bool val = LaserDevice() == 1;
            string adb = AdbPath();
            laserState = "Connecting to the " + PjName + "...";
            Thread t = new Thread(() =>
            {
                try { string why0 = LaserEnsure(adb, s2 => { laserState = s2; PjRepaint(); });   // 2.168.7
                    laserState = why0 ?? TitanLaser.Test(adb, LaserIp(), method, s2 => { laserState = s2; PjRepaint(); }, val); }
                catch (Exception ex) { laserState = "Failed: " + ex.Message; TitanLaser.Log("test failed: " + ex); }
                finally { laserBusy = false; PjRepaint(); }
            });
            t.IsBackground = true;
            t.Start();
        }

#if PLAYER
        bool FilmHeld()
        {
            if (playing != null) return paused || OverlayWanted();
            return false;
        }
#endif
        // 2.168.2: the shortest black that is switched: Auto (0) = long enough for the light to be back for the
        // picture (about 0.8 s), or 200-600 ms (shorter blacks switch too; the next shot starts dark for a moment)
        // 2.168.8: per projector (Valerion's key ends in V), up to 1.5 s
        static readonly int[] LaserShortSteps = { 0, 200, 300, 400, 500, 600, 700, 800, 1000, 1200, 1500 };
        int LaserShort() { int v; return int.TryParse(Ini(LK("LaserShort"), "300"), out v) && Array.IndexOf(LaserShortSteps, v) >= 0 ? v : 300; }   // 2.168.3: default 0.3 s
        int LaserMode() { int v; return int.TryParse(Ini("LaserOff", "0"), out v) && v >= 0 && v <= 2 ? v : 0; }
        // 2.165.0: the look-ahead used (0-6 frames, default 6) and the shortest black that turns the light off
        // (1-5 s, default 2): the TITAN's screen off takes about 0.4-0.6 s and on 0.5-0.8 s (2.164.2's test)
        // 2.166.0: how early on and off are sent: Auto (0) = the TITAN's own call times, measured as it
        // plays (start: on 650 ms, off 450 ms), or a fixed 200-1000 ms in steps of 50
        // 2.167.4: off goes out at the first black frame (0 ms early) and on 450 ms early by default, from
        // DeusJon's 240 fps camera measurements on the TITAN (laser off reaches the screen almost at once,
        // laser on about 0.45 s; the command's answer takes about 0.6 s, so timing from the answer was early).
        // Off: 0-1000 ms. On: Auto (-1, the answer times as learned) or 0-1000 ms.
        // 2.167.6: defaults from ClipGuard Meter J (13:42): light on 542 ms after a picture sent at the same moment
        // (+-64), light off 244 ms before it (+-84). On 650 ms early, off 350 ms late: on lands ~110 ms before the
        // picture, off ~100 ms into the black, nearly always. New ini keys, so these defaults take effect.
        int LaserOnSet() { int v; return int.TryParse(Ini("LaserOnTime2", "650"), out v) && (v == -1 || (v >= 0 && v <= 1000)) ? v : 650; }
        // 2.167.5: off can also be late (negative): the TITAN's light goes off about 0.15-0.2 s before a picture
        // sent at the same moment (ClipGuard Meter's J test), so off waits until 250 ms of the black has been
        // shown by default, landing late rather than early. -500 (late) to 1000 (early) ms.
        // 2.168.3: off is set in whole frames (negative = late), what the renderer works in: no rounding.
        // Default 2 frames late (what "50 ms late" really was at 24p, rounded up to 2 frames, and looked right).
        // 2.168.6: which projector: 0 TITAN, 1 Valerion; its address; the timing rows are kept per projector (Valerion's keys end in V)
        int LaserDevice() { return Ini("LaserDevice", "0") == "1" ? 1 : 0; }
        // 2.168.7: the address: fixed in clipguard.ini (TitanAdbIp / ValerionAdbIp), else the one found on the network
        string PjName { get { return LaserDevice() == 1 ? "Valerion" : "TITAN"; } }
        string FoundKey { get { return LaserDevice() == 1 ? "ValerionFoundIp" : "TitanFoundIp"; } }
        string LaserManualIp() { return Ini(LaserDevice() == 1 ? "ValerionAdbIp" : "TitanAdbIp", ""); }
        string LaserIp() { string m = LaserManualIp(); return m.Length > 0 ? m : Ini(FoundKey, ""); }
        volatile string pjSearch = "";
        // 2.0.2 (an AVS report on 1.20.0): Right on Projector address: the address is typed in the menu; and a search started from
        // the menu that finds nothing shows the steps to do on the projector. pjDlg: 0 none, 1 typing the address, 2 the steps
        int pjDlg;
        string pjDlgIp = "", pjDlgWhy = "";
        string ManualKey { get { return LaserDevice() == 1 ? "ValerionAdbIp" : "TitanAdbIp"; } }
        // 2.232.0: the ClipGuard Laser app (dblefix/companion): install / remove from the menu, state for the menu row
        volatile string laserAppBusy = "";   // what the row shows after Right / Left (the step, then the result)
        volatile bool laserAppRun;
        DateTime laserAppShown = DateTime.MinValue;
        string LaserAppText()
        {
            if (laserAppBusy.Length > 0 && (laserAppRun || DateTime.Now < laserAppShown)) return laserAppBusy;
            if (LaserDevice() == 1) return !DpOf(1) ? "Valerion: starts by itself with EBL+" : LaserApp.Path_ == 1 ? "Valerion: working, " + LaserApp.LastMs.ToString("0", CultureInfo.InvariantCulture) + " ms" : "Valerion: not answering yet (Right: start it again)";   // 2.244.17
            if (Ini("LaserApp", "0") != "1") return "Not installed (Right: install)";
            if (LaserApp.Path_ == 1) return "Working, " + LaserApp.LastMs.ToString("0", CultureInfo.InvariantCulture) + " ms";
            if (LaserApp.Path_ == 2) return "Installed, not answering: ADB in use";
            return "Installed (not used yet)";
        }
        // 2.269.0: the Settings row "Copy picture settings into Game mode" (TitanLaser.GameCopy), on its own thread; the row shows the result
        volatile string gameCopyMsg = ""; volatile bool gameCopyRun, gameCopyBack; DateTime gameCopyShown = DateTime.MinValue;
        void GameIniLoad()
        {
            if (TitanLaser.GmFilmSave != null) return;
            TitanLaser.GmFilm = Ini("TitanFilmPicture", ""); TitanLaser.GmStock = Ini("TitanGameStock", ""); TitanLaser.GmOn = Ini("TitanGameCopied", "0") == "1";   // 2.270.0: + the Game picture's own values, and whether the copy is the current state
            TitanLaser.GmStockSave = delegate (string s) { SetIni("TitanGameStock", s); }; TitanLaser.GmOnSave = delegate (bool on) { SetIni("TitanGameCopied", on ? "1" : "0"); };
            TitanLaser.GmFilmSave = delegate (string s) { SetIni("TitanFilmPicture", s); };
        }
        void GameCopyKey(bool back)
        {
            if (gameCopyRun) return;
            GameIniLoad();
            gameCopyRun = true; gameCopyBack = back; gameCopyMsg = back ? "Putting the stock Game picture back ..." : "Copying ..."; PjRepaint();
            Thread t = new Thread(delegate ()
            {
                string msg;
                try { msg = back ? TitanLaser.GameRestore() : TitanLaser.GameCopy(); } catch (Exception ex) { msg = "Game mode copy: " + ex.Message; }
                gameCopyMsg = msg; gameCopyShown = DateTime.Now.AddSeconds(20); gameCopyRun = false; PjRepaint();
            });
            t.IsBackground = true; t.Start();
        }
        void LaserAppKey(int dir)
        {
            if (laserAppRun) return;
            if (LaserDevice() != 0) { valAppUp = false; laserAppBusy = DpOf(1) ? "Valerion: starting it again ..." : "Valerion: turn EBL+ on, it starts by itself"; laserAppShown = DateTime.Now.AddSeconds(5); PjRepaint(); return; }   // 2.244.17
            laserAppRun = true;
            laserAppBusy = dir > 0 ? "Installing ..." : "Removing ...";
            PjRepaint();
            Thread t = new Thread(delegate ()
            {
                string msg;
                try { msg = dir > 0 ? LaserAppInstall() : LaserAppRemove(); }
                catch (Exception ex) { msg = "Laser app: " + ex.Message; }
                TitanLaser.Log(msg);
                laserAppBusy = msg;
                laserAppShown = DateTime.Now.AddSeconds(15);
                laserAppRun = false;
                PjRepaint();
            });
            t.IsBackground = true;
            t.Start();
        }
        // 2.244.17: the Valerion: our program (ClipGuardValerion.jar) is copied over and started through the debugging connection, with the
        // rights that has (app_process): nothing is installed. Once for each connection, with a new key each time. Null when it answers.
        volatile bool valAppUp;
        string ValAppStart()
        {
            string jar = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ClipGuardValerion.jar");
            if (!File.Exists(jar)) return "ClipGuardValerion.jar is missing from the player folder";
            // 2.250.5: asked again right before the copy: 24 Dec 06:41 the player, set to Valerion at the power-on pick, copied this
            // program to the TITAN (its log said "model: XGIMI TITAN Noir Max" just before). Only a Valerion gets it.
            string pm = TitanLaser.AdbRun("shell getprop ro.product.model", 5000) ?? "";
            if (pm.IndexOf("VisionMaster", StringComparison.OrdinalIgnoreCase) < 0 && pm.IndexOf("VALERION", StringComparison.OrdinalIgnoreCase) < 0)
            {
                TitanLaser.Log("Valerion program NOT copied: the connected projector is \"" + pm.Trim() + "\", not a Valerion");
                return "the connected projector isn't a Valerion (" + pm.Trim() + ")";
            }
            byte[] kb = new byte[16];
            using (System.Security.Cryptography.RandomNumberGenerator rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(kb);
            string key = BitConverter.ToString(kb).Replace("-", "").ToLowerInvariant();
            LaserApp.Close();
            string r = TitanLaser.AdbRun("push \"" + jar + "\" /data/local/tmp/clipguard-valerion.jar", 15000);
            if (r.IndexOf("pushed", StringComparison.OrdinalIgnoreCase) < 0) return "it couldn't be copied over: " + (r.Length > 0 ? r : "no answer");
            TitanLaser.AdbRun("shell pkill -f '[V]alerionLaser'", 5000);   // on its own: it would match the next line's own shell
            TitanLaser.AdbRun("shell \"CLASSPATH=/data/local/tmp/clipguard-valerion.jar nohup app_process /system/bin ValerionLaser --es key " + key + " </dev/null >/dev/null 2>&1 &\"", 8000);
            SetIni("LaserAppKeyV", key);
            LaserApp.Key = key;
            string why = "no answer";
            for (int i = 0; i < 12 && why != null && !closing; i++) { Thread.Sleep(250); LaserApp.Retry(); why = LaserApp.Ping(); }
            return why;
        }
        string LaserAppInstall()
        {
            TitanLaser.Log("Laser app: install started");
            if (!TitanLaser.Ready || TitanLaser.Valerion) return "Laser app: the TITAN isn't connected over ADB, so it can't be installed";
            string apk = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ClipGuardLaser.apk");
            if (!File.Exists(apk)) return "Laser app: ClipGuardLaser.apk is missing from the player folder";
            // 2.244.7: a new key at every install (the one before stops working); saved once the app has been started with it
            byte[] kb = new byte[16];
            using (System.Security.Cryptography.RandomNumberGenerator rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(kb);
            string key = BitConverter.ToString(kb).Replace("-", "").ToLowerInvariant();
#if PLAYER
            DpLetGo();   // 2.244.0: the old app gives the laser back before it is replaced
#endif
            LaserApp.Close();
            string r = TitanLaser.AdbRun("install -r \"" + apk + "\"", 90000);
#if PLAYER
            dpStop = false;
#endif
            if (r.IndexOf("Success", StringComparison.OrdinalIgnoreCase) < 0) return "Laser app: install failed: " + (r.Length > 0 ? r : "no answer");
            // keep it running in the background (not stopped to save power), then start it with the key
            TitanLaser.AdbRun("shell dumpsys deviceidle whitelist +com.clipguard.laser", 8000);
            r = TitanLaser.AdbRun("shell am start-foreground-service -n com.clipguard.laser/.LaserService --es key " + key, 8000);
            if (r.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0) return "Laser app: installed, but it didn't start: " + r;
            SetIni("LaserAppKey", key);
            SetIni("LaserApp", "1");
            TitanLaser.Log("Laser app: paired with a new key");
            LaserApp.Key = key; LaserApp.On = true; LaserApp.Retry();
            Thread.Sleep(1500);
            // the check doesn't touch the projector: connect, ping, read the app's log
            string ping = LaserApp.Ping();
            return ping == null ? "Laser app installed and working (it answers from the projector)" : "Laser app installed, but it isn't answering yet: " + ping + " (ADB is used meanwhile; see laser.log)";
        }
        string LaserAppRemove()
        {
            TitanLaser.Log("Laser app: remove started");
#if PLAYER
            DpLetGo();   // 2.244.0: the laser back first
#endif
            LaserApp.On = false; LaserApp.Close();
            SetIni("LaserApp", "0");
#if PLAYER
            dpStop = false;
#endif
            if (!TitanLaser.Ready || TitanLaser.Valerion) return "Laser app: turned off here; the TITAN isn't connected, so it's still on the projector (remove it there under Apps, or here again later)";
            string r = TitanLaser.AdbRun("uninstall com.clipguard.laser", 30000);
            return r.IndexOf("Success", StringComparison.OrdinalIgnoreCase) >= 0 ? "Laser app removed from the projector" : "Laser app: turned off here; uninstall answered: " + (r.Length > 0 ? r : "nothing");
        }

        // adb.exe: next to the player if there, else Google's platform tools, downloaded once into
        // %LOCALAPPDATA%\ClipGuard\adb the first time the TITAN is used (not shipped with the player)
        internal static string AdbDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "adb"); } }
        internal static string AdbPath()
        {
            string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "adb", "adb.exe");
            return File.Exists(local) ? local : Path.Combine(AdbDir, "adb.exe");
        }
        internal static string AdbDownload(Action<string> state)
        {
            string zip = Path.Combine(Path.GetTempPath(), "cg-platform-tools-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                state("Downloading adb from Google (once)...");
                TitanLaser.Log("adb: downloading Google's platform tools");
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (WebClient wc = new WebClient()) wc.DownloadFile("https://dl.google.com/android/repository/platform-tools-latest-windows.zip", zip);
                Directory.CreateDirectory(AdbDir);
                using (System.IO.Compression.ZipArchive za = System.IO.Compression.ZipFile.OpenRead(zip))
                {
                    foreach (string n in new[] { "adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll", "NOTICE.txt" })
                    {
                        System.IO.Compression.ZipArchiveEntry e = za.GetEntry("platform-tools/" + n);
                        if (e != null) System.IO.Compression.ZipFileExtensions.ExtractToFile(e, Path.Combine(AdbDir, n), true);
                        else if (n != "NOTICE.txt") return n + " was not in Google's download";
                    }
                }
                TitanLaser.Log("adb: ready in " + AdbDir);
                return null;
            }
            catch (Exception ex) { TitanLaser.Log("adb: download failed: " + ex.Message); return "could not download adb from Google (" + ex.Message + ")"; }
            finally { try { File.Delete(zip); } catch (Exception) { } }
        }
        volatile string pjWrongSaid = "";   // 1.17.0: the other projector already pointed out on screen
        volatile int valMax;   // 0 not looked at yet, 1 the projector has the VisionMaster Max's laser table, 2 another one: EBL+ stays off
        // Connects to the chosen projector: the remembered address first, else searches the network. Null when ready.
        string LaserEnsure(string adb, Action<string> state)
        {
            if (!File.Exists(adb)) { string dw = AdbDownload(state); if (dw != null) return dw; adb = AdbPath(); }
            bool val = LaserDevice() == 1;
            string ip = LaserIp();
            if (ip.Length > 0)
            {
                state("Connecting to the " + PjName + " at " + ip + "...");
                string why = TitanLaser.Open(adb, ip, val);
                if (why == null) return null;
                if (LaserManualIp().Length > 0) return why;
                SetIni(FoundKey, "");
            }
            state("Looking for the " + PjName + " on the network...");
            pjSearch = "searching"; PjRepaint();
            string found = TitanLaser.Find(adb, val);
            pjSearch = ""; PjRepaint();
            if (found == null && TitanLaser.WrongPj.Length > 0)
            {
                // 1.17.0: a reminder on screen (once per start of the player for each projector found) that the setting is likely wrong
                string other = TitanLaser.WrongPj.Substring(0, TitanLaser.WrongPj.IndexOf(' '));
                string msg = "Found a " + TitanLaser.WrongPj + ", but Laser projector is set to " + PjName + ". Change it in Settings > Laser off on black > Laser projector.";
                TitanLaser.Log("wrong projector setting? " + msg);
#if PLAYER
                if (pjWrongSaid != TitanLaser.WrongPj) { pjWrongSaid = TitanLaser.WrongPj; try { if (IsHandleCreated) BeginInvoke(new Action(() => Say(msg, 12000))); } catch (Exception) { } }
#endif
                return "Found a " + other + ", but this is set to " + PjName;
            }
            if (found == null) return TitanLaser.LastFindWhy.Length > 0 ? TitanLaser.LastFindWhy : "no " + PjName + " found on the network (" + (val ? "USB debugging" : "ADB over network") + " on, same network as this PC?)";
            SetIni(FoundKey, found);
            return null;
        }
        // Enter on the address row, a projector change, or the power-on pick: forget the found address and search again
        void LaserSearchKey() { LaserSearchKey(false); }
        void LaserSearchKey(bool help)
        {
            if (laserBusy) return;
            laserBusy = true;
            SetIni(FoundKey, "");
            string adb = AdbPath();
            Thread t = new Thread(() =>
            {
                try
                {
                    string why = LaserEnsure(adb, s2 => { }); TitanLaser.Log(why == null ? "found " + PjName + " at " + LaserIp() : "search: " + why);
#if PLAYER
                    // 2.0.2: nothing found, and the search was started from the menu: the steps to do on the projector (not for the other
                    // projector found, which has its own message, nor for adb that couldn't be downloaded)
                    if (help && why != null && TitanLaser.WrongPj.Length == 0 && !why.StartsWith("could not download", StringComparison.Ordinal) && IsHandleCreated)
                        BeginInvoke(new Action(() => { pjDlgWhy = why; pjDlg = 2; Invalidate(); }));
#endif
                }
                catch (Exception ex) { TitanLaser.Log("search failed: " + ex.Message); }
                finally { pjSearch = ""; laserBusy = false; PjRepaint(); }
            });
            t.IsBackground = true;
            t.Start();
        }
        string LK(string key) { return LaserDevice() == 1 ? key + "V" : key; }
        // 2.168.10: default 1 frame early on the TITAN (its switch is done ~100 ms after the call, tested 5 Dec), 0 on the Valerion
        int LaserOffDefault() { return LaserDevice() == 1 ? 0 : 1; }
        int LaserOffSet() { int v; return int.TryParse(Ini(LK("LaserOffFramesMp"), ""), out v) && v >= -12 && v <= 24 ? v : LaserOffDefault(); }   // 2.168.4: Media Player, default 0 (on the first black frame)
        // 2.168.4: the Video Processor's own off timing: 1 frame late at the earliest (its newest measure is a frame behind the shown one)
        // 2.168.4: on early by, whole frames (default 12: about 500 ms at 24p)
        int LaserOnFrames() { int v; return int.TryParse(Ini(LK("LaserOnFrames"), "8"), out v) && v >= 0 && v <= 23 ? v : 8; }   // 2.168.10: default 8 (both projectors, by eye 5 Dec)
        static string LaserFramesText(int fo) { string ms = Math.Round(Math.Abs(fo) * 1000 / 23.976).ToString(CultureInfo.InvariantCulture); return fo == 0 ? "0 frames (on the first black frame)" : Math.Abs(fo) + (Math.Abs(fo) == 1 ? " frame " : " frames ") + (fo < 0 ? "late" : "early") + "  (" + ms + " ms at 24p)"; }
        int LaserOffMs() { return LaserOffSet(); }   // 2.168.3: frames (the view's laserMin)
        // 2.169.0: DBLE off at cuts (TITAN, Titan Noir Max DBLE High (Predictive), films with look-ahead): the
        // renderer says when (Local\\ClipGuard_laser_v1, word 7), the loop switches DBLE over adb. Off early by:
        // frames before the frame that needs the laser (2.170.0: 0-22 with the 24-frame hold, where the renderer
        // measures each frame as it enters the hold; ClipGuard's own model sees 10 frames ahead with a shorter
        // hold). Back on after: frames after it (0-72; 32 = DBLE's own 1.3 s rise at 24p).
        bool DbleCut() { return Ini("DbleCut", "0") == "1"; }
        // 2.171.0: DBLE only in dark scenes (TITAN, test): DBLE is on only while the banner's DBLE level stays under the
        // threshold (ViewShared.dbleDark); the renderer decides, the loop switches DBLE the same way as for cuts.
        bool DbleDark() { return Ini("DbleDark", "0") == "1"; }
        int DbleDarkBelow() { int v; return int.TryParse(Ini("DbleDarkBelow", "120"), out v) && v >= 5 && v <= 250 ? v : 120; }
        // 2.244.0: DBLE+ (TITAN, private): the laser app holds the laser from the player's start to its end
        // 2.244.17: the Valerion's is EBL+, with its own values (keys
        // ending in V; Lift and Deepest dimming start at the TITAN's)
        bool DpOf(int dev) { return Ini(dev == 1 ? "DblePlusV" : "DblePlus", "0") == "1"; }
        bool DblePlus() { return DpOf(LaserDevice()); }
        static string DpName(bool val) { return val ? "EBL+" : "DBLE+"; }
        // 2.244.2: while DBLE+ is on, DBLE off at cuts and DBLE only in dark scenes are ignored, whatever their
        // saved setting (DBLE+ runs its own rule on every scene); with DBLE+ off they work as before
        bool DpRules() { return DblePlus(); }   // 2.244.17: the TITAN's DBLE+ or the Valerion's EBL+
        bool EblCutUsed() { return EblCut() && LaserDevice() == 1 && !DpRules(); }
        bool EblDarkUsed() { return EblDark() && LaserDevice() == 1 && !DpRules(); }
        bool DbleCutUsed() { return DbleCut() && LaserDevice() == 0 && !DpRules(); }
        bool DbleDarkUsed() { return DbleDark() && LaserDevice() == 0 && !DpRules(); }
        // 2.244.2: DBLE+'s lift: 0 Whole picture, 1 Per area, 2 (2.244.21) AI per area (ViewShared.dpLift)
        int DpLiftOf(int dev) { string t = Ini("DpLift", "2");   // 2.246.0: AI per area unless chosen otherwise
 t = (dev == 1 ? Ini("DpLiftV", t) : t).Trim(); return t == "1" ? 1 : t == "2" ? 2 : 0; }
        static readonly string[] DpLifts = { "Whole picture", "Per area", "AI per area" };
        int DpLift() { return DpLiftOf(LaserDevice()); }
        // 2.244.15: DBLE+'s deepest dimming, x-times: 5 (as deep as stock DBLE), 8, 10 or 12 (ViewShared.dpDeep)
        // 2.257.0: the TITAN also 16x and 20x (laser app 28; its laser was
        // metered down to 20x). (Until 2.258.0 the Valerion stayed at 12x.)
        // 2.258.0:
        // one list for both projectors. Over 12x only once the Deep dimming color correction has been run and saved for that projector
        // (DeepHas: its twelve factors, 8x to 20x, in clipguard.ini); without it a kept 16 / 20 counts as 12.
        static readonly int[] DpDeeps = { 5, 8, 10, 12, 16, 20 };
        bool DeepHas(int dev) { return Ini(dev == 1 ? "DeepFixValerion" : "DeepFixTitan", "").Split(',').Length == 12; }
        int DpDeepOf(int dev)
        {
            int v; string t = Ini("DpDeepest", "8");
            if (dev == 1) t = Ini("DpDeepestV", t);
            if (!int.TryParse(t, out v) || Array.IndexOf(DpDeeps, v) < 0) return 8;
            if (v > 12 && !DeepHas(dev)) v = 12;
            return v;
        }
#if PLAYER
        const string DeepFirst = "Run the deep dimming color correction first.";
        void DpDeepStep(int dev, int dir)
        {
            int n = DpDeeps[Math.Max(0, Math.Min(DpDeeps.Length - 1, Array.IndexOf(DpDeeps, DpDeepOf(dev)) + (dir < 0 ? -1 : 1)))];
            if (n > 12 && !DeepHas(dev)) { message = DeepFirst; Invalidate(); return; }
            SetIni(dev == 1 ? "DpDeepestV" : "DpDeepest", n.ToString(CultureInfo.InvariantCulture)); PublishView();
        }
#endif
        int DpDeep() { return DpDeepOf(LaserDevice()); }
        // 2.251.0: Stay dark, how much small bright areas may lift the laser
        // (ViewShared.dpDark): 0 Off (as 2.244.4: half the area rule, half the brightest 0.05%), 1 Mild (the area rule alone),
        // 2 Strong (and a bright area counts 3x smaller), 3 Max (10x smaller). Each projector its own (DpStayDarkV), default Off
        static readonly string[] DpDarks = { "Off", "Mild", "Strong", "Max" };
        int DpDarkOf(int dev) { int v; return int.TryParse(Ini(dev == 1 ? "DpStayDarkV" : "DpStayDark", "0"), out v) && v >= 0 && v <= 3 ? v : 0; }
        int DpDark() { return DpDarkOf(LaserDevice()); }
        // 2.252.0: Smooth deep scenes (ViewShared.dpSmooth): 0 Off, 1 Mild, 2 Strong. The renderer gives the dark areas a share of the
        // lift per area as the dimming gets deeper (none at 2x, up to half / three quarters at 12x). Each projector its own (DpSmoothV), default Off
        static readonly string[] DpSmooths = { "Off", "Mild", "Strong" };
        int DpSmoothOf(int dev) { int v; return int.TryParse(Ini(dev == 1 ? "DpSmoothV" : "DpSmooth", "0"), out v) && v >= 0 && v <= 2 ? v : 0; }
        int DpSmooth() { return DpSmoothOf(LaserDevice()); }
        // 2.253.0: Ignore subtitles (ViewShared.subIgn): the dimming's measurements leave out the bars and the bottom 14% of the picture,
        // laser off on black doesn't. Each projector its own (IgnoreSubsV: the Valerion), default Off
        bool SubIgnOf(int dev) { return Ini(dev == 1 ? "IgnoreSubsV" : "IgnoreSubs", "0") == "1"; }
        // 2.242.0: DBLE only in dark scenes (TITAN) goes by the picture's average level, x10 (5-500 = 0.5-50%, steps of 0.5%)
        static int AvgIni10(string v, int def) { int n; return int.TryParse(v, out n) && n >= 5 && n <= 500 && n % 5 == 0 ? n : def; }
        int DbleDarkAvg() { return AvgIni10(Ini("DbleDarkAvg", "100"), 100); }
        static string Avg10Text(int v) { return (v / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + "% average"; }
        static int DpShareMicro(int sh) { return Math.Max(1, Math.Min(1000000, (int)Math.Round(sh / 65535.0 * 1000000.0))); }   // a light share x 65535 (the renderer's plan) as the laser app takes it
        // 2.171.1: default 120 (was 65)
        // 2.177.0: iris in dark scenes (TITAN, test): the renderer decides from the look-ahead (ViewShared.irisDark,
        // irisBelow; Local\\ClipGuard_laser_v1 word 9), the loop closes the iris to F7.0 over adb and opens it again.
        // 0 Off, 1 Darker picture (iris only), 2 Deeper blacks (the renderer brightens the picture to match).
        static readonly string[] IrisDarkNames = { "Off", "Darker picture", "Deeper blacks" };
        int IrisDark() { int v; return int.TryParse(Ini("IrisDark", "0"), out v) && v >= 0 && v <= 2 ? v : 0; }
        // 2.178.0: two lines, both in the banner's DBLE level (now the real level at every level): the iris closes
        // below one and opens again only at the other or more (new ini keys: the test value of the first build is dropped)
        int IrisCloseBelow() { int v; return int.TryParse(Ini("IrisCloseBelow", "10"), out v) && v >= 2 && v <= 60 ? v : 10; }
        int IrisOpenAt() { int v; return int.TryParse(Ini("IrisOpenAt", "60"), out v) && v >= 20 && v <= 250 ? v : 60; }   // 2.179.0: up to 250
        // clipguard.ini only: what F7.0 takes away, x100 (measured 6 Dec 2026: 37% of the light left = 2.7 times), and
        // how long after the switch is wanted the picture follows it, ms
        int IrisGain() { int v; return int.TryParse(Ini("IrisGain", "270"), out v) && v >= 100 && v <= 500 ? v : 270; }
        int IrisGainDelay() { int v; return int.TryParse(Ini("IrisGainDelay", "700"), out v) && v >= 0 && v <= 3000 ? v : 700; }
        // 2.180.0: how often the iris was closed / opened in this film (the switches the projector answered), for the banner
        volatile int irisClosedN, irisOpenedN;
        int DbleCutLead() { int v; return int.TryParse(Ini("DbleCutLead", "14"), out v) && v >= 0 && v <= 22 ? v : 14; }   // 2.170.0: up to 22, default 14
        int DbleCutBack() { int v; return int.TryParse(Ini("DbleCutBack", "32"), out v) && v >= 0 && v <= 72 ? v : 32; }
        // 2.201.0: Valerion EBL: the same two switches as the TITAN's DBLE, with their own values (taken from the
        // DBLE rows the first time), and Custom EBL: the player sends its own ClipPixel, Aperture and Speed to the
        // Valerion's laser board (video item data 30, commands 0xBD, 0xB8, 0xC0) on top of EBL High.
        int EblInt(string key, int dflt, int lo, int hi)
        {
            string v0 = Ini(key, "");
            int v;
            if (v0.Length == 0) { SetIni(key, dflt.ToString(CultureInfo.InvariantCulture)); return dflt; }
            return int.TryParse(v0, out v) && v >= lo && v <= hi ? v : dflt;
        }
        bool EblCut() { return Ini("EblCut", "0") == "1"; }
        int EblCutLead() { return EblInt("EblCutLead", DbleCutLead(), 0, 22); }
        int EblCutBack() { return EblInt("EblCutBack", DbleCutBack(), 0, 72); }
        bool EblDark() { return Ini("EblDark", "0") == "1"; }
        int EblDarkBelow() { return EblInt("EblDarkBelow", DbleDarkBelow(), 5, 250); }
        bool EblCustom() { return Ini("EblCustom", "0") == "1"; }
        static readonly string[] EblValKeys = { "EblClipPixel", "EblAp1", "EblAp2", "EblAp3", "EblAp4", "EblSpeed" };
        static readonly int[] EblValHigh = { 10000, 32, 0, 254, 0, 4 };   // the Valerion's own High (DLP_SSI.ini)
        // 2.203.0: the Custom EBL starting values (tested 10 Dec 2026). 2.203.1: ClipPixel 5000 (12000 clipped a light badly, 5000 did not).
        // Aperture 2 and 4 are no longer settable: always 0, as at every stock level.
        static readonly int[] EblValDefault = { 5000, 16, 0, 126, 0, 16 };
        static readonly int[] EblRows = { 0, 1, 3, 5 };   // the settable values, in menu / E bar order
        static readonly int[] EblValMax = { 30000, 254, 254, 254, 254, 16 };
        static readonly int[] EblValStep = { 500, 4, 4, 4, 4, 1 };
        int EblVal(int i) { if (i == 2 || i == 4) return 0; int v; return int.TryParse(Ini(EblValKeys[i], ""), out v) && v >= 0 && v <= EblValMax[i] ? v : EblValDefault[i]; }
        string EblValSig() { StringBuilder b = new StringBuilder(EblCustom() ? "1" : "0"); for (int i = 0; i < 6; i++) b.Append(',').Append(EblVal(i)); return b.ToString(); }
        static string FramesMs(int f) { return f + (f == 1 ? " frame" : " frames") + "  (" + Math.Round(f * 1000 / 23.976).ToString(CultureInfo.InvariantCulture) + " ms at 24p)"; }

#if PLAYER
        Thread laserThread;
        volatile bool laserIsOff, laserGateOpen;
        volatile bool lightDoubt;   // 2.244.7: a light switch wasn't answered: "on" is sent until it is
        volatile bool laserEnd;     // 2.244.7: the player is closing: the loop stops
        volatile bool dbleIsOff;   // 2.169.0: DBLE off at cuts: DBLE is switched off right now
        volatile bool dpIsOn, dpTaking;   // 2.244.0: DBLE+: the laser app holds the laser / was asked to and hasn't answered yet
        volatile bool dpStop;      // the laser app is being installed or removed, or the player is closing: DBLE+ lets go
        // 2.0.2: the compare key: C on a paused film gives the laser back (the projector's own DBLE / EBL runs, the frame is drawn
        // without the lift); C again takes it back. Nothing is drawn for it (the projector's own dimming would react to it), only
        // log lines. dpCmpPlay: play was pressed while compared: the film goes on once the laser is held again
        volatile bool dpCmp, dpCmpPlay;
        DateTime dpCmpUntil = DateTime.MinValue;
        // gives the laser back and waits until it is (up to 6 s); dpStop stays on until the caller is done
        void DpLetGo() { dpStop = true; for (int i = 0; i < 60 && (dpIsOn || dpTaking) && laserThread != null; i++) Thread.Sleep(100); }
        // 2.244.19: while Calibrate a projector runs, DBLE+ / EBL+ let go and the projector's own DBLE / EBL is off; the loop does both and puts it
        // back as it was when the run closes. calWas: how it was (DBLE 0 / 1, EBL its level, -1 = nothing to put back), kept in clipguard.ini
        // (CalDimWas, T or V before it) for a player that didn't get to it.
        volatile bool calWant, calOff; volatile int calWas = -1; volatile bool calWasV; volatile string calWhy = "";
        static bool DpRefSend(int t)
        {
            double ms; int[] rep;
            string a = LaserApp.Call('p', 6, new[] { t }, out ms, out rep);
            bool ok = a != null && a.StartsWith("OK");
            TitanLaser.Log("EBL+: the white's temperature " + (t / 100.0).ToString("0.0", CultureInfo.InvariantCulture) + " C" + (ok ? "" : " NOT taken: " + (a ?? "no answer")));
            return ok;
        }
        // 2.255.0: the Deep dimming color correction (ClipGuard Meter's run) is kept in clipguard.ini
        // alone: DeepFixTitan / DeepFixValerion, six light factors (red, green, blue at 8x, then at 12x; 0.5-2.0). The programs on the projectors
        // hold it in memory and save nothing (laser app 27, Valerion program 105), so it is sent (p 7) before every take of the laser. Nothing
        // saved here: nothing sent. A program too old for p 7 (TITAN app under 26, until it has been updated): not sent. False: it was not taken.
        // 2.262.0: for the banner's "applied now" row (ViewShared.dpFix at 752): bit 0 a Color shift correction is saved for the projector in
        // use, bit 1 a Deep dimming color correction is saved, bits 2 / 3 each was in what the laser program took last (it answered OK),
        // bit 4 the program did not take what was sent.
        volatile int dpFixSent = 0;
        int DpFixBits() { int dev = TitanLaser.Valerion ? 1 : 0; return (ShiftHas(dev) ? 1 : 0) | (DeepHas(dev) ? 2 : 0) | dpFixSent; }
        void DpFixShow(int sent) { dpFixSent = sent; try { if (viewAcc != null) viewAcc.Write(752, DpFixBits()); } catch (Exception) { } }
        bool DpDeepSend()
        {
            bool v = TitanLaser.Valerion;
            string dt = Ini(v ? "DeepFixValerion" : "DeepFixTitan", "");
            double[] dp = ShiftFix.Parse(dt, 12) ?? ShiftFix.Parse(dt, 6), cf = ShiftFix.ParseColor(Ini(v ? "ColorFixValerion" : "ColorFixTitan", ""));
            double[] k;
            bool both = LaserApp.Version >= (v ? 108 : 30);
            if (both) k = ShiftFix.Compose(cf, dp);   // 2.259.0 / 2.260.0: all twelve levels (Color shift correction + Deep dimming color correction)
            else
            {   // an older program: the deep dimming one alone, as before (the TITAN's app under 28: its first six)
                k = dp;
                if (k != null && k.Length == 12 && !v && LaserApp.Version < 28) Array.Resize(ref k, 6);
                if (LaserApp.Version < (v ? 104 : 26)) { DpFixShow(0); return true; }
            }
            if (k == null) { DpFixShow(0); return true; }
            int[] a = new int[k.Length];
            for (int i = 0; i < k.Length; i++) a[i] = (int)Math.Round(k[i] * 1e6);
            string[] q = { ShiftFix.Text(k) };
            double ms; int[] rep;
            string r = LaserApp.Call('p', 7, a, out ms, out rep);
            bool ok = r != null && r.StartsWith("OK");
            DpFixShow(ok ? ((both && cf != null ? 4 : 0) | (dp != null ? 8 : 0)) : 16);   // 2.262.0
            TitanLaser.Log((v ? "EBL+" : "DBLE+") + ": the laser colour correction " + string.Join(",", q) + (ok ? " sent" : " NOT taken: " + (r ?? "no answer")));
            return ok;
        }
        // The laser's temperature through a calibration on the Valerion (every 5 s), and its average into the new LUT's .txt: over the half hour
        // before the .txt was written, so a check alone (it writes none) changes nothing
        readonly List<KeyValuePair<DateTime, int>> calTemps = new List<KeyValuePair<DateTime, int>>();
        void CalSaveTemp(string txt, DateTime start)
        {
            try
            {
                if (!File.Exists(txt) || File.GetLastWriteTime(txt) < start) return;
                DateTime w = File.GetLastWriteTime(txt); double sum = 0; int n = 0;
                lock (calTemps) foreach (KeyValuePair<DateTime, int> k in calTemps) if (k.Key >= start && k.Key >= w.AddMinutes(-30) && k.Key <= w) { sum += k.Value; n++; }
                if (n < 12) { TitanLaser.Log("calibration: the laser's temperature was read " + n + " times: not saved with the LUT"); return; }
                List<string> l = new List<string>(File.ReadAllLines(txt)); l.RemoveAll(x => x.StartsWith("laser_temp="));
                l.Add("laser_temp=" + (sum / n).ToString("0.0", CultureInfo.InvariantCulture));
                File.WriteAllText(txt, string.Join("\n", l) + "\n");
                TitanLaser.Log("calibration: " + Path.GetFileName(txt) + ": " + l[l.Count - 1] + " (" + n + " readings)");
            }
            catch (Exception ex) { TitanLaser.Log("calibration: the laser's temperature wasn't saved with the LUT: " + ex.Message); }
        }
        // Off, and read back as off: null, else why not (the switching goes on in the background all the same)
        // 2.250.5: the calibration program got the answer only once, at its start (24 Dec: "the projector isn't connected" at 10:09:39,
        // though DBLE was off at 10:10:31 and kept off), so it warned on every run. Now the state goes to dimming-state.txt in the
        // calibration folder whenever it changes ("1|..." off, "0|..." not, with why), and the calibration program reads it every 2 s.
        volatile string calStateWritten = "";
        static string CalStateFile { get { return Path.Combine(CalDir, "dimming-state.txt"); } }
        void CalDimState(bool v)
        {
            if (!calWant) return;
            string pj = v ? "EBL+ and EBL" : "DBLE+ and DBLE", on = v ? "Valerion" : "TITAN";
            string t = calOff ? "1|" + pj + " are off on the " + on : "0|" + pj + " on the " + on + ": " + calWhy;
            if (t == calStateWritten) return;
            try { File.WriteAllText(CalStateFile, t, new UTF8Encoding(false)); calStateWritten = t; } catch (Exception) { }
        }
        string CalDimOff()
        {
            calStateWritten = ""; try { File.Delete(CalStateFile); } catch (Exception) { }   // 2.250.5: nothing left from an earlier run
            try { TitanLaser.DynContrastOff("calibration"); } catch (Exception) { }   // 2.250.5: this runs on its own thread already
            calWhy = "the projector isn't connected"; calOff = false; calWant = true;
            if (laserThread == null) return calWhy;
            lock (calTemps) calTemps.Clear();
            for (int i = 0; i < 350 && !calOff && !closing; i++) Thread.Sleep(100);
            TitanLaser.Log("calibration: " + (calOff ? "the laser dimming is off" : "the laser dimming is NOT known to be off: " + calWhy));
            return calOff ? null : calWhy;
        }
        // The app's "OK <late> <us until set; 0 before app 2.9.4> <r> <g> <b> <temperature x100> <corrected at x100>": currents and temperatures for the banner
        static bool DpNow(string a, out int cur, out int temp)
        {
            cur = 0; temp = 0;
            string[] q = (a ?? "").Split(' ');
            int r, g, b, t, c;
            if (q.Length < 8 || q[0] != "OK" || !int.TryParse(q[3], out r) || !int.TryParse(q[4], out g) || !int.TryParse(q[5], out b) || !int.TryParse(q[6], out t) || !int.TryParse(q[7], out c)) return false;
            cur = ((r & 1023) << 20) | ((g & 1023) << 10) | (b & 1023); temp = ((t & 0x7FFF) << 16) | (c & 0xFFFF);
            return true;
        }
        // 2.244.3 (laser app 2.9.2): the app reads the currents every 40 ms and sets them again only when the projector has changed
        // them. Its answer goes on with: times changed, r g b found last, reads failed, a read's average us (0 = not known yet).
        int dpChk, dpChkBad, dpChkUs;
        void DpChecked(string a, bool taken)
        {
            if (taken) dpChk = dpChkBad = dpChkUs = 0;
            string[] q = (a ?? "").Split(' ');
            int n, bad, us;
            if (q.Length < 14 || !int.TryParse(q[8], out n) || !int.TryParse(q[12], out bad) || !int.TryParse(q[13], out us)) return;
            if (n > dpChk) TitanLaser.Log("DBLE+: the projector had changed the currents to " + q[9] + "/" + q[10] + "/" + q[11] + ": ours set again (" + n + " since the take, " + (n - dpChk) + " new)");
            if (bad > 0 && dpChkBad == 0) TitanLaser.Log("DBLE+: the currents couldn't be read back: the app sets them again instead");
            if (us > 0 && dpChkUs == 0) TitanLaser.Log("DBLE+: reading the currents back takes " + us + " us on average");
            dpChk = Math.Max(dpChk, n); dpChkBad = Math.Max(dpChkBad, bad); dpChkUs = us > 0 ? us : dpChkUs;
        }
        // TITAN, laser app 2.9.8: the white follows a fixed iris setting while DBLE+ holds. The app's answers go
        // on with the iris, the brightness mode and the menu's laser level. At the take the white shows which of the projector's tables it
        // is (IrisWhite); when the iris changes, that table's white for the new one goes to the app. Not known for sure = nothing is changed.
        int irZoom = -1, irList, irIris = -1, irMenu = -1; string irLast = ""; DateTime irNext = DateTime.MinValue;
        void DpIris(string a, bool taken)
        {
            string[] q = (a ?? "").Split(' ');
            int iris, menu, r, g, b, t;
            if (q.Length < 17 || !int.TryParse(q[14], out iris) || !int.TryParse(q[16], out menu) || !int.TryParse(q[3], out r) || !int.TryParse(q[4], out g) || !int.TryParse(q[5], out b) || !int.TryParse(q[7], out t)) return;
            if (taken)
            {
                int row;
                irZoom = -1; irIris = iris; irMenu = menu; irLast = ""; irNext = DateTime.MinValue;
                if (IrisWhite.Find(iris, r, g, b, t / 100.0, out irZoom, out irList, out row)) IrisLog("iris F" + (iris / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + ": the projector's table found (zoom " + irZoom + ", list " + irList + ", level " + row + "): the colours follow the iris");
                else { irZoom = -1; IrisLog("iris " + iris + ": the white " + r + "/" + g + "/" + b + " fits none of the projector's tables" + (IrisWhite.Why.Length > 0 ? " (" + IrisWhite.Why + ")" : "") + ": after an iris change the player must be opened again"); }
                return;
            }
            if (irZoom < 0 || iris < 0 || (iris == irIris && menu == irMenu) || DateTime.Now < irNext) return;
            int[] w = IrisWhite.Get(irZoom, irList, iris, menu);
            if (w == null) { IrisLog("iris " + iris + ", laser level " + menu + ": no table for it: the colours stay as they are"); return; }
            double now;
            if (!LaserApp.AppNow(out now) || LaserQueue.Send(6, -1, true, now, 'p', 6, w) == null) { irNext = DateTime.Now.AddSeconds(1); return; }
            IrisLog("iris F" + (iris / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + ", laser level " + menu + ": its white " + w[0] + "/" + w[1] + "/" + w[2] + " (49 C) sent");
            irIris = iris; irMenu = menu;
        }
        void IrisLog(string s) { if (s != irLast) TitanLaser.Log("DBLE+: " + s); irLast = s; }
        int lastPlanShown = -1, appPathSent = -1, appMsSent = -1;   // 2.238.0: switches sent ahead; the banner's laser line
        double lastIrisDue = double.MinValue;
        volatile bool irisIsClosed;   // 2.177.0: iris in dark scenes: the iris is closed to F7.0 right now
        volatile int irisNormal = -1;   // the iris as it was before (F-number x10), -1 = not read yet
        void LaserStart()
        {
            if (laserThread != null) return;
            // 2.166.1: Auto starts from what it learned last time (saved when the player closes)
            double v;
            if (double.TryParse(Ini("LaserAutoOnMs", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 100 && v <= 2000) TitanLaser.AvgOnMs = v;
            if (double.TryParse(Ini("LaserAutoOffMs", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 100 && v <= 2000) TitanLaser.AvgOffMs = v;
            laserThread = new Thread(LaserLoop);
            laserThread.IsBackground = true;
            laserThread.Name = "laser off on black";
            laserThread.Start();
        }
        void LaserLoop()
        {
            System.IO.MemoryMappedFiles.MemoryMappedFile map = null;
            System.IO.MemoryMappedFiles.MemoryMappedViewAccessor acc = null;
            DateTime nextOpen = DateTime.MinValue, nextMap = DateTime.MinValue;
            string adb = AdbPath();
            bool titan = false;
            bool capF = false;   // public 1.14.0: Capture sound This PC
            bool dble = false, dbleSaved = false, dbleSynced = false;   // 2.169.0: DBLE off at cuts is on (TITAN chosen); DBLE was switched on once after connecting
            DateTime nextDble = DateTime.MinValue;   // after a call with no answer: not before this
            DateTime nextLight = DateTime.MinValue, nextBeat = DateTime.MinValue, dcNext = DateTime.MinValue, gmNext = DateTime.Now.AddSeconds(2);   // 2.244.7: the same for the light; the next line that tells the app we are here   // 2.250.13: dcNext, the dynamic contrast check
            bool iris = false;   // 2.177.0: iris in dark scenes is on (TITAN chosen)
            // 2.244.0: DBLE+: dpWhy why it doesn't hold (ViewShared.dpWhy), dpLevel the level set (share x 65535), dpQ each coming
            // frame's level as queued, dpLive the renderer has given levels for this film, dpHeard the app's last answer,
            // dpGone until then the app may still hold the laser after the connection was lost (DBLE isn't switched), dpNextLevel after a level that failed
            bool dplus = false, dpLive = false; int dpWhy = 0, dpLevel = 65535, dpCur = 0, dpTemp = 0, dpStateSent = -1, dpWhySent = -1, dpCurSent = -1, dpTempSent = -1;
            DateTime dpNextTry = DateTime.MinValue, dpNextAsk = DateTime.MinValue, dpHeard = DateTime.MinValue, dpGone = DateTime.MinValue, dpNextLevel = DateTime.MinValue; object dpFilm = null;
            Dictionary<int, int> dpQ = new Dictionary<int, int>();
            bool eblCustom = false;   // 2.201.0: Custom EBL on (Valerion chosen)
            string eblSig = "", eblSent = "";   // the custom values wanted / last sent
            int eblOn = 2;   // the EBL level that is "on" (read at connect: Low 1, High 2, Medium 4; else High)
            DateTime nextEblSend = DateTime.MinValue;
            DateTime nextIris = DateTime.MinValue;
            DateTime nextIni = DateTime.MinValue;
            int blackSinceTick = -1;
            int dpRef = -1; DateTime nextRef = DateTime.MinValue;   // 2.244.20: the white's temperature our program on the Valerion has
            DateTime nextCal = DateTime.MinValue; bool calDev = false;   // 2.244.19; calDev: the Valerion is chosen
            {   // left from a player that didn't get to put it back
                string cw = Ini("CalDimWas", ""); int cv;
                if (cw.Length > 1 && int.TryParse(cw.Substring(1), out cv) && cv > 0) { calWasV = cw[0] == 'V'; calWas = cv; TitanLaser.Log("calibration: the laser dimming wasn't put back last time (" + cw + "): it will be"); }
            }
            int appAuto = 0; DateTime appAutoNext = DateTime.MinValue;   // 2.246.0
            bool pjOther = false;   // 2.265.0: "A different projector" was chosen (GreetProjector 2)
            DateTime nextState = DateTime.MinValue;   // 2.165.2: the loop's state, once a second while a film plays
            while (!closing && !laserEnd)
            {
                try
                {
                    if (DateTime.Now >= nextIni) { nextIni = DateTime.Now.AddMilliseconds(500); bool vDev = LaserDevice() == 1; LaserApp.On = vDev ? DblePlus() || dpIsOn || dpTaking : Ini("LaserApp", "0") == "1"; LaserApp.Key = Ini(vDev ? "LaserAppKeyV" : "LaserAppKey", ""); titan = LaserMode() == 1; dble = LaserDevice() == 0 ? (DbleCutUsed() || DbleDarkUsed()) : (EblCutUsed() || EblDarkUsed()); dbleSaved = LaserDevice() == 0 && (DbleCut() || DbleDark()); iris = IrisDark() > 0 && LaserDevice() == 0; dplus = DblePlus();   // 2.232.0: the laser app   // 2.234.2: these were inside the comment since 2.232.0
                        eblCustom = vDev && EblCustom() && !dplus; eblSig = EblValSig();   // 2.201.0
                        calDev = vDev;
                        titan = LaserMode() == 1 || LaserVp(); capF = CapFiles();   // public 1.9.0 / 1.14.0: either switch
                        pjOther = Ini("GreetProjector", "0") == "2";   // 2.265.0
                    }   // 2.168.4: either switch   // the ini, twice a second
                    bool calNow = calWant || (calWas >= 0 && calWasV == calDev);   // 2.244.19: a calibration: nothing of ours dims or switches the laser
                    if (calNow) { titan = dble = dbleSaved = iris = dplus = eblCustom = false; }
                    // the gate: a film playing, not paused, nothing over it
                    // public 1.14.0 / 1.9.0: films use Laser off on black; capture uses it with Capture sound This PC, and the Video Processor's own switch with Receiver
                    laserGateOpen = titan && ((playing != null && LaserMode() == 1) || (capturing && (capF ? LaserMode() == 1 : LaserVp()))) && !FilmHeld();
                    if ((titan || dble || iris || eblCustom || dplus || laserIsOff || lightDoubt || calNow) && !TitanLaser.Ready && !pjOther && DateTime.Now >= nextOpen)   // 2.265.0: a different projector: nothing to connect to   // 2.169.0: + DBLE off at cuts   // 2.177.0: + iris in dark scenes
                    {
                        nextOpen = DateTime.Now.AddSeconds(15);
                        if (!laserBusy)   // 2.168.7: remembered address, else search (a search or test already running does it)
                        {
                            string why;
                            laserBusy = true; try { why = LaserEnsure(adb, s2 => { }); } finally { laserBusy = false; }
                            TitanLaser.Log(why == null ? "connected" : "not connected: " + why);
                            valAppUp = false;   // 2.244.17
                            valMax = 0;   // looked at again after every connection
                            if (why != null && dplus) dpWhy = 2;
                        }
                    }
                    if (acc == null && DateTime.Now >= nextMap)
                    {
                        nextMap = DateTime.Now.AddSeconds(2);
                        try { map = System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting("Local\\ClipGuard_laser_v1", System.IO.MemoryMappedFiles.MemoryMappedFileRights.Read); acc = map.CreateViewAccessor(0, 512, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read); }   // 2.233.0: 128 (DBLE 2.0, words 20-24); 2.234.3: 512 (its frames ahead)
                        catch (Exception) { acc = null; }
                    }
                    bool wantOff = false, black = false;
                    int frame = 0, peak = -1, rWant = -9, rAge = -1, rMagic = 0;
                    int rDble = 0;   // 2.169.0: the renderer's DBLE state for the shown frame (1 = off)
                    int rIris = 0;   // 2.177.0: the renderer's iris state for the shown frame (1 = closed)
                    int rLvReal = -1, rLvModel = -1;
                    int rAimUs = int.MinValue;   // 2.244.9: from the renderer's moment to the refresh the shown frame comes up on (us; MinValue = not known)
                    long rQms = 0; int rFrUs = 0, rPlanShown = -1; int[] rPlan = new int[23];   // 2.240.4: 23 frames (was 13)   // 2.238.0: the renderer's moment (QPC ms), frame length (us), shown frame, and its switch plan
                    if (acc != null)
                    {
                        rMagic = acc.ReadInt32(0);
                        if (rMagic == 0x4C415352)
                        {
                            int tick = acc.ReadInt32(12);
                            rWant = acc.ReadInt32(4); rAge = unchecked(Environment.TickCount - tick);
                            frame = acc.ReadInt32(8); peak = acc.ReadInt32(16);
                            rDble = acc.ReadInt32(28);
                            rIris = acc.ReadInt32(36);
                            rLvReal = acc.ReadInt32(44); rLvModel = acc.ReadInt32(48);   // 2.178.0: the banner's DBLE level (real) and ClipGuard's own, x10
                            rQms = ((long)acc.ReadInt32(104) << 32) | (uint)acc.ReadInt32(100); rFrUs = acc.ReadInt32(108);   // 2.238.0
                            rAimUs = acc.ReadInt32(84) == 1 ? acc.ReadInt32(80) : int.MinValue;   // 2.244.9
                            for (int j = 0; j < 23; j++) rPlan[j] = acc.ReadInt32(416 + 4 * j);
                            rPlanShown = acc.ReadInt32(508);   // 2.240.4: [127] (was [117])
                            // 2.167.0: the renderer's real hold, ms; the sound follows it
                            int hold = acc.ReadInt32(24);
                            if (playing != null && rAge >= 0 && rAge < 2000 && hold >= 0 && hold <= 5000 && Math.Abs(hold - rendererHoldMs) >= 5)   // 2.244.22: was 2000: 48 frames at 23.976 fps are 2002 ms, so after a 0 the sound stayed 2 s early
                            {
                                rendererHoldMs = hold;
                                TitanLaser.Log("renderer hold now " + hold + " ms: the sound follows");
                                if (IsHandleCreated) { try { BeginInvoke(new Action(ApplyDelay)); } catch (Exception) { } }
                            }
                        }
                    }
                    if (laserGateOpen && rMagic == 0x4C415352) black = rAge >= 0 && rAge < 500 && rWant == 1;
                    // 2.166.0: the renderer times off and on itself (early by the call times); followed at once
                    if (!black) blackSinceTick = -1;
                    else if (blackSinceTick == -1) blackSinceTick = Environment.TickCount;
                    wantOff = black;
                    // 2.169.0: DBLE off at cuts: followed while a film plays with nothing over it; on again for pause, menus and stop
                    bool wantDbleOff = dble && !dpIsOn && !dpTaking && (playing != null || (capturing && capF)) && !FilmHeld() && rMagic == 0x4C415352 && rAge >= 0 && rAge < 500 && rDble == 1;   // public 1.14.0: Receiver capture: DBLE left alone
                    // 2.233.0: DBLE 2.0 drives the laser while a film plays with nothing over it and the renderer works it out;
                    // DBLE is off for exactly that time (DBLE off at cuts / only in dark scenes don't switch the projector then)
                    // 2.235.0: paused, it keeps going on the paused frame (also with the F7 menu up); the renderer draws a paused
                    // frame less often, so its answer may be up to 3 s old then
                    if ((titan || dble || iris || eblCustom || dplus) && (playing != null || capturing || laserGrey) && DateTime.Now >= nextState)   // 2.168.4: + Video Processor
                    {
                        nextState = DateTime.Now.AddSeconds(1);
                        TitanLaser.Log(string.Format(CultureInfo.InvariantCulture,
                            "loop: sound " + (sentDelay == int.MinValue ? "-" : sentDelay.ToString(CultureInfo.InvariantCulture)) + " ms for a picture held " + rendererHoldMs + " ms, gate {0} (paused {1}, overlay {2}), adb {3}, renderer {4}, want {5}, age {6} ms, frame {7}, peak {8}, off wanted for {9} ms, on / off early {10}, light {11}"
                            ,
                            laserGateOpen ? "open" : "closed", paused, OverlayWanted(), TitanLaser.Ready ? "ready" : "not ready",
                            acc == null ? "not found" : (rMagic == 0x4C415352 ? "ok" : "no data"), rWant, rAge, frame, peak,
                            blackSinceTick == -1 ? 0 : unchecked(Environment.TickCount - blackSinceTick), LaserOnFrames() + " / " + LaserOffSet() + " frames", laserIsOff ? "OFF" : "on")
                            + (dble ? (TitanLaser.Valerion ? ", EBL " : ", DBLE ") + (dbleIsOff ? "OFF" : "on") + " (renderer wants " + (rDble == 1 ? "off" : "on") + ")" : "")
                            + (iris ? ", iris " + (irisIsClosed ? "F7.0" : "open") + " (normal " + irisNormal + ", renderer wants " + (rIris == 1 ? "closed" : "open") + ")" : "")
                            + string.Format(CultureInfo.InvariantCulture, ", DBLE level real {0} / ClipGuard's own {1}", rLvReal < 0 ? "-" : (rLvReal / 10.0).ToString("0.0", CultureInfo.InvariantCulture), rLvModel < 0 ? "-" : (rLvModel / 10.0).ToString("0.0", CultureInfo.InvariantCulture))
                            + (dplus ? string.Format(CultureInfo.InvariantCulture, ", DBLE+ {0}, laser {1:0.0}%, currents {2}/{3}/{4}, {5:0.00} C (corrected at {6:0.00} C)", dpIsOn ? "holds" : dpTaking ? "starting" : "doesn't hold (" + dpWhy + ")", dpLevel / 655.35, (dpCur >> 20) & 1023, (dpCur >> 10) & 1023, dpCur & 1023, (dpTemp >> 16) / 100.0, (dpTemp & 0xFFFF) / 100.0) : ""));
                    }
                    // 2.238.0: the switches sent ahead to the laser app (LaserQueue): while a film plays with nothing over it, laser
                    // off on black, DBLE and the iris follow the renderer's plan for the shown frame and the 12 after it; anything
                    // else (pause, menus, stop, the app not answering) goes the usual way below, at once
                    foreach (LaserQueue.Item it in LaserQueue.TakeResults())
                    {
                        if (it.Kind >= 3)   // 2.244.0: DBLE+: 3 take the laser, 4 a level, 5 its state (once a second)
                        {
                            int cur, temp;
                            if (it.Ok)
                            {
                                dpHeard = DateTime.Now; TitanLaser.LastPath = 1; TitanLaser.LastQueued = true;
                                if (DpNow(it.Answer, out cur, out temp))
                                {
                                    if ((temp & 0xFFFF) != (dpTemp & 0xFFFF) || it.Kind == 3) TitanLaser.Log(string.Format(CultureInfo.InvariantCulture, "DBLE+: colours corrected at {0:0.00} C, currents {1}/{2}/{3}", (temp & 0xFFFF) / 100.0, (cur >> 20) & 1023, (cur >> 10) & 1023, cur & 1023));
                                    dpCur = cur; dpTemp = temp;
                                }
                                DpChecked(it.Answer, it.Kind == 3);
                                if (!TitanLaser.Valerion) DpIris(it.Answer, it.Kind == 3);
                                if (it.Kind == 4)
                                {
                                    {   // 2.250.8: the app's answer: started this many ms after due, set after this many us
                                        string[] aq = it.Answer.Split(' '); double alate, aus;
                                        DpTrace.Add('A', it.Frame, -1, it.Share,
                                            double.NaN,
                                            aq.Length > 1 && double.TryParse(aq[1], NumberStyles.Float, CultureInfo.InvariantCulture, out alate) ? alate : double.NaN,
                                            aq.Length > 2 && double.TryParse(aq[2], NumberStyles.Float, CultureInfo.InvariantCulture, out aus) && aus > 0 ? aus / 1000.0 : double.NaN);
                                    }
                                    if (laserGrey && dpLevel > 0 && it.Share > 0 && Math.Abs(Math.Log((double)it.Share / dpLevel)) > 0.2)   // 2.244.10: the grey laser test's jumps: when the laser really got them
                                    {
                                        string[] lq = it.Answer.Split(' '); int lus;
                                        TitanLaser.Log(string.Format(CultureInfo.InvariantCulture, "grey laser test: frame {0}: laser {1:0}% -> {2:0}% started {3} ms after it was due, set after {4}",
                                            it.Frame, dpLevel / 655.35, it.Share / 655.35, lq.Length > 1 ? lq[1] : "?", lq.Length > 2 && int.TryParse(lq[2], out lus) && lus > 0 ? (lus / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " ms" : "? (laser app 2.9.4 needed)"));
                                    }
                                    dpLevel = it.Share;
                                }
                                if (it.Kind == 3) { dpTaking = false; dpIsOn = true; dbleIsOff = true; eblSent = ""; dpWhy = 0; dpLevel = 65535; dpQ.Clear(); dpNextAsk = DateTime.MinValue; TitanLaser.Log("DBLE+: the laser app holds the laser: " + it.Answer); }
                                continue;
                            }
                            TitanLaser.Log(LaserQueue.KindName(it.Kind, it.State) + " NOT made: " + it.Answer);
                            bool gone = it.Answer.StartsWith("ERR not holding") || it.Answer == "connection closed";
                            if (it.Answer == "connection closed") valAppUp = false;   // 2.244.17: started again if it doesn't answer
                            if (it.Kind == 3) { dpTaking = false; dpWhy = it.Answer == "connection closed" ? 1 : it.Answer.IndexOf("setcurrent") >= 0 ? 5 : it.Answer.IndexOf("too hot") >= 0 ? 6 : 4; dpNextTry = DateTime.Now.AddSeconds(10); dpGone = DateTime.Now.AddSeconds(it.Answer == "connection closed" ? 8 : 0); }
                            else if (gone && dpIsOn) { dpIsOn = false; dpWhy = 1; dbleIsOff = false; dpNextTry = DateTime.Now.AddMilliseconds(300); dpGone = DateTime.Now.AddSeconds(6); }   // the app puts stock back by itself (5 s); asked again at once
                            else if (it.Kind == 6) { irIris = -1; irNext = DateTime.Now.AddSeconds(1); }   // the white not taken: again
                            else if (it.Kind == 4) { DpTrace.Add('N', it.Frame, -1, it.Share, double.NaN, double.NaN, double.NaN); LaserQueue.CancelAll(null, true); dpQ.Clear(); dpNextLevel = DateTime.Now.AddMilliseconds(200); }   // a level not set: sent again below   // 2.250.8: traced
                            continue;
                        }
                        TitanLaser.Log(string.Format(CultureInfo.InvariantCulture, "{0} for frame {1} {2}: {3}", LaserQueue.KindName(it.Kind, it.State), it.Frame, it.Ok ? "made" : "NOT made", it.Answer));
                        if (!it.Ok) { if (it.Kind == 0) lightDoubt = true; continue; }   // 2.244.7: it may have been made all the same
                        if (it.Kind == 0) { laserIsOff = it.State; lightDoubt = false; }
                        else if (it.Kind == 1) dbleIsOff = it.State;
                        else
                        {
                            irisIsClosed = it.State;
                            if (it.State) irisClosedN = irisClosedN + 1; else irisOpenedN = irisOpenedN + 1;
                            if (IsHandleCreated) { try { BeginInvoke(new Action(PublishView)); } catch (Exception) { } }
                        }
                    }
                    if (rPlanShown >= 0 && lastPlanShown >= 0 && (rPlanShown < lastPlanShown - 2 || rPlanShown > lastPlanShown + 240))
                    {
                        LaserQueue.CancelAll("the renderer counts from a new frame (seek or new film)", true);
                        dpQ.Clear();
                    }
                    if (rPlanShown >= 0) lastPlanShown = rPlanShown;
                    bool planOk = TitanLaser.Ready && !TitanLaser.Valerion && LaserApp.On && (playing != null || capturing) && !FilmHeld()
                        && rMagic == 0x4C415352 && rAge >= 0 && rAge < 500 && rPlanShown >= 0 && rFrUs > 0 && rQms > 0 && LaserQueue.Usable;
                    double planNow = 0;
                    if (planOk && !LaserApp.AppNow(out planNow)) planOk = false;
                    if (!planOk) { if (LaserQueue.Snapshot().Count > 0) LaserQueue.CancelAll(FilmHeld() ? "paused or a menu is up" : "not sent ahead now"); }
                    bool planLight = planOk && titan && laserGateOpen, planDble = planOk && dble && dbleSynced && !dpIsOn && !dpTaking && DateTime.Now >= dpGone && (playing != null || (capturing && capF)), planIris = planOk && iris && irisNormal >= 0;
                    // 2.244.0: DBLE+: the laser app takes the laser as soon as it answers, and keeps it: menus, pause and stops
                    // included. Once a second its state is asked for (it gives the laser back by itself after 5 s without a word)
                    if (dpCmp && (playing == null || !paused)) { dpCmp = false; TitanLaser.Log("Compare: ended (the film is no longer paused)"); }   // 2.0.2
                    if (dpCmpPlay && (dpIsOn || playing == null || !paused || DateTime.Now >= dpCmpUntil) && IsHandleCreated)
                        BeginInvoke(new Action(() => { if (dpCmpPlay) { dpCmpPlay = false; if (playing != null && paused) Play(true); } }));
                    bool dpWant = dplus && !dpStop && !laserAppRun && TitanLaser.Valerion == (LaserDevice() == 1) && !dpCmp;   // 2.244.17: either projector, the one connected
                    double dpNowMs = 0;
                    // 2.246.0: the TITAN's laser app older than the one in
                    // the player folder: replaced by itself, as Right on its row does. Never with something playing; up to 3 tries a start.
                    if (appAuto < 3 && !dpStop && !laserAppRun && DateTime.Now >= appAutoNext && LaserDevice() == 0 && TitanLaser.Ready && !TitanLaser.Valerion && LaserApp.On && playing == null && !capturing && !laserGrey && !calNow && LaserApp.AppNow(out dpNowMs))
                    {
                        appAutoNext = DateTime.Now.AddSeconds(60);
                        if (LaserApp.Version >= LaserApp.Bundled) appAuto = 3;   // up to date
                        else { appAuto++; TitanLaser.Log("Laser app: version " + LaserApp.Version + " on the projector, " + LaserApp.Bundled + " here: it is updated by itself (try " + appAuto + ")"); LaserAppKey(1); dpWant = false; }
                    }
                    // public 1.17.0 / 2.0.0: EBL+'s numbers were measured on a VisionMaster Max, so on a Valerion it only runs when the
                    // projector has the same laser table (read only). 7 = another table: EBL+ stays off; 4 = not read yet
                    if (dpWant && TitanLaser.Valerion && valMax == 0 && TitanLaser.Ready && DateTime.Now >= dpNextTry)
                    {
                        valMax = TitanLaser.MaxTable();
                        if (valMax == 0) { dpWhy = 4; dpNextTry = DateTime.Now.AddSeconds(15); }
                    }
                    if (dpWant && TitanLaser.Valerion && valMax != 1) { if (valMax == 2) dpWhy = 7; }
                    else
                    if (dpWant && !LaserApp.On) dpWhy = 3;   // not installed
                    else if (dpWant && !dpIsOn && !dpTaking && TitanLaser.Ready && DateTime.Now >= dpNextTry)
                    {
                        dpNextTry = DateTime.Now.AddSeconds(2);
                        if (TitanLaser.Valerion && !valAppUp && LaserApp.Ping() != null)   // 2.244.17: still there from before: used as it is
                        {
                            string vw = ValAppStart();
                            TitanLaser.Log("EBL+: our program on the Valerion: " + (vw == null ? "started" : "didn't start: " + vw));
                            if (vw != null) { dpWhy = 1; dpNextTry = DateTime.Now.AddSeconds(15); }
                            else valAppUp = true;
                        }
                        else valAppUp = TitanLaser.Valerion;
                        if (TitanLaser.Valerion && !valAppUp) { }
                        else if (!LaserApp.AppNow(out dpNowMs)) { dpWhy = 1; valAppUp = false; }
                        else if (LaserApp.Version < (TitanLaser.Valerion ? 108 : (DpDeep() > 12 ? 28 : 22))) { dpWhy = 3; if (TitanLaser.Valerion) LaserApp.Quit(); valAppUp = false; }   // 2.255.0: the Valerion's 105 (saves nothing there; 104 did)   // 2.258.0: 106 (16x / 20x, twelve factors)   // 2.257.0: 16x / 20x need the TITAN's app 28 (27 sends nothing under 12x: the lift would not match the laser)   // 2.244.20: an older one of ours still running there: ended, the next try starts this one
                        else if (TitanLaser.Valerion && !DpRefSend(dpRef = lutTemp)) { dpWhy = 1; dpRef = -1; }     // 2.244.15: 2.9.7: the metered colours, down to 12x (an older one stops at 8x while the lift goes on)   // 2.244.17: the Valerion's starts at 101
                        else if (!DpDeepSend()) { dpWhy = 1; }   // 2.255.0: the Deep dimming color correction kept here goes to the program before every take
                        else if (LaserQueue.Send(3, -1, true, dpNowMs, 'p', 1, new int[0]) != null) { dpTaking = true; dpWhy = 0; dpHeard = DateTime.Now; TitanLaser.Log("DBLE+: the laser app was asked to take the laser"); }
                        else dpWhy = 1;
                    }
                    else if (!dpWant && dpIsOn)
                    {
                        LaserQueue.CancelAll("DBLE+ lets go", true);
                        double cms; int[] crep;
                        string a = LaserApp.Call('p', 0, new int[0], out cms, out crep);
                        TitanLaser.Log("DBLE+: the laser given back: " + (a ?? "the app didn't answer; it does it by itself after 5 s"));
                        if (a == null) dpGone = DateTime.Now.AddSeconds(6);   // 2.244.19: DBLE / EBL isn't switched before that
                        dpIsOn = false; dbleIsOff = false; dbleSynced = true; dpQ.Clear();
                        if (dpCmp) dpNextTry = dpGone > DateTime.Now ? dpGone : DateTime.Now.AddSeconds(2);   // 2.0.2: taken back only once the program has let go
                    }
                    if (dpIsOn && TitanLaser.Valerion && dpRef != lutTemp && DateTime.Now >= nextRef) { nextRef = DateTime.Now.AddSeconds(2); int rt = lutTemp; if (DpRefSend(rt)) dpRef = rt; }   // another LUT
                    if (!dpWant) dpWhy = 0;
                    if (dpIsOn && (DateTime.Now - dpHeard).TotalSeconds > 4)   // nothing back for 4 s: the connection is dead
                    {
                        TitanLaser.Log("DBLE+: no answer from the laser app for 4 s");
                        LaserQueue.CloseNow(); dpIsOn = false; dpWhy = 1; dbleIsOff = false; dpNextTry = DateTime.Now.AddMilliseconds(300); dpGone = DateTime.Now.AddSeconds(6);
                    }
                    else if (dpTaking && (DateTime.Now - dpHeard).TotalSeconds > 16)   // taking it is about 7 s (app 2.9.6: the fresh start)
                    {
                        TitanLaser.Log("DBLE+: no answer to taking the laser for 16 s");
                        LaserQueue.CloseNow(); dpTaking = false; dpWhy = 1; dpNextTry = DateTime.Now.AddSeconds(10); dpGone = DateTime.Now.AddSeconds(8);
                    }
                    if (dpIsOn && DateTime.Now >= dpNextAsk && LaserApp.AppNow(out dpNowMs)) { dpNextAsk = DateTime.Now.AddSeconds(1); LaserQueue.Send(5, -1, true, dpNowMs, 'p', 2, new int[0]); }
                    {   // ViewShared.dpOn / dpWhy / dpTemp / dpCur for the renderer
                        bool held = (playing != null || laserGrey) && paused;
                        int st = (dpIsOn ? (PanelUp() ? 2 : 1) : dpTaking ? 3 : 0) | (held ? 16 : 0), why = dpIsOn || dpTaking ? 0 : dpWhy;
                        tabSt = st; tabWhy = why; tabCur = dpCur; tabTemp = dpTemp;   // 2.266.0: for the tablet app
                        if (viewAcc != null && (st != dpStateSent || why != dpWhySent || dpCur != dpCurSent || dpTemp != dpTempSent))
                        {
                            try
                            {
                                bool redraw = held && (st & 15) != (dpStateSent & 15);
                                viewAcc.Write(696, why); viewAcc.Write(700, dpTemp); viewAcc.Write(704, dpCur); viewAcc.Write(692, st);
                                dpStateSent = st; dpWhySent = why; dpCurSent = dpCur; dpTempSent = dpTemp;
                                if (redraw && IsHandleCreated) BeginInvoke(new Action(() => UnpluggedSettings.Redraw()));   // paused: the picture's lift follows at once
                            }
                            catch (Exception) { }
                        }
                    }
                    if (planOk)
                    {
                        double qNow = LaserQueue.QpcNow(), frMs = rFrUs / 1000.0;
                        for (int k = 0; k < 3; k++)
                        {
                            if ((k == 0 && !planLight) || (k == 1 && !planDble) || (k == 2 && !planIris)) continue;
                            int wantBit = 1 << k, knownBit = 8 << k;
                            bool conf = k == 0 ? laserIsOff : (k == 1 ? dbleIsOff : irisIsClosed);
                            List<LaserQueue.Item> pend = new List<LaserQueue.Item>();
                            foreach (LaserQueue.Item it in LaserQueue.Snapshot()) if (it.Kind == k && !it.Cancelled) pend.Add(it);
                            pend.Sort((a, b) => a.Frame.CompareTo(b.Frame));
                            Func<int, bool> expected = f => { bool st = conf; foreach (LaserQueue.Item it in pend) if (it.Frame <= f) st = it.State; return st; };
                            for (int j = 0; j < 23; j++)
                            {
                                int bits = rPlan[j];
                                if ((bits & knownBit) == 0) break;   // not known that far
                                bool want = (bits & wantBit) != 0;
                                int f = rPlanShown + j;
                                if (want == expected(f)) continue;
                                if (j == 0) { bool running = false; foreach (LaserQueue.Item it in pend) if (it.Frame <= f) running = true; if (running) break; }   // one already being made
                                foreach (LaserQueue.Item it in pend) if (it.Frame >= f) LaserQueue.Cancel(it, "the plan changed");
                                pend.RemoveAll(it => it.Cancelled);
                                bool cur = expected(f - 1);
                                bool failed = false;
                                for (int jj = j; jj < 23; jj++)
                                {
                                    int b2 = rPlan[jj];
                                    if ((b2 & knownBit) == 0) break;
                                    bool w2 = (b2 & wantBit) != 0;
                                    if (w2 == cur) continue;
                                    int ff = rPlanShown + jj;
                                    double due = jj == 0 ? planNow : planNow + (rQms + (ff - rPlanShown) * frMs - qNow);
                                    if (k == 2 && due - lastIrisDue < 1000) break;   // at most one iris switch a second (as before)
                                    LaserQueue.Item sent = k == 0 ? LaserQueue.Send(0, ff, w2, due, 'd', 168, new[] { w2 ? 0 : 1, 1 })
                                        : k == 1 ? LaserQueue.Send(1, ff, w2, due, 'd', 172, new[] { w2 ? 0 : 1 })
                                        : LaserQueue.Send(2, ff, w2, due, 'g', 199, new[] { w2 ? 70 : irisNormal });
                                    if (sent == null) { failed = true; break; }
                                    TitanLaser.Log(string.Format(CultureInfo.InvariantCulture, "{0} for frame {1} sent ahead, due in {2:0} ms (switch {3})", LaserQueue.KindName(k, w2), ff, due - planNow, sent.Id));
                                    if (k == 2) lastIrisDue = due;
                                    TitanLaser.LastPath = 1; TitanLaser.LastQueued = true;
                                    cur = w2;
                                }
                                if (failed) { if (k == 0) planLight = false; else if (k == 1) planDble = false; else planIris = false; }   // at once, the usual way
                                break;
                            }
                        }
                    }
                    // 2.244.0: DBLE+'s levels. While a film runs each frame's light share (DBLE 2.0's rule, down to Deepest dimming) goes to the
                    // app ahead, due at the frame's refresh + DpAfterMs (2.244.9; LALD-DESIGN 3 and 10), when it differs by 0.5% or more from the one before; a frame the
                    // renderer changes after it was queued is queued again with the frames after it. Paused: the shown frame's own
                    // level. No film, or the renderer hasn't started on it: full.
                    if (playing == null && !capturing && !laserGrey) { dpLive = false; dpFilm = null; }
                    else if (!ReferenceEquals(playing, dpFilm)) { dpLive = false; dpFilm = playing; }
                    if (rMagic == 0x4C415352 && rAge >= 0 && rAge < 500 && (playing != null || capturing || laserGrey)) dpLive = true;
                    if (dpIsOn && DateTime.Now >= dpNextLevel && LaserApp.AppNow(out dpNowMs))
                    {
                        Func<int, int> shareOf = bits => (bits & 192) == 192 ? Math.Max(1, (bits >> 8) & 0xFFFF) : 65535;
                        Func<int, int, bool> same = (a, b) => a == b || (a != 65535 && Math.Abs(Math.Log((double)a / b)) < 0.005);
                        int last = dpLevel; long lastId = -1;   // the newest level on its way, else the one set
                        foreach (LaserQueue.Item it in LaserQueue.Snapshot()) if (it.Kind == 4 && !it.Cancelled && it.Id > lastId) { lastId = it.Id; last = it.Share; }
                        bool runs = dpLive && rAge < 500 && !((playing != null || laserGrey) && paused) && rPlanShown >= 0 && rFrUs > 0 && rQms > 0
                            && LaserQueue.QpcNow() - rQms < rFrUs * 3 / 1000.0;   // its moment is this frame's: not just after a pause or while the picture stands still
                        if (!runs)
                        {
                            int sh = dpLive ? shareOf(rPlan[0]) : 65535;
                            if (dpQ.Count > 0 || !same(sh, last))
                            {
                                foreach (LaserQueue.Item it in LaserQueue.Snapshot()) if (it.Kind == 4 && !it.Cancelled) LaserQueue.Cancel(it, null);
                                dpQ.Clear();
                                if (LaserQueue.Send(4, rPlanShown, true, dpNowMs, 'p', 5, new[] { DpShareMicro(sh) }, sh) != null) DpTrace.Add('S', rPlanShown, rPlanShown, sh, 0, double.NaN, double.NaN);   // 2.250.8
                            }
                        }
                        else
                        {
                            double qNow = LaserQueue.QpcNow(), frMs = rFrUs / 1000.0;
                            List<int> oldF = new List<int>();
                            foreach (int f in dpQ.Keys) if (f < rPlanShown - 4) oldF.Add(f);
                            foreach (int f in oldF) dpQ.Remove(f);
                            for (int j = 0; j < 23; j++)
                            {
                                if ((rPlan[j] & 128) == 0 && j > 0) break;   // not known that far
                                int ff = rPlanShown + j, sh = shareOf(rPlan[j]), had; bool changed = false;
                                if (dpQ.TryGetValue(ff, out had))
                                {
                                    if (same(sh, had)) continue;
                                    foreach (LaserQueue.Item it in LaserQueue.Snapshot()) if (it.Kind == 4 && !it.Cancelled && it.Frame >= ff) LaserQueue.Cancel(it, null);
                                    List<int> later = new List<int>();
                                    foreach (int f in dpQ.Keys) if (f >= ff) later.Add(f);
                                    foreach (int f in later) dpQ.Remove(f);
                                    changed = true;
                                }
                                if (j > 0 && dpQ.TryGetValue(ff - 1, out had) && same(sh, had)) { dpQ[ff] = had; continue; }
                                if (j == 0 && !changed && same(sh, last)) { dpQ[ff] = last; continue; }
                                // 2.244.9: from the refresh the frame really comes up on (frame lock, RIFE's wait in it), not from when it was
                                // drawn. DpAfterMs: the grey laser test of 15 Dec (LALD-DESIGN 10). Not known: as before, 20 ms after drawn.
                                bool aim = rAimUs != int.MinValue && rAimUs > -100000 && rAimUs < 250000;
                                double due = aim ? dpNowMs + (rQms + rAimUs / 1000.0 + j * frMs - qNow) + DpAfter() + (laserGrey ? dpTestMs : 0) : j == 0 ? dpNowMs : dpNowMs + (rQms + j * frMs - qNow) + 20;
                                if (LaserQueue.Send(4, ff, true, due, 'p', 5, new[] { DpShareMicro(sh) }, sh) == null) break;
                                DpTrace.Add('S', ff, rPlanShown, sh, due - dpNowMs, double.NaN, double.NaN);   // 2.250.8
                                dpQ[ff] = sh;
                            }
                        }
                    }
                    else dpQ.Clear();
                    {   // 2.238.0: the banner's line: how the switches go and the last one's time
                        int path = (TitanLaser.Valerion && !dplus) || !(titan || dble || iris || dplus) ? 0 : TitanLaser.LastPath;
                        double ms = path == 1 && LaserQueue.NetMs >= 0 && TitanLaser.LastQueued ? LaserQueue.NetMs : TitanLaser.LastMs;
                        int ms10 = (int)Math.Round(Math.Max(0, ms) * 10);
                        if ((path != appPathSent || Math.Abs(ms10 - appMsSent) >= 5) && viewAcc != null) { try { viewAcc.Write(708, path); viewAcc.Write(712, ms10); appPathSent = path; appMsSent = ms10; } catch (Exception) { } }
                    }
                    if (DateTime.Now >= dcNext) { dcNext = DateTime.Now.AddSeconds(5); TitanLaser.DynContrastKeep(); }   // 2.250.13: the TITAN's dynamic contrast stays off (read every 5 s, off again when on)
                    if (DateTime.Now >= gmNext) { gmNext = DateTime.Now.AddSeconds(5); GameIniLoad(); TitanLaser.GameKeep(); }   // 2.269.0: Game mode keeps the film picture + Original frame rate
                    // 2.244.7: "on" counts only once it is answered; without an answer it is sent again a second later, after a new
                    // connection too (before: it was taken as done, and the light could stay off)
                    if ((!planLight || lightDoubt) && (wantOff != laserIsOff || (!wantOff && lightDoubt)) && DateTime.Now >= nextLight
                        && (TitanLaser.Ready || (!wantOff && LaserApp.On && !TitanLaser.Valerion)))
                    {
                        if (TitanLaser.Set(wantOff, frame, peak)) { laserIsOff = wantOff; lightDoubt = false; }
                        else { lightDoubt = true; nextLight = DateTime.Now.AddSeconds(1); }
                        if (LaserOnSet() < 0 && IsHandleCreated) { try { BeginInvoke(new Action(PublishView)); } catch (Exception) { } }   // 2.166.0: Auto follows the measured times
                    }
                    // 2.244.7: while the light or DBLE is off or the iris closed, the app hears from us every second: after 5 s of
                    // silence (the player crashed, the network is gone) it puts them back by itself. DBLE+ asks every second anyway.
                    if ((laserIsOff || lightDoubt || dbleIsOff || irisIsClosed || dpTaking) && !dpIsOn && LaserApp.On && !TitanLaser.Valerion && DateTime.Now >= nextBeat)
                    {
                        nextBeat = DateTime.Now.AddSeconds(1);
                        if (!LaserQueue.Beat()) LaserApp.Beat();
                    }
                    // 2.169.0: DBLE off at cuts, after the laser's own switch. A new connection starts by switching
                    // DBLE on once (it stays as it was left if the player closed with it off); a call with no answer
                    // is tried again a second later, so DBLE is never left off.
                    if (calNow)
                    {   // 2.244.19: a calibration: DBLE / EBL off, read every 5 s (something else may put it on: the laser app does after a lost
                        // connection); afterwards as it was. Nothing is switched while DBLE+ / EBL+ is still letting go.
                        bool cV = TitanLaser.Valerion;
                        if (!TitanLaser.Ready) { calOff = false; if (calWant) calWhy = "the projector isn't connected"; }
                        else if (DateTime.Now >= nextCal && !dpIsOn && !dpTaking && DateTime.Now >= dpGone && cV == calDev)
                        {
                            if (calWant)
                            {
                                int st = cV ? TitanLaser.EblRead() : TitanLaser.DbleRead();
                                if (st < 0) { calOff = false; calWhy = (cV ? "EBL" : "DBLE") + " couldn't be read"; nextCal = DateTime.Now.AddSeconds(1); }
                                else
                                {
                                    if (calWas < 0 || calWasV != cV)
                                    {
                                        int was = st > 0 ? st : dbleIsOff ? (cV ? eblOn : 1) : 0;   // off by us just now (at a cut): on
                                        calWasV = cV; calWas = was;
                                        if (was > 0) SetIni("CalDimWas", (cV ? "V" : "T") + was.ToString(CultureInfo.InvariantCulture));
                                        TitanLaser.Log("calibration: " + (cV ? "EBL" : "DBLE") + " was " + was);
                                    }
                                    if (st == 0)
                                    {
                                        calOff = true; nextCal = DateTime.Now.AddSeconds(5);
                                        int lt = cV ? TitanLaser.LaserTempRead() : -1;
                                        if (lt > 0) lock (calTemps) calTemps.Add(new KeyValuePair<DateTime, int>(DateTime.Now, lt));
                                    }
                                    else
                                    {
                                        if (calOff) TitanLaser.Log("calibration: " + (cV ? "EBL" : "DBLE") + " was on again: off");
                                        calOff = false; calWhy = (cV ? "EBL" : "DBLE") + " didn't go off";
                                        if (cV) TitanLaser.Ebl(0, -1);
                                        else if (TitanLaser.Dble(true, -1)) dbleIsOff = true;   // the app hears from us every second above, else it puts DBLE on
                                        nextCal = DateTime.Now.AddMilliseconds(400);   // read back
                                    }
                                }
                            }
                            else if (calWas == 0 || (cV ? TitanLaser.Ebl(calWas, -1) : TitanLaser.Dble(false, -1)))
                            {
                                TitanLaser.Log("calibration over: " + (cV ? "EBL" : "DBLE") + " as it was (" + calWas + ")");
                                SetIni("CalDimWas", ""); dbleIsOff = false; dbleSynced = false; eblSent = ""; calOff = false; calWas = -1;
                            }
                            else nextCal = DateTime.Now.AddSeconds(1);
                        }
                        CalDimState(cV);   // 2.250.5
                    }
                    else if (!TitanLaser.Ready) { dbleSynced = false; eblSent = ""; }
                    else if (TitanLaser.Valerion && DateTime.Now >= nextDble && !dpIsOn && !dpTaking && DateTime.Now >= dpGone)   // 2.244.17: EBL stays off while EBL+ holds
                    {
                        // 2.201.0: the Valerion's EBL: off = high_dynamic 0, on = the level read at connect. After every
                        // switch on, and every 5 s while it is on, Custom EBL sends its values again (the projector puts
                        // its own back whenever it applies EBL itself). Custom EBL going off puts the level back once.
                        bool wantE = dble || eblCustom || eblSent.Length > 0;
                        if (wantE && !dbleSynced)
                        {
                            int lv = TitanLaser.EblRead();
                            if (lv == 1 || lv == 2 || lv == 4) eblOn = lv;
                            TitanLaser.Log("EBL: the projector reads " + lv + "; on = " + eblOn);
                            if (TitanLaser.Ebl(eblOn, -1)) { dbleSynced = true; dbleIsOff = false; eblSent = ""; nextEblSend = DateTime.MinValue; }
                            else nextDble = DateTime.Now.AddSeconds(1);
                        }
                        else if (dbleSynced && wantDbleOff != dbleIsOff)
                        {
                            if (TitanLaser.Ebl(wantDbleOff ? 0 : eblOn, frame)) { dbleIsOff = wantDbleOff; if (!dbleIsOff) nextEblSend = DateTime.MinValue; }
                            else nextDble = DateTime.Now.AddSeconds(1);
                        }
                        else if (dbleSynced && eblCustom && !dbleIsOff && (eblSig != eblSent || DateTime.Now >= nextEblSend))
                        {
                            if (eblOn != 2 && eblSent.Length == 0) { eblOn = 2; TitanLaser.Ebl(2, -1); }   // Custom EBL goes on top of High
                            int[] v = new int[6]; for (int i = 0; i < 6; i++) v[i] = EblVal(i);
                            if (TitanLaser.EblValues(v, eblSig != eblSent)) eblSent = eblSig;
                            nextEblSend = DateTime.Now.AddSeconds(5);
                        }
                        else if (dbleSynced && !eblCustom && eblSent.Length > 0 && !dbleIsOff)
                        {
                            if (TitanLaser.Ebl(eblOn, -1)) { eblSent = ""; TitanLaser.Log("Custom EBL off: the projector's own values again"); }
                            else nextDble = DateTime.Now.AddSeconds(1);
                        }
                    }
                    else if (!TitanLaser.Valerion && DateTime.Now >= nextDble && !dpIsOn && !dpTaking && DateTime.Now >= dpGone)   // 2.244.0: DBLE stays off while DBLE+ holds
                    {
                        if ((dble || dbleSaved) && !dbleSynced)   // 2.244.2: dbleSaved: also while DBLE+ is on but doesn't hold, as before
                        {
                            if (TitanLaser.Dble(false, -1)) { dbleSynced = true; dbleIsOff = false; }
                            else nextDble = DateTime.Now.AddSeconds(1);
                        }
                        else if (!planDble && wantDbleOff != dbleIsOff)   // with the setting off wantDbleOff is false: back on   // 2.238.0: unless sent ahead
                        {
                            if (TitanLaser.Dble(wantDbleOff, frame)) dbleIsOff = wantDbleOff;
                            else nextDble = DateTime.Now.AddSeconds(1);
                        }
                    }
                    // 2.177.0: iris in dark scenes. Only the iris is switched (GmTvManager 199), never the laser. The iris
                    // as it is at the start of a film is read (200) and remembered; closed means F7.0, open means that
                    // one again. Followed while a film plays; while paused it stays as it is; open again when the film
                    // stops, on a seek, when the setting goes off and when the player closes.
                    if (TitanLaser.Ready && !TitanLaser.Valerion && DateTime.Now >= nextIris)
                    {
                        if (irisNormal >= 0 && playing == null && !capturing && !irisIsClosed) irisNormal = -1;   // read again for the next film
                        if (iris && irisNormal < 0 && (playing != null || capturing))
                        {
                            // 2.180.0: a new film: the banner's count starts again
                            if (irisClosedN != 0 || irisOpenedN != 0) { irisClosedN = 0; irisOpenedN = 0; if (IsHandleCreated) { try { BeginInvoke(new Action(PublishView)); } catch (Exception) { } } }
                            int v = TitanLaser.IrisRead();
                            if (v == 70)
                            {
                                // left closed (the player was closed in a dark scene, or the menu has F7.0): the one remembered
                                int was; if (!int.TryParse(Ini("IrisNormal", "40"), out was) || !TitanLaser.IrisOk(was) || was == 70) was = 40;
                                irisNormal = was; irisIsClosed = true;
                                TitanLaser.Log("iris in dark scenes: the iris reads F7.0 at the start; normal taken as " + was);
                            }
                            else if (TitanLaser.IrisOk(v)) { irisNormal = v; irisIsClosed = false; SetIni("IrisNormal", v.ToString(CultureInfo.InvariantCulture)); TitanLaser.Log("iris in dark scenes: normal iris reads " + v); }
                            else { nextIris = DateTime.Now.AddSeconds(5); TitanLaser.Log("iris in dark scenes: the iris could not be read (" + v + "); not used"); }
                        }
                        else if (irisNormal >= 0)
                        {
                            bool wantClosed;
                            if (!iris || (playing == null && !capturing)) wantClosed = false;
                            else if (FilmHeld()) wantClosed = irisIsClosed;   // paused: as it is
                            else wantClosed = rMagic == 0x4C415352 && rAge >= 0 && rAge < 500 && rIris == 1;
                            if (!planIris && wantClosed != irisIsClosed)   // 2.238.0: unless sent ahead
                            {
                                if (TitanLaser.Iris(wantClosed ? 70 : irisNormal, frame))
                                {
                                    irisIsClosed = wantClosed;
                                    if (wantClosed) irisClosedN = irisClosedN + 1; else irisOpenedN = irisOpenedN + 1;   // 2.180.0: for the banner
                                    if (IsHandleCreated) { try { BeginInvoke(new Action(PublishView)); } catch (Exception) { } }
                                }
                                nextIris = DateTime.Now.AddSeconds(1);   // at most one iris switch a second (also after a call with no answer)
                            }
                        }
                    }
                }
                catch (Exception ex) { TitanLaser.Log("loop: " + ex.Message); Thread.Sleep(500); }
                Thread.Sleep(2);
            }
        }
        // On close, once, from Quit: the windows are hidden, then the loop stops, then everything we switched goes back.
        // 2.244.7: before, this ran only when the window itself closed, which Quit's exit never let happen, and the loop could still
        // switch the light off after it.
        int laserHanded;
        void LaserOnAtExit()
        {
            if (Interlocked.Exchange(ref laserHanded, 1) != 0) return;
            dpStop = true;
            laserEnd = true;
            Thread lt = laserThread;
            if (lt == null) return;
            if (!lt.Join(1500)) TitanLaser.Log("the player is closing: the laser loop is still busy after 1.5 s");
            try
            {
                LaserQueue.CancelAll("the player is closing", true);   // 2.238.0
                // what was sent ahead and isn't known to be undone counts as made
                List<LaserQueue.Item> sent = LaserQueue.TakeResults();
                sent.AddRange(LaserQueue.Snapshot());
                foreach (LaserQueue.Item it in sent)
                {
                    if (it.Kind == 3) dpTaking = true;
                    if (it.Kind > 2 || (!it.State && !(it.Done && it.Ok))) continue;
                    if (it.Kind == 1) dbleIsOff = it.State; else if (it.Kind == 2) irisIsClosed = it.State;
                }
            }
            catch (Exception) { }
            bool pj = TitanLaser.Ready || (LaserApp.On && !TitanLaser.Valerion);
            TitanLaser.Log("the player is closing: light " + (laserIsOff ? "OFF" : "on") + (TitanLaser.LightUsed ? "" : " (never switched)") + ", DBLE " + (dbleIsOff ? "OFF" : "on") + ", iris " + (irisIsClosed ? "closed" : "open") + ", DBLE+ " + (dpIsOn || dpTaking ? "holds" : "doesn't hold"));
            // DBLE+ lets go: the white written back, the colour monitor on, DBLE on (the app does all three)
            try { if (dpIsOn || dpTaking) { double cms; int[] crep; string a = LaserApp.Call('p', 0, new int[0], out cms, out crep); TitanLaser.Log("DBLE+: the laser given back (the player is closing): " + (a ?? "the app didn't answer; it does it by itself after 5 s")); dpIsOn = dpTaking = false; if (a != null) dbleIsOff = false; } } catch (Exception) { }
            try { if (TitanLaser.Valerion && valAppUp) LaserApp.Quit(); } catch (Exception) { }   // 2.244.17: our program on the Valerion ends too
            try { if (TitanLaser.LightUsed && pj) { bool on = TitanLaser.Set(false, -1, -1); if (!on) { LaserApp.Retry(); on = TitanLaser.Set(false, -1, -1); } if (on) laserIsOff = false; } } catch (Exception) { }   // 2.244.7: also when it should be on already
            try   // 2.244.19: closed while a calibration had it off: as it was
            {
                if (calWas >= 0 && calWasV == TitanLaser.Valerion && TitanLaser.Ready
                    && (calWas == 0 || (calWasV ? TitanLaser.Ebl(calWas, -1) : TitanLaser.Dble(false, -1)))) { calWas = -1; SetIni("CalDimWas", ""); dbleIsOff = false; }
            }
            catch (Exception) { }
            try { if (dbleIsOff && pj && !TitanLaser.Valerion && TitanLaser.Dble(false, -1)) dbleIsOff = false; } catch (Exception) { }   // 2.169.0: DBLE back on too
            try { if (TitanLaser.Ready && TitanLaser.Valerion && (dbleIsOff || (EblCustom() && !DpRules()))) { int lv = TitanLaser.EblRead(); TitanLaser.Ebl(lv == 1 || lv == 4 ? lv : 2, -1); dbleIsOff = false; } } catch (Exception) { }   // 2.201.0: EBL back on with the projector's own values
            try { if (irisIsClosed && irisNormal >= 0 && pj && !TitanLaser.Valerion && TitanLaser.Iris(irisNormal, -1)) irisIsClosed = false; } catch (Exception) { }   // 2.177.0: the iris open again too
            try   // 2.166.1: keep what Auto learned for next time
            {
                SetIni("LaserAutoOnMs", Math.Round(TitanLaser.AvgOnMs).ToString(CultureInfo.InvariantCulture));
                SetIni("LaserAutoOffMs", Math.Round(TitanLaser.AvgOffMs).ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception) { }
            TitanLaser.LogFlush(2000);   // 2.255.0: the lines still waiting for the log's own thread are written before the player ends
        }

#else
        void LaserStart() { }
#endif
        void PjRepaint() { try { if (IsHandleCreated) BeginInvoke(new Action(Invalidate)); } catch (Exception) { } }
        void SetIni(string key, string val) { try { Native.WritePrivateProfileString("MediaPlayer", key, val, seedIni); } catch (Exception) { } }

        static System.Windows.Forms.Screen UnpluggedScreen()
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName("Unplugged"))
                    if (p.MainWindowHandle != IntPtr.Zero) return System.Windows.Forms.Screen.FromHandle(p.MainWindowHandle);
            }
            catch (Exception) { }
            return System.Windows.Forms.Screen.PrimaryScreen;
        }

        bool cursorHidden;
        // ---- 1.4.0: Windowed ----------------------------------------------------------------------
        // Settings > Windowed: the library and the film in a normal window that can be moved,
        // resized and maximised, instead of borderless full screen on top of everything. Its
        // place and size are kept (ini [MediaPlayer] Windowed=0/1, WindowRect=x,y,w,h). Frame
        // rate matching and 48 Hz for films work the same as full screen.
        bool Windowed() { return Ini("Windowed", "0") == "1"; }

        Rectangle StageBounds()
        {
            Rectangle full = UnpluggedScreen().Bounds;
            if (!Windowed()) return full;
            string[] p = Ini("WindowRect", "").Split(',');
            int x, y, w, h;
            if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) && int.TryParse(p[2], out w) && int.TryParse(p[3], out h) && w >= 320 && h >= 180)
            {
                Rectangle r = new Rectangle(x, y, w, h);
                foreach (System.Windows.Forms.Screen sc in System.Windows.Forms.Screen.AllScreens)
                    if (sc.WorkingArea.IntersectsWith(r)) return r;
            }
            Rectangle wa = UnpluggedScreen().WorkingArea;
            int ww = wa.Width * 2 / 3, wh = ww * 9 / 16;
            return new Rectangle(wa.X + (wa.Width - ww) / 2, wa.Y + (wa.Height - wh) / 2, ww, wh);
        }

        void WindowStyle(Form f)
        {
            bool w = Windowed();
            if (!w && f.WindowState != FormWindowState.Normal) f.WindowState = FormWindowState.Normal;
            f.FormBorderStyle = w ? FormBorderStyle.Sizable : FormBorderStyle.None;
            f.TopMost = !w;
            f.MinimumSize = w ? new Size(480, 300) : Size.Empty;
            f.Bounds = StageBounds();
        }

#if PLAYER
        // The window moved or was resized: kept, and the other window (library / film) follows.
        bool windowSync;
        void WindowMoved(Form from)
        {
            if (!Windowed() || windowSync || from.WindowState == FormWindowState.Minimized) return;
            windowSync = true;
            try
            {
                Form other = from == this ? (Form)video : this;
                if (from.WindowState == FormWindowState.Normal)
                {
                    Rectangle r = from.Bounds;
                    SetIni("WindowRect", r.X.ToString(CultureInfo.InvariantCulture) + "," + r.Y.ToString(CultureInfo.InvariantCulture) + "," + r.Width.ToString(CultureInfo.InvariantCulture) + "," + r.Height.ToString(CultureInfo.InvariantCulture));
                    if (other != null) { if (other.WindowState != FormWindowState.Normal) other.WindowState = FormWindowState.Normal; other.Bounds = r; }
                }
                else if (other != null && other.WindowState != from.WindowState) other.WindowState = from.WindowState;
            }
            finally { windowSync = false; }
            Invalidate();
            if (ovl != null && video != null && video.Visible) ovl.Kick();
        }

        void SetWindowed(bool on)
        {
            SetIni("Windowed", on ? "1" : "0");
            WindowStyle(this);
            if (video != null) WindowStyle(video);
#if PLAYER
            try
            {
                if (on) { if (backdrop != null) { backdrop.Close(); backdrop = null; } }
                else if (backdrop == null) { backdrop = new Backdrop(this, Bounds); backdrop.Show(); BringToFront(); }
            }
            catch (Exception) { }
#endif
            Activate();
            Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
        protected override void OnResizeEnd(EventArgs e) { base.OnResizeEnd(e); WindowMoved(this); }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); if (WindowState != FormWindowState.Normal || Windowed()) WindowMoved(this); }
        // The window's close button closes the player, the same as Power > Close.
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !quitting) { e.Cancel = true; Quit(); return; }
            base.OnFormClosing(e);
        }
#endif

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
#if PLAYER
            try
            {
                if (!Windowed())   // 1.4.0: no black backdrop behind a window
                {
                backdrop = new Backdrop(this, Bounds);
                backdrop.Show();
                BringToFront();
                }
            }
            catch (Exception) { }
#endif
            Activate();
            Cursor.Hide();
            cursorHidden = true;
            StartMouseTimer();   // 0.9.2: mouse
            // Video Processor stops while the library is up (and a film needs Unplugged closed first).
            Bg2(delegate { CloseUnplugged(); }, delegate { Start(); });
        }

#if PLAYER
        // ---- 2.100.0: the startup greeting (Film leader) -------------------------------------
        bool greetOn, greetThenVp;
        int greetSel;
        Movie greetArt;
        string[] greetLuts;   // 2.104.0: the newest LUT of each projector, read once per greeting

        // The newest LUT in the Calibration folder whose name starts with the projector's name
        // (2.154.2: or its short name: TNM for the Titan Noir Max).
        static string[] LutPrefixes(string projector) { return projector == "Titan" ? new[] { "Titan", "TNM" } : new[] { projector }; }
        static string NewestLut(string projector)
        {
            string best = null; DateTime t = DateTime.MinValue;
            try
            {
                foreach (string f in Directory.GetFiles(CalDir, "*.cube"))
                    if (Array.Exists(LutPrefixes(projector), delegate(string p) { return Path.GetFileName(f).StartsWith(p, StringComparison.OrdinalIgnoreCase); }))
                    {
                        DateTime w = File.GetLastWriteTime(f);
                        if (w > t) { t = w; best = f; }
                    }
            }
            catch (Exception) { }
            return best;
        }

        static readonly string[] GreetNames = { "Valerion Max", "Titan Noir Max" };

        // 2.254.1: the calibration LUT
        // chosen in the LUT row is remembered per projector, clipguard.ini [MediaPlayer] LutChoiceTitan / LutChoiceValerion:
        // "none", "newest" (the newest was chosen, so a new calibration is still picked up), or a file name in the Calibration
        // folder. Nothing saved yet (or the file is gone): the newest, as before. The start greeting loads this instead of always
        // the newest, which turned a chosen None back into the newest LUT at every start.
        static string LutChoiceKey(string proj) { return proj == "Titan" ? "LutChoiceTitan" : proj == "Other" ? "LutChoiceOther" : "LutChoiceValerion"; }   // 2.265.0: Other
        // the LUT for a projector: "" = None, null = none found (the LUT set stays)
        string LutForProjector(string proj)
        {
            string c = Ini(LutChoiceKey(proj), "");
            if (c == "none") return "";
            if (c.Length > 0 && c != "newest")
            {
                string f = Path.Combine(CalDir, c);
                if (File.Exists(f)) return f;
            }
            return NewestLut(proj);
        }
        void RememberLutChoice(string file)
        {
            string proj = ScreenProjector().Split(' ')[0];
            string c = string.IsNullOrEmpty(file) ? "none"
                : string.Equals(file, NewestLut(proj), StringComparison.OrdinalIgnoreCase) ? "newest" : Path.GetFileName(file);
            SetIni(LutChoiceKey(proj), c);
        }
        static readonly string[] GreetDble = { "Universal DBLE", "DBLE High" };

        // 2.265.0: at start the projector is found by itself and its settings are set, with no screen. Only
        // when neither a Titan Noir Max nor a Valerion Max answers does a screen ask (DrawGreet). Before: the greeting asked at
        // every start.
        // What "found" is: adb answers at the address and the device's model / brand says XGIMI or VALERION / VisionMaster
        // (TitanLaser.Open, as before). Order: the projector used last at its remembered address, the other one at its
        // remembered address, then a search of the network for the one used last, then for the other one.
        int greetRow;                 // the screen's rows: 0 a different projector, 1 Titan Noir Max, 2 Valerion Max
        int greetLookGen;             // the "keep looking" thread that counts (a newer pick ends the older one)
        void GreetDetect()
        {
            string adb = AdbPath();
            bool lastVal = LaserDevice() == 1;
            bool wasOther = Ini("GreetProjector", "0") == "2";
            Thread t = new Thread(() =>
            {
                int found = -1;   // GreetNames: 0 Valerion Max, 1 Titan Noir Max
                try
                {
                    for (int w = 0; w < 100 && laserBusy && !closing; w++) Thread.Sleep(100);   // a connect already running ends first
                    laserBusy = true;
                    try
                    {
                        bool[] order = { lastVal, !lastVal };
                        foreach (bool val in order)
                        {
                            if (found >= 0) break;
                            string man = Ini(val ? "ValerionAdbIp" : "TitanAdbIp", "");
                            string ip = man.Length > 0 ? man : Ini(val ? "ValerionFoundIp" : "TitanFoundIp", "");
                            if (ip.Length > 0 && TitanLaser.Open(adb, ip, val) == null) found = val ? 0 : 1;
                        }
                        foreach (bool val in order)
                        {
                            if (found >= 0) break;
                            if (Ini(val ? "ValerionAdbIp" : "TitanAdbIp", "").Length > 0) continue;   // a fixed address: no search (as LaserEnsure)
                            string ip = TitanLaser.Find(adb, val);
                            if (ip != null) { SetIni(val ? "ValerionFoundIp" : "TitanFoundIp", ip); found = val ? 0 : 1; }
                        }
                    }
                    finally { laserBusy = false; }
                }
                catch (Exception ex) { TitanLaser.Log("start: looking for the projector failed: " + ex.Message); }
                TitanLaser.Log(found >= 0 ? "start: found the " + GreetNames[found] + ", its settings are set" : "start: neither a Titan Noir Max nor a Valerion Max answered" + (wasOther ? " (a different projector was chosen before: no question)" : ""));
                int f = found;
                try { BeginInvoke((MethodInvoker)delegate { GreetFound(f, wasOther); }); } catch (Exception) { }
            });
            t.IsBackground = true; t.Name = "projector at start";
            t.Start();
        }
        void GreetFound(int found, bool wasOther)
        {
            if (found >= 0) { string said = GreetApply(found, false); GreetDone(); Say(said.Replace(": ", " found: "), 5000); return; }
            // not found. "A different projector" was answered before: not asked again. A film already playing: not interrupted.
            if (wasOther || playing != null) { GreetDone(); return; }
            greetRow = 0;
            greetOn = true;
            Invalidate();
        }
        // one projector's settings: its LUT, DBLE setting, laser control and lens / geometry profile (what Enter did on the old
        // greeting). sel: GreetNames. keepLooking: picked by hand while it didn't answer: looked for until it does.
        string GreetApply(int sel, bool keepLooking)
        {
            greetLuts = null;
            string lut = LutForProjector(GreetNames[sel].Split(' ')[0]);   // 2.254.1: the saved choice ("" = None), else the newest
            if (lut != null) { UnpluggedSettings.SetLut(lut); UnpluggedSettings.PushLut(); }
            IPlayerHost h = PHost;
            if (h != null) h.SetProjector(sel == 1 ? 1 : 0);
            SetIni("GreetProjector", sel.ToString(CultureInfo.InvariantCulture));
            // 2.168.7: laser off on black follows the pick (Valerion Max = Valerion, Titan Noir Max = TITAN) and finds it
            string dv = sel == 1 ? "0" : "1";
            if (Ini("LaserDevice", "0") != dv) { SetIni("LaserDevice", dv); laserState = ""; PublishView(); }
            int gen = ++greetLookGen;
            if (keepLooking)
            {
                string adbG = AdbPath();
                Thread tg = new Thread(() =>
                {
                    // every 30 s until it answers, another pick is made or the player closes
                    while (!closing && gen == greetLookGen)
                    {
                        try
                        {
                            if (TitanLaser.Ready && TitanLaser.Valerion == (dv == "1")) break;
                            if (!laserBusy)
                            {
                                string w;
                                laserBusy = true; try { w = LaserEnsure(adbG, s2 => { }); } finally { laserBusy = false; }
                                TitanLaser.Log(w == null ? "picked by hand: found the " + PjName + " at " + LaserIp() : "picked by hand, still looking: " + w);
                                if (w == null) break;
                            }
                        }
                        catch (Exception) { }
                        for (int i = 0; i < 60 && !closing && gen == greetLookGen; i++) Thread.Sleep(500);
                    }
                });
                tg.IsBackground = true; tg.Name = "projector, keep looking"; tg.Start();
            }
            LoadScreenProfile();   // 2.105.0: this projector's lens and geometry
            return GreetNames[sel] + ": " + (lut == null ? "no LUT found" : lut.Length == 0 ? "LUT None" : LutName(lut) + " LUT") + ", " + GreetDble[sel];   // 2.254.1: None
        }

        bool GreetKey(Keys k)
        {
            if (k == Keys.Up || k == Keys.Left) { greetRow = (greetRow + 2) % 3; Invalidate(); return true; }
            if (k == Keys.Down || k == Keys.Right) { greetRow = (greetRow + 1) % 3; Invalidate(); return true; }
            if (k == Keys.Enter)
            {
                if (greetRow == 0)
                {
                    // a different projector: Universal, no laser control (the laser loop looks for nothing: pjOther); the LUT set stays
                    IPlayerHost h = PHost;
                    if (h != null) h.SetProjector(0);
                    SetIni("GreetProjector", "2");
                    ++greetLookGen;
                    LoadScreenProfile();
                    GreetDone();
                    Say("A different projector: Universal settings", 4000);
                    return true;
                }
                string said = GreetApply(greetRow == 1 ? 1 : 0, true);
                GreetDone();
                Say(said, 4000);
                return true;
            }
            if (k == Keys.Back || k == Keys.BrowserBack) { GreetDone(); return true; }   // keeps the settings as they are
            return true;
        }

        void GreetDone()
        {
            greetOn = false;
            Invalidate();
            if (greetThenVp) { greetThenVp = false; BeginInvoke((MethodInvoker)delegate { StartCapture(); }); }
        }

        static Font FC(float size)
        {
            // Bahnschrift's condensed cut (Windows 10 and later), else Segoe UI bold; 2.104.0: made once per size
            long k = (long)Math.Round(size * 100);
            Font f;
            if (fontCacheC.TryGetValue(k, out f)) return f;
            f = null;
            foreach (string n in new[] { "Bahnschrift SemiBold Condensed", "Bahnschrift Condensed" })
                if (f == null) try { using (FontFamily ff = new FontFamily(n)) f = new Font(ff, size, FontStyle.Regular, GraphicsUnit.Pixel); } catch (Exception) { }
            if (f == null) f = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
            fontCacheC[k] = f;
            return f;
        }

        static void Spaced(Graphics g, string s, Font f, Color c, float x, float y, float gap)
        {
            using (SolidBrush b = new SolidBrush(c))
            using (StringFormat sf = StringFormat.GenericTypographic)
                foreach (char ch in s)
                {
                    string t = ch.ToString();
                    g.DrawString(t, f, b, x, y, sf);
                    x += (ch == ' ' ? f.Size * 0.3f : g.MeasureString(t, f, 1000, sf).Width) + gap;
                }
        }

        void DrawGreet(Graphics g)
        {
            using (SolidBrush b = new SolidBrush(Bg)) g.FillRectangle(b, -2000, -2000, 6000, 6000);
            // a random film's backdrop from the library, at 4K
            if (greetArt == null && movies.Count > 0)
            {
                List<Movie> withArt = movies.FindAll(delegate(Movie mm) { return mm.Art.Length > 0; });
                if (withArt.Count > 0) greetArt = withArt[new Random().Next(withArt.Count)];
            }
            Image art = greetArt != null ? Img(greetArt, greetArt.Art, 3840, 2160) : null;
            if (art != null) DrawFit(g, art, new RectangleF(0, 0, 1920, 1080), 170, Bg);   // 2.104.0: the dim layer baked in

            // film strip down the left edge
            using (SolidBrush b = new SolidBrush(Color.FromArgb(11, 11, 13))) g.FillRectangle(b, 0, 0, 70, 1080);
            using (SolidBrush b = new SolidBrush(Card))
                for (int i = 0; i < 10; i++) g.FillRectangle(b, 20, 34 + i * 106, 30, 40);
            using (Pen p = new Pen(Color.FromArgb(42, 44, 49), 3)) g.DrawLine(p, 71, 0, 71, 1080);

            // the countdown leader
            const float cx = 540, cy = 540, R = 350;
            using (SolidBrush rb = new SolidBrush(Color.FromArgb(115, 232, 32, 42))) g.FillPie(rb, cx - R, cy - R, 2 * R, 2 * R, -90, 90);
            using (Pen gp = new Pen(Grey, 3))
            {
                g.DrawLine(gp, cx - R, cy, cx + R, cy);
                g.DrawLine(gp, cx, cy - R, cx, cy + R);
                g.DrawEllipse(gp, cx - R + 60, cy - R + 60, 2 * R - 120, 2 * R - 120);
            }
            using (Pen wp = new Pen(Color.White, 6)) g.DrawEllipse(wp, cx - R, cy - R, 2 * R, 2 * R);
            { Font f = FC(420); using (SolidBrush wb = new SolidBrush(Color.White))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("?", f, wb, new RectangleF(cx - R, cy - R + 10, 2 * R, 2 * R), sf); }

            // 2.265.0: the question and the three answers. Shown only when neither projector answered at start. No name on it.
            float x = 1010;
            Spaced(g, "CLIPGUARD MEDIA PLAYER", FontC(28, true), Color.FromArgb(232, 32, 42), x, 150, 8);
            using (SolidBrush wb = new SolidBrush(Color.White))
                g.DrawString("WHICH PROJECTOR ARE YOU USING?", FC(104), wb, new RectangleF(x, 186, 860, 240));
            Txt(g, "We can't find a Titan Noir Max or a Valerion Max on your", 30, false, Grey, x, 420);
            Txt(g, "network. Are you using a different projector?", 30, false, Grey, x, 461);
            string[] rowName = { "A different projector", "Titan Noir Max", "Valerion Max" };
            string[] rowSub = { "Universal settings. Works with any display.", "It's here, just not found yet. Keep looking for it.", "It's here, just not found yet. Keep looking for it." };
            for (int i = 0; i < 3; i++)
            {
                RectangleF r = new RectangleF(x, 560 + i * 152, 780, 128);
                bool sel = i == greetRow;
                using (SolidBrush b = new SolidBrush(sel ? Yellow : Card)) g.FillRectangle(b, r);
                if (sel) using (Pen w = new Pen(Color.White, 4)) g.DrawRectangle(w, r.X - 8, r.Y - 8, r.Width + 16, r.Height + 16);
                Color tc = sel ? Bg : Color.White;
                using (SolidBrush tb = new SolidBrush(tc)) g.DrawString(rowName[i], FC(56), tb, r.X + 30, r.Y + 12);
                Txt(g, rowSub[i], 24, false, sel ? Bg : Grey, r.X + 34, r.Y + 82);
                int ii = i;
                hits.Add(new HitZone { R = r, Select = delegate { greetRow = ii; } });
            }
            Txt(g, "Up / Down to choose, Enter to continue. A Titan or Valerion is picked up by itself once it answers.", 22, false, Grey, x, 1010);
        }

        // 2.100.0: the display as the player wants it: 3840 x 2160 at 23.976 Hz (saved as
        // Windows' setting), RGB 10-bit full range, and Reference mode's defaults (a straight
        // gamma ramp, digital vibrance and hue at default). Returns a note when something
        // could not be set.
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string driver, string device, string output, IntPtr init);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr hdc, ushort[] ramp);
        static string ForceDisplay(string dev, bool flag, bool bt2020, bool films48, bool eightBit)
        {
            List<string> bad = new List<string>();
            try
            {
                DEVMODE cur = NewMode();
                // 2.128.10: 4K at 47.952 or 48 Hz (twice the film's rate, a custom resolution) is
                // kept as well; Windows reports 47.952 as 47. 2.129.0: with 48 Hz for films,
                // 47.952 (or 48) is the one set when the display offers it.
                int[] keepHz = films48 ? new[] { 47, 48 } : new[] { 23, 47, 48 };
                int[] wantHz = films48 ? new[] { 47, 48, 23 } : new[] { 23 };
                if (EnumDisplaySettingsW(dev, ENUM_CURRENT_SETTINGS, ref cur)
                    && !(cur.dmPelsWidth == 3840 && cur.dmPelsHeight == 2160 && Array.IndexOf(keepHz, cur.dmDisplayFrequency) >= 0))
                {
                    int foundHz = 0;
                    foreach (int hz in wantHz)
                    {
                        for (int i = 0; foundHz == 0; i++)
                        {
                            DEVMODE m = NewMode();
                            if (!EnumDisplaySettingsW(dev, i, ref m)) break;
                            if (m.dmPelsWidth == 3840 && m.dmPelsHeight == 2160 && m.dmDisplayFrequency == hz) foundHz = hz;
                        }
                        if (foundHz != 0) break;
                    }
                    bool found = foundHz != 0;
                    if (!found) bad.Add("4K 23.976 Hz (not offered by the display)");
                    else if (cur.dmPelsWidth == 3840 && cur.dmPelsHeight == 2160 && cur.dmDisplayFrequency == foundHz) { }
                    else
                    {
                        DEVMODE set = cur;
                        set.dmPelsWidth = 3840; set.dmPelsHeight = 2160; set.dmDisplayFrequency = foundHz;
                        set.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
                        if (ChangeDisplaySettingsExW(dev, ref set, IntPtr.Zero, 1 /* CDS_UPDATEREGISTRY */, IntPtr.Zero) != 0) bad.Add("4K 23.976 Hz");
                        else Thread.Sleep(3000);   // the link re-syncs before the colour settings
                    }
                }
            }
            catch (Exception) { }
            if (!NvRange.ForceRgbFull(dev, eightBit)) bad.Add(eightBit ? "RGB 8-bit Full" : "RGB 10-bit Full");   // 2.181.0: Output bit depth
            if (flag && !NvRange.SendColorimetry(dev, bt2020)) bad.Add(bt2020 ? "BT.2020 flag" : "BT.709 flag");   // 2.106.2 / 2.108.0
            NvRange.ResetVibranceHue(dev);
            try
            {
                IntPtr dc = CreateDC("DISPLAY", dev, null, IntPtr.Zero);
                if (dc != IntPtr.Zero)
                {
                    ushort[] ramp = new ushort[768];
                    for (int i = 0; i < 256; i++) ramp[i] = ramp[256 + i] = ramp[512 + i] = (ushort)(i * 257);
                    SetDeviceGammaRamp(dc, ramp);
                    DeleteDC(dc);
                }
            }
            catch (Exception) { }
            return bad.Count > 0 ? "Display: could not set " + string.Join(", ", bad.ToArray()) : "";
        }

#endif
#if PLAYER
        // ---- 2.105.0: anamorphic lens and 12-point screen geometry, per projector ----------
        // Saved as "<projector>.screen" in the Calibration folder (next to its LUTs) and loaded
        // with the projector (the startup greeting's choice). The renderer reads it through
        // Local\ClipGuard_view_v1: lens x100, screen x100, the film's aspect x1000 (0 = the
        // frame's own, -1 = not scope), geometry on, 0, then the 12 points' moves (4 across x
        // 3 down, row by row, x / y in 1/10000 of the width / height).
        sealed class ScreenProf
        {
            public int Lens, Screen = 240, Mode;   // Mode: 0 Auto, 1 Scope, 2 Not scope
            public bool GeoOn = true;
            public int[] Pt = new int[24];
            public bool CaOn = true;            // 2.157.0: lens colour fringe correction
            public int[] Ca = new int[60];      // 5 x 3 zones, row by row: red x, y, blue x, y in 1/100 px at 4K
        }
        static readonly int[] LensVals = { 0, 125, 133, 150 };
        ScreenProf scrProf = new ScreenProf();
        int viewAspect;   // the film's aspect sent with the lens (x1000; 0 frame, -1 not scope)
        MemoryMappedFile viewMap;
        MemoryMappedViewAccessor viewAcc;
        int viewSeq;
        int viewFilm;   // 2.105.2: counts films, so the renderer starts each one's scope check afresh

        string ScreenProjector() { string gp = Ini("GreetProjector", "0"); return gp == "2" ? "Other projector" : GreetNames[gp == "1" ? 1 : 0]; }   // 2.265.0: "2" = a different projector: its own lens / geometry file and LUT choice
        string ScreenFile() { return Path.Combine(CalDir, ScreenProjector() + ".screen"); }

        // public 2.0.0: settings kept by public 1.x under other names are brought over (each only while the new name is not
        // set yet, so a later choice is never overwritten). Left at the new defaults, because they mean something else now:
        // LaserOnEarly (-> LaserOnTime2), LaserOffTime (ms; now frames) and DbleDarkBelow (DBLE level; now the average).
        void CarryFrom1x()
        {
            try
            {
                string[][] map = { new[] { "EblPlus", "DblePlusV" }, new[] { "EblPlusLift", "DpLiftV" }, new[] { "EblPlusDeep", "DpDeepestV" },
                                   new[] { "EblStayDark", "DpStayDarkV" }, new[] { "EblSmooth", "DpSmoothV" }, new[] { "EblIgnoreSubs", "IgnoreSubsV" }, new[] { "DbleIgnoreSubs", "IgnoreSubs" } };   // the last four: public 1.19.0
                foreach (string[] m in map) { string o = Ini(m[0], "").Trim(); if (o.Length > 0 && Ini(m[1], "").Trim().Length == 0) SetIni(m[1], o); }
                // 1.x kept one "shortest black" for both projectors; here the Valerion has its own
                string sh = Ini("LaserShort", "").Trim();
                if (sh.Length > 0 && Ini("LaserDevice", "0") == "1" && Ini("LaserShortV", "").Trim().Length == 0) SetIni("LaserShortV", sh);
            }
            catch (Exception) { }
        }
        // 1.x kept the lens / screen geometry / fringe values in "Screen.screen"; here each projector has its own file. A
        // projector without one yet starts from the 1.x file (same format).
        void CarryScreenFile()
        {
            try
            {
                string old = Path.Combine(CalDir, "Screen.screen"), now = ScreenFile();
                if (!File.Exists(now) && File.Exists(old)) File.Copy(old, now);
            }
            catch (Exception) { }
        }
        void LoadScreenProfile()
        {
            CarryScreenFile();
            ScreenProf p = new ScreenProf();
            bool layout2 = false;
            try
            {
                if (File.Exists(ScreenFile()))
                    foreach (string line in File.ReadAllLines(ScreenFile()))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
                        int n;
                        if (k == "lens" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) p.Lens = Array.IndexOf(LensVals, n) >= 0 ? n : 0;
                        else if (k == "screen" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) p.Screen = n == 235 ? 235 : 240;
                        else if (k == "shape" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) p.Mode = Math.Max(0, Math.Min(2, n));
                        else if (k == "geometry") p.GeoOn = v != "0";
                        else if (k == "layout" && v == "2") layout2 = true;   // 2.106.0
                        else if (k == "fringe") p.CaOn = v != "0";   // 2.157.0
                        else if (k == "fringe_zones")
                        {
                            string[] parts = v.Split(',');
                            for (int i = 0; i < 60 && i < parts.Length; i++)
                                if (int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) p.Ca[i] = Math.Max(-800, Math.Min(800, n));
                        }
                        else if (k == "points")
                        {
                            string[] parts = v.Split(',');
                            for (int i = 0; i < 24 && i < parts.Length; i++)
                                if (int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) p.Pt[i] = Math.Max(-2500, Math.Min(2500, n));
                        }
                    }
            }
            catch (Exception) { }
            if (!layout2) p.Pt = new int[24];   // 2.106.0: points from the old layout (4 x 3) start again
            scrProf = p;
            PublishView();
        }

        void SaveScreenProfile()
        {
            try
            {
                Directory.CreateDirectory(CalDir);
                List<string> pts = new List<string>(), cas = new List<string>();
                foreach (int v in scrProf.Pt) pts.Add(v.ToString(CultureInfo.InvariantCulture));
                foreach (int v in scrProf.Ca) cas.Add(v.ToString(CultureInfo.InvariantCulture));
                File.WriteAllLines(ScreenFile(), new[] {
                    "; ClipGuard screen: anamorphic lens and 12-point geometry for " + ScreenProjector(),
                    "lens=" + scrProf.Lens.ToString(CultureInfo.InvariantCulture),
                    "screen=" + scrProf.Screen.ToString(CultureInfo.InvariantCulture),
                    "shape=" + scrProf.Mode.ToString(CultureInfo.InvariantCulture),
                    "geometry=" + (scrProf.GeoOn ? "1" : "0"),
                    "layout=2",
                    "points=" + string.Join(",", pts.ToArray()),
                    "fringe=" + (scrProf.CaOn ? "1" : "0"),   // 2.157.0: lens colour fringe, 5 x 3 zones (red x, y, blue x, y in 1/100 px at 4K)
                    "fringe_zones=" + string.Join(",", cas.ToArray()) });
            }
            catch (Exception) { }
            PublishView();
        }

        // Once per film (or capture): the film's shape for the lens. It isn't changed while
        // the film plays.
        void ViewForFilm(Movie m)
        {
            // 2.105.2: Plex's aspect is the file's (a letterboxed scope film reads 1.78), so Auto
            // leaves it to the renderer, which reads the letterbox once at the film's start.
            viewAspect = scrProf.Mode == 1 ? 2400 : (scrProf.Mode == 2 ? -1 : 0);
            viewFilm++;
            PublishView();
        }

        // 2.154.0: gamut mapping to the projector's measured primaries: only for a LUT built
        // without the edge fade (its .txt says edge=map) for BT.2020. The renderer also needs
        // BT.2020 output and the LUT in Full 3D.
        // 2.244.20: the Valerion's currents don't say what temperature its white was
        // set at. A calibration saves the laser's temperature with the LUT (laser_temp= in its .txt) and EBL+ keeps the white as it is there.
        // x100; 41 C (the white of 16 Dec 2026) without a LUT or for one without it.
        volatile int lutTemp = LutGamut.NoTemp;
        string gmKey;
        LutGamut.Prims gmPrims;
        double[,] gmM, gmI; double[] gmY;
        void WriteGamut(MemoryMappedViewAccessor a)
        {
            string f = UnpluggedSettings.LutFile();
            string t = string.IsNullOrEmpty(f) ? "" : Path.ChangeExtension(f, ".txt");
            string key = f + "|" + (t.Length > 0 && File.Exists(t) ? File.GetLastWriteTimeUtc(t).Ticks.ToString(CultureInfo.InvariantCulture) : "");
            if (key != gmKey)
            {
                gmKey = key;
                gmPrims = LutGamut.Read(f);
                lutTemp = LutGamut.LaserTemp(t);   // 2.244.20
                gmM = gmI = null; gmY = null;
                if (gmPrims != null && gmPrims.EdgeByMap)   // 2.155.0: BT.709 too
                {
                    try { LutGamut.Matrices(gmPrims, out gmM, out gmI, out gmY); } catch (Exception) { gmM = null; }
                    if (gmM != null) for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) if (double.IsNaN(gmM[i, j]) || double.IsInfinity(gmM[i, j]) || double.IsNaN(gmI[i, j]) || double.IsInfinity(gmI[i, j])) gmM = null;
                }
                PlayerLog.Write("[GAMUT] LUT " + (f.Length > 0 ? Path.GetFileName(f) : "none") + ": " + (gmM != null ? "gamut mapping to its primaries (gamma " + gmPrims.Gamma.ToString("0.0#", CultureInfo.InvariantCulture) + ")" : gmPrims != null ? "primaries listed, no gamut mapping (not a gamut-mapped LUT)" : "no primaries"));
            }
            bool on = gmM != null;
            a.Write(200, on ? 1 : 0);
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    a.Write(204 + (i * 3 + j) * 4, on ? (float)gmM[i, j] : 0f);
                    a.Write(240 + (i * 3 + j) * 4, on ? (float)gmI[i, j] : 0f);
                }
            for (int i = 0; i < 3; i++) a.Write(276 + i * 4, on ? (float)gmY[i] : 0f);
            a.Write(288, gmPrims != null ? (float)gmPrims.Gamma : 0f);   // 2.244.6: for every LUT that says its gamma (was: gamut-mapped ones only)
            // 2.154.2: the advanced banner: on/off, and the LUT's primaries whether or not it maps to them
            a.Write(292, Ini("AdvBanner", "0") == "1" ? 1 : 0);
            bool pOk = gmPrims != null;
            a.Write(296, pOk ? 1 : 0);
            for (int i = 0; i < 3; i++)
            {
                a.Write(300 + i * 8, pOk ? (float)gmPrims.P[i][0] : 0f);
                a.Write(304 + i * 8, pOk ? (float)gmPrims.P[i][1] : 0f);
            }
            a.Write(324, pOk && gmPrims.White != null ? (float)gmPrims.White[0] : 0f);
            a.Write(328, pOk && gmPrims.White != null ? (float)gmPrims.White[1] : 0f);
            a.Write(332, pOk ? (float)(LutGamut.Coverage(gmPrims, LutGamut.B2020) * 100) : 0f);
            a.Write(336, pOk ? (float)(LutGamut.Coverage(gmPrims, LutGamut.DciP3) * 100) : 0f);
            a.Write(340, pOk ? (float)(LutGamut.Coverage(gmPrims, LutGamut.B709) * 100) : 0f);
            a.Write(344, pOk && !gmPrims.Space2020 ? 0 : 1);
            bool lOk = pOk && gmPrims.L != null;   // 2.155.2: the primaries through the LUT
            a.Write(348, lOk ? 1 : 0);
            for (int i = 0; i < 3; i++) { a.Write(352 + i * 8, lOk ? (float)gmPrims.L[i][0] : 0f); a.Write(356 + i * 8, lOk ? (float)gmPrims.L[i][1] : 0f); }   // 2.155.0: the LUT's target space (the output must match it for gamut mapping)
            // 2.157.0: lens colour fringe: on at 376, the 60 zone values from 380
            a.Write(376, scrProf.CaOn ? 1 : 0);
            // 2.157.3: negated: a + value now moves the colour right / down (the renderer's offset
            // is where it samples from, so the picture moved the other way to the arrows)
            for (int i = 0; i < 60; i++) a.Write(380 + i * 4, scrProf.Ca != null && i < scrProf.Ca.Length ? -scrProf.Ca[i] : 0);
        }

        void PublishView()
        {
            try
            {
                if (viewAcc == null)
                {
                    viewMap = MemoryMappedFile.CreateOrOpen(@"Local\ClipGuard_view_v1", 4096);
                    viewAcc = viewMap.CreateViewAccessor(0, 4096);
                }
                int mode = scrProf.Mode;
                int aspect = mode == 1 ? 2400 : (mode == 2 ? -1 : viewAspect);
                viewAcc.Write(8, scrProf.Lens);
                viewAcc.Write(12, scrProf.Screen);
                viewAcc.Write(16, aspect);
                viewAcc.Write(20, scrProf.GeoOn ? 1 : 0);
                viewAcc.Write(24, viewFilm);
                for (int i = 0; i < 24; i++) viewAcc.Write(28 + i * 4, scrProf.Pt[i]);
                int cbs = ClipBitState();   // 2.109.0: ClipBit decides
                viewAcc.Write(124, cbs != 0 ? DetDetail() : 0);
                viewAcc.Write(128, cbs != 0 ? DetGrain() : 0);
                viewAcc.Write(132, cbs);
                viewAcc.Write(136, (int)Math.Min(int.MaxValue, ClipBitKbps()));
                viewAcc.Write(140, ClipBitMode());
                const bool capLens = false;
                viewAcc.Write(144, capLens ? 0 : LensUp());   // 2.110.0 (2.115.0: 0 Standard, 1 Neural 2x first, 2 Lightweight)
                viewAcc.Write(148, ChromaCg());   // 2.111.0
                viewAcc.Write(152, Ini("Ravu", "1") == "1" ? 1 : 0);   // 2.114.0: RAVU-Zoom-AR for upscales
                viewAcc.Write(156, SsimDown());   // 2.114.0: SSimDownscaler for downscales
                // 2.120.0: the theme, so the renderer's banner and in-film panel match the player
                viewAcc.Write(168, Bg.ToArgb() & 0xFFFFFF);
                viewAcc.Write(172, Card.ToArgb() & 0xFFFFFF);
                viewAcc.Write(176, Dim.ToArgb() & 0xFFFFFF);
                viewAcc.Write(180, Grey.ToArgb() & 0xFFFFFF);
                viewAcc.Write(184, Yellow.ToArgb() & 0xFFFFFF);
                viewAcc.Write(164, 1);
                viewAcc.Write(188, S3d());
                viewAcc.Write(192, RifePct());   // 2.144.0: 0 off, 10-100 strength (2.150.0: 5-100)
                WriteGamut(viewAcc);   // 2.154.0
                viewAcc.Write(620, RifeMove());   // 2.159.0: ViewShared.rifeMove
                viewAcc.Write(624, LaserMode() == 1 ? 1 : 0);   // 2.164.0: ViewShared.laserMode, laserLead, laserMin
                viewAcc.Write(628, LaserOnFrames());    // 2.168.4: how early on is sent, frames (was ms)
                viewAcc.Write(632, LaserOffMs());   // 2.166.0: how early off is sent, ms
                viewAcc.Write(636, LaserVp() ? 1 : 0);   // public 1.9.0: ViewShared.laserVp (Capture sound Receiver)
                viewAcc.Write(640, LaserShort());   // 2.168.2: ViewShared.laserShort
                viewAcc.Write(644, LaserOffVp());   // public 1.9.0: ViewShared.laserOffVp
                bool vEbl = LaserDevice() == 1;   // 2.201.0: the Valerion: EBL's own rows (dbleCut 2, dbleDark 1000 + level)
                viewAcc.Write(648, vEbl ? (EblCutUsed() ? 2 : 0) : (DbleCutUsed() ? 1 : 0));   // 2.169.0: ViewShared.dbleCut, dbleLead, dbleBack
                viewAcc.Write(652, vEbl ? EblCutLead() : DbleCutLead());
                viewAcc.Write(656, vEbl ? EblCutBack() : DbleCutBack());
                viewAcc.Write(660, vEbl ? (EblDarkUsed() ? 1000 + EblDarkBelow() : 0) : (DbleDarkUsed() ? 2000 + DbleDarkAvg() : 0));   // 2.242.0: 2000 + the average x10   // 2.171.0: ViewShared.dbleDark
                viewAcc.Write(664, LaserDevice() == 0 ? IrisDark() : 0);   // 2.177.0: ViewShared.irisDark, irisBelow, irisGain, irisDelay
                viewAcc.Write(668, IrisCloseBelow());
                viewAcc.Write(672, IrisGain());
                viewAcc.Write(676, IrisGainDelay());
                viewAcc.Write(680, Math.Max(IrisOpenAt(), IrisCloseBelow() + 10));   // 2.178.0: ViewShared.irisOpen
                viewAcc.Write(684, irisClosedN);   // 2.180.0: ViewShared.irisNClose, irisNOpen
                viewAcc.Write(688, irisOpenedN);
                // 692-704: ViewShared.dpOn, dpWhy, dpTemp, dpCur: from the laser loop (2.244.0); 708, 712: appPath, appMs10
                viewAcc.Write(716, DpRules() ? DpLift() : 0);   // 2.244.2: ViewShared.dpLift
                viewAcc.Write(720, laserGrey ? 1 : 0);   // 2.244.8: ViewShared.dpTest
                viewAcc.Write(724, DpDeep());   // 2.244.15: ViewShared.dpDeep
                viewAcc.Write(728, vEbl && DpRules() ? 1 : 0);   // 2.244.17: ViewShared.dpProj: 1 = the Valerion's EBL+
                viewAcc.Write(732, DpDark());   // 2.251.0: ViewShared.dpDark: Stay dark
                viewAcc.Write(736, DpSmooth());   // 2.252.0: ViewShared.dpSmooth: Smooth deep scenes
                viewAcc.Write(740, SubIgnOf(LaserDevice()) ? 1 : 0);   // 2.253.0: ViewShared.subIgn: Ignore subtitles (the projector in use)
                { int vn = 0; string[] vq = PlayerProgram.MediaPlayerVersion.Split('.'); int va, vb, vc; if (vq.Length == 3 && int.TryParse(vq[0], out va) && int.TryParse(vq[1], out vb) && int.TryParse(vq[2], out vc)) vn = va * 1000000 + vb * 1000 + vc; viewAcc.Write(756, vn); }   // 2.264.0: ViewShared.ver: this player's version, for the renderer's banner, menu and log
                viewAcc.Write(752, DpFixBits());   // 2.262.0: ViewShared.dpFix: which laser colour corrections are saved and were taken (the banner's applied row)
                viewAcc.Write(760, CapFiles() ? 0 : 1);   // public edition: ViewShared.capOld: 1 = Capture sound Receiver (public 1.14.0's capFiles, the other way round, so the private player's 0 stays "like files")
                viewAcc.Write(748, MlGen());   // 2.256.0: ViewShared.mlGen: Tone models, 0 Gen 1, 1 Gen 2
                LaserStart();   // 2.167.0: always (it also reads the renderer's hold for the sound); the TITAN only when laser off on black is on
                viewAcc.Write(196, RifeUp());   // 2.150.0: the made frame's upscale: 0 Lanczos, 1 RAVU-Zoom-AR   // 2.141.0: RIFE 48p (ViewShared.rife)   // 2.139.0: 3D films (the renderer's ViewShared.stereo)
                viewAcc.Write(4, ++viewSeq);
                viewAcc.Write(0, 0x56574543);
            }
            catch (Exception) { }
            if (playing != null && paused) UnpluggedSettings.Redraw();
        }

        // ---- Define screen: the editor (the player's own screen, drawn through the same
        // warp the renderer uses, so what lines up here lines up on films) ----------------
        bool geoEdit;
        int geoSel;
        int[] geoUndo;
        Keys geoLastKey;
        DateTime geoLastAt;
        int geoRun;
        // 2.106.0: all 12 on the edges: 0-3 the top (left to right), 4-7 the bottom, 8-9 the
        // left side (upper, lower third), 10-11 the right side. OK goes round clockwise.
        static readonly string[] GeoPointNames = {
            "top left corner", "top, left third", "top, right third", "top right corner",
            "bottom left corner", "bottom, left third", "bottom, right third", "bottom right corner",
            "left side, upper third", "left side, lower third", "right side, upper third", "right side, lower third" };
        static readonly int[] GeoOrder = { 0, 1, 2, 3, 10, 11, 7, 6, 5, 4, 9, 8 };
        static readonly float[] GeoU = { 0f, 1f / 3f, 2f / 3f, 1f, 0f, 1f / 3f, 2f / 3f, 1f, 0f, 0f, 1f, 1f };
        static readonly float[] GeoV = { 0f, 0f, 0f, 0f, 1f, 1f, 1f, 1f, 1f / 3f, 2f / 3f, 1f / 3f, 2f / 3f };

        // ---- 2.157.0: lens colour fringe: the editor runs over a test pattern played as a film,
        // so the renderer's correction is what you see ------------------------------------
        bool caEdit;
        int caZone = 7, caCh;   // caCh 0 red, 1 blue
        int[] caUndo;
        Keys caLastKey;
        DateTime caLastAt;
        int caRun;
        // 2.157.2: an on-screen panel that stays up the whole time. Select mode: arrows move the
        // yellow highlight between buttons, OK presses it. Adjust mode: arrows move the fringe,
        // OK or Back go back to Select. The panel also takes mouse clicks.
        bool caAdjust;
        int caFocus = 7;
        readonly List<KeyValuePair<RectangleF, int>> caHits = new List<KeyValuePair<RectangleF, int>>();
        const int CaBRed = 15, CaBBlue = 16, CaBMove = 17, CaBUndoZone = 18, CaBZeroZone = 19, CaBSave = 20, CaBCancel = 21;
        static readonly int[][] CaRows = {
            new[] { 0, 1, 2, 3, 4 }, new[] { 5, 6, 7, 8, 9 }, new[] { 10, 11, 12, 13, 14 },
            new[] { CaBRed, CaBBlue }, new[] { CaBMove }, new[] { CaBUndoZone, CaBZeroZone }, new[] { CaBSave, CaBCancel } };
        static readonly string[] CaRowNames = { "top", "middle", "bottom" };
        static readonly string[] CaColNames = { "left", "left of centre", "centre", "right of centre", "right" };
        static readonly Color CaRed = Color.FromArgb(232, 32, 42), CaBlue = Color.FromArgb(40, 110, 230);

        void CaEditStart()
        {
            string clip = Path.Combine(appDir, "ca_pattern.mkv");
            if (!File.Exists(clip)) { message = "The colour fringe pattern is missing: " + clip; Invalidate(); return; }
            caUndo = (int[])scrProf.Ca.Clone();
            scrProf.CaOn = true;
            caZone = 7; caCh = 0; caFocus = 7; caAdjust = false;
            caEdit = true;
            // 2.157.2: the pattern is a scope picture: shown as scope (stretched for the lens) without
            // waiting for the renderer's letterbox check, which this clip (no film) doesn't start
            viewAspect = 2400;
            viewFilm++;
            PublishView();
            PlayerLog.Write("[FRINGE] editor started for " + ScreenProjector() + " (lens " + scrProf.Lens.ToString(CultureInfo.InvariantCulture) + ")");
            Launch(clip, 0, null, false);   // (the film starts a moment later: player is set then)
        }

        void CaEditEnd(bool keep)
        {
            if (!keep && caUndo != null) scrProf.Ca = (int[])caUndo.Clone();
            caEdit = false; caAdjust = false;
            SaveScreenProfile();
            PlayerLog.Write("[FRINGE] " + (keep ? "saved: " : "cancelled, back to: ") + string.Join(",", Array.ConvertAll(scrProf.Ca, x => x.ToString(CultureInfo.InvariantCulture))));
            StopFilm(false);
            viewAspect = scrProf.Mode == 1 ? 2400 : (scrProf.Mode == 2 ? -1 : 0);   // back to the screen's setting
            PublishView();
            message = keep ? "Colour fringe saved for " + ScreenProjector() + "." : "Colour fringe left as it was.";
            Invalidate();
        }

        void CaLog(string what)
        {
            int j = caZone * 4;
            PlayerLog.Write("[FRINGE] " + what + ": " + (caAdjust ? "adjust" : "select") + ", zone " + (caZone + 1).ToString(CultureInfo.InvariantCulture) + ", " + (caCh == 0 ? "red" : "blue")
                + "; red " + scrProf.Ca[j].ToString(CultureInfo.InvariantCulture) + "," + scrProf.Ca[j + 1].ToString(CultureInfo.InvariantCulture)
                + " blue " + scrProf.Ca[j + 2].ToString(CultureInfo.InvariantCulture) + "," + scrProf.Ca[j + 3].ToString(CultureInfo.InvariantCulture) + " (1/100 px)");
        }

        void CaRefresh()
        {
            PublishView();
            if (paused) UnpluggedSettings.Redraw();
            Kick();
            if (ovl != null) ovl.Invalidate();
        }

        // a button pressed (OK on it, or clicked)
        void CaPress(int b)
        {
            caFocus = b;
            if (b < 15) { caZone = b; caFocus = caCh == 0 ? CaBRed : CaBBlue; }   // then pick the colour
            else if (b == CaBRed || b == CaBBlue) { caCh = b == CaBRed ? 0 : 1; caAdjust = true; }
            else if (b == CaBMove) caAdjust = true;
            else if (b == CaBUndoZone) { for (int n = 0; n < 4; n++) scrProf.Ca[caZone * 4 + n] = caUndo[caZone * 4 + n]; }
            else if (b == CaBZeroZone) { for (int n = 0; n < 4; n++) scrProf.Ca[caZone * 4 + n] = 0; }
            else if (b == CaBSave) { CaLog("button " + b); CaEditEnd(true); return; }
            else if (b == CaBCancel) { CaLog("button " + b); CaEditEnd(false); return; }
            CaLog("button " + b);
            CaRefresh();
        }

        // a click on the overlay, in the overlay's 1080-high layout
        public void CaClick(PointF p, bool right)
        {
            if (!caEdit) return;
            if (right) { CaEditKey(Keys.Escape); return; }
            for (int i = caHits.Count - 1; i >= 0; i--)
                if (caHits[i].Key.Contains(p)) { caAdjust = false; CaPress(caHits[i].Value); return; }
        }

        public void CaHover(PointF p)
        {
            if (!caEdit || caAdjust) return;
            for (int i = caHits.Count - 1; i >= 0; i--)
                if (caHits[i].Key.Contains(p)) { if (caFocus != caHits[i].Value) { caFocus = caHits[i].Value; if (ovl != null) ovl.Invalidate(); } return; }
        }

        bool CaEditKey(Keys k)
        {
            bool back = k == Keys.Back || k == Keys.BrowserBack || k == Keys.Escape;
            bool play = k == Keys.MediaPlayPause || k == Keys.Space || k == Keys.Play || k == Keys.Pause;
            bool arrow = k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down;
            if (play) caCh = 1 - caCh;
            else if (k == Keys.MediaStop) { for (int n = 0; n < 4; n++) scrProf.Ca[caZone * 4 + n] = caUndo[caZone * 4 + n]; }   // 2.157.4: undo zone, in either mode
            else if (caAdjust)
            {
                if (back || k == Keys.Enter) { caAdjust = false; caFocus = CaBMove; }
                else if (arrow)
                {
                    // a quarter pixel (at 4K) a press; held or pressed quickly, 1 pixel
                    DateTime now = DateTime.Now;
                    caRun = (k == caLastKey && (now - caLastAt).TotalMilliseconds < 300) ? Math.Min(caRun + 1, 40) : 0;
                    caLastKey = k; caLastAt = now;
                    int step = caRun < 8 ? 25 : 100;
                    int i = caZone * 4 + caCh * 2;
                    if (k == Keys.Left) scrProf.Ca[i] -= step;
                    if (k == Keys.Right) scrProf.Ca[i] += step;
                    if (k == Keys.Up) scrProf.Ca[i + 1] -= step;
                    if (k == Keys.Down) scrProf.Ca[i + 1] += step;
                    scrProf.Ca[i] = Math.Max(-800, Math.Min(800, scrProf.Ca[i]));
                    scrProf.Ca[i + 1] = Math.Max(-800, Math.Min(800, scrProf.Ca[i + 1]));
                }
            }
            else
            {
                if (back) { CaLog("key " + k); CaEditEnd(true); return true; }
                if (k == Keys.Enter) { CaPress(caFocus); return true; }
                if (arrow)
                {
                    int r = 0, c = 0;
                    for (int a = 0; a < CaRows.Length; a++) { int x = Array.IndexOf(CaRows[a], caFocus); if (x >= 0) { r = a; c = x; } }
                    if (k == Keys.Left) c = Math.Max(0, c - 1);
                    else if (k == Keys.Right) c = Math.Min(CaRows[r].Length - 1, c + 1);
                    else
                    {
                        // up / down: keep the same place across the width
                        float u = (c + 0.5f) / CaRows[r].Length;
                        r = k == Keys.Up ? Math.Max(0, r - 1) : Math.Min(CaRows.Length - 1, r + 1);
                        c = Math.Min(CaRows[r].Length - 1, (int)(u * CaRows[r].Length));
                    }
                    caFocus = CaRows[r][c];
                }
            }
            CaLog("key " + k);
            CaRefresh();
            return true;
        }

        static string CaPx(int v) { return (v >= 0 ? "+" : "") + (v / 100.0).ToString("0.00", CultureInfo.InvariantCulture); }

        void CaButton(Graphics g, RectangleF r, int id, string text, Color fill)
        {
            bool foc = !caAdjust && caFocus == id;
            using (SolidBrush b = new SolidBrush(fill)) g.FillRectangle(b, r);
            using (Pen p = new Pen(foc ? Yellow : Color.White, foc ? 6 : 2)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            if (text != null)
            {
                SizeF s = g.MeasureString(text, FontC(20, true));
                Txt(g, text, 20, true, Color.White, r.X + (r.Width - s.Width) / 2, r.Y + (r.Height - 28) / 2);
            }
            caHits.Add(new KeyValuePair<RectangleF, int>(r, id));
        }

        void DrawCaEdit(Graphics g, float W)
        {
            caHits.Clear();
            int row = caZone / 5, col = caZone % 5;
            // the panel at the side away from the zone being set, or (2.157.3) the zone the
            // yellow box is on, so it moves before you land on a zone it covers
            int sideCol = !caAdjust && caFocus < 15 ? caFocus % 5 : col;
            float pw = 440, ph = 1000, px = sideCol >= 3 ? 30 : W - pw - 30, py = 40, x0 = px + 24, iw = pw - 48;
            using (SolidBrush b = new SolidBrush(Color.FromArgb(235, 14, 15, 18))) g.FillRectangle(b, px, py, pw, ph);
            using (Pen p = new Pen(Color.White, 2)) g.DrawRectangle(p, px, py, pw, ph);
            Txt(g, "COLOUR FRINGE", 26, true, Color.White, x0, py + 14);
            Txt(g, ScreenProjector(), 18, false, Color.White, x0, py + 48);
            // the mode, big
            Color cc = caCh == 0 ? CaRed : CaBlue;
            RectangleF mr = new RectangleF(x0, py + 82, iw, 64);
            using (SolidBrush b = new SolidBrush(caAdjust ? cc : Color.FromArgb(42, 45, 51))) g.FillRectangle(b, mr);
            using (Pen p = new Pen(caAdjust ? Yellow : Color.White, caAdjust ? 6 : 2)) g.DrawRectangle(p, mr.X, mr.Y, mr.Width, mr.Height);
            Txt(g, caAdjust ? "ADJUSTING " + (caCh == 0 ? "RED" : "BLUE") : "SELECT", 28, true, Color.White, x0 + 16, py + 96);
            // the 15 zones as the screen: a dot where a zone has a correction
            float gy = py + 166, cw = (iw - 4 * 8) / 5f, chh = 52;
            for (int z = 0; z < 15; z++)
            {
                RectangleF r = new RectangleF(x0 + (z % 5) * (cw + 8), gy + (z / 5) * (chh + 8), cw, chh);
                bool cur = z == caZone;
                CaButton(g, r, z, null, cur ? cc : Color.FromArgb(42, 45, 51));
                Txt(g, (z + 1).ToString(CultureInfo.InvariantCulture), 18, true, Color.White, r.X + 8, r.Y + 4);
                bool set = scrProf.Ca[z * 4] != 0 || scrProf.Ca[z * 4 + 1] != 0 || scrProf.Ca[z * 4 + 2] != 0 || scrProf.Ca[z * 4 + 3] != 0;
                if (set) using (SolidBrush b = new SolidBrush(Color.White)) g.FillEllipse(b, r.Right - 18, r.Bottom - 18, 10, 10);
            }
            float y = gy + 3 * (chh + 8) + 6;
            Txt(g, "Zone " + (caZone + 1).ToString(CultureInfo.InvariantCulture) + ": " + CaRowNames[row] + " " + CaColNames[col], 22, true, Color.White, x0, y);
            y += 40;
            float hw = (iw - 12) / 2;
            CaButton(g, new RectangleF(x0, y, hw, 60), CaBRed, "RED", caCh == 0 ? CaRed : Color.FromArgb(42, 45, 51));
            CaButton(g, new RectangleF(x0 + hw + 12, y, hw, 60), CaBBlue, "BLUE", caCh == 1 ? CaBlue : Color.FromArgb(42, 45, 51));
            y += 72;
            int i = caZone * 4;
            Txt(g, "Red   x " + CaPx(scrProf.Ca[i]) + "   y " + CaPx(scrProf.Ca[i + 1]) + " px", 22, true, caCh == 0 ? Color.White : Color.FromArgb(200, 200, 200), x0, y);
            Txt(g, "Blue  x " + CaPx(scrProf.Ca[i + 2]) + "   y " + CaPx(scrProf.Ca[i + 3]) + " px", 22, true, caCh == 1 ? Color.White : Color.FromArgb(200, 200, 200), x0, y + 32);
            y += 76;
            CaButton(g, new RectangleF(x0, y, iw, 60), CaBMove, "MOVE " + (caCh == 0 ? "RED" : "BLUE") + " WITH ARROWS", Color.FromArgb(42, 45, 51));
            y += 72;
            CaButton(g, new RectangleF(x0, y, hw, 54), CaBUndoZone, "Undo zone", Color.FromArgb(42, 45, 51));
            CaButton(g, new RectangleF(x0 + hw + 12, y, hw, 54), CaBZeroZone, "Zero zone", Color.FromArgb(42, 45, 51));
            y += 66;
            CaButton(g, new RectangleF(x0, y, hw, 54), CaBSave, "Save & exit", Color.FromArgb(42, 45, 51));
            CaButton(g, new RectangleF(x0 + hw + 12, y, hw, 54), CaBCancel, "Cancel", Color.FromArgb(42, 45, 51));
            y += 74;
            string[] help = caAdjust
                ? new[] { "Arrows: move " + (caCh == 0 ? "red" : "blue") + " (hold: faster)", "until the white lines have no", "coloured edge in this zone.", "Play/Pause: switch red / blue", "Stop: undo this zone", "OK or Back: done" }
                : new[] { "Arrows: move the yellow box", "OK: press it", "Pick a zone, then RED or BLUE", "Play/Pause: switch red / blue", "Stop: undo this zone", "Back: save & exit" };
            foreach (string h in help) { Txt(g, h, 20, false, Color.White, x0, y); y += 30; }
        }

        void GeoEditStart()
        {
            geoUndo = (int[])scrProf.Pt.Clone();
            geoEdit = true;
            geoSel = 0;
            Invalidate();
        }

        bool GeoEditKey(Keys k)
        {
            if (k == Keys.Enter) { geoSel = GeoOrder[(Array.IndexOf(GeoOrder, geoSel) + 1) % 12]; Invalidate(); return true; }
            if (k == Keys.Back || k == Keys.BrowserBack || k == Keys.Escape)
            {
                geoEdit = false;
                SaveScreenProfile();
                message = "Screen geometry saved for " + ScreenProjector() + ".";
                Invalidate();
                return true;
            }
            if (k == Keys.MediaStop) { scrProf.Pt = (int[])geoUndo.Clone(); Invalidate(); return true; }   // back to how it was
            if (k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down)
            {
                // 1 pixel (at 4K) a press; held or pressed quickly, faster (up to 16)
                DateTime now = DateTime.Now;
                geoRun = (k == geoLastKey && (now - geoLastAt).TotalMilliseconds < 300) ? Math.Min(geoRun + 1, 40) : 0;
                geoLastKey = k; geoLastAt = now;
                int px = geoRun < 6 ? 1 : (geoRun < 16 ? 4 : 16);
                int i = geoSel * 2;
                if (k == Keys.Left) scrProf.Pt[i] -= (int)Math.Round(px * 10000.0 / 3840);
                if (k == Keys.Right) scrProf.Pt[i] += (int)Math.Round(px * 10000.0 / 3840);
                if (k == Keys.Up) scrProf.Pt[i + 1] -= (int)Math.Round(px * 10000.0 / 2160);
                if (k == Keys.Down) scrProf.Pt[i + 1] += (int)Math.Round(px * 10000.0 / 2160);
                scrProf.Pt[i] = Math.Max(-2500, Math.Min(2500, scrProf.Pt[i]));
                scrProf.Pt[i + 1] = Math.Max(-2500, Math.Min(2500, scrProf.Pt[i + 1]));
                Invalidate();
                return true;
            }
            return true;
        }

        // The same surface as the renderer (2.106.0): each edge a smooth curve through its 4
        // points (a corner, two thirds, a corner), the inside blended from the four edges
        // (a Coons patch), so nothing inside can kink.
        static float Lag4(float t, float a, float b, float c, float d)
        {
            float[] n = { 0f, 1f / 3f, 2f / 3f, 1f }, v = { a, b, c, d };
            float r = 0;
            for (int j = 0; j < 4; j++) { float l = 1; for (int m = 0; m < 4; m++) if (m != j) l *= (t - n[m]) / (n[j] - n[m]); r += l * v[j]; }
            return r;
        }
        // ---- 2.108.0: the screen geometry on the player's own screens (menus, library, and the
        // playback bar and banners over the film). The renderer only bends the film; these are
        // drawn by the player, so each is drawn whole, then bent the same way: a map from each
        // screen pixel to the spot it shows (made once from the 12 points, the renderer's
        // 48 x 27 mesh filled in), then bilinear. Keyed: the overlay's see-through colour
        // stays exact, so its shape stays see-through.
        bool GeoActive()
        {
            if (!scrProf.GeoOn || geoEdit || scrProf.Pt == null) return false;
            foreach (int v in scrProf.Pt) if (v != 0) return true;
            return false;
        }
        sealed class GeoMap
        {
            public int W, H; public string Key;
            public int[] Src;      // source pixel index (top-left tap), -1 = outside the picture
            public byte[] Fx, Fy;  // the bilinear fractions, 0-255
        }
        static GeoMap geoMap;
        static int[] geoBufA, geoBufO;
        static readonly object geoMapLock = new object();
        static GeoMap GetGeoMap(int[] pt, int W, int H)
        {
            string key = W + "x" + H + ":" + string.Join(",", Array.ConvertAll(pt, delegate(int x) { return x.ToString(CultureInfo.InvariantCulture); }));
            lock (geoMapLock)
            {
                if (geoMap != null && geoMap.Key == key) return geoMap;
                GeoMap m = new GeoMap { W = W, H = H, Key = key, Src = new int[W * H], Fx = new byte[W * H], Fy = new byte[W * H] };
                for (int i = 0; i < m.Src.Length; i++) m.Src[i] = -1;
                const int NX = 48, NY = 27;
                PointF[,] P = new PointF[NX + 1, NY + 1];
                for (int j = 0; j <= NY; j++) for (int i = 0; i <= NX; i++) P[i, j] = GeoWarp(pt, i / (float)NX, j / (float)NY, W, H);
                Action<PointF, PointF, PointF, PointF, PointF, PointF> tri = delegate(PointF a, PointF b, PointF c, PointF ua, PointF ub, PointF uc)
                {
                    float den = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
                    if (Math.Abs(den) < 1e-6f) return;
                    int x0 = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)))), x1 = Math.Min(W - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
                    int y0 = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)))), y1 = Math.Min(H - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
                    for (int y = y0; y <= y1; y++)
                    {
                        float py = y + 0.5f;
                        for (int x = x0; x <= x1; x++)
                        {
                            float px = x + 0.5f;
                            float l1 = ((b.Y - c.Y) * (px - c.X) + (c.X - b.X) * (py - c.Y)) / den;
                            float l2 = ((c.Y - a.Y) * (px - c.X) + (a.X - c.X) * (py - c.Y)) / den;
                            float l3 = 1 - l1 - l2;
                            if (l1 < -1e-4f || l2 < -1e-4f || l3 < -1e-4f) continue;
                            float sxp = (l1 * ua.X + l2 * ub.X + l3 * uc.X) * W - 0.5f;
                            float syp = (l1 * ua.Y + l2 * ub.Y + l3 * uc.Y) * H - 0.5f;
                            sxp = Math.Max(0, Math.Min(W - 1.001f, sxp)); syp = Math.Max(0, Math.Min(H - 1.001f, syp));
                            int ix = (int)sxp, iy = (int)syp, o = y * W + x;
                            m.Src[o] = iy * W + ix;
                            m.Fx[o] = (byte)((sxp - ix) * 255); m.Fy[o] = (byte)((syp - iy) * 255);
                        }
                    }
                };
                for (int j = 0; j < NY; j++)
                    for (int i = 0; i < NX; i++)
                    {
                        PointF u00 = new PointF(i / (float)NX, j / (float)NY), u10 = new PointF((i + 1) / (float)NX, j / (float)NY);
                        PointF u01 = new PointF(i / (float)NX, (j + 1) / (float)NY), u11 = new PointF((i + 1) / (float)NX, (j + 1) / (float)NY);
                        tri(P[i, j], P[i + 1, j], P[i, j + 1], u00, u10, u01);
                        tri(P[i + 1, j], P[i + 1, j + 1], P[i, j + 1], u10, u11, u01);
                    }
                geoMap = m;
                return m;
            }
        }
        // Bends src (32bpp, W x H) into a new bitmap. key != 0: that colour stays exact (taps of
        // it are left out of the mix; a pixel nearest to it stays it), outside = key; else black.
        static Bitmap GeoBend(Bitmap src, int[] pt, int key)
        {
            int W = src.Width, H = src.Height;
            GeoMap m = GetGeoMap(pt, W, H);
            System.Drawing.Imaging.PixelFormat pf = System.Drawing.Imaging.PixelFormat.Format32bppArgb;
            Rectangle r = new Rectangle(0, 0, W, H);
            if (geoBufA == null || geoBufA.Length != W * H) { geoBufA = new int[W * H]; geoBufO = new int[W * H]; }   // kept: no 4K garbage per redraw
            int[] a = geoBufA, o = geoBufO;
            System.Drawing.Imaging.BitmapData bd = src.LockBits(r, System.Drawing.Imaging.ImageLockMode.ReadOnly, pf);
            try { System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, a, 0, a.Length); } finally { src.UnlockBits(bd); }
            int outside = key != 0 ? key : unchecked((int)0xFF000000);
            System.Threading.Tasks.Parallel.For(0, H, delegate(int y)
            {
                int row = y * W;
                for (int x = 0; x < W; x++)
                {
                    int i = row + x, s0 = m.Src[i];
                    if (s0 < 0) { o[i] = outside; continue; }
                    int fx = m.Fx[i], fy = m.Fy[i];
                    int sx = s0 % W;
                    int s1 = sx < W - 1 ? s0 + 1 : s0, s2 = s0 + W < a.Length ? s0 + W : s0, s3 = s2 + (s1 - s0);
                    int c0 = a[s0], c1 = a[s1], c2 = a[s2], c3 = a[s3];
                    int w0 = (255 - fx) * (255 - fy), w1 = fx * (255 - fy), w2 = (255 - fx) * fy, w3 = fx * fy;
                    if (key != 0)
                    {
                        int near = fx < 128 ? (fy < 128 ? c0 : c2) : (fy < 128 ? c1 : c3);
                        if (near == key) { o[i] = key; continue; }
                        if (c0 == key) w0 = 0; if (c1 == key) w1 = 0; if (c2 == key) w2 = 0; if (c3 == key) w3 = 0;
                    }
                    int wt = w0 + w1 + w2 + w3;
                    if (wt <= 0) { o[i] = c0; continue; }
                    int rr = (((c0 >> 16) & 255) * w0 + ((c1 >> 16) & 255) * w1 + ((c2 >> 16) & 255) * w2 + ((c3 >> 16) & 255) * w3) / wt;
                    int gg = (((c0 >> 8) & 255) * w0 + ((c1 >> 8) & 255) * w1 + ((c2 >> 8) & 255) * w2 + ((c3 >> 8) & 255) * w3) / wt;
                    int bb = ((c0 & 255) * w0 + (c1 & 255) * w1 + (c2 & 255) * w2 + (c3 & 255) * w3) / wt;
                    int px = unchecked((int)0xFF000000) | (rr << 16) | (gg << 8) | bb;
                    if (key != 0 && px == key) px ^= 0x010000;   // a mix that lands on the key would show through
                    o[i] = px;
                }
            });
            Bitmap dst = new Bitmap(W, H, pf);
            bd = dst.LockBits(r, System.Drawing.Imaging.ImageLockMode.WriteOnly, pf);
            try { System.Runtime.InteropServices.Marshal.Copy(o, 0, bd.Scan0, o.Length); } finally { dst.UnlockBits(bd); }
            return dst;
        }
        int[] GeoPts() { return GeoActive() ? (int[])scrProf.Pt.Clone() : null; }

        // 2.157.4: the lens colour fringe on the player's own screens (menus, the bar over a film,
        // the fringe panel), after the geometry bend, as the renderer does on the film
        int[] CaPts()
        {
            if (!scrProf.CaOn || scrProf.Ca == null) return null;
            foreach (int v in scrProf.Ca) if (v != 0) return (int[])scrProf.Ca.Clone();
            return null;
        }

        static int[] caBufA, caBufO;
        // ca: per zone red x, y, blue x, y in 1/100 px at 4K; + moves the colour right / down.
        // key: the overlay's see-through colour (0 for none): kept, and never mixed in.
        static Bitmap CaShift(Bitmap src, int[] ca, int key)
        {
            int W = src.Width, H = src.Height;
            System.Drawing.Imaging.PixelFormat pf = System.Drawing.Imaging.PixelFormat.Format32bppArgb;
            Rectangle r = new Rectangle(0, 0, W, H);
            if (caBufA == null || caBufA.Length != W * H) { caBufA = new int[W * H]; caBufO = new int[W * H]; }
            int[] a = caBufA, o = caBufO;
            System.Drawing.Imaging.BitmapData bd = src.LockBits(r, System.Drawing.Imaging.ImageLockMode.ReadOnly, pf);
            try { System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, a, 0, a.Length); } finally { src.UnlockBits(bd); }
            float sc = W / 3840f / 100f;
            System.Threading.Tasks.Parallel.For(0, H, delegate(int y)
            {
                int row = y * W;
                float zy = Math.Max(0f, Math.Min(2f, (y + 0.5f) / H * 3f - 0.5f));
                int z0y = Math.Min((int)zy, 1);
                float fy = zy - z0y;
                for (int x = 0; x < W; x++)
                {
                    int i = row + x, c = a[i];
                    if (key != 0 && c == key) { o[i] = key; continue; }
                    float zx = Math.Max(0f, Math.Min(4f, (x + 0.5f) / W * 5f - 0.5f));
                    int z0x = Math.Min((int)zx, 3);
                    float fx = zx - z0x;
                    int za = (z0y * 5 + z0x) * 4, zb = za + 4, zc = za + 20, zd = za + 24;
                    float w0 = (1 - fx) * (1 - fy), w1 = fx * (1 - fy), w2 = (1 - fx) * fy, w3 = fx * fy;
                    // the colour moves by +v: it is read from -v away
                    float rx = -(ca[za] * w0 + ca[zb] * w1 + ca[zc] * w2 + ca[zd] * w3) * sc;
                    float ry = -(ca[za + 1] * w0 + ca[zb + 1] * w1 + ca[zc + 1] * w2 + ca[zd + 1] * w3) * sc;
                    float bx = -(ca[za + 2] * w0 + ca[zb + 2] * w1 + ca[zc + 2] * w2 + ca[zd + 2] * w3) * sc;
                    float by = -(ca[za + 3] * w0 + ca[zb + 3] * w1 + ca[zc + 3] * w2 + ca[zd + 3] * w3) * sc;
                    int rr = CaSample(a, W, H, x + rx, y + ry, 16, key, (c >> 16) & 255);
                    int bb = CaSample(a, W, H, x + bx, y + by, 0, key, c & 255);
                    int px = unchecked((int)0xFF000000) | (rr << 16) | (c & 0x00FF00) | bb;
                    if (key != 0 && px == key) px ^= 0x010000;   // a mix that lands on the key would show through
                    o[i] = px;
                }
            });
            Bitmap dst = new Bitmap(W, H, pf);
            bd = dst.LockBits(r, System.Drawing.Imaging.ImageLockMode.WriteOnly, pf);
            try { System.Runtime.InteropServices.Marshal.Copy(o, 0, bd.Scan0, o.Length); } finally { dst.UnlockBits(bd); }
            return dst;
        }

        // one channel, bicubic (2.158.0: Catmull-Rom, 4 x 4; was bilinear); see-through (key)
        // pixels left out; own value when none is left; kept within the nearest 4 (no halos)
        static int CaSample(int[] a, int W, int H, float x, float y, int sh, int key, int own)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            float fx = x - x0, fy = y - y0;
            float wx0, wx1, wx2, wx3, wy0, wy1, wy2, wy3;
            CaCubic(fx, out wx0, out wx1, out wx2, out wx3);
            CaCubic(fy, out wy0, out wy1, out wy2, out wy3);
            float sum = 0, wt = 0, lo = 255, hi = 0;
            for (int j = 0; j < 4; j++)
                for (int i = 0; i < 4; i++)
                {
                    float wxi = i == 0 ? wx0 : i == 1 ? wx1 : i == 2 ? wx2 : wx3, wyj = j == 0 ? wy0 : j == 1 ? wy1 : j == 2 ? wy2 : wy3;
                    int xx = Math.Max(0, Math.Min(W - 1, x0 + i - 1)), yy = Math.Max(0, Math.Min(H - 1, y0 + j - 1));
                    int c = a[yy * W + xx];
                    if (key != 0 && c == key) continue;
                    float v = (c >> sh) & 255, w = wxi * wyj;
                    sum += v * w; wt += w;
                    if (i >= 1 && i <= 2 && j >= 1 && j <= 2) { if (v < lo) lo = v; if (v > hi) hi = v; }
                }
            if (Math.Abs(wt) <= 0.0001f) return own;
            float r = sum / wt;
            if (hi >= lo) r = Math.Max(lo, Math.Min(hi, r));
            return Math.Max(0, Math.Min(255, (int)(r + 0.5f)));
        }
        static void CaCubic(float t, out float w0, out float w1, out float w2, out float w3)
        {
            float t2 = t * t, t3 = t2 * t;
            w0 = -0.5f * t3 + t2 - 0.5f * t; w1 = 1.5f * t3 - 2.5f * t2 + 1; w2 = -1.5f * t3 + 2 * t2 + 0.5f * t; w3 = 0.5f * t3 - 0.5f * t2;
        }

        static PointF GeoWarp(int[] pt, float u, float v, float W, float H)
        {
            float[] d = new float[2];
            for (int c = 0; c < 2; c++)
            {
                Func<int, float> P = delegate(int i) { return pt[i * 2 + c] / 10000f; };
                float T = Lag4(u, P(0), P(1), P(2), P(3)), B = Lag4(u, P(4), P(5), P(6), P(7));
                float L = Lag4(v, P(0), P(8), P(9), P(4)), R = Lag4(v, P(3), P(10), P(11), P(7));
                float corners = (1 - u) * (1 - v) * P(0) + u * (1 - v) * P(3) + (1 - u) * v * P(4) + u * v * P(7);
                d[c] = (1 - v) * T + v * B + (1 - u) * L + u * R - corners;
            }
            return new PointF((u + d[0]) * W, (v + d[1]) * H);
        }

        void DrawGeoEdit(Graphics g)
        {
            GraphicsState st = g.Save();
            g.ResetTransform();
            float W = ClientSize.Width, H = ClientSize.Height;
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int[] pt = scrProf.Pt;
            float lw = Math.Max(1f, H / 1080f);
            // the grid: 12 x 6, the lines through the points stronger
            using (Pen thin = new Pen(Color.FromArgb(150, 150, 150), lw))
            using (Pen thick = new Pen(Color.White, lw * 2.5f))
            {
                for (int i = 0; i <= 12; i++)
                {
                    float u = i / 12f;
                    PointF[] line = new PointF[49];
                    for (int s2 = 0; s2 <= 48; s2++) line[s2] = GeoWarp(pt, u, s2 / 48f, W, H);
                    g.DrawLines(i % 4 == 0 ? thick : thin, line);
                }
                for (int j = 0; j <= 6; j++)
                {
                    float v = j / 6f;
                    PointF[] line = new PointF[65];
                    for (int s2 = 0; s2 <= 64; s2++) line[s2] = GeoWarp(pt, s2 / 64f, v, W, H);
                    g.DrawLines(j % 2 == 0 ? thick : thin, line);   // 2.106.0: the edges and the side points' thirds
                }
            }
            // the 12 points
            float R = 22 * lw;
            for (int i = 0; i < 12; i++)
            {
                PointF c = GeoWarp(pt, GeoU[i], GeoV[i], W, H);
                RectangleF rr = new RectangleF(c.X - R, c.Y - R, 2 * R, 2 * R);
                if (i == geoSel)
                {
                    using (SolidBrush b = new SolidBrush(Yellow)) g.FillEllipse(b, rr);
                    using (Pen p = new Pen(Color.White, lw * 4)) g.DrawEllipse(p, rr);
                }
                else using (Pen p = new Pen(Color.White, lw * 3)) g.DrawEllipse(p, rr);
            }
            // the instructions, in the middle
            g.Restore(st);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(225, 14, 15, 18))) g.FillRectangle(b, 560, 400, 800, 230);
            using (Pen p = new Pen(Color.White, 2)) g.DrawRectangle(p, 560, 400, 800, 230);
            Txt(g, "DEFINE SCREEN  ·  " + ScreenProjector().ToUpperInvariant(), 26, true, Color.FromArgb(232, 32, 42), 600, 420);
            Txt(g, "Point " + (Array.IndexOf(GeoOrder, geoSel) + 1).ToString(CultureInfo.InvariantCulture) + " of 12:  " + GeoPointNames[geoSel], 30, true, Color.White, 600, 470);
            Txt(g, "Arrows move it onto the screen's edge (hold for faster)", 22, false, Color.White, 600, 525);
            Txt(g, "OK: next point     Back: save     Stop: undo all", 22, true, Color.White, 600, 565);
        }
#endif

        bool startedOnce;
        void Start()
        {
#if PLAYER
            // 2.64.0: Picture > Start in: Video Processor starts the capture at once; the
            // library loads behind it.
            // 2.100.0: first the display is set (4K 23.976 Hz, RGB 10-bit full, Reference-mode
            // defaults), then the greeting asks which projector is on; Video Processor waits for it.
            if (!startedOnce)
            {
                startedOnce = true;
                LoadScreenProfile();   // 2.105.0
                greetThenVp = Ini("StartIn", "Library") == "VideoProcessor";
                greetOn = false;   // 2.265.0: no greeting: the projector is looked for; a screen asks only when none answers
                GreetDetect();
            }
#endif
            if (token.Length == 0) { BeginSignIn(); return; }
            // 2.55.0: the servers that answered last time, and the library as it was, at once;
            // Plex is asked again in the background.
            List<Server> known = LoadServerCache();
            if (known.Count == 0) { FindServers(); return; }
            servers = known;
            if (choice != "all" && servers.Find(delegate(Server x) { return x.Id == choice; }) == null) choice = "all";
            if (LoadLibraryCache())
            {
                scr = Screen2.Home; tab = 0; homeRow = HomeRows()[0];
                Invalidate();
                CheckServersThenRefresh();
            }
            else CheckServersThenRefresh();
        }

        // Each remembered server is asked once (4 s); if one doesn't answer, the full
        // search through plex.tv runs, as before. 2.244.7: not for one that didn't answer last time either (LibraryWatchTick
        // keeps trying it); one that answers again is used again.
        void CheckServersThenRefresh()
        {
            bool showing = scr == Screen2.Home || scr == Screen2.Movies;
            if (!showing) Busy("Connecting to your Plex servers...");
            List<Server> use = new List<Server>(servers);
            List<Server> ok = null;
            Bg2(delegate { ok = AskKnown(use); }, delegate
            {
                bool search = ok.Count == 0;
                foreach (Server sv in use)
                {
                    bool down = !ok.Contains(sv);
                    if (down && !sv.Down) search = true;
                    sv.Down = down;
                }
                if (search) { if (showing) FindServersQuiet(); else FindServers(); return; }
                SaveServerCache();
                LoadLibrary(showing);
            });
        }

        // the ones of these servers that answer at the address we know (4 s)
        List<Server> AskKnown(List<Server> use)
        {
            List<Server> ok = new List<Server>();
            List<Thread> ts = new List<Thread>();
            foreach (Server sv0 in use)
            {
                Server sv = sv0;
                Thread th = new Thread(delegate()
                {
                    try { Plex.Http("GET", sv.Uri + "/identity", sv.Token, 4000); PlexLog("check " + sv.Name + " " + sv.Uri + ": ok"); lock (ok) ok.Add(sv); }
                    catch (Exception ex) { PlexLog("check " + sv.Name + " " + sv.Uri + ": " + PlexErr(ex)); }
                });
                th.IsBackground = true; th.Start(); ts.Add(th);
            }
            foreach (Thread th in ts) th.Join(6000);
            lock (ok) return new List<Server>(ok);
        }

        void FindServersQuiet()
        {
            // The cached library stays on screen while plex.tv is asked.
            Screen2 keep = scr;
            FindServers();
            if (movies.Count > 0) { scr = keep; Invalidate(); }
        }

        void SaveServerCache()
        {
            SetIni("PlexServerCount", servers.Count.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < servers.Count; i++)
            {
                Server sv = servers[i];
                SetIni("PlexSrv" + i.ToString(CultureInfo.InvariantCulture), string.Join("|", new[] {
                    Uri.EscapeDataString(sv.Id), Uri.EscapeDataString(sv.Name), Uri.EscapeDataString(sv.Uri), Uri.EscapeDataString(sv.Token), sv.Owned ? "1" : "0", sv.Down ? "1" : "0" }));
            }
        }

        List<Server> LoadServerCache()
        {
            List<Server> l = new List<Server>();
            int n;
            if (!int.TryParse(Ini("PlexServerCount", "0"), out n)) return l;
            for (int i = 0; i < n && i < 16; i++)
            {
                StringBuilder sb = new StringBuilder(2048);
                GetPrivateProfileString("MediaPlayer", "PlexSrv" + i.ToString(CultureInfo.InvariantCulture), "", sb, sb.Capacity, seedIni);
                string[] f = sb.ToString().Split('|');
                if (f.Length < 5) continue;
                Server sv = new Server();
                sv.Id = Uri.UnescapeDataString(f[0]); sv.Name = Uri.UnescapeDataString(f[1]); sv.Uri = Uri.UnescapeDataString(f[2]);
                sv.Token = Uri.UnescapeDataString(f[3]); sv.Owned = f[4] == "1"; sv.Down = f.Length > 5 && f[5] == "1";
                if (sv.Id.Length > 0 && sv.Uri.Length > 0) l.Add(sv);
            }
            return l;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetPrivateProfileString(string section, string key, string def, StringBuilder ret, int size, string file);

        // The library list on disk (no tokens: those stay in clipguard.ini).
        string LibraryCacheFile { get { return Path.Combine(cacheDir, "library.json"); } }

        static Dictionary<string, object> Pack(Movie m)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["s"] = m.Srv.Id; d["k"] = m.Key; d["t"] = m.Title; d["th"] = m.Thumb; d["a"] = m.Art; d["su"] = m.Summary; d["r"] = m.Rating;
            d["y"] = m.Year; d["du"] = m.Duration; d["o"] = m.Offset; d["v"] = m.ViewCount; d["ad"] = m.AddedAt;
            d["re"] = m.Res; d["h"] = m.Hdr; d["au"] = m.Audio; d["dv"] = m.Dovi; d["fr"] = m.Fps;
            d["ty"] = m.Type; d["st"] = m.ShowTitle; d["sk"] = m.ShowKey; d["pk"] = m.SeasonKey; d["sth"] = m.ShowThumb;
            d["sn"] = m.SeasonNum; d["en"] = m.EpNum; d["lc"] = m.LeafCount; d["vl"] = m.ViewedLeafCount;
                d["lib"] = m.Lib;   // 1.17.0
            return d;
        }

        Movie Unpack(object o)
        {
            string sid = Plex.Str(o, "s");
            Server sv = servers.Find(delegate(Server x) { return x.Id == sid; });
            if (sv == null) return null;
            Movie m = new Movie();
            m.Srv = sv; m.Key = Plex.Str(o, "k"); m.Title = Plex.Str(o, "t"); m.Thumb = Plex.Str(o, "th"); m.Art = Plex.Str(o, "a");
            m.Summary = Plex.Str(o, "su"); m.Rating = Plex.Str(o, "r"); m.Year = (int)Plex.Num(o, "y"); m.Duration = Plex.Num(o, "du");
            m.Offset = Plex.Num(o, "o"); m.ViewCount = (int)Plex.Num(o, "v"); m.AddedAt = Plex.Num(o, "ad");
            m.Res = Plex.Str(o, "re"); m.Hdr = Plex.Str(o, "h"); m.Audio = Plex.Str(o, "au"); m.Dovi = Plex.Str(o, "dv"); m.Fps = Plex.Dbl(o, "fr");
            string ty = Plex.Str(o, "ty"); if (ty.Length > 0) m.Type = ty;
            m.ShowTitle = Plex.Str(o, "st"); m.ShowKey = Plex.Str(o, "sk"); m.SeasonKey = Plex.Str(o, "pk"); m.ShowThumb = Plex.Str(o, "sth");
            m.SeasonNum = (int)Plex.Num(o, "sn"); m.EpNum = (int)Plex.Num(o, "en"); m.LeafCount = (int)Plex.Num(o, "lc"); m.ViewedLeafCount = (int)Plex.Num(o, "vl");
                m.Lib = Plex.Str(o, "lib");   // 1.17.0
            return m;
        }

        void SaveLibraryCache()
        {
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["choice"] = choice;
                foreach (KeyValuePair<string, List<Movie>> kv in new[] {
                    new KeyValuePair<string, List<Movie>>("movies", movies), new KeyValuePair<string, List<Movie>>("cont", cont), new KeyValuePair<string, List<Movie>>("recent", recent),
                    new KeyValuePair<string, List<Movie>>("shows", shows), new KeyValuePair<string, List<Movie>>("nextup", nextUp),
                    new KeyValuePair<string, List<Movie>>("recenttv", recentTv) })
                {
                    List<object> l = new List<object>();
                    foreach (Movie m in kv.Value) l.Add(Pack(m));
                    d[kv.Key] = l;
                }
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;
                File.WriteAllText(LibraryCacheFile, js.Serialize(d), new UTF8Encoding(false));
            }
            catch (Exception) { }
        }

        bool LoadLibraryCache()
        {
            try
            {
                if (!File.Exists(LibraryCacheFile)) return false;
                object d = Plex.Json(File.ReadAllText(LibraryCacheFile, Encoding.UTF8));
                if (Plex.Str(d, "choice") != choice) return false;
                List<Movie>[] ls = { new List<Movie>(), new List<Movie>(), new List<Movie>(), new List<Movie>(), new List<Movie>(), new List<Movie>() };
                string[] keys = { "movies", "cont", "recent", "shows", "nextup", "recenttv" };
                for (int i = 0; i < keys.Length; i++)
                    foreach (object o in Plex.Arr(d, keys[i])) { Movie m = Unpack(o); if (m != null) ls[i].Add(m); }
                if (ls[0].Count == 0 && ls[3].Count == 0) return false;
                movies = ls[0]; cont = ls[1]; recent = ls[2]; shows = ls[3]; nextUp = ls[4]; recentTv = ls[5];
                return true;
            }
            catch (Exception) { return false; }
        }

        void Busy(string text) { scr = Screen2.Busy; busyText = text; Invalidate(); }

        // Runs work on a background thread, then done on this one (or fail, else the error box).
        void Bg2(Action work, Action done) { Bg2(work, done, null); }

        void Bg2(Action work, Action done, Action<Exception> fail)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                Exception err = null;
                try { work(); } catch (Exception ex) { err = ex; }
                if (closing) return;
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (err != null) { if (fail != null) fail(err); else ShowError(err); return; }
                        if (done != null) done();
                    });
                }
                catch (Exception) { }
            });
        }

        void ShowError(Exception ex)
        {
            string m = ex.Message;
            WebException we = ex as WebException;
            if (we != null && we.Response is HttpWebResponse && ((HttpWebResponse)we.Response).StatusCode == HttpStatusCode.Unauthorized)
                m = "Plex did not accept the sign-in. Sign out in Settings and sign in again.";
            message = m;
            if (scr == Screen2.Busy) scr = token.Length == 0 ? Screen2.SignIn : SetScreen;
            if (scr == SetScreen) tab = TabSettings;
            Invalidate();
        }

        // ---- sign-in: two Plex PINs (2.52.1) ---------------------------------------------
        // The short code is for plex.tv/link; the app.plex.tv link in the QR code
        // needs a long ("strong") one. Either one signing in is enough.
        long pinId2;
        void BeginSignIn()
        {
            Busy("Asking Plex for a sign-in code...");
            string json = null, json2 = null;
            Bg2(delegate
            {
                json = Plex.Http("POST", "https://plex.tv/api/v2/pins", null, 15000);
                try { json2 = Plex.Http("POST", "https://plex.tv/api/v2/pins?strong=true", null, 15000); } catch (Exception) { json2 = null; }
            }, delegate
            {
                object o = Plex.Json(json);
                pinId = Plex.Num(o, "id");
                pinCode = Plex.Str(o, "code");
                qr = null;
                pinId2 = 0;
                if (json2 != null)
                {
                    object o2 = Plex.Json(json2);
                    pinId2 = Plex.Num(o2, "id");
                    string url = "https://app.plex.tv/auth#?clientID=" + Uri.EscapeDataString(Plex.ClientId) + "&code=" + Uri.EscapeDataString(Plex.Str(o2, "code"))
                        + "&context%5Bdevice%5D%5Bproduct%5D=" + Uri.EscapeDataString(Plex.Product);
                    try { qr = Qr.Encode(url, -1); } catch (Exception) { qr = null; }
                }
                pinStarted = DateTime.Now;
                scr = Screen2.SignIn;
                message = "";
                Invalidate();
                if (pinTimer == null)
                {
                    pinTimer = new System.Windows.Forms.Timer();
                    pinTimer.Interval = 2000;
                    pinTimer.Tick += delegate { PollPin(); };
                }
                pinTimer.Start();
            });
        }

        volatile bool pinBusy;
        DateTime pinStarted = DateTime.Now;
        void PollPin()
        {
            if (scr != Screen2.SignIn || pinBusy) return;
            if ((DateTime.Now - pinStarted).TotalMinutes > 14) { pinTimer.Stop(); BeginSignIn(); return; }
            pinBusy = true;
            string t = "";
            long a = pinId, b = pinId2;
            Bg2(delegate
            {
                foreach (long id in new[] { a, b })
                {
                    if (id == 0 || t.Length > 0) continue;
                    try { t = Plex.Str(Plex.Json(Plex.Http("GET", "https://plex.tv/api/v2/pins/" + id.ToString(CultureInfo.InvariantCulture), null, 10000)), "authToken"); }
                    catch (Exception) { }
                }
            }, delegate
            {
                pinBusy = false;
                if (t.Length == 0) return;
                pinTimer.Stop();
                token = t;
                SetIni("PlexToken", token);
                FindServers();
            }, delegate(Exception ex) { pinBusy = false; });
        }

        // ---- the servers: every Plex Media Server of the account that answers (2.52.1) -------
        // Your own servers first. Each is tried at its local addresses first, all at once.
        void FindServers()
        {
            Busy("Looking for your Plex servers...");
            List<Server> found = null, were = new List<Server>(servers);
            Bg2(delegate { found = AskPlexTv(were); }, delegate
            {
                PlexLog("found " + found.Count + " server(s): " + string.Join(", ", found.ConvertAll(delegate(Server x) { return x.Name + " " + x.Uri + (x.Owned ? " (owned)" : "") + (x.Down ? " (not answering)" : ""); }).ToArray()));
                servers = found;
                if (choice != "all" && servers.Find(delegate(Server x) { return x.Id == choice; }) == null) choice = "all";
                SaveServerCache();
                LoadLibrary(movies.Count > 0 && (scr == Screen2.Home || scr == Screen2.Movies));
            });
        }

        // The account's servers, each at the first address that answers. 2.244.7: the ones that don't answer too, marked Down, at the
        // address they had; none answers: an error.
        List<Server> AskPlexTv(List<Server> were)
        {
            List<Server> found = new List<Server>();
            List<object> all = new List<object>();
            object res = Plex.Json(Plex.Http("GET", "https://plex.tv/api/v2/resources?includeHttps=1&includeRelay=0", token, 15000));
            object[] list = res as object[];
            if (list == null && res is System.Collections.ArrayList) list = ((System.Collections.ArrayList)res).ToArray();
            if (list == null) list = new object[0];
            List<Thread> ts = new List<Thread>();
            foreach (object r0 in list)
            {
                object r = r0;
                if (!Plex.Str(r, "provides").Contains("server")) continue;
                all.Add(r);
                Thread th = new Thread(delegate()
                {
                    string tk = Plex.Str(r, "accessToken");
                    if (tk.Length == 0) tk = token;
                    List<string> tries = new List<string>();
                    foreach (object c in Plex.Arr(r, "connections"))
                        if (Plex.Bool(c, "local"))
                        {
                            tries.Add("http://" + Plex.Str(c, "address") + ":" + Plex.Str(c, "port"));
                            tries.Add(Plex.Str(c, "uri"));
                        }
                    foreach (object c in Plex.Arr(r, "connections"))
                        if (!Plex.Bool(c, "local") && !Plex.Bool(c, "relay")) tries.Add(Plex.Str(c, "uri"));
                    foreach (string u in tries)
                    {
                        try
                        {
                            Plex.Http("GET", u + "/identity", tk, 4000);
                            Server sv = new Server();
                            sv.Name = Plex.Str(r, "name"); sv.Id = Plex.Str(r, "clientIdentifier"); sv.Uri = u; sv.Token = tk; sv.Owned = Plex.Bool(r, "owned");
                            lock (found) found.Add(sv);
                            return;
                        }
                        catch (Exception) { }
                    }
                });
                th.IsBackground = true;
                th.Start();
                ts.Add(th);
            }
            foreach (Thread th in ts) th.Join(30000);
            List<Server> o;
            lock (found) o = new List<Server>(found);
            if (o.Count == 0) throw new Exception("No Plex server answered. Check that your Plex PC is on, then choose Plex server in Settings and press Enter to look again.");
            foreach (object r in all)
            {
                string id = Plex.Str(r, "clientIdentifier");
                if (o.Exists(delegate(Server x) { return x.Id == id; })) continue;
                Server sv = new Server();
                sv.Down = true;
                sv.Name = Plex.Str(r, "name"); sv.Id = id; sv.Owned = Plex.Bool(r, "owned");
                sv.Token = Plex.Str(r, "accessToken"); if (sv.Token.Length == 0) sv.Token = token;
                Server was = were.Find(delegate(Server x) { return x.Id == id; });
                if (was != null) sv.Uri = was.Uri;
                else foreach (object c in Plex.Arr(r, "connections")) if (!Plex.Bool(c, "relay")) { sv.Uri = Plex.Str(c, "uri"); if (Plex.Bool(c, "local")) break; }
                if (sv.Id.Length > 0 && sv.Uri.Length > 0) o.Add(sv);
            }
            o.Sort(delegate(Server x, Server y) { return x.Owned != y.Owned ? (x.Owned ? -1 : 1) : string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase); });
            return o;
        }

        List<Server> Chosen()
        {
            // 2.244.7: the ones that answer; the chosen one doesn't: all the others, until it does again
            List<Server> up = servers.FindAll(delegate(Server x) { return !x.Down; });
            if (up.Count == 0) up = new List<Server>(servers);
            List<Server> one = up.FindAll(delegate(Server x) { return x.Id == choice; });
            return one.Count > 0 ? one : up;
        }

        static string Url(Server s, string path) { return s.Uri + path; }

        // ---- the library -----------------------------------------------------------
        void LoadLibrary() { LoadLibrary(false); }

        // 2.152.0: films added to Plex show up without a restart. While the library is on screen,
        // every 2 minutes (and just after a film ends) the servers' library sections are asked
        // (one small request each); when a section's update or scan time changed since the last
        // look, the library reloads quietly (where you are stays as it is).
        DateTime libNextCheck = DateTime.MaxValue;
        string libSig;
        bool libChecking;
        bool CapNow
        {
            get
            {
#if PLAYER
                return capturing || quitting;
#else
                return false;   // ClipGuard Meter compiles this file too, without Video Processor
#endif
            }
        }
        void LibraryWatchTick()
        {
            if (libChecking || DateTime.Now < libNextCheck) return;
            if (player != null || CapNow || servers == null || servers.Count == 0) return;
            if (!(scr == Screen2.Home || scr == Screen2.Movies || scr == Screen2.Details || scr == Screen2.Shows || scr == Screen2.Show)) return;
            libChecking = true;
            libNextCheck = DateTime.Now.AddMinutes(2);
            List<Server> use = Chosen();
            string sig = null;
            // 2.244.7: a server that didn't answer is tried again: at its address, then at every address plex.tv has for it
            List<Server> were = new List<Server>(servers), gone = were.FindAll(delegate(Server x) { return x.Down; });
            if (gone.Count > 0)
            {
                List<Server> back = null, now = null;
                Bg2(delegate
                {
                    back = AskKnown(gone);
                    if (back.Count == 0) now = AskPlexTv(were);
                }, delegate
                {
                    libChecking = false;
                    if (servers.Count != were.Count || !servers.TrueForAll(delegate(Server x) { return were.Contains(x); })) return;   // looked for, or signed out, meanwhile
                    if (now != null)
                    {
                        if (!now.Exists(delegate(Server x) { return !x.Down && gone.Exists(delegate(Server y) { return y.Id == x.Id; }); })) { LibraryCheck(use, sig); return; }
                        servers = now;
                    }
                    else foreach (Server sv in back) sv.Down = false;
                    SaveServerCache();
                    PlexLog("a server answers again: loading its films");
                    if (player == null && !CapNow) LoadLibrary(true); else libSig = "";   // "": the next look loads them
                }, delegate(Exception ex) { LibraryCheck(use, sig); });
                return;
            }
            LibraryCheck(use, sig);
        }

        void LibraryCheck(List<Server> use, string sig)
        {
            libChecking = true;
            Bg2(delegate
            {
                StringBuilder sb = new StringBuilder();
                foreach (Server sv in use)
                {
                    object secs = Plex.Get(Plex.Json(Plex.Http("GET", Url(sv, "/library/sections"), sv.Token, 10000)), "MediaContainer");
                    foreach (object d in Plex.Arr(secs, "Directory"))
                        sb.Append(sv.Id).Append(':').Append(Plex.Str(d, "key")).Append(':').Append(Plex.Str(d, "updatedAt")).Append(':')
                          .Append(Plex.Str(d, "scannedAt")).Append(':').Append(Plex.Str(d, "contentChangedAt")).Append(';');
                }
                sig = sb.ToString();
            }, delegate
            {
                libChecking = false;
                bool changed = libSig != null && sig != libSig;
                libSig = sig;
                if (changed && player == null && !CapNow) LoadLibrary(true);
            }, delegate(Exception ex) { libChecking = false; });
        }

        // quiet: the cached library stays on screen and is swapped for the fresh one.
        void LoadLibrary(bool quiet)
        {
            libSig = null; libNextCheck = DateTime.Now.AddSeconds(30);   // 2.152.0: a new baseline soon after this load
            if (!quiet) Busy("Loading your movies...");
            List<Movie> all = new List<Movie>(), c = new List<Movie>(), rec = new List<Movie>(), tv = new List<Movie>(), rtv = new List<Movie>();
            List<Server> use = Chosen();
            // 2.200.1: every load is written to plex.log, and a load that fails or comes back short
            // looks for the servers again and reloads once (what signing out and in did by hand)
            bool bad = false;
            PlexLog("load" + (quiet ? " (quiet)" : "") + ": server choice " + choice + ", " + use.Count + " server(s): " +
                string.Join(", ", use.ConvertAll(delegate(Server x) { return x.Name + " " + x.Uri + (x.Owned ? " (owned)" : ""); }).ToArray()));
            Bg2(delegate
            {
                foreach (Server sv in use)
                {
                    try
                    {
                        object secs = Plex.Get(Plex.Json(Plex.Http("GET", Url(sv, "/library/sections"), sv.Token, 15000)), "MediaContainer");
                        PlexLog(sv.Name + ": " + Plex.Arr(secs, "Directory").Length + " section(s)");
                        foreach (object d in Plex.Arr(secs, "Directory"))
                        {
                            string k = Plex.Str(d, "key");
                            if (Plex.Str(d, "type") == "show")
                            {
                                // 2.68.0: TV shows
                                try
                                {
                                    object sc = Plex.Get(Plex.Json(Plex.Http("GET", Url(sv, "/library/sections/" + k + "/all?type=2&sort=titleSort"), sv.Token, 60000)), "MediaContainer");
                                    int n0 = tv.Count;
                                    foreach (object m in Plex.Arr(sc, "Metadata")) { Movie mv = Plex.ToMovie(m); mv.Srv = sv; mv.Type = "show";
                            mv.Lib = Plex.Str(d, "title");   // 1.17.0
                            tv.Add(mv); }
                                    PlexLog(sv.Name + ": TV section " + k + " \"" + Plex.Str(d, "title") + "\": " + (tv.Count - n0) + " shows (Plex says " + Plex.Num(sc, "totalSize") + "/" + Plex.Num(sc, "size") + ")");
                                }
                                catch (Exception ex) { bad = true; PlexLog(sv.Name + ": TV section " + k + " failed: " + PlexErr(ex)); }
                                // 2.71.0: Recently Added TV (Plex groups a season added at once into one item)
                                try
                                {
                                    object ra = Plex.Get(Plex.Json(Plex.Http("GET", Url(sv, "/library/sections/" + k + "/recentlyAdded?X-Plex-Container-Start=0&X-Plex-Container-Size=30"), sv.Token, 15000)), "MediaContainer");
                                    foreach (object m in Plex.Arr(ra, "Metadata")) { Movie mv = RecentTvItem(m); if (mv != null) { mv.Srv = sv; rtv.Add(mv); } }
                                }
                                catch (Exception ex) { bad = true; PlexLog(sv.Name + ": recently added TV " + k + " failed: " + PlexErr(ex)); }
                                continue;
                            }
                            if (Plex.Str(d, "type") != "movie") continue;
                            object mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(sv, "/library/sections/" + k + "/all?type=1&sort=titleSort"), sv.Token, 60000)), "MediaContainer");
                            int a0 = all.Count;
                            foreach (object m in Plex.Arr(mc, "Metadata")) { Movie mv = Plex.ToMovie(m); mv.Srv = sv;
                            mv.Lib = Plex.Str(d, "title");   // 1.17.0
                            all.Add(mv); }
                            long total = Plex.Num(mc, "totalSize"), size = Plex.Num(mc, "size");
                            PlexLog(sv.Name + ": movie section " + k + " \"" + Plex.Str(d, "title") + "\": " + (all.Count - a0) + " movies (Plex says " + total + "/" + size + ")");
                            if (total > all.Count - a0) bad = true;
                            try
                            {
                                object rc = Plex.Get(Plex.Json(Plex.Http("GET", Url(sv, "/library/sections/" + k + "/recentlyAdded?X-Plex-Container-Start=0&X-Plex-Container-Size=30"), sv.Token, 15000)), "MediaContainer");
                                int r0 = rec.Count;
                                foreach (object m in Plex.Arr(rc, "Metadata")) if (Plex.Str(m, "type") == "movie") { Movie mv = Plex.ToMovie(m); mv.Srv = sv; rec.Add(mv); }
                                PlexLog(sv.Name + ": recently added movies " + k + ": " + (rec.Count - r0));
                            }
                            catch (Exception ex) { bad = true; PlexLog(sv.Name + ": recently added movies " + k + " failed: " + PlexErr(ex)); }
                        }
                        int c0 = c.Count;
                        LoadContinue(sv, c);
                        PlexLog(sv.Name + ": continue watching " + (c.Count - c0));
                    }
                    catch (Exception ex) { bad = true; PlexLog(sv.Name + " failed: " + PlexErr(ex)); if (use.Count == 1) throw; }
                }
                rec.Sort(delegate(Movie a, Movie b) { return b.AddedAt.CompareTo(a.AddedAt); });
                if (rec.Count > 30) rec.RemoveRange(30, rec.Count - 30);
                rtv.Sort(delegate(Movie a, Movie b) { return b.AddedAt.CompareTo(a.AddedAt); });
                if (rtv.Count > 30) rtv.RemoveRange(30, rtv.Count - 30);
            }, delegate
            {
                int before = movies.Count;
                if (before >= 10 && all.Count < before / 2) { bad = true; PlexLog("short: " + all.Count + " movies, " + before + " before"); }
                PlexLog("done: " + all.Count + " movies, " + rec.Count + " recently added, " + tv.Count + " shows, " + c.Count + " continue/next up" + (bad ? " (not right)" : ""));
                if (bad && LibRetry()) return;
                if (!bad) libRetried = false;
                all.Sort(delegate(Movie a, Movie b) { return string.Compare(SortTitle(a.Title ?? ""), SortTitle(b.Title ?? ""), StringComparison.OrdinalIgnoreCase); });
                tv.Sort(delegate(Movie a, Movie b) { return string.Compare(SortTitle(a.Title ?? ""), SortTitle(b.Title ?? ""), StringComparison.OrdinalIgnoreCase); });
                movies = all; recent = rec; shows = tv; recentTv = rtv;
                SplitContinue(c);
                HdrFill();   // 2.89.0: each film's HDR type for the cover tags
                showIdx = Math.Min(showIdx, Math.Max(0, shows.Count - 1));
                SaveLibraryCache();
                if (quiet)
                {
                    // Keep where you are; only the lists change.
                    gridIdx = Math.Min(gridIdx, Math.Max(0, movies.Count - 1));
                    for (int r = 0; r < 4; r++) homeCol[r] = Math.Min(homeCol[r], Math.Max(0, HomeList(r).Count - 1));
                    if (HomeRows().IndexOf(homeRow) < 0) homeRow = HomeRows()[0];
                    if (scr == Screen2.Details && det != null)
                    {
                        Movie fresh = movies.Find(delegate(Movie x) { return x.Srv.Id == det.Srv.Id && x.Key == det.Key; });
                        if (fresh != null && !fresh.Detailed && det.Detailed) { fresh.Versions = det.Versions; fresh.VerIdx = det.VerIdx; fresh.Detailed = true; Plex.Use(fresh); }
                    }
                    Invalidate();
                    return;
                }
                scr = TabScreen(tab);
                if (tab == 0) homeRow = HomeRows()[0];
                Invalidate();
            }, delegate(Exception ex)
            {
                PlexLog("load failed: " + PlexErr(ex));
                if (LibRetry()) return;
                if (!quiet) ShowError(ex);
            });
        }

        // 2.200.1: once per bad load (until a good one), look for the servers again through plex.tv
        // and reload; the library on screen stays meanwhile.
        bool libRetried;
        bool LibRetry()
        {
            if (libRetried || string.IsNullOrEmpty(token)) return false;
            libRetried = true;
            PlexLog("looking for the servers again");
            FindServersQuiet();
            return true;
        }

        internal static readonly string PlexLogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "MediaPlayer", "plex.log");
        static void PlexLog(string line)
        {
            try
            {
                lock (PlexLogPath)
                {
                    FileInfo fi = new FileInfo(PlexLogPath);
                    if (fi.Exists && fi.Length > 2000000) File.Delete(PlexLogPath);
                    File.AppendAllText(PlexLogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + line + "\r\n");
                }
            }
            catch (Exception) { }
        }

        static string PlexErr(Exception ex)
        {
            WebException we = ex as WebException;
            if (we != null && we.Response is HttpWebResponse) return "HTTP " + (int)((HttpWebResponse)we.Response).StatusCode + " " + we.Message;
            return ex.GetType().Name + ": " + ex.Message;
        }

        // 2.71.0: Continue Watching keeps what you are partway through; an episode not started
        // (the next one of a show you watch) goes to Next Up.
        void SplitContinue(List<Movie> c)
        {
            List<Movie> a = new List<Movie>(), n = new List<Movie>();
            foreach (Movie m in c) { if (m.Type == "episode" && m.Offset <= 0) n.Add(m); else a.Add(m); }
            cont = a; nextUp = n;
        }

        // A recently added TV item: an episode as it is, a season (or show) as its show.
        static Movie RecentTvItem(object m)
        {
            string ty = Plex.Str(m, "type");
            if (ty == "episode") return Plex.ToMovie(m);
            if (ty != "season" && ty != "show") return null;
            Movie s = Plex.ToMovie(m);
            if (ty == "season")
            {
                s.Key = Plex.Str(m, "parentRatingKey");
                s.Title = Plex.Str(m, "parentTitle");
                string pt = Plex.Str(m, "parentThumb");
                if (pt.Length > 0) s.Thumb = pt;
                s.SeasonNum = (int)Plex.Num(m, "index");
            }
            s.Type = "show";
            return s.Key.Length > 0 ? s : null;
        }

        static void LoadContinue(Server sv, List<Movie> c)
        {
            object mc = null;
            try { mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(sv, "/hubs/continueWatching/items"), sv.Token, 15000)), "MediaContainer"); }
            catch (Exception) { }
            if (mc == null) mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(sv, "/library/onDeck"), sv.Token, 15000)), "MediaContainer");
            foreach (object m in Plex.Arr(mc, "Metadata"))
            {
                string ty = Plex.Str(m, "type");
                if (ty == "movie" || ty == "episode") { Movie mv = Plex.ToMovie(m); mv.Srv = sv; c.Add(mv); }   // 2.68.0: and episodes
            }
        }

        void RefreshContinue()
        {
            List<Movie> c = new List<Movie>();
            List<Server> use = Chosen();
            Bg2(delegate { foreach (Server sv in use) { try { LoadContinue(sv, c); } catch (Exception) { } } }, delegate
            {
                SplitContinue(c);   // 2.71.0
                ShareMedia();   // 2.195.0: the reloaded copies get the HDR details (the DV / HDR10 tags) again
                // Keep the grid's resume points in step.
                Dictionary<string, Movie> byKey = new Dictionary<string, Movie>();
                foreach (Movie m in c) byKey[m.Srv.Id + "/" + m.Key] = m;
                foreach (Movie m in movies) { Movie u; if (byKey.TryGetValue(m.Srv.Id + "/" + m.Key, out u)) m.Offset = u.Offset; }
                homeCol[0] = Math.Min(homeCol[0], Math.Max(0, cont.Count - 1));
                homeCol[2] = Math.Min(homeCol[2], Math.Max(0, nextUp.Count - 1));
                if (HomeRows().IndexOf(homeRow) < 0) homeRow = HomeRows()[0];
                Invalidate();
            });
        }

        static string SortTitle(string t)
        {
            foreach (string a in new[] { "The ", "A ", "An " })
                if (t.StartsWith(a, StringComparison.OrdinalIgnoreCase)) return t.Substring(a.Length);
            return t;
        }

        // ---- images: posters and backdrops from the server, cached on the HTPC ---------
        Image Img(Movie m, string path, int w, int h)
        {
            if (string.IsNullOrEmpty(path) || m.Srv == null) return null;
            string key = m.Srv.Id + "|" + path + "@" + w.ToString(CultureInfo.InvariantCulture) + "x" + h.ToString(CultureInfo.InvariantCulture);
            lock (imgLock)
            {
                Image im;
                if (imgs.TryGetValue(key, out im)) return im;
                if (!imgPending.Contains(key)) { imgPending.Add(key); imgSrv[key] = m.Srv; imgWant.Push(key); Monitor.Pulse(imgLock); }
            }
            return null;
        }

        void ImgLoop()
        {
            while (!closing)
            {
                string key;
                Server sv;
                lock (imgLock)
                {
                    while (imgWant.Count == 0 && !closing) Monitor.Wait(imgLock, 1000);
                    if (closing) return;
                    key = imgWant.Pop();
                    sv = imgSrv[key];
                }
                Image im = null;
                try
                {
                    int at = key.LastIndexOf('@'), bar = key.IndexOf('|');
                    string path = key.Substring(bar + 1, at - bar - 1);
                    string[] wh = key.Substring(at + 1).Split('x');
                    string file = Path.Combine(cacheDir, Hash(key) + ".jpg");
                    byte[] b = null;
                    if (File.Exists(file)) b = File.ReadAllBytes(file);
                    else
                    {
                        b = Plex.Bytes(sv.Uri + "/photo/:/transcode?width=" + wh[0] + "&height=" + wh[1] + "&minSize=1&upscale=1" + (path.IndexOf("clearLogo", StringComparison.OrdinalIgnoreCase) >= 0 ? "&format=png" : "") + "&url=" + Uri.EscapeDataString(path)
                            + "&X-Plex-Token=" + Uri.EscapeDataString(sv.Token), 15000);
                        try { File.WriteAllBytes(file, b); } catch (Exception) { }
                    }
                    using (MemoryStream ms = new MemoryStream(b))
                    using (Image tmp = Image.FromStream(ms))
                        im = new Bitmap(tmp);
                }
                catch (Exception) { }
                lock (imgLock)
                {
                    imgPending.Remove(key);
                    imgSrv.Remove(key);
                    if (im != null)
                    {
                        imgs[key] = im;
                        imgOrder.AddLast(key);
                        while (imgOrder.Count > 140)
                        {
                            string old = imgOrder.First.Value;
                            imgOrder.RemoveFirst();
                            Image o;
                            if (imgs.TryGetValue(old, out o)) { imgs.Remove(old); o.Dispose(); }
                        }
                    }
                }
                if (im != null && !closing) { try { BeginInvoke((Action)Invalidate); } catch (Exception) { } }
            }
        }

        static string Hash(string s)
        {
            using (System.Security.Cryptography.SHA1 h = System.Security.Cryptography.SHA1.Create())
            {
                byte[] d = h.ComputeHash(Encoding.UTF8.GetBytes(s));
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 10; i++) sb.Append(d[i].ToString("x2"));
                return sb.ToString();
            }
        }

        // ---- keys ------------------------------------------------------------------
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
#if PLAYER
            if (SsInput()) return true;   // 2.249.0: this key only ends the screensaver
#endif
            if (learning) { LearnCode(keyData, Remote.OfKey(keyData)); Invalidate(); return true; }
#if PLAYER
            if (calState != 0) { CalDlgKey(keyData); Invalidate(); return true; }   // typing: no remote mapping
            if (pjDlg != 0) { PjDlgKey(keyData); Invalidate(); return true; }   // 2.0.2: the projector's address / its setup steps
#endif
            Keys tk = Remote.Translate(remote, keyData);
#if PLAYER && TEST
            if (t48State != 0) { T48Key(tk); Invalidate(); return true; }   // 2.129.0: the 48 Hz test's answer
#endif
            if (OnKey(tk)) { MenuSound(tk & Keys.KeyCode); Invalidate(); return true; }   // 2.86.0: menu sounds
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // Learned buttons, for the video window too.
        public Keys MapKey(Keys k) { return Remote.Translate(remote, k); }
        public Keys MapApp(int cmd) { return Remote.TranslateApp(remote, cmd); }

        // ---- 2.63.0: Learn remote ------------------------------------------------------
        void StartLearn()
        {
            learnMap = new string[Remote.Actions.Length];
            learnIdx = 0;
            learnNote = "";
            learning = true;
            learnDeadline = DateTime.Now.AddMilliseconds(LearnSkipMs);
            if (learnTimer == null)
            {
                learnTimer = new System.Windows.Forms.Timer();
                learnTimer.Interval = 200;
                learnTimer.Tick += delegate
                {
                    if (!learning) { learnTimer.Stop(); return; }
                    if (DateTime.Now >= learnDeadline) { learnMap[learnIdx] = KeptButton(learnIdx); LearnNext(); }   // 2.80.0: a skipped button keeps what it had
                    Invalidate();
                };
            }
            learnTimer.Start();
            Invalidate();
        }

        void LearnCode(Keys k, string code)
        {
            Keys kc = k & Keys.KeyCode;
            if (kc == Keys.ControlKey || kc == Keys.ShiftKey || kc == Keys.Menu || kc == Keys.LWin || kc == Keys.RWin || kc == Keys.None) return;
            if (kc == Keys.Delete && (k & Keys.Modifiers) == 0) { learnMap[learnIdx] = ""; LearnNext(); return; }   // 2.244.25: Delete on the keyboard: no button for this one (clears what it had)
            int used = Remote.Find(learnMap, code);
            if (used >= 0)
            {
                learnNote = "That button is already " + Remote.Names[used] + ". Press another one, or wait to skip.";
                learnDeadline = DateTime.Now.AddMilliseconds(LearnSkipMs);
                return;
            }
            learnMap[learnIdx] = code;
            LearnNext();
        }

        string KeptButton(int i)
        {
            string v = remote != null && i < remote.Length ? (remote[i] ?? "") : "";
            return v.Length > 0 && Remote.Find(learnMap, v) < 0 ? v : "";
        }

        void LearnNext()
        {
            learnNote = "";
            learnIdx++;
            learnDeadline = DateTime.Now.AddMilliseconds(LearnSkipMs);
            if (learnIdx < Remote.Actions.Length) return;
            learning = false;
            if (learnTimer != null) learnTimer.Stop();
            Remote.Save(seedIni, learnMap);
            remote = learnMap;
            List<string> skipped = new List<string>();
            for (int i = 0; i < learnMap.Length; i++) if (string.IsNullOrEmpty(learnMap[i])) skipped.Add(Remote.Names[i]);
            int got = learnMap.Length - skipped.Count;
            message = "Remote learned: " + got.ToString(CultureInfo.InvariantCulture) + " of " + learnMap.Length.ToString(CultureInfo.InvariantCulture) + " buttons."
                + (skipped.Count > 0 ? "  Skipped: " + string.Join(", ", skipped.ToArray()) + "." : "")
                + "  The keyboard keys still work too. ClipGuard uses the Menu button and, in its menu, the arrows, OK and Back, from its next start.";
            Invalidate();
        }

        void DrawLearn(Graphics g)
        {
            RectangleF r = new RectangleF(360, 330, 1200, 420);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(245, 30, 32, 38))) g.FillRectangle(b, r);
            using (Pen p = new Pen(Yellow, 4)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            Txt(g, "Learn remote   " + (learnIdx + 1).ToString(CultureInfo.InvariantCulture) + " of " + Remote.Actions.Length.ToString(CultureInfo.InvariantCulture), 24, false, Grey, r.X + 40, r.Y + 30);
            Txt(g, "Press the button for", 30, false, Color.White, r.X + 40, r.Y + 90);
            TextBox(g, Remote.Names[Math.Min(learnIdx, Remote.Names.Length - 1)], 48, true, Yellow, new RectangleF(r.X + 40, r.Y + 140, r.Width - 80, 80));
            if (learnNote.Length > 0) TextBox(g, learnNote, 22, false, Color.White, new RectangleF(r.X + 40, r.Y + 240, r.Width - 80, 70));
            int left = Math.Max(0, (int)Math.Ceiling((learnDeadline - DateTime.Now).TotalSeconds));
            Txt(g, "No such button? Wait " + left.ToString(CultureInfo.InvariantCulture) + " s to keep what it had.   Delete on the keyboard: clear it.", 22, false, Grey, r.X + 40, r.Bottom - 60);
        }

        bool OnKey(Keys k)
        {
#if PLAYER
            if (calState != 0) return CalDlgKey(k);   // 2.66.0: the calibration dialog has the keyboard
            if (pjDlg != 0) return PjDlgKey(k);   // 2.0.2
            if (aboutOn) return AboutKey(k);   // 2.89.1
            if (greetOn) return GreetKey(k);   // 2.100.0
            if (geoEdit) return GeoEditKey(k);   // 2.105.0
            // 2.73.0: Esc is Back; the player closes only from the Power tab (Alt+F4 stays as a
            // keyboard-only way out).
            if (k == (Keys.Alt | Keys.F4)) { Quit(); return true; }
            if (k == Keys.Escape) k = Keys.Back;
            // 2.74.0: the remote's two shortcut buttons (Ctrl+V, Ctrl+M on a keyboard).
            if (k == (Keys.Control | Keys.V)) { if (scr != Screen2.Busy && scr != Screen2.SignIn) StartCapture(); return true; }
            if (k == (Keys.Control | Keys.M))
            {
                if (scr == Screen2.Starting) CancelStarting();
                if (scr != Screen2.Busy && scr != Screen2.SignIn) { scr = Screen2.Home; tab = 0; navFocus = false; }
                return true;
            }
#endif
#if PLAYER
            // 2.64.0: F4 in the library is Video Processor (capture), as its help line says.
            if (k == Keys.F4) { if (scr != Screen2.Busy && scr != Screen2.Starting) StartCapture(); return true; }
            // 2.70.0: a film starting: Back cancels it.
            if (scr == Screen2.Starting)
            {
                if (k == Keys.Back || k == Keys.BrowserBack || k == Keys.MediaStop) CancelStarting();
                return true;
            }
#else
            if (k == Keys.F4) { if (scr != Screen2.Busy) ExitToProcessor(); return true; }
#endif
            if (scr == Screen2.Busy) return true;
#if PLAYER
            bool back = k == Keys.Back || k == Keys.BrowserBack;
#else
            bool back = k == Keys.Escape || k == Keys.Back || k == Keys.BrowserBack;
#endif
            if (message.Length > 0 && (k == Keys.Enter || back)) { message = ""; return true; }
            if (scr == Screen2.SignIn)
            {
#if !PLAYER
                if (back) { ExitToProcessor(); return true; }
#endif
                return true;
            }
            if (scr == Screen2.Details) return DetailsKey(k, back);
#if PLAYER
            if (scr == Screen2.Show) return ShowKey(k, back);
#endif
            if (sortOpen) return SortKey(k, back);   // 2.86.1
            if (navFocus)
            {
                // 2.86.1: OK on Movies or TV Shows opens the sort menu (Down goes into the grid).
                if (k == Keys.Enter && (scr == Screen2.Movies || scr == Screen2.Shows)) { sortOpen = true; sortIdx = SortMode(); return true; }
                if (k == Keys.Left) tab = (tab + TabCount - 1) % TabCount;
                else if (k == Keys.Right) tab = (tab + 1) % TabCount;
                else if (k == Keys.Down || k == Keys.Enter)
                {
#if PLAYER
                    if (tab == TabVP && (k == Keys.Enter || k == Keys.Down)) { StartCapture(); return true; }
#endif
                    navFocus = false;
                }
#if PLAYER
                else if (back) { tab = 0; }   // 2.73.0: Back on the menu goes Home, never closes
#else
                else if (back) { ExitToProcessor(); return true; }
#endif
                scr = TabScreen(tab);
                return true;
            }
#if PLAYER
            if (back && PictureBack()) return true;
#endif
            if (back)
            {
                // 2.183.0: Movies / TV Shows: from the covers first to the A to Z strip, then to the tabs
                if ((scr == Screen2.Movies || scr == Screen2.Shows) && !azFocus)
                {
                    List<Movie> gl = GL();
                    if (gl.Count > 0) { azFocus = true; azIdx = AzOf(gl[Math.Max(0, Math.Min(GIdx, gl.Count - 1))]); return true; }
                }
                azFocus = false;
                navFocus = true;
                return true;
            }
            switch (scr)
            {
                case Screen2.Home: return HomeKey(k);
                case Screen2.Movies: return GridKey(k);
                case Screen2.Shows: return GridKey(k);
                case Screen2.Settings: return SettingsKey(k);
#if PLAYER
                case Screen2.VP: if (k == Keys.Enter) StartCapture(); else if (k == Keys.Up) navFocus = true; return true;
                case Screen2.Picture: return PictureKey(k);
                case Screen2.ClipGuard: return CgTabKey(k);
                case Screen2.Power: return PowerKey(k);
#endif
            }
            return false;
        }

#if PLAYER
        // ---- 2.73.0: Power: close the player, or shut the PC down ------------------------
        int pwrIdx;
        bool pwrConfirm;

        bool PowerKey(Keys k)
        {
            if (pwrConfirm)
            {
                if (k == Keys.Enter) { pwrConfirm = false; ShutDownPc(); }
                else if (k == Keys.Back || k == Keys.BrowserBack) pwrConfirm = false;
                return true;
            }
            if (k == Keys.Up) { if (pwrIdx == 0) navFocus = true; else pwrIdx--; }
            else if (k == Keys.Down) pwrIdx = Math.Min(2, pwrIdx + 1);
            else if (k == Keys.Enter) { if (pwrIdx == 0) RestartPlayer(); else if (pwrIdx == 1) Quit(); else pwrConfirm = true; }
            else return false;
            return true;
        }


        void RestartPlayer()
        {
            try
            {
                string exe = Application.ExecutablePath.Replace("'", "''");
                int pid = Process.GetCurrentProcess().Id;
                ProcessStartInfo si = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -WindowStyle Hidden -Command \"Wait-Process -Id " + pid.ToString(CultureInfo.InvariantCulture)
                    + " -Timeout 20 -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 500; Start-Process -FilePath '" + exe + "'\"");
                si.CreateNoWindow = true;
                si.UseShellExecute = false;
                si.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(si);
            }
            catch (Exception ex) { message = "The player could not be restarted: " + ex.Message; Invalidate(); return; }
            Quit();
        }

        // 2.106.0: Update and shut down: Windows installs what it has downloaded, shows its own
        // "Working on updates", then powers off. Without updates it is a plain shutdown.
        [StructLayout(LayoutKind.Sequential)] struct TokPriv { public uint Count; public long Luid; public uint Attr; }
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr tok);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LookupPrivilegeValue(string sys, string name, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr tok, bool disableAll, ref TokPriv newState, int len, IntPtr prev, IntPtr retLen);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint InitiateShutdownW(string machine, string message, uint grace, uint flags, uint reason);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        static bool UpdateAndShutDown()
        {
            try
            {
                IntPtr tok;
                if (OpenProcessToken(GetCurrentProcess(), 0x20 | 0x8, out tok))   // adjust, query
                {
                    TokPriv tp = new TokPriv { Count = 1, Attr = 2 };   // enabled
                    if (LookupPrivilegeValue(null, "SeShutdownPrivilege", out tp.Luid)) AdjustTokenPrivileges(tok, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
                }
                // power off + install updates, 5 s grace (the player closes cleanly first), planned
                return InitiateShutdownW(null, null, 5, 0x8 | 0x40, 0x80000000u) == 0;
            }
            catch (Exception) { return false; }
        }

        // 2.106.0: while the player runs, Windows Update is asked to look for updates and
        // download them (two minutes after the start, in the background), so "Update and shut
        // down" has them ready. What happened goes to winupdate.log next to clipguard.ini.
        static void WinUpdatePrefetch(string logDir)
        {
            Thread t = new Thread(delegate()
            {
                Thread.Sleep(120000);
                Action<string> log = delegate(string line)
                {
                    try { File.AppendAllText(Path.Combine(logDir, "winupdate.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + line + "\r\n"); } catch (Exception) { }
                };
                Func<object, string, object[], object> call = delegate(object o, string name, object[] a) { return o.GetType().InvokeMember(name, System.Reflection.BindingFlags.InvokeMethod, null, o, a); };
                Func<object, string, object[], object> get = delegate(object o, string name, object[] a) { return o.GetType().InvokeMember(name, System.Reflection.BindingFlags.GetProperty, null, o, a); };
                try
                {
                    object session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session"));
                    object searcher = call(session, "CreateUpdateSearcher", null);
                    object result = call(searcher, "Search", new object[] { "IsInstalled=0 and IsHidden=0 and Type='Software'" });
                    object updates = get(result, "Updates", null);
                    int n = (int)get(updates, "Count", null);
                    if (n == 0) { log("No updates waiting."); return; }
                    object coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl"));
                    List<string> names = new List<string>();
                    for (int i = 0; i < n; i++)
                    {
                        object u = get(updates, "Item", new object[] { i });
                        if (!(bool)get(u, "EulaAccepted", null)) continue;           // one needing a licence accepted is left to Windows
                        if ((bool)get(u, "IsDownloaded", null)) { names.Add(get(u, "Title", null) + " (already downloaded)"); continue; }
                        call(coll, "Add", new object[] { u });
                        names.Add((string)get(u, "Title", null));
                    }
                    log(n.ToString(CultureInfo.InvariantCulture) + " waiting: " + string.Join("; ", names.ToArray()));
                    if ((int)get(coll, "Count", null) == 0) return;
                    object dl = call(session, "CreateUpdateDownloader", null);
                    dl.GetType().InvokeMember("Updates", System.Reflection.BindingFlags.SetProperty, null, dl, new object[] { coll });
                    object r = call(dl, "Download", null);
                    log("Download finished, result " + get(r, "ResultCode", null) + " (2 = done; they install at the next Update and shut down).");
                }
                catch (Exception ex) { log("Windows Update could not be asked: " + (ex.InnerException ?? ex).Message); }
            });
            t.IsBackground = true;
            t.Start();
        }

        void ShutDownPc()
        {
            // Windows waits 5 s, so the player closes cleanly first (Plex told where you
            // stopped, the projector's refresh rate restored).
                try
                {
                    ProcessStartInfo si = new ProcessStartInfo("shutdown.exe", "/s /t 5");
                    si.CreateNoWindow = true;
                    si.UseShellExecute = false;
                    Process.Start(si);
                }
                catch (Exception ex) { message = "Windows did not start the shutdown: " + ex.Message; Invalidate(); return; }
            Quit();
        }

        void DrawPower(Graphics g)
        {
            string[][] rows = {
                new[] { "Restart ClipGuard Media Player", "Press Enter   (opens again straight away)" },
                new[] { "Close ClipGuard Media Player", "Press Enter" },
                new[] { "Shut down the HTPC", "Press Enter   (asks first)" } };
            for (int i = 0; i < rows.Length; i++)
            {
                float y = 150 + i * 88;
                RectangleF r = new RectangleF(96, y, 1728, 70);
                FillCard(g, r);
                Txt(g, rows[i][0], 26, true, Color.White, 126, y + 18);
                Txt(g, rows[i][1], 24, false, Grey, 720, y + 20);
                { int ii = i; Hit(r, delegate { navFocus = false; pwrIdx = ii; }); }   // 0.9.2: mouse
                if (!navFocus && i == pwrIdx) Focus(g, r);
            }
            if (pwrConfirm)
            {
                RectangleF c = new RectangleF(560, 400, 800, 230);
                using (SolidBrush b = new SolidBrush(Card)) g.FillRectangle(b, c);
                using (SolidBrush yb = new SolidBrush(Yellow)) g.FillRectangle(yb, c.X, c.Y, c.Width, 5);
                using (Pen w = new Pen(Color.White, 3)) g.DrawRectangle(w, c.X, c.Y, c.Width, c.Height);
                Txt(g, "Shut down the HTPC?", 34, true, Color.White, c.X + 40, c.Y + 40);
                Txt(g, "Enter: yes        Back: no", 26, false, Grey, c.X + 40, c.Y + 130);
            }
        }
#endif

        // 0 Continue Watching, 1 Recently Added Movies, 2 Next Up, 3 Recently Added TV (2.71.0)
        List<Movie> HomeList(int r) { return r == 0 ? cont : (r == 1 ? recent : (r == 2 ? nextUp : recentTv)); }

        // The rows shown: the movie row always, the others when they have something.
        List<int> HomeRows()
        {
            List<int> l = new List<int>();
            if (cont.Count > 0) l.Add(0);
            l.Add(1);
            if (nextUp.Count > 0) l.Add(2);
            if (recentTv.Count > 0) l.Add(3);
            return l;
        }

        bool HomeKey(Keys k)
        {
            List<int> rows = HomeRows();
            if (rows.IndexOf(homeRow) < 0) homeRow = rows[0];
            int pos = rows.IndexOf(homeRow);
            List<Movie> l = HomeList(homeRow);
            if (k == Keys.Up)
            {
                if (pos > 0) homeRow = rows[pos - 1]; else navFocus = true;
            }
            else if (k == Keys.Down) { if (pos < rows.Count - 1) homeRow = rows[pos + 1]; }
            else if (k == Keys.Left) homeCol[homeRow] = Math.Max(0, homeCol[homeRow] - 1);
            else if (k == Keys.Right) homeCol[homeRow] = Math.Min(Math.Max(0, l.Count - 1), homeCol[homeRow] + 1);
            else if (k == Keys.Enter && l.Count > 0)
            {
                Movie m = l[Math.Min(homeCol[homeRow], l.Count - 1)];
#if PLAYER
                if (m.Type == "show") { showFrom = Screen2.Home; OpenShow(m); return true; }   // a season added: its show
#endif
                OpenDetails(m, Screen2.Home);
            }
            else return false;
            return true;
        }

        const int Cols = 7;
        // 2.176.0: the A to Z strip over the Movies / TV Shows covers: # then A-Z; Up from the first row of covers moves
        // onto it, Left / Right picks a letter that has titles (the covers jump there), Down or OK returns to the covers.
        bool azFocus;
        int azIdx;
        static int AzOf(Movie m)
        {
            string t = SortTitle(m.Title ?? "");
            if (t.Length == 0) return 0;
            char ch = char.ToUpperInvariant(t[0]);
            return ch >= 'A' && ch <= 'Z' ? 1 + (ch - 'A') : 0;
        }
        static int AzFirst(List<Movie> v, int letter)
        {
            for (int i = 0; i < v.Count; i++) if (AzOf(v[i]) == letter) return i;
            return -1;
        }
        void AzJump(int letter)   // the mouse: the list by title, then the first title of the letter
        {
            bool tv = scr == Screen2.Shows;
            if (SortModeOf(tv) != 0) SetIni(SortKeyName(tv), "0");
            int at = AzFirst(GL(), letter);
            if (at >= 0) { GIdx = at; azIdx = letter; }
        }

        // 2.68.0: the grid shows the films or the TV shows.
        List<Movie> GL() { return SortedView(scr == Screen2.Shows); }

        // ---- 2.86.1: sorting and filtering Movies and TV Shows ----------------------------
        static readonly string[] SortNames = { "Title (A-Z)", "Date added (newest first)", "Release year (newest first)", "Release year (oldest first)", "Running time (shortest first)" };
        static readonly string[] SortShort = { "Title", "Date added", "Newest", "Oldest", "Running time" };
        bool sortOpen;
        int sortIdx;
        string SortKeyName(bool tv) { return tv ? "SortShows" : "SortMovies"; }
        int SortMode() { return SortModeOf(scr == Screen2.Shows); }
        int SortModeOf(bool tv) { int v; return int.TryParse(Ini(SortKeyName(tv), "0"), out v) ? Math.Max(0, Math.Min(SortNames.Length - 1, v)) : 0; }
        bool UnwatchedOf(bool tv) { return Ini(tv ? "UnwatchedShows" : "UnwatchedMovies", "0") == "1"; }
        // 1.17.0: one Plex library at a time (asked for on AVS: trailers, test patterns and demos in their own libraries, not mixed with the films).
        // The libraries of that kind (movie or show) by name, from all servers; the choice is kept in clipguard.ini; "" = all of them.
        string LibKeyName(bool tv) { return tv ? "LibShows" : "LibMovies"; }
        List<string> LibsOf(bool tv)
        {
            List<string> l = new List<string>();
            foreach (Movie m in tv ? shows : movies) if (m.Lib.Length > 0 && !l.Contains(m.Lib)) l.Add(m.Lib);
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l;
        }
        string LibOf(bool tv) { string s = Ini(LibKeyName(tv), ""); return s.Length > 0 && LibsOf(tv).Contains(s) ? s : ""; }

        List<Movie> svSrcM, svSrcS, svViewM, svViewS;
        int svCountM = -1, svCountS = -1;
        string svKeyM = "", svKeyS = "";

        List<Movie> SortedView(bool tv)
        {
            List<Movie> src = tv ? shows : movies;
            int mode = SortModeOf(tv);
            bool uw = UnwatchedOf(tv);
            string lib = LibOf(tv);   // 1.17.0
            string key = mode.ToString(CultureInfo.InvariantCulture) + (uw ? "u" : "a") + "|" + lib;
            if (tv && src == svSrcS && src.Count == svCountS && key == svKeyS && svViewS != null) return svViewS;
            if (!tv && src == svSrcM && src.Count == svCountM && key == svKeyM && svViewM != null) return svViewM;
            List<Movie> v = uw ? src.FindAll(delegate(Movie m) { return tv ? (m.LeafCount <= 0 || m.ViewedLeafCount < m.LeafCount) : m.ViewCount == 0; }) : new List<Movie>(src);
            if (lib.Length > 0) v = v.FindAll(delegate(Movie m) { return m.Lib == lib; });   // 1.17.0
            Comparison<Movie> byTitle = delegate(Movie a, Movie b) { return string.Compare(SortTitle(a.Title ?? ""), SortTitle(b.Title ?? ""), StringComparison.OrdinalIgnoreCase); };
            Comparison<Movie> cmp = mode == 1 ? delegate(Movie a, Movie b) { int c = b.AddedAt.CompareTo(a.AddedAt); return c != 0 ? c : byTitle(a, b); }
                : mode == 2 ? delegate(Movie a, Movie b) { int c = b.Year.CompareTo(a.Year); return c != 0 ? c : byTitle(a, b); }
                : mode == 3 ? delegate(Movie a, Movie b) { int c = (a.Year > 0 ? a.Year : 9999).CompareTo(b.Year > 0 ? b.Year : 9999); return c != 0 ? c : byTitle(a, b); }
                : mode == 4 ? delegate(Movie a, Movie b) { int c = (a.Duration > 0 ? a.Duration : long.MaxValue).CompareTo(b.Duration > 0 ? b.Duration : long.MaxValue); return c != 0 ? c : byTitle(a, b); }
                : byTitle;
            v.Sort(cmp);
            if (tv) { svSrcS = src; svCountS = src.Count; svKeyS = key; svViewS = v; }
            else { svSrcM = src; svCountM = src.Count; svKeyM = key; svViewM = v; }
            return v;
        }

        string SortLabel()
        {
            bool tv = scr == Screen2.Shows;
            string lib = LibOf(tv);
            return (lib.Length > 0 ? lib + " \u00b7 " : "") + SortShort[SortModeOf(tv)] + (UnwatchedOf(tv) ? " \u00b7 Unwatched" : "");   // 1.17.0: + the library
        }

        // Rows: the sorts, then All, then Unwatched only; 1.17.0: then, with more than one library, All libraries and each library.
        List<string> SortLibRows(bool tv) { List<string> l = LibsOf(tv); return l.Count > 1 ? l : new List<string>(); }
        bool SortKey(Keys k, bool back)
        {
            bool tv = scr == Screen2.Shows;
            List<string> libs = SortLibRows(tv);
            int n = SortNames.Length + 2 + (libs.Count > 0 ? libs.Count + 1 : 0);
            if (back) { sortOpen = false; return true; }
            if (k == Keys.Up) sortIdx = Math.Max(0, sortIdx - 1);
            else if (k == Keys.Down) sortIdx = Math.Min(n - 1, sortIdx + 1);
            else if (k == Keys.Enter || k == Keys.Space)
            {
                if (sortIdx < SortNames.Length) SetIni(SortKeyName(tv), sortIdx.ToString(CultureInfo.InvariantCulture));
                else if (sortIdx < SortNames.Length + 2) SetIni(tv ? "UnwatchedShows" : "UnwatchedMovies", sortIdx == SortNames.Length + 1 ? "1" : "0");
                else { int li = sortIdx - SortNames.Length - 2; SetIni(LibKeyName(tv), li == 0 ? "" : libs[li - 1]); }   // 1.17.0
                GIdx = 0; GScroll = 0;
                sortOpen = false;
            }
            return true;
        }

        void DrawSortMenu(Graphics g)
        {
            bool tv = scr == Screen2.Shows;
            int mode = SortModeOf(tv);
            bool uw = UnwatchedOf(tv);
            List<string> libs = SortLibRows(tv); string lib = LibOf(tv);   // 1.17.0
            int nRows = SortNames.Length + 2 + (libs.Count > 0 ? libs.Count + 1 : 0);
            const float w = 640;
            float rowH = libs.Count > 0 ? 44 : 54;   // 1.17.0: closer rows when the libraries are listed too
            float h = 70 + SortNames.Length * rowH + 50 + 2 * rowH + (libs.Count > 0 ? 50 + (libs.Count + 1) * rowH : 0) + 30;
            float y = Math.Max(20f, Math.Min(120f, 1080f - 20f - h));   // 1.17.0: moved up when it would not fit
            float x = 96;
            RectangleF card = new RectangleF(x, y, w, h);
            using (SolidBrush b = new SolidBrush(Card)) g.FillRectangle(b, card);
            using (SolidBrush yb = new SolidBrush(Yellow)) g.FillRectangle(yb, x, y, w, 5);
            using (Pen p = new Pen(Color.White, 2)) g.DrawRectangle(p, x, y, w, h);
            Txt(g, "Sort by", 24, true, Color.White, x + 32, y + 22);
            float ry = y + 70;
            for (int i = 0; i < nRows; i++)
            {
                if (i == SortNames.Length) { Txt(g, "Show", 24, true, Color.White, x + 32, ry + 8); ry += 50; }
                if (i == SortNames.Length + 2) { Txt(g, "Library", 24, true, Color.White, x + 32, ry + 8); ry += 50; }   // 1.17.0
                int li = i - SortNames.Length - 2;
                string name = i < SortNames.Length ? SortNames[i] : i < SortNames.Length + 2 ? (i == SortNames.Length ? "All" : "Unwatched only") : (li == 0 ? "All libraries" : libs[li - 1]);
                bool cur = i < SortNames.Length ? i == mode : i < SortNames.Length + 2 ? (i == SortNames.Length + 1) == uw : (li == 0 ? lib.Length == 0 : libs[li - 1] == lib);
                RectangleF r = new RectangleF(x + 16, ry, w - 32, rowH - 6);
                if (cur) Txt(g, "\u25CF", 18, false, Yellow, r.X + 14, ry + 12);
                Txt(g, name, 22, i == sortIdx, i == sortIdx ? Color.White : Color.FromArgb(220, 222, 226), r.X + 44, ry + 10);
                { int ii = i; Hit(r, delegate { sortIdx = ii; }); }
                if (i == sortIdx) Focus(g, r);
                ry += rowH;
            }
        }
        int GIdx { get { return scr == Screen2.Shows ? showIdx : gridIdx; } set { if (scr == Screen2.Shows) showIdx = value; else gridIdx = value; } }
        int GScroll { get { return scr == Screen2.Shows ? showScroll : gridScroll; } set { if (scr == Screen2.Shows) showScroll = value; else gridScroll = value; } }

        bool GridKey(Keys k)
        {
            List<Movie> movies = GL();
            int gridIdx = GIdx;
            bool r = GridKey2(k, movies, ref gridIdx);
            GIdx = gridIdx;
            return r;
        }

        bool GridKey2(Keys k, List<Movie> movies, ref int gridIdx)
        {
            int n = movies.Count;
            if (azFocus)   // 2.176.0: on the A to Z strip
            {
                if (k == Keys.Up) { azFocus = false; navFocus = true; }
                else if (k == Keys.Down || k == Keys.Enter) azFocus = false;
                else if (k == Keys.Left || k == Keys.Right)
                {
                    List<Movie> v = movies;
                    if (SortMode() != 0) { SetIni(SortKeyName(scr == Screen2.Shows), "0"); v = GL(); }   // letters need the list by title
                    int dir = k == Keys.Left ? -1 : 1;
                    for (int j = azIdx + dir; j >= 0 && j < 27; j += dir)
                    {
                        int at = AzFirst(v, j);
                        if (at >= 0) { azIdx = j; gridIdx = at; break; }
                    }
                }
                else return false;
                return true;
            }
            if (k == Keys.Up)
            {
                if (gridIdx >= Cols) gridIdx -= Cols;
                else if (n > 0) { azFocus = true; azIdx = AzOf(movies[Math.Min(gridIdx, n - 1)]); }   // 2.176.0: first the A to Z strip, then the tabs
                else navFocus = true;
            }
            else if (k == Keys.Down) { if (gridIdx + Cols < n) gridIdx += Cols; else if (gridIdx / Cols < (n - 1) / Cols) gridIdx = n - 1; }
            else if (k == Keys.Left) gridIdx = Math.Max(0, gridIdx - 1);
            else if (k == Keys.Right) gridIdx = Math.Min(Math.Max(0, n - 1), gridIdx + 1);
            else if (k == Keys.PageDown) gridIdx = Math.Min(Math.Max(0, n - 1), gridIdx + Cols * 2);
            else if (k == Keys.PageUp) gridIdx = Math.Max(0, gridIdx - Cols * 2);
            else if (k == Keys.Enter && n > 0)
            {
#if PLAYER
                if (scr == Screen2.Shows) { showFrom = Screen2.Shows; OpenShow(movies[gridIdx]); return true; }
#endif
                OpenDetails(movies[gridIdx], Screen2.Movies);
            }
            else if (k >= Keys.A && k <= Keys.Z || k >= Keys.D0 && k <= Keys.D9)
            {
                char c = k >= Keys.A && k <= Keys.Z ? (char)('A' + (k - Keys.A)) : (char)('0' + (k - Keys.D0));
                for (int i = 0; i < n; i++)
                {
                    string t = SortTitle(movies[i].Title);
                    if (t.Length > 0 && char.ToUpperInvariant(t[0]) >= c) { gridIdx = i; break; }
                }
            }
            else return false;
            return true;
        }

        // ---- details -----------------------------------------------------------------
        bool detOnVersion;   // 2.55.0: focus on the Version row (films with more than one version)
        // 2.99.0: details screen rows below the buttons: chapters (2) and More like this (3)
        int detLow, detChap, detSim;
        float detScroll;

        // 2.99.0: films like this one in the library (Plex's similar list, else its related hub).
        static void LoadSimilar(Movie m)
        {
            if (m.Type != "movie" || m.Similar != null) return;
            List<Movie> l = new List<Movie>();
            try
            {
                object mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(m.Srv, "/library/metadata/" + m.Key + "/similar?count=16"), m.Srv.Token, 15000)), "MediaContainer");
                foreach (object o in Plex.Arr(mc, "Metadata")) if (Plex.Str(o, "type") == "movie" && l.Count < 16) { Movie x = Plex.ToMovie(o); x.Srv = m.Srv; l.Add(x); }
            }
            catch (Exception) { }
            if (l.Count == 0)
                try
                {
                    object mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(m.Srv, "/hubs/metadata/" + m.Key + "/related?count=16"), m.Srv.Token, 15000)), "MediaContainer");
                    foreach (object h in Plex.Arr(mc, "Hub"))
                        foreach (object o in Plex.Arr(h, "Metadata"))
                            if (Plex.Str(o, "type") == "movie" && l.Count < 16 && Plex.Str(o, "ratingKey") != m.Key && !l.Exists(delegate(Movie y) { return y.Key == Plex.Str(o, "ratingKey"); }))
                            { Movie x = Plex.ToMovie(o); x.Srv = m.Srv; l.Add(x); }
                }
                catch (Exception) { }
            m.Similar = l;
        }

        void OpenDetails(Movie m, Screen2 from)
        {
            detLow = 0; detChap = 0; detSim = 0; detScroll = 0;
            det = m;
            detailsFrom = from;
            detBtn = 0;
            detOnVersion = false;
            scr = Screen2.Details;
            if (!m.Detailed || !m.Info)   // 2.98.0: and the cast, ratings and logo
            {
                Bg2(delegate
                {
                    object mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(m.Srv, "/library/metadata/" + m.Key + "?includeChapters=1"), m.Srv.Token, 15000)), "MediaContainer");
                    object[] md = Plex.Arr(mc, "Metadata");
                    if (md.Length > 0) LoadSimilar(m);   // 2.99.0
                    if (md.Length > 0) { Plex.FillMedia(m, md[0]); Plex.FillExtras(m, md[0]); Plex.FillInfo(m, md[0]); if (m.Summary.Length == 0) m.Summary = Plex.Str(md[0], "summary"); m.Offset = Plex.Num(md[0], "viewOffset"); }
                }, delegate { Invalidate(); });
            }
        }

        List<string> DetailButtons()
        {
            List<string> b = new List<string>();
            if (det.Offset > 60000) { b.Add("Resume from " + Clock(det.Offset)); b.Add("Play from start"); }
            else b.Add("Play");
            b.Add(det.ViewCount > 0 ? "Mark unwatched" : "Mark watched");
            return b;
        }

        bool DetailsKey(Keys k, bool back)
        {
            List<string> b = DetailButtons();
#if PLAYER
            if (nextAt != DateTime.MaxValue)
            {
                // 2.68.0: the next episode's countdown: Enter plays it now, Back stops.
                if (k == Keys.Enter) { nextAt = DateTime.MaxValue; Play(det, 0); return true; }
                if (back) { nextAt = DateTime.MaxValue; Invalidate(); return true; }
            }
            if (back && detailsFrom == Screen2.Show) { scr = Screen2.Show; LoadEpisodes(); return true; }
#endif
            if (back) { scr = detailsFrom; return true; }
            bool many = det.Versions.Count > 1;
            // 2.99.0: Up / Down move through the rows: buttons, version, chapters, More like this
            if (k == Keys.Down || k == Keys.Up)
            {
                List<int> rows = new List<int> { 0 };
                if (many) rows.Add(1);
                if (det.Chapters.Count > 0) rows.Add(2);
                if (det.Similar != null && det.Similar.Count > 0) rows.Add(3);
                int cur = rows.IndexOf(detLow != 0 ? detLow : (detOnVersion ? 1 : 0));
                int nx = Math.Max(0, Math.Min(rows.Count - 1, cur + (k == Keys.Down ? 1 : -1)));
                int r = rows[nx];
                detOnVersion = r == 1;
                detLow = r >= 2 ? r : 0;
                return true;
            }
            if (detLow == 2)
            {
                int n = det.Chapters.Count;
                if (k == Keys.Left) detChap = Math.Max(0, detChap - 1);
                else if (k == Keys.Right) detChap = Math.Min(n - 1, detChap + 1);
                else if (k == Keys.Enter && n > 0) Play(det, det.Chapters[Math.Min(detChap, n - 1)].Start);
                return true;
            }
            if (detLow == 3)
            {
                int n = det.Similar == null ? 0 : det.Similar.Count;
                if (k == Keys.Left) detSim = Math.Max(0, detSim - 1);
                else if (k == Keys.Right) detSim = Math.Min(n - 1, detSim + 1);
                else if (k == Keys.Enter && n > 0) OpenDetails(det.Similar[Math.Min(detSim, n - 1)], detailsFrom);
                return true;
            }
            if (detOnVersion)
            {
                if (k == Keys.Left || k == Keys.Right)
                {
                    int n = det.Versions.Count;
                    det.VerIdx = (det.VerIdx + (k == Keys.Right ? 1 : n - 1)) % n;
                    Plex.Use(det);
                }
                else if (k == Keys.Enter) detOnVersion = false;
                return true;
            }
            if (k == Keys.Left) detBtn = Math.Max(0, detBtn - 1);
            else if (k == Keys.Right) detBtn = Math.Min(b.Count - 1, detBtn + 1);
            else if (k == Keys.Enter)
            {
                string s = b[Math.Min(detBtn, b.Count - 1)];
                if (s.StartsWith("Resume", StringComparison.Ordinal)) Play(det, det.Offset);
                else if (s.StartsWith("Play", StringComparison.Ordinal)) Play(det, 0);
                else
                {
                    Movie m = det;
                    bool watch = m.ViewCount == 0;
                    Bg2(delegate
                    {
                        Plex.Http("GET", Url(m.Srv, "/:/" + (watch ? "scrobble" : "unscrobble") + "?identifier=com.plexapp.plugins.library&key=" + m.Key), m.Srv.Token, 10000);
                    }, delegate { m.ViewCount = watch ? 1 : 0; if (watch) m.Offset = 0; RefreshContinue(); Invalidate(); });
                }
            }
            else return false;
            return true;
        }

        static string Clock(long ms)
        {
            long s = ms / 1000;
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", s / 3600, s / 60 % 60, s % 60);
        }

        // ---- settings ------------------------------------------------------------------
        // 2.167.0: the picture's real hold in ms, as the renderer reports it (frames x the film's own frame
        // length; 0 in HDR passthrough). Until it has reported, the old estimate at 23.976 fps.
        static volatile int rendererHoldMs = -1;
        int LookAheadMs() { int r = rendererHoldMs; return r >= 0 ? r : (int)Math.Round(host.LookAheadFrames() * 1000.0 / 23.976); }
        int TotalDelay() { return LookAheadMs() + unpluggedDelay; }

#if PLAYER
        // 2.69.0: the capture card's HDMI audio. DeckLinkSource plays it on this PC's sound
        // device only while this block says so (Local\ClipGuard_CaptureAudio, "CGA1"), held back
        // by the picture's look-ahead plus the Game audio delay; Dolby / DTS bitstream is muted.
        static System.IO.MemoryMappedFiles.MemoryMappedFile capAudioMap;
        static System.IO.MemoryMappedFiles.MemoryMappedViewAccessor capAudioView;
        int GameAudioDelay()
        {
            int d;
            if (!int.TryParse(Ini("GameAudioDelay", "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out d)) d = 0;
            return Math.Max(-500, Math.Min(500, d));
        }
        // public 1.14.0: Capture sound: 0 Receiver (the capture card after the receiver, which plays the sound: the Video
        // Processor's own look-ahead and laser switch), 1 This PC (the source straight into the capture card, sending PCM:
        // the PC plays it, and capture works like files: their look-ahead and settings)
        bool CapFiles() { return Ini("CaptureSound", "0") == "1"; }
        bool IsCapSoundRow() { string[] r = SettingsRows(); return setIdx >= 0 && setIdx < r.Length && r[setIdx].StartsWith("Capture sound\t", StringComparison.Ordinal); }
        bool IsWindowedRow() { string[] r = SettingsRows(); return setIdx >= 0 && setIdx < r.Length && r[setIdx].StartsWith("Windowed\t", StringComparison.Ordinal); }   // 1.4.0
        // public 1.9.0: the Video Processor's own laser off on black switch and its off timing (Receiver only)
        bool LaserVp() { return Ini("LaserVp", "0") == "1"; }
        int LaserOffVp() { int v; return int.TryParse(Ini(LK("LaserOffFramesVp"), "-1"), out v) && v >= -12 && v <= -1 ? v : -1; }
        // 2.194.0: RIFE 48p while capturing holds the picture 3 refreshes more (as for files): 63 ms at 47.952 Hz
        int CapRifeMs()
        {
            if (!RifeOn()) return 0;
            DEVMODE cur = NewMode();
            return EnumDisplaySettingsW(FrmDevice(), ENUM_CURRENT_SETTINGS, ref cur) && cur.dmDisplayFrequency == 47 ? 63 : 0;
        }
        int capPubTick;
        void PublishCaptureAudio()
        {
            try
            {
                if (capAudioView == null)
                {
                    capAudioMap = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateOrOpen(@"Local\ClipGuard_CaptureAudio", 64);
                    capAudioView = capAudioMap.CreateViewAccessor(0, 64);
                }
                capAudioView.Write(4, 1);                          // version
                capAudioView.Write(8, 1);                          // enabled
                capAudioView.Write(12, host.LookAheadFrames());    // the Video Processor's look-ahead while capturing
                capAudioView.Write(16, CapFiles() ? ClampDelay(unpluggedDelay) + CapRifeMs() : GameAudioDelay());   // public 1.14.0: This PC: the files' lip sync (+ RIFE's); Receiver: the Game audio delay
                if (PHost != null) PHost.SetCaptureFiles(CapFiles());
                capAudioView.Write(0, 0x31414743);                 // "CGA1"
            }
            catch (Exception) { }
        }
#endif

        // ---- 2.89.1: Settings > About: the version and build, this PC and its connections,
        // read when it opens (the Plex server's version is asked for in the background).
        bool aboutOn;
        List<string[]> aboutRows = new List<string[]>();   // { heading } or { label, value }
        string aboutStatus = "";

#if PLAYER && TEST
        // ---- 2.122.0 (Test only, private): Dolby Vision tunnel (TV-led Dolby Vision) ------------
        // Settings > Dolby Vision tunnel: On makes Video Processor capture an RGB signal as
        // 10-bit RGB and decode the Dolby Vision tunnel in it (engine: CLIPGUARD_DV_TUNNEL=1,
        // read when the capture's input is enabled or the signal changes). Off (the default)
        // leaves capture exactly as before. ini [MediaPlayer] DvTunnel=0/1.
        bool DvTunnel() { return Ini("DvTunnel", "0") == "1"; }
        void ApplyDvTunnel()
        {
            try { Environment.SetEnvironmentVariable("CLIPGUARD_DV_TUNNEL", DvTunnel() ? "1" : null); } catch (Exception) { }
        }
        bool IsDvTunnelRow()
        {
            string[] r = SettingsRows();
            return setIdx >= 0 && setIdx < r.Length && r[setIdx].StartsWith("Dolby Vision tunnel\t", StringComparison.Ordinal);
        }
#endif
#if PLAYER && TEST
        // ---- 2.126.0 (Test only, private): Low latency (Video Processor) --------------------------
        // 2.126.1: On: the engine stamps each captured frame with the playback clock's time when
        // it arrived (plus two thirds of a frame), so it is shown within a refresh instead of on a
        // schedule that started at the first frame. No frame is dropped. Engine:
        // CLIPGUARD_LOW_LATENCY=1, read for every frame. ini [MediaPlayer] LowLatency.
        bool LowLatency() { return Ini("LowLatency", "1") == "1"; }   // public 1.1.0: on unless turned off
        void ApplyLowLatency()
        {
            try { Environment.SetEnvironmentVariable("CLIPGUARD_LOW_LATENCY", LowLatency() ? "1" : null); } catch (Exception) { }
            try { Environment.SetEnvironmentVariable("CLIPGUARD_FRAME_LOCK", FrameLock() ? "1" : null); } catch (Exception) { }   // 2.136.0
        }
        // 2.136.0 (private test): Frame lock for file playback: each film frame is aimed at a fixed
        // refresh (two apart at 47.952 Hz), so it no longer flips between two refreshes. On by
        // default; Off is the old timing, for comparing. ini [MediaPlayer] FrameLock=0/1.
        bool FrameLock() { return Ini("FrameLock", "1") != "0"; }
        bool IsFrameLockRow() { return IsRowNamed("Frame lock"); }
        bool IsLowLatencyRow()
        {
            string[] r = SettingsRows();
            return setIdx >= 0 && setIdx < r.Length && r[setIdx].StartsWith("Low latency\t", StringComparison.Ordinal);
        }
        // ---- 2.129.0 (Test only, private): 48 Hz for films ----------------------------------------
        // 48 Hz for films: 23.976 films (and the Video Processor at 23.976) play at 47.952 Hz, two
        // refreshes per film frame, so a late frame slips half a frame instead of a whole one.
        // Turned on by its test (Enter): an existing 4K 47.952/48 Hz mode, or an NVIDIA custom
        // resolution (CVT reduced blanking), shown for 15 s; OK keeps it (saved), anything else or
        // the time running out goes back. ini [MediaPlayer] Films48=0/1.
        bool Films48() { return Ini("Films48", "0") == "1"; }
        // 2.181.0: Picture > Output > Output bit depth: the display is set to RGB 10-bit Full at the player's start, or 8-bit
        bool OutDepth8() { return Ini("OutputDepth", "10") == "8"; }
        bool IsRowNamed(string name)
        {
            string[] r = SettingsRows();
            return setIdx >= 0 && setIdx < r.Length && r[setIdx].StartsWith(name + "\t", StringComparison.Ordinal);
        }
        bool IsFilms48Row() { return IsRowNamed("48 Hz for films"); }

        int t48State;          // 0 no test, 1 an existing mode on trial, 2 an NVIDIA custom mode on trial
        DateTime t48Until;

        // A 4K mode at 47.952 Hz (Windows reports 47) or 48 Hz with the desktop's colour depth.
        bool Has48(string dev, out DEVMODE found)
        {
            found = NewMode();
            DEVMODE cur = NewMode();
            if (!EnumDisplaySettingsW(dev, ENUM_CURRENT_SETTINGS, ref cur)) return false;
            foreach (int hz in new[] { 47, 48 })
                for (int i = 0; ; i++)
                {
                    DEVMODE m = NewMode();
                    if (!EnumDisplaySettingsW(dev, i, ref m)) break;
                    if (m.dmPelsWidth == 3840 && m.dmPelsHeight == 2160 && m.dmDisplayFrequency == hz && m.dmBitsPerPel == cur.dmBitsPerPel) { found = m; return true; }
                }
            return false;
        }

        // 2.129.1: the library shows its own message box (Say only shows over a playing film).
        void Msg48(string text) { message = text; Invalidate(); }

        // 2.129.1: the display is at 4K 47.952 (47) or 48 Hz now.
        bool Cur48(string dev)
        {
            DEVMODE cur = NewMode();
            return EnumDisplaySettingsW(dev, ENUM_CURRENT_SETTINGS, ref cur) && cur.dmPelsWidth == 3840 && cur.dmPelsHeight == 2160
                && (cur.dmDisplayFrequency == 47 || cur.dmDisplayFrequency == 48);
        }

        void T48Start()
        {
            string dev = FrmDevice();
            if (Cur48(dev))
            {
                SetIni("Films48", "1");   // 2.129.1: already there, nothing to test
                Msg48("The display is already at 4K 47.952 Hz. 48 Hz for films is On.");
                return;
            }
            DEVMODE m;
            if (Has48(dev, out m))
            {
                DEVMODE set = m;
                set.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
                int rc = ChangeDisplaySettingsExW(dev, ref set, IntPtr.Zero, CDS_FULLSCREEN, IntPtr.Zero);
                if (rc != 0) { Msg48("Windows did not switch to 48 Hz (" + rc + ")."); return; }
                t48State = 1;
            }
            else
            {
                string why = NvCustom.Try(dev, 3840, 2160, 47.952f);
                if (why.Length > 0)
                {
                    Msg48("48 Hz could not be tried: " + why + ". Add 3840 x 2160 at 47.952 Hz (CVT reduced blank) as a custom resolution in NVIDIA Control Panel, then test again.");
                    return;
                }
                t48State = 2;
            }
            t48Until = DateTime.Now.AddSeconds(15);
            T48Tick();
        }

        void T48Tick()
        {
            if (t48State == 0) return;
            int left = (int)Math.Ceiling((t48Until - DateTime.Now).TotalSeconds);
            if (left <= 0) { T48End(false); return; }
            Msg48("48 Hz test: if you can see this, press OK to keep it. Any other button goes back. Going back in " + left + " s.");
        }

        void T48Key(Keys k)
        {
            T48End((k & Keys.KeyCode) == Keys.Enter);
        }

        void T48End(bool keep)
        {
            string dev = FrmDevice();
            int st = t48State;
            t48State = 0;
            if (!keep)
            {
                if (st == 2) NvCustom.Revert(dev);
                else try { ChangeDisplaySettingsExW(dev, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero); } catch (Exception) { }
                Bt2020Later(dev);
                Msg48("Back to the mode before. 48 Hz for films stays " + (Films48() ? "On." : "Off."));
                return;
            }
            bool saved = st != 2 || NvCustom.Save(dev);
            DEVMODE m;
            if (Has48(dev, out m))
            {
                DEVMODE set = m;
                set.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
                try { ChangeDisplaySettingsExW(dev, ref set, IntPtr.Zero, 1 /* CDS_UPDATEREGISTRY */, IntPtr.Zero); } catch (Exception) { }
            }
            SetIni("Films48", "1");
            Bt2020Later(dev);
            Msg48(saved ? "48 Hz kept: 23.976 films now play at 47.952 Hz." : "48 Hz shows, but the NVIDIA driver did not save it. Add it in NVIDIA Control Panel to keep it.");
        }
#else
        bool IsLowLatencyRow() { return false; }
        bool IsFilms48Row() { return false; }
        bool IsFrameLockRow() { return false; }
        void T48Tick() { }
#endif
#if !(PLAYER && TEST)
        bool IsDvTunnelRow() { return false; }
#endif

        bool IsAboutRow()
        {
            string[] r = SettingsRows();
            return setIdx >= 0 && setIdx < r.Length && r[setIdx].StartsWith("About\t", StringComparison.Ordinal);
        }

#if PLAYER
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        class MemStatus
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MemStatus));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        static extern bool GlobalMemoryStatusEx([In, Out] MemStatus m);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetLogicalProcessorInformation(IntPtr buffer, ref uint length);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        }
        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DevMode devMode);

        static int PhysicalCores()
        {
            try
            {
                uint len = 0;
                GetLogicalProcessorInformation(IntPtr.Zero, ref len);
                if (len == 0) return 0;
                IntPtr buf = Marshal.AllocHGlobal((int)len);
                try
                {
                    if (!GetLogicalProcessorInformation(buf, ref len)) return 0;
                    int size = IntPtr.Size == 8 ? 32 : 24, n = 0;
                    for (int off = 0; off + size <= len; off += size)
                        if (Marshal.ReadInt32(buf, off + IntPtr.Size) == 0) n++;   // RelationProcessorCore
                    return n;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch (Exception) { return 0; }
        }

        static string RegStr(RegistryKey k, string name) { try { object v = k == null ? null : k.GetValue(name); return v == null ? "" : v.ToString(); } catch (Exception) { return ""; } }

        static string WindowsText()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string name = RegStr(k, "ProductName"), disp = RegStr(k, "DisplayVersion"), build = RegStr(k, "CurrentBuild"), ubr = RegStr(k, "UBR");
                    int b; if (int.TryParse(build, out b) && b >= 22000) name = name.Replace("Windows 10", "Windows 11");
                    return (name + (disp.Length > 0 ? " " + disp : "") + "  (build " + build + (ubr.Length > 0 ? "." + ubr : "") + ")").Trim();
                }
            }
            catch (Exception) { return Environment.OSVersion.VersionString; }
        }

        static List<string> GpuTexts()
        {
            List<string> l = new List<string>();
            try
            {
                using (RegistryKey cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    foreach (string sub in cls.GetSubKeyNames())
                    {
                        if (sub.Length != 4) continue;
                        using (RegistryKey k = cls.OpenSubKey(sub))
                        {
                            string name = RegStr(k, "DriverDesc"), ver = RegStr(k, "DriverVersion");
                            if (name.Length == 0 || name.IndexOf("Basic", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Remote", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            string drv = ver;
                            if (name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                // 32.0.15.6214 -> 562.14
                                string digits = ver.Replace(".", "");
                                if (digits.Length >= 5) { string d5 = digits.Substring(digits.Length - 5); drv = d5.Substring(0, 3) + "." + d5.Substring(3) + "  (" + ver + ")"; }
                            }
                            string mem = "";
                            object q = null;
                            try { q = k.GetValue("HardwareInformation.qwMemorySize"); } catch (Exception) { }
                            if (q is long && (long)q > 0) mem = ", " + ((long)q / 1073741824.0).ToString("0", CultureInfo.InvariantCulture) + " GB";
                            else if (q is byte[] && ((byte[])q).Length == 8) { long v = BitConverter.ToInt64((byte[])q, 0); if (v > 0) mem = ", " + (v / 1073741824.0).ToString("0", CultureInfo.InvariantCulture) + " GB"; }
                            string t = name + mem + "  ·  driver " + drv;
                            if (!l.Contains(t)) l.Add(t);
                        }
                    }
            }
            catch (Exception) { }
            if (l.Count == 0) l.Add("not found");
            return l;
        }

        static string FileVer(string path)
        {
            try
            {
                if (!File.Exists(path)) return "not found";
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                string s2 = (v.ProductVersion ?? v.FileVersion ?? "").Trim();
                return (s2.Length > 0 ? s2 : "present") + "  (" + File.GetLastWriteTime(path).ToString("d MMM yyyy", CultureInfo.InvariantCulture) + ")";
            }
            catch (Exception) { return "?"; }
        }

        void AboutOpen()
        {
            List<string[]> r = new List<string[]>();
            r.Add(new[] { "CLIPGUARD MEDIA PLAYER" });
#if STANDALONE
            string ver = PlayerProgram.MediaPlayerVersion;
#else
            string ver = "?";
#endif
            ver += "  public beta";
            r.Add(new[] { "Version", ver });
            string bf = Path.Combine(PlayerDir, "installed_build.txt");
            string build = "not recorded";
            try { if (File.Exists(bf)) build = "run " + File.ReadAllText(bf).Trim() + ", installed " + File.GetLastWriteTime(bf).ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture); } catch (Exception) { }
            r.Add(new[] { "Build", build });
            r.Add(new[] { "Installed in", PlayerDir });
            string filters = Path.Combine(PlayerDir, "filters");
            r.Add(new[] { "Renderer", FileVer(Path.Combine(filters, "unplugged_vr.ax")) });
            r.Add(new[] { "Engine", FileVer(Path.Combine(PlayerDir, "s3engine.dll")) });
            r.Add(new[] { "LAV Filters", FileVer(Path.Combine(filters, "LAVVideo.ax")) });
            r.Add(new[] { "ArgyllCMS", File.Exists(Path.Combine(PlayerDir, "spotread.exe")) ? "included  (" + File.GetLastWriteTime(Path.Combine(PlayerDir, "spotread.exe")).ToString("d MMM yyyy", CultureInfo.InvariantCulture) + ")" : "not found" });

            r.Add(new[] { "THIS PC" });
            r.Add(new[] { "Computer", Environment.MachineName });
            r.Add(new[] { "Windows", WindowsText() });
            string cpu = "";
            try { using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")) cpu = RegStr(k, "ProcessorNameString").Trim(); } catch (Exception) { }
            int cores = PhysicalCores();
            r.Add(new[] { "Processor", (cpu.Length > 0 ? cpu : "?") + "  ·  " + (cores > 0 ? cores + " cores / " : "") + Environment.ProcessorCount + " threads" });
            MemStatus ms = new MemStatus();
            string ram = "?";
            try { if (GlobalMemoryStatusEx(ms)) ram = (ms.ullTotalPhys / 1073741824.0).ToString("0", CultureInfo.InvariantCulture) + " GB  (" + ms.dwMemoryLoad + "% in use)"; } catch (Exception) { }
            r.Add(new[] { "Memory", ram });
            List<string> gpus = GpuTexts();
            for (int i = 0; i < gpus.Count; i++) r.Add(new[] { i == 0 ? "Graphics" : "", gpus[i] });
            try
            {
                Screen sc = Screen.FromControl(this);
                DevMode dm = new DevMode(); dm.dmSize = (short)Marshal.SizeOf(typeof(DevMode));
                string mode = sc.Bounds.Width + " x " + sc.Bounds.Height;
                if (EnumDisplaySettings(sc.DeviceName, -1, ref dm)) mode = dm.dmPelsWidth + " x " + dm.dmPelsHeight + " at " + dm.dmDisplayFrequency + " Hz";
                r.Add(new[] { "Display", mode + "  (" + sc.DeviceName.Replace(@"\\.\", "") + (sc.Primary ? ", main" : "") + ")" });
            }
            catch (Exception) { }

            r.Add(new[] { "CONNECTIONS" });
            int pi = r.Count;
            r.Add(new[] { "Plex server", servers.Count == 0 ? "none found" : "asking..." });
            aboutRows = r;
            aboutStatus = "";
            aboutOn = true;
            Invalidate();
            if (servers.Count > 0)
            {
                List<Server> ss = new List<Server>(servers);
                List<string> got = new List<string>();
                Bg2(delegate
                {
                    foreach (Server sv in ss)
                    {
                        string v = "";
                        try { v = Plex.Str(Plex.Get(Plex.Json(Plex.Http("GET", Url(sv, "/identity"), sv.Token, 5000)), "MediaContainer"), "version"); } catch (Exception) { v = "not answering"; }
                        got.Add(sv.Name + "  ·  " + (v.Length > 0 ? "Plex Media Server " + v : "?") + (sv.Owned ? "" : "  (shared with you)"));
                    }
                }, delegate
                {
                    if (!aboutOn || aboutRows != r) return;
                    r[pi] = new[] { "Plex server", got.Count > 0 ? got[0] : "?" };
                    for (int i = 1; i < got.Count; i++) r.Insert(pi + i, new[] { "", got[i] });
                    Invalidate();
                });
            }
        }

        string AboutText()
        {
            StringBuilder b = new StringBuilder();
            foreach (string[] a in aboutRows)
            {
                if (a.Length == 1) { if (b.Length > 0) b.Append("\r\n"); b.Append(a[0]).Append("\r\n"); }
                else b.Append(a[0].Length > 0 ? a[0] + ": " : "    ").Append(a[1]).Append("\r\n");
            }
            return b.ToString();
        }

        bool AboutKey(Keys k)
        {
            if (k == Keys.Enter || k == Keys.C || k == Keys.Right)
            {
                try { Clipboard.SetText(AboutText()); aboutStatus = "Copied to the clipboard."; } catch (Exception) { aboutStatus = "Couldn't copy to the clipboard."; }
            }
            else if (k == Keys.Escape || k == Keys.Back || k == Keys.BrowserBack || k == Keys.Left) aboutOn = false;
            Invalidate();
            return true;
        }

        void DrawAbout(Graphics g)
        {
            RectangleF r = new RectangleF(200, 90, 1520, 900);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(250, 30, 32, 38))) g.FillRectangle(b, r);
            using (SolidBrush y = new SolidBrush(Yellow)) g.FillRectangle(y, r.X, r.Y, r.Width, 5);
            Txt(g, "About", 30, true, Color.White, r.X + 40, r.Y + 26);
            float yy = r.Y + 88;
            foreach (string[] a in aboutRows)
            {
                if (yy > r.Bottom - 90) break;
                if (a.Length == 1)
                {
                    yy += 8;
                    Txt(g, a[0], 18, true, Yellow, r.X + 40, yy);
                    yy += 32;
                    continue;
                }
                Txt(g, a[0], 20, false, Grey, r.X + 40, yy);
                TextBox(g, a[1], 20, false, Color.White, new RectangleF(r.X + 300, yy, r.Width - 340, 30));
                yy += 31;
            }
            Txt(g, "OK: copy to the clipboard (for a GitHub issue)      Back: close" + (aboutStatus.Length > 0 ? "      " + aboutStatus : ""), 20, false, Grey, r.X + 40, r.Bottom - 48);
        }
#else
        void AboutOpen() { }
        bool AboutKey(Keys k) { aboutOn = false; return true; }
        void DrawAbout(Graphics g) { }
#endif

        string[] SettingsRows()
        {
#if !PLAYER
            int fr = host.LookAheadFrames();
#endif
            string srv = "All servers (" + servers.Count.ToString(CultureInfo.InvariantCulture) + ")";
            Server one = servers.Find(delegate(Server x) { return x.Id == choice; });
            if (one != null) srv = one.Name + (one.Owned ? "" : " (shared with you)") + (one.Down ? " (not answering)" : "");
            return new[] {
#if PLAYER
                // 2.71.0: one row, the delay you get (the look-ahead is inside it and followed).
                "Audio delay\t" + TotalDelay().ToString(CultureInfo.InvariantCulture) + " ms   (Left / Right; [ and ] while a film plays)",
#else
                "Unplugged delay\t" + unpluggedDelay.ToString(CultureInfo.InvariantCulture) + " ms   (Left / Right)",
                "Audio delay now\t" + TotalDelay().ToString(CultureInfo.InvariantCulture) + " ms   (" + (fr >= 48 ? "48 frames" : fr >= 24 ? "Ultra High Performance" : fr >= 12 ? "High Performance" : fr.ToString(CultureInfo.InvariantCulture) + " frames") + " look-ahead + " + unpluggedDelay.ToString(CultureInfo.InvariantCulture) + " ms)",
#endif
                "Lip sync test\tPress Enter",
                "Plex server\t" + srv + "   (Left / Right: choose, Enter: look again)",
                "Sign out of Plex\tPress Enter",
                "Learn remote\tPress Enter   (" + LearnedCount().ToString(CultureInfo.InvariantCulture) + " of " + Remote.Actions.Length.ToString(CultureInfo.InvariantCulture) + " buttons learned)",
#if PLAYER
                "Next episode\t" + (Ini("NextEpisode", "1") != "0" ? "On" : "Off") + "   (plays the next episode after a 10 s countdown; Left / Right)",
                "Game audio delay\t" + GameAudioDelay().ToString(CultureInfo.InvariantCulture) + " ms   (capture card sound, added to the look-ahead; Left / Right)",
#endif
#if PLAYER
                "Start with Windows\t" + (StartWithWindows() ? "On" : "Off") + "   (opens the player when you sign in to Windows; Left / Right)",
                "Theme\t" + ThemeNames[themeIdx] + "   (Left / Right)",
                "Menu sounds\t" + new[] { "Off", "Soft", "Normal" }[MenuSoundLevel()] + "   (Left / Right)"
#if PLAYER && TEST
                , "Dolby Vision tunnel\t" + (DvTunnel() ? "On" : "Off") + "   (Video Processor, TV-led Dolby Vision; Left / Right)"   // 2.122.0
#endif
#if PLAYER && TEST
                , "Low latency\t" + (LowLatency() ? "On" : "Off") + "   (Video Processor, for lip sync; Left / Right)"   // 2.126.0
                , "48 Hz for films\t" + (Films48() ? "On" : "Off") + "   (23.976 at 47.952 Hz; Enter: test it, Left / Right: Off)"   // 2.129.0
                , "Frame lock\t" + (FrameLock() ? "On" : "Off") + "   (films from the library; Left / Right)"   // 1.2.1
#endif
                , "Windowed\t" + (Windowed() ? "On" : "Off") + "   (a normal window you can move and resize; Left / Right)"   // 1.4.0
                , "About\tVersion, build and this PC   (Enter)"   // 2.89.1
                , "Capture sound\t" + (CapFiles() ? "This PC" : "Receiver") + "   (" + (CapFiles() ? "source straight into the capture card, sending PCM" : "the capture card after your receiver") + "; Left / Right)"   // 1.14.0
                , "Clear learned buttons\tPress Enter   (" + LearnedCount().ToString(CultureInfo.InvariantCulture) + " learned)"   // 2.244.25
                };
#else
                "Back to Video Processor\tPress Enter   (F4)",
                "Clear learned buttons\tPress Enter   (" + LearnedCount().ToString(CultureInfo.InvariantCulture) + " learned)" };   // 2.244.25
#endif
        }

        // 2.71.0: the row's meaning: the player has no "Audio delay now" row (row 1), so the
        // rows after it are one place higher on screen than their number here.
#if PLAYER
        int SetRow() { int r = setIdx >= 1 ? setIdx + 1 : setIdx; return r >= 10 ? r + 2 : r; }
#else
        int SetRow() { return setIdx; }
#endif

#if PLAYER

        // ---- 2.86.0: the film's file details for the top banner (FILE column) -------------
        static readonly InfoShared fileInfo = new InfoShared(@"Local\ClipGuard_FileInfo");

        void FileInfoTick()
        {
            if (player != null) return;   // 0.9.1: no FILE column in the public build
            try
            {
                if (player == null || capturing || playing == null) return;
                fileInfo.Write(string.Join("\n", FileInfoLines().ToArray()));
            }
            catch (Exception) { }
        }

        static string Mbps(long kbps) { return (kbps / 1000.0).ToString(kbps >= 100000 ? "0" : "0.0", CultureInfo.InvariantCulture) + " Mbps"; }

        List<string> FileInfoLines()
        {
            Movie m = playing;
            Ver v = curVer;
            List<string> l = new List<string>();
            string title = m.Type == "episode" && m.ShowTitle.Length > 0 ? m.ShowTitle + " " + m.Code : m.Title + (m.Year > 0 ? " (" + m.Year.ToString(CultureInfo.InvariantCulture) + ")" : "");
            l.Add(InfoShared.Ascii(title));
            if (v == null) return l;
            string name = v.File.Length > 0 ? Path.GetFileName(v.File.Replace('/', '\\')) : "";
            if (name.Length > 48) name = name.Substring(0, 45) + "...";
            if (name.Length > 0) l.Add(InfoShared.Ascii(name));
            List<string> cs = new List<string>();
            if (v.Container.Length > 0) cs.Add(v.Container.ToUpperInvariant());
            if (v.Size > 0) cs.Add((v.Size / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB");
            if (cs.Count > 0) l.Add(string.Join(" \u00B7 ", cs.ToArray()));
            if (v.Bitrate > 0) l.Add(Mbps(v.Bitrate) + " overall" + (v.VBitrate > 0 ? ", " + Mbps(v.VBitrate) + " video" : ""));
            List<string> vp = new List<string>();
            string codec = v.VCodec.Equals("hevc", StringComparison.OrdinalIgnoreCase) ? "HEVC" : v.VCodec.Equals("h264", StringComparison.OrdinalIgnoreCase) ? "H.264" : v.VCodec.ToUpperInvariant();
            if (codec.Length > 0) vp.Add((codec + " " + (v.VProfile.Length > 0 ? char.ToUpperInvariant(v.VProfile[0]) + v.VProfile.Substring(1) : "")).Trim());
            if (v.Dovi.Length > 0) vp.Add("Dolby Vision profile " + v.Dovi);
            else if (v.Hdr.Length > 0 && v.Hdr != "SDR") vp.Add(v.Hdr);
            if (vp.Count > 0) l.Add(InfoShared.Ascii(string.Join(", ", vp.ToArray())));
            int a = AudioNow();
            string au = a >= 0 && a < audioNames.Count ? audioNames[a] : v.Audio;
            if (au.Length > 0) l.Add("Audio: " + InfoShared.Ascii(au.Replace("  \u00b7  ", " \u00B7 ")));
            int sb = SubNow();
            string su = sb >= 0 && sb < subNames.Count + extSubs.Count ? SubName(sb) : "Off";
            l.Add("Subtitles: " + InfoShared.Ascii(su.Replace("  \u00b7  ", " \u00B7 ")));
            if (m.Edition.Length > 0) l.Add("Edition: " + InfoShared.Ascii(m.Edition));
            return l;
        }

        // ---- 2.86.0: menu sounds (library and settings only, never in a film or capture) -------
        // Short tones made here (no files): a tick to move, a rising click to select, a falling
        // one to go back. Settings > Menu sounds: Off, Soft, Normal (ini MenuSounds 0 / 1 / 2).
        int MenuSoundLevel() { int v; return int.TryParse(Ini("MenuSounds", "1"), out v) ? Math.Max(0, Math.Min(2, v)) : 1; }
        readonly Dictionary<string, byte[]> soundCache = new Dictionary<string, byte[]>();

        // 2.86.1: a silent stream runs while the menus are on screen, so the HDMI audio link
        // to the receiver stays locked and the short tones are heard; it stops for a film or
        // Video Processor, leaving the device to the video engine.
        readonly MenuAudio menuAudio = new MenuAudio();

        void MenuAudioTick()
        {
            bool want = player == null && !capturing && Visible && MenuSoundLevel() > 0 && scr != Screen2.Starting;
            if (want) menuAudio.Start(); else menuAudio.Stop();
        }

        void MenuSound(Keys k)
        {
            try
            {
                if (player != null || capturing || learning) return;
                int lvl = MenuSoundLevel();
                if (lvl == 0) return;
                string kind = (k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right) ? "move"
                    : (k == Keys.Enter || k == Keys.Space) ? "select"
                    : (k == Keys.Escape || k == Keys.Back || k == Keys.BrowserBack || k == Keys.F4) ? "back" : null;
                if (kind == null) return;
                string key = kind + lvl.ToString(CultureInfo.InvariantCulture);
                byte[] wav;
                if (!soundCache.TryGetValue(key, out wav))
                {
                    double amp = lvl == 1 ? 0.10 : 0.25;
                    wav = kind == "move" ? Tone(1700, 1700, 0.018, amp) : kind == "select" ? Tone(900, 1350, 0.045, amp) : Tone(1100, 700, 0.045, amp);
                    soundCache[key] = wav;
                }
                menuAudio.Start();
                menuAudio.Play(wav);
            }
            catch (Exception) { }
        }

        // A sine sweep from f0 to f1 Hz, with a 2 ms fade in and an exponential fade out (16-bit mono WAV).
        static byte[] Tone(double f0, double f1, double seconds, double amp)
        {
            const int rate = 44100;
            int n = (int)(rate * seconds);
            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / n;
                double f = f0 + (f1 - f0) * t;
                ph += 2 * Math.PI * f / rate;
                double env = Math.Min(1.0, i / (rate * 0.002)) * Math.Exp(-4.0 * t);
                w.Write((short)(Math.Sin(ph) * env * amp * 32767));
            }
            w.Flush();
            return ms.ToArray();
        }

#else
        void FileInfoTick() { }
        void MenuSound(Keys k) { }
#endif

        int LearnedCount()
        {
            int n = 0;
            if (remote != null) foreach (string c in remote) if (!string.IsNullOrEmpty(c)) n++;
            return n;
        }

        // 2.244.25: Clear learned buttons (Settings, Remote): Enter, then Enter again within 5 s, clears every learned button.
        DateTime remoteClearAsk = DateTime.MinValue;
        bool RemoteClearRow()
        {
            string[] r = SettingsRows();
            return setIdx >= 0 && setIdx < r.Length && r[setIdx].StartsWith("Clear learned buttons\t", StringComparison.Ordinal);
        }
        void RemoteClear()
        {
            int n = LearnedCount();
            if (n == 0) { remoteClearAsk = DateTime.MinValue; message = "No buttons are learned."; return; }
            if (DateTime.Now > remoteClearAsk)
            {
                remoteClearAsk = DateTime.Now.AddSeconds(5);
                message = "Press Enter again to clear all " + n.ToString(CultureInfo.InvariantCulture) + " learned button" + (n == 1 ? "" : "s") + ".";
                return;
            }
            remoteClearAsk = DateTime.MinValue;
            string[] none = new string[Remote.Actions.Length];
            for (int i = 0; i < none.Length; i++) none[i] = "";
            Remote.Save(seedIni, none);
            remote = none;
            message = "Learned buttons cleared. The keyboard keys work as before. ClipGuard's own menu goes back to its keys from its next start.";
        }

        bool SettingsKey(Keys k)
        {
            int n = SettingsRows().Length;
            if (k == Keys.Up) { if (setIdx == 0) navFocus = true; else setIdx--; }
            else if (k == Keys.Down) setIdx = Math.Min(n - 1, setIdx + 1);
            else if (k == Keys.Enter && IsAboutRow()) AboutOpen();   // 2.89.1
            else if (k == Keys.Enter && RemoteClearRow()) RemoteClear();   // 2.244.25
#if PLAYER && PUBLIC
            else if ((k == Keys.Left || k == Keys.Right) && IsWindowedRow()) SetWindowed(!Windowed());   // 1.4.0
            else if ((k == Keys.Left || k == Keys.Right) && IsCapSoundRow())   // public 1.14.0
            {
                SetIni("CaptureSound", CapFiles() ? "0" : "1");
                PublishCaptureAudio();
                PublishView();
            }
#endif
#if PLAYER && TEST
            else if ((k == Keys.Left || k == Keys.Right) && IsDvTunnelRow())
            {
                SetIni("DvTunnel", DvTunnel() ? "0" : "1");   // 2.122.0
                ApplyDvTunnel();
            }
#endif
#if PLAYER && TEST
            else if ((k == Keys.Left || k == Keys.Right) && IsLowLatencyRow())
            {
                SetIni("LowLatency", LowLatency() ? "0" : "1");   // 2.126.0
                ApplyLowLatency();
            }
            else if (k == Keys.Enter && IsFilms48Row()) T48Start();   // 2.129.0
            else if ((k == Keys.Left || k == Keys.Right) && IsFrameLockRow())
            {
                SetIni("FrameLock", FrameLock() ? "0" : "1");   // 2.136.0
                ApplyLowLatency();
            }
            else if ((k == Keys.Left || k == Keys.Right) && IsFilms48Row())
            {
                if (Films48()) SetIni("Films48", "0");
                else if (Cur48(FrmDevice())) SetIni("Films48", "1");   // 2.129.1: already at 48 Hz
                else Msg48("The display is not at 48 Hz yet. Press Enter on this row to test it.");
            }
#endif
            else if ((k == Keys.Left || k == Keys.Right) && SetRow() == 0)
            {
                unpluggedDelay = ClampDelay(unpluggedDelay + (k == Keys.Right ? 5 : -5));
                SetIni(DelayKey, unpluggedDelay.ToString(CultureInfo.InvariantCulture));
            }
#if PLAYER
            else if ((k == Keys.Left || k == Keys.Right) && SetRow() == 6) SetIni("NextEpisode", Ini("NextEpisode", "1") != "0" ? "0" : "1");
            else if ((k == Keys.Left || k == Keys.Right) && SetRow() == 8) SetStartWithWindows(!StartWithWindows());   // 2.73.0
            else if ((k == Keys.Left || k == Keys.Right) && SetRow() == 9)
            {
                ApplyTheme((themeIdx + (k == Keys.Right ? 1 : Themes.Length - 1)) % Themes.Length);   // 2.75.0: live
                SetIni("Theme", themeIdx.ToString(CultureInfo.InvariantCulture));
                PublishView();   // 2.120.0: the renderer's banner follows the theme
                BackColor = Bg;
                if (video != null) video.BackColor = Color.Black;
            }
            else if ((k == Keys.Left || k == Keys.Right) && SetRow() == 12)
                SetIni("MenuSounds", ((MenuSoundLevel() + (k == Keys.Right ? 1 : 2)) % 3).ToString(CultureInfo.InvariantCulture));   // 2.86.0
            else if ((k == Keys.Left || k == Keys.Right) && SetRow() == 7)
            {
                SetIni("GameAudioDelay", Math.Max(-500, Math.Min(500, GameAudioDelay() + (k == Keys.Right ? 10 : -10))).ToString(CultureInfo.InvariantCulture));
                PublishCaptureAudio();
            }
#endif
            else if ((k == Keys.Left || k == Keys.Right) && SetRow() == 3 && servers.Count > 0)
            {
                // All servers, then each one; the library reloads for the choice.
                int i = choice == "all" ? -1 : servers.FindIndex(delegate(Server x) { return x.Id == choice; });
                int n2 = servers.Count + 1;
                i = ((i + 1) + (k == Keys.Right ? 1 : n2 - 1)) % n2 - 1;
                choice = i < 0 ? "all" : servers[i].Id;
                SetIni("PlexServerChoice", choice);
                LoadLibrary();
            }
            else if (k == Keys.Enter)
            {
                if (SetRow() == 2) StartLipSync();
                else if (SetRow() == 3) FindServers();
                else if (SetRow() == 4)
                {
                    token = ""; servers.Clear(); choice = "all";
                    foreach (string key in new[] { "PlexToken", "PlexServerChoice" }) SetIni(key, "");
                    movies.Clear(); cont.Clear(); recent.Clear();
                    BeginSignIn();
                }
                else if (SetRow() == 5) StartLearn();
#if PLAYER
                else if (SetRow() == 6) SetIni("NextEpisode", Ini("NextEpisode", "1") != "0" ? "0" : "1");
                else if (SetRow() == 8) SetStartWithWindows(!StartWithWindows());
#else
                else if (SetRow() == 6) ExitToProcessor();
#endif
            }
            else return false;
            return true;
        }


        // ---- Unplugged ---------------------------------------------------------------
        // 2.52.2: the Unplugged on the HTPC is the new one (not the MPC-HC one): it keeps its
        // mode in %USERPROFILE%\.unplugged\app_config.json and, in Video Processor mode,
        // opens the capture card at start and ignores the film. So: Media Player mode while
        // a film plays, the saved mode back on the way out. (Its audio delay, resume and
        // position are not reachable from outside yet.)
        static string UConfig { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".unplugged", "app_config.json"); } }
        static readonly Regex ModeRx = new Regex("(\"app_mode\"\\s*:\\s*\")([^\"]*)(\")");
        string savedMode;

        static string UMode()
        {
            try { Match m = ModeRx.Match(File.ReadAllText(UConfig, Encoding.UTF8)); return m.Success ? m.Groups[2].Value : null; }
            catch (Exception) { return null; }
        }

        static void USetMode(string mode)
        {
            string j = File.ReadAllText(UConfig, Encoding.UTF8);
            if (!ModeRx.IsMatch(j)) return;
            j = ModeRx.Replace(j, delegate(Match m) { return m.Groups[1].Value + mode + m.Groups[3].Value; }, 1);
            File.WriteAllText(UConfig, j, new UTF8Encoding(false));
        }

        void SetUnplugged(int delayMs)
        {
            string cur = UMode();
            if (savedMode == null && cur != null) savedMode = cur;
            if (cur != null && cur != "media_player") USetMode("media_player");
        }

        void RestoreUnplugged()
        {
            if (savedMode == null) return;
            try { if (UMode() != savedMode) USetMode(savedMode); } catch (Exception) { }
            savedMode = null;
        }

        static void CloseUnplugged()
        {
            Process[] ps = Process.GetProcessesByName("Unplugged");
            foreach (Process p in ps) { try { p.CloseMainWindow(); } catch (Exception) { } }
            DateTime until = DateTime.Now.AddSeconds(10);
            foreach (Process p in ps)
            {
                try
                {
                    int left = (int)Math.Max(0, (until - DateTime.Now).TotalMilliseconds);
                    if (!p.WaitForExit(left)) { p.Kill(); p.WaitForExit(5000); }
                }
                catch (Exception) { }
            }
        }

        static string WebGet(string path, int timeoutMs)
        {
            HttpWebRequest rq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + WebPort.ToString(CultureInfo.InvariantCulture) + path);
            rq.Timeout = timeoutMs;
            rq.ReadWriteTimeout = timeoutMs;
            rq.Proxy = null;
            using (HttpWebResponse r = (HttpWebResponse)rq.GetResponse())
            using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        static long Var(string html, string id)
        {
            Match m = Regex.Match(html, "id=\"" + id + "\">(-?\\d+)<");
            long v;
            return m.Success && long.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : -1;
        }

        // ---- playing -----------------------------------------------------------------
        void Play(Movie m, long startMs)
        {
#if PLAYER
            BeginStarting(m);   // 2.70.0: the starting screen (the server's drive may be asleep)
            int seq = startSeq;
#else
            Busy("Asking " + m.Srv.Name + " for \"" + m.Title + "\"...");
#endif
            string url = "";
#if PLAYER
            ThreadPool.QueueUserWorkItem(delegate { try { TitanLaser.DynContrastOff("film start"); } catch (Exception) { } });   // 2.250.5
            TitanLaser.GameFilmStart();   // 2.274.0: the Game picture gets the film values again
#endif
            Bg2(delegate
            {
#if PLAYER
                // 2.57.0: always asked again: the chosen sound / subtitle tracks, chapters, logo.
                try
                {
                    object mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(m.Srv, "/library/metadata/" + m.Key + "?includeChapters=1"), m.Srv.Token, 15000)), "MediaContainer");
                    object[] md = Plex.Arr(mc, "Metadata");
                    if (md.Length > 0) { Plex.FillMedia(m, md[0]); Plex.FillExtras(m, md[0]); }
                }
                catch (Exception) { if (m.PartKey.Length == 0) throw; }
#else
                if (m.PartKey.Length == 0)
                {
                    object mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(m.Srv, "/library/metadata/" + m.Key), m.Srv.Token, 15000)), "MediaContainer");
                    object[] md = Plex.Arr(mc, "Metadata");
                    if (md.Length > 0) Plex.FillMedia(m, md[0]);
                }
#endif
                if (m.PartKey.Length == 0) throw new Exception("Plex did not give a file for \"" + m.Title + "\".");
                // Direct play: the original file, as it is on the server's disk.
                url = m.Srv.Uri + m.PartKey + (m.PartKey.Contains("?") ? "&" : "?") + "X-Plex-Token=" + Uri.EscapeDataString(m.Srv.Token);
#if PLAYER
                WakeFile(url, m, seq);   // 2.70.0: the first data arrives before the player opens it
#endif
            },
#if PLAYER
            delegate { if (seq != startSeq) return; EndStarting(); ViewForFilm(m); Launch(url, startMs, m, false); },   // 2.105.0: the lens fit, once per film
            delegate(Exception ex) { if (seq != startSeq) return; EndStarting(); scr = startFrom; message = ex.Message; Invalidate(); });
#else
            delegate { Launch(url, startMs, m, false); }, delegate(Exception ex) { scr = Screen2.Details; message = ex.Message; Invalidate(); });
#endif
        }

#if PLAYER
        // ---- 2.70.0: starting a film. A Plex server's drive that has spun down takes up to ~30 s
        // to send the first data; the player opened the file straight away and waited inside the
        // open, frozen. Now the first MB is read here first (the drive wakes), with a starting
        // screen that can be cancelled, and the open that follows is quick.
        Movie startM;
        int startSeq;
        volatile int startStage;            // 0 asking Plex, 1 reading the file
        DateTime stageAt = DateTime.Now;
        HttpWebRequest startReq;
        System.Windows.Forms.Timer startTimer;
        Screen2 startFrom = Screen2.Details;

        void BeginStarting(Movie m)
        {
            startM = m;
            startSeq++;
            startStage = 0;
            stageAt = DateTime.Now;
            if (scr != Screen2.Starting && scr != Screen2.Busy) startFrom = scr;
            scr = Screen2.Starting;
            if (startTimer == null)
            {
                startTimer = new System.Windows.Forms.Timer();
                startTimer.Interval = 33;
                startTimer.Tick += delegate { if (scr == Screen2.Starting) Invalidate(); else startTimer.Stop(); };
            }
            startTimer.Start();
            Invalidate();
        }

        void EndStarting()
        {
            if (startTimer != null) startTimer.Stop();
            if (scr == Screen2.Starting) scr = startFrom;
        }

        void CancelStarting()
        {
            startSeq++;
            HttpWebRequest r = startReq;
            if (r != null) try { r.Abort(); } catch (Exception) { }
            EndStarting();
            Invalidate();
        }

        void WakeFile(string url, Movie m, int seq)
        {
            stageAt = DateTime.Now;
            startStage = 1;
            HttpWebRequest rq = (HttpWebRequest)WebRequest.Create(url);
            rq.Method = "GET";
            rq.AddRange(0L, 1048575L);
            rq.Timeout = 60000;
            rq.ReadWriteTimeout = 60000;
            rq.KeepAlive = false;
            startReq = rq;
            try
            {
                using (WebResponse r = rq.GetResponse())
                using (Stream st = r.GetResponseStream())
                {
                    byte[] b = new byte[65536];
                    int tot = 0, n;
                    while (tot < 1048576 && seq == startSeq && (n = st.Read(b, 0, b.Length)) > 0) tot += n;
                }
            }
            catch (WebException ex)
            {
                if (seq != startSeq) return;   // cancelled
                if (ex.Status == WebExceptionStatus.Timeout)
                    throw new Exception("The Plex server did not start sending \"" + m.Title + "\" within 60 s. Its drive may still be waking up: try again in a moment.");
                throw;
            }
            finally { startReq = null; }
        }

        void DrawStarting(Graphics g)
        {
            Movie m = startM;
            if (m == null) return;
            Image art = Img(m, m.Art, 1920, 1080);
            if (art != null) DrawFit(g, art, new RectangleF(0, 0, 1920, 1080), 215, Bg);   // 2.104.0
            Poster(g, m, 0, 200, 270, 360, 540, false);
            const float x = 640, w = 1080;
            bool ep = m.Type == "episode";
            TextBox(g, ep ? m.ShowTitle : m.Title, 56, true, Color.White, new RectangleF(x, 300, w, 80));
            List<string> meta = new List<string>();
            if (ep) meta.Add(m.Code + "  " + m.Title);
            else if (m.Year > 0) meta.Add(m.Year.ToString(CultureInfo.InvariantCulture));
            if (m.Duration > 0) meta.Add(DurText(m.Duration));
            Txt(g, string.Join("  \u00b7  ", meta.ToArray()), 26, false, Grey, x, 392);

            DateTime now = DateTime.Now;
            double se = (now - stageAt).TotalSeconds;
            string srv = m.Srv != null ? m.Srv.Name : "Plex";
            string line = startStage == 0 ? "Asking " + srv + "..." : (se < 2 ? "Opening the file..." : "Waking the server's drive...");
            Txt(g, line, 32, true, Color.White, x, 500);

            // A yellow light gliding along a track, easing at the ends.
            RectangleF track = new RectangleF(x, 566, w, 8);
            using (SolidBrush b = new SolidBrush(Dim)) g.FillRectangle(b, track);
            double t = (now.Ticks / 10000L % 1800L) / 1800.0;
            double p = 0.5 - 0.5 * Math.Cos(2 * Math.PI * t);
            const float seg = 240;
            float sx = x + (float)(p * (w - seg));
            using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(sx - 1, 0, seg + 2, 1), Color.FromArgb(0, Yellow), Yellow, LinearGradientMode.Horizontal))
            {
                ColorBlend cb = new ColorBlend(3);
                cb.Colors = new[] { Color.FromArgb(0, Yellow), Yellow, Color.FromArgb(0, Yellow) };
                cb.Positions = new[] { 0f, 0.5f, 1f };
                lb.InterpolationColors = cb;
                g.FillRectangle(lb, sx, track.Y - 2, seg, track.Height + 4);
            }

            if (startStage == 1 && se >= 2)
                Txt(g, ((int)se).ToString(CultureInfo.InvariantCulture) + " s   \u00b7   a drive that has spun down takes up to 30 s", 22, false, Grey, x, 600);
            Txt(g, "Back: cancel", 20, false, Grey, x, 680);
        }
#endif

        // 2.156.0: motion test clips (Motion test row): 24 squares, one lit per frame, at each frame
        // rate, played through the normal path (frame rate matching, frame lock, RIFE). A 1-2 s
        // photo shows even squares when every frame is shown for the same time.
        static readonly string[] MotionRates = { "23.976", "24", "25", "29.97", "30", "50", "59.94", "60" };
        int motionIdx;
        void StartMotionTest()
        {
            string clip = Path.Combine(appDir, "motion", "motion_" + MotionRates[motionIdx] + ".mkv");
            if (!File.Exists(clip)) { message = "The motion test clip is missing: " + clip; Invalidate(); return; }
            Launch(clip, 0, null, false);
        }


        void StartLipSync()
        {
            string clip = Path.Combine(appDir, "lipsync.mkv");   // 2.63.2: the 4K 23.976 Dolby Digital test with the ms scale
            if (!File.Exists(clip)) { message = "lipsync.mkv is missing next to ClipGuard.exe."; Invalidate(); return; }
            lipDelta = 0;
            Launch(clip, 0, null, true);
        }

#if !PLAYER
        void Launch(string file, long startMs, Movie m, bool lip)
        {
            Busy(lip ? "Starting the lip sync test..." : "Starting \"" + m.Title + "\"...");
            int delay = TotalDelay();
            Process p = null;
            Bg2(delegate
            {
                CloseUnplugged();
                SetUnplugged(delay);
                string args = "\"" + file + "\"";   // 2.52.2: the new Unplugged takes only the file
                ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(workRoot, "Unplugged.exe"), args);
                psi.WorkingDirectory = workRoot;
                psi.UseShellExecute = false;
                p = Process.Start(psi);
                for (int i = 0; i < 150 && !p.HasExited; i++)
                {
                    p.Refresh();
                    if (p.MainWindowHandle != IntPtr.Zero) break;
                    Thread.Sleep(100);
                }
            }, delegate
            {
                player = p;
                playing = m;
            playStarted = DateTime.Now;   // 2.89.0
                lipSync = lip;
                lastPos = startMs > 0 ? startMs : -1;
                lastDur = m != null ? m.Duration : 0;
                lastState = -1;
                nextTimeline = DateTime.Now.AddSeconds(10);
                Hide();
                try { if (!p.HasExited && p.MainWindowHandle != IntPtr.Zero) SetForegroundWindow(p.MainWindowHandle); } catch (Exception) { }
                RegisterHotKey(Handle, HK_F4, MOD_NOREPEAT, (uint)Keys.F4);
                if (lip)
                {
                    RegisterHotKey(Handle, HK_L, 0, (uint)Keys.Left);
                    RegisterHotKey(Handle, HK_R, 0, (uint)Keys.Right);
                    RegisterHotKey(Handle, HK_ENTER, MOD_NOREPEAT, (uint)Keys.Enter);
                    RegisterHotKey(Handle, HK_ESC, MOD_NOREPEAT, (uint)Keys.Escape);
                }
                playTimer.Start();
            });
        }

        protected override void WndProc(ref Message msg)
        {
            if (msg.Msg == WM_HOTKEY && player != null)
            {
                int id = msg.WParam.ToInt32();
                if (id == HK_F4 || id == HK_ESC) StopFilm(false);
                else if (id == HK_ENTER && lipSync) StopFilm(true);
                else if (id == HK_L || id == HK_R)
                {
                    int cmd = id == HK_R ? 905 : 906;   // ID_PLAY_INCAUDDELAY / DECAUDDELAY: 10 ms
                    lipDelta += id == HK_R ? 10 : -10;
                    ThreadPool.QueueUserWorkItem(delegate { try { WebGet("/command.html?wm_command=" + cmd.ToString(CultureInfo.InvariantCulture), 2000); } catch (Exception) { } });
                }
                return;
            }
            if (msg.Msg == 0x0319)   // WM_APPCOMMAND: learning, or a learned remote button
            {
                int cmd = (int)(((long)msg.LParam >> 16) & 0x0FFF);
#if PLAYER
                if (player == null && SsInput()) { msg.Result = (IntPtr)1; return; }   // 2.249.0: only ends the screensaver
#endif
                if (learning) { LearnCode(Keys.Attn, Remote.OfApp(cmd)); Invalidate(); msg.Result = (IntPtr)1; return; }
                Keys t = Remote.TranslateApp(remote, cmd);
                if (t != Keys.None && OnKey(t)) { Invalidate(); msg.Result = (IntPtr)1; return; }
            }
            base.WndProc(ref msg);
        }

        void PlayTick()
        {
            if (player == null) { playTimer.Stop(); return; }
            bool exited;
            try { exited = player.HasExited; } catch (Exception) { exited = true; }
            if (exited) { FilmEnded(); return; }
            if (polling) return;
            polling = true;
            Movie m = playing;
            bool sendTl = m != null && DateTime.Now >= nextTimeline;
            if (sendTl) nextTimeline = DateTime.Now.AddSeconds(10);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string h = WebGet("/variables.html", 1500);
                    long pos = Var(h, "position"), dur = Var(h, "duration");
                    int st = (int)Var(h, "state");
                    if (pos >= 0 && dur > 0) { lastPos = pos; lastDur = dur; }
                    if (st >= 0) lastState = st;
                    if (sendTl && lastPos >= 0) Timeline(m, lastState == 1 ? "paused" : "playing");
                }
                catch (Exception) { }
                polling = false;
            });
        }

#endif
#if PLAYER
        // ---- ClipGuard+ Player (test): the film plays here, in our own engine build -------
        // (s3engine.dll next to the player: Unplugged's engine with Plex streaming added).
        VideoForm video;
        Overlay ovl;
        string curUrl = "";
        Ver curVer;                         // 2.57.0: the version playing (its Plex streams)
        int audioCur = -1, subCur = -1;     // engine track numbers asked for (-1: the file's default / Off)
        int reconnects;
        DateTime lastMove = DateTime.MinValue, lastReconnect = DateTime.MinValue;
        long lastMovePos = -1;
        bool reconnecting, paused;
        Image logoImg;

        // ---- 2.64.0: Video Processor (DeckLink capture) ---------------------------------
        bool capturing;
        string capDevice = "";
        DateTime capStarted = DateTime.MinValue;

        // The card: Picture > Capture card, else (2.250.0, private) the DeckLink Quad HDMI Recorder input for the
        // source chosen on the top banner, else the one Unplugged last used, else the Mini Recorder 4K.
        string CaptureDevice()
        {
            string d = Ini("CaptureDevice", "");
            if (d.Length > 0) return d;
            try
            {
                Match mm = Regex.Match(File.ReadAllText(UConfig, Encoding.UTF8), "\"active_input_url\"\\s*:\\s*\"decklink://([^\"]+)\"");
                if (mm.Success) return mm.Groups[1].Value;
            }
            catch (Exception) { }
            return "DeckLink Mini Recorder 4K";
        }

        void EnsureVideo()
        {
            if (video == null)
            {
                video = new VideoForm(this, UnpluggedScreen().Bounds);
                WindowStyle(video);   // 1.4.0
                video.Show();
                ControlForm.PlayerVideoWindow = video.Handle;   // 2.54.0: ClipGuard's keys work on the picture
                Engine.Attach(video.Host.Handle);
                ovl = new Overlay(this);
            }
            else
            {
                if (Windowed() && WindowState == FormWindowState.Normal) video.Bounds = Bounds;   // 1.4.0: where the library window is
                video.Show();
            }
            video.Activate();
        }

        public void StartCapture()
        {
            ViewForFilm(null);   // 2.105.0: capture: the frame's own shape (or the override)
            if (player != null || capturing || quitting) return;   // (also from Start in, while the library still loads)
            if (scr == Screen2.Starting) CancelStarting();
            nextAt = DateTime.MaxValue;                      // and so would the next episode
            capDevice = CaptureDevice();
            capturing = true; laserGrey = false;
            ThreadPool.QueueUserWorkItem(delegate { try { TitanLaser.DynContrastOff("capture start"); } catch (Exception) { } });   // 2.250.5
            TitanLaser.GameFilmStart();   // 2.274.0
            capLogLast = ""; capSoundLast = ""; capSoundKey = -1; CapLog("capture started (" + capDevice + ")");   // 2.199.0
            capRecover = 0; capArrivedLast = -1; capArrivedAt = DateTime.MinValue; capRecoverAt = DateTime.MinValue; capPicLogged = false; capLockedLast = -1;   // 2.199.1
            PublishView();   // 2.118.1: the capture's lens scaling and chroma
            playing = null;
            lipSync = false;
            menuOpen = false;
            barUntil = DateTime.MinValue; msgUntil = DateTime.MinValue;
            capUntil = DateTime.MinValue;
            capWaiting = false; capInfo = false;
            capStarted = DateTime.Now;
            pushedGen = -1;
            capFpsLast = 0; lutCompareOff = false;
            if (PHost != null) PHost.SetPlayerSource(2);   // 2.64.1: Video Processor's look-ahead
            PublishCaptureAudio();                          // 2.69.0: before the card starts (the filter reads it then)
            EnsureVideo();
            Hide();
            string dev = capDevice;
            video.BeginInvoke((MethodInvoker)delegate
            {
                UnpluggedSettings.Push();
                int rc = Engine.StartDevice(dev);
                if (rc != 0)
                {
                    capturing = false; PublishView();   // 2.118.1
                    player = null;
                    scr = Screen2.VP; tab = TabVP; navFocus = true;
                    message = "Video Processor could not start the capture card \"" + dev + "\" (0x" + rc.ToString("X8") + ").";
                    ShowOverVideo();   // 2.70.0: the library first, then the picture goes (no desktop between)
                    return;
                }
                player = Process.GetCurrentProcess();   // the picture is up
                playTimer.Interval = 1000;
                playTimer.Start();
                CapCard("Video Processor", dev, 5000);
            });
        }

        // 2.64.1: Video Processor's messages: a card in the library's style, bottom centre.
        string capTitle = "", capLine = "";
        DateTime capUntil = DateTime.MinValue;
        void CapCard(string title, string line, int ms)
        {
            capTitle = title; capLine = line;
            capInfo = false;
            capUntil = DateTime.Now.AddMilliseconds(ms);
            Kick();
        }

        // ---- 2.70.0: Waiting for signal, and the Info card ----------------------------------
        DateTime capNoSigSince = DateTime.MinValue;   // 2.82.0
        bool capWaiting;          // no signal: the waiting card stays up until the picture comes
        bool capInfo;             // the card on screen is Info
        int capWaitTick;
        int sLocked, sW, sH, sNum, sDen, sCs, sDr, sDepth, sChroma, sIl;
        int sRgbProbe = -1;   // 2.121.0: the card's HDMI capture formats (engine "dl.rgbProbe")
        int sDvt = -1; long sDvFrames, sDvRejected; double sDvMs;   // 2.122.0: the Dolby Vision tunnel

        string capLogLast = "";
        long sArrived = -1, capArrivedLast = -1;   // 2.199.1
        DateTime capArrivedAt = DateTime.MinValue, capRecoverAt = DateTime.MinValue;
        int capRecover, capLockedLast = -1;
        bool capPicLogged;
        internal static readonly string CapLogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "MediaPlayer", "capture.log");
        internal static void CapLog(string line)
        {
            try
            {
                FileInfo fi = new FileInfo(CapLogPath);
                if (fi.Exists && fi.Length > 500000) File.Delete(CapLogPath);
                File.AppendAllText(CapLogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + line + "\r\n");
            }
            catch (Exception) { }
        }
        void LogSignal()
        {
            string t = sLocked < 0 ? "no signal block from the engine"
                : string.Format(CultureInfo.InvariantCulture, "signal {0}, {1}x{2} {3}, colour space {4}, range {5}, depth {6}, chroma {7}, interlaced {8}, Dolby Vision tunnel {9}",
                    sLocked == 0 ? "NONE (not locked)" : "locked", sW, sH, sDen > 0 ? ((double)sNum / sDen).ToString("0.000", CultureInfo.InvariantCulture) + " Hz" : "rate ?",
                    sCs, sDr, sDepth, sChroma, sIl, sDvt);
            if (t == capLogLast) return;
            capLogLast = t;
            CapLog(t);
        }

        // the capture's sound, to capture.log whenever it changes: how many of the card's 8 channels carry sound, and how many
        // this PC plays. The most seen: quiet channels come and go, so it only counts up until the signal or the device changes.
        string capSoundLast = "";
        int capSoundIn = 0, capSoundKey = -1;
        void LogCapSound()
        {
            int st = 0, act = 0, dev = 0, n = 0;
            try { if (capAudioView != null) { st = capAudioView.ReadInt32(20); act = capAudioView.ReadInt32(24); dev = capAudioView.ReadInt32(28); n = capAudioView.ReadInt32(32); } }
            catch (Exception) { return; }
            if (dev == 0) return;
            int key = dev * 100 + n;
            if (key != capSoundKey) { capSoundKey = key; capSoundIn = 0; }
            if (st == 1 && act > capSoundIn) capSoundIn = act;
            string t = "sound: " + (st == 4 ? "Dolby / DTS bitstream passed to the receiver" + CapPassNote : st == 2 ? "Dolby / DTS bitstream on the card (muted)" : st == 3 ? "none on the card" : st == 1 ? "PCM, " + capSoundIn.ToString(CultureInfo.InvariantCulture) + " channels with sound on the card" : "waiting")
                + (st == 4 ? "; sent from here as bitstream (" + n.ToString(CultureInfo.InvariantCulture) + " channels)" : "; played here as " + (n == 8 ? "7.1" : n == 6 ? "5.1" : n == 2 ? "stereo (centre and surrounds mixed in)" : n.ToString(CultureInfo.InvariantCulture) + " channels") + (dev == 1 ? ", exclusive" : ", shared"));
            if (t == capSoundLast) return;
            capSoundLast = t;
            CapLog(t);
        }

        void CapWatch()
        {
            if (!capturing) { capRecover = 0; capLockedLast = -1; return; }
            DateTime now = DateTime.Now;
            if (capArrivedAt == DateTime.MinValue || capLockedLast != sLocked) { capArrivedAt = now; capLockedLast = sLocked; }
            if (sArrived != capArrivedLast)
            {
                bool first = capArrivedLast <= 0 && sArrived > 0;
                capArrivedLast = sArrived; capArrivedAt = now;
                if (sArrived > 0 && !capPicLogged) { capPicLogged = true; CapLog("picture: frames arriving" + (capRecover > 0 ? " (after recovery step " + capRecover.ToString(CultureInfo.InvariantCulture) + ")" : "")); }
                if (sArrived > 0) capRecover = 0;
                if (!first) return;
                return;
            }
            if (sLocked != 1) { capPicLogged = false; return; }
            if ((now - capArrivedAt).TotalSeconds < 12 || (now - capStarted).TotalSeconds < 12 || (now - capRecoverAt).TotalSeconds < 15) return;
            capPicLogged = false;
            capRecoverAt = now; capArrivedAt = now;
            capRecover++;
            string dev = capDevice;
            if (capRecover == 1)
            {
                CapLog("signal but no picture for 12 s: restarting the capture input");
                video.BeginInvoke((MethodInvoker)delegate { try { if (!capturing) return; Engine.StartDevice(""); Thread.Sleep(400); if (capturing) Engine.StartDevice(dev); } catch (Exception ex) { CapLog("restart failed: " + ex.Message); } });
            }
            else if (capRecover == 2)
            {
                CapLog("still no picture");
            }
            else if (capRecover == 3) CapLog("still no picture after both steps: stopped trying");
        }

        void ReadSignal(string j)
        {
            Match g = Regex.Match(j, "\"signal\"\\s*:\\s*\\{([^}]*)\\}");
            if (!g.Success) { sLocked = -1; return; }
            string b = g.Groups[1].Value;
            sLocked = JInt(b, "locked"); sW = JInt(b, "w"); sH = JInt(b, "h"); sNum = JInt(b, "fpsNum"); sDen = JInt(b, "fpsDen");
            sCs = JInt(b, "cs"); sDr = JInt(b, "dr"); sDepth = JInt(b, "depth"); sChroma = JInt(b, "chroma"); sIl = JInt(b, "il");
            // 2.71.0: the signal monitor leaves size and rate at 0; the capture filter has them.
            Match d = Regex.Match(j, "\"dl\"\\s*:\\s*\\{([^}]*)\\}");
            if (d.Success)
            {
                string c = d.Groups[1].Value;
                if (sW <= 0 || sH <= 0) { sW = JInt(c, "w"); sH = JInt(c, "h"); }
                if (sNum <= 0 || sDen <= 0) { sNum = JInt(c, "fpsNum"); sDen = JInt(c, "fpsDen"); }
                Match am = Regex.Match(c, "\"arrived\"\\s*:\\s*(\\d+)");   // 2.199.1: frames the card has delivered
                sArrived = am.Success ? long.Parse(am.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
                sRgbProbe = Regex.IsMatch(c, "\"rgbProbe\"") ? JInt(c, "rgbProbe") : -1;
                sDvt = Regex.IsMatch(c, "\"dvt\"") ? JInt(c, "dvt") : -1;
                Match dm = Regex.Match(c, "\"dvf\"\\s*:\\s*(\\d+)");
                sDvFrames = dm.Success ? long.Parse(dm.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                dm = Regex.Match(c, "\"dvr\"\\s*:\\s*(\\d+)");
                sDvRejected = dm.Success ? long.Parse(dm.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                dm = Regex.Match(c, "\"dvms\"\\s*:\\s*([0-9.]+)");
                double dms;
                sDvMs = dm.Success && double.TryParse(dm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out dms) ? dms : 0;
            }
            DvSignal.Mode = sDvt;
        }

        static string RgbProbeText(int v)
        {
            if ((v & (1 << 16)) == 0) return "not asked yet";
            string[] n = { "RGB10", "ARGB8", "BGRA8", "RGB12", "YUV10" };
            System.Text.StringBuilder t = new System.Text.StringBuilder();
            for (int pass = 0; pass < 1; ++pass)   // 2.122.0: the 4K23.976 answer only (the row was cut off)
            {
                t.Append("4K24: ");
                for (int i = 0; i < 5; ++i)
                    t.Append(i > 0 ? ", " : "").Append(n[i]).Append((v & (1 << (i + pass * 8))) != 0 ? " yes" : " no");
            }
            if ((v & (1 << 17)) != 0) t.Append("   (query failed)");
            return t.ToString();
        }

        static int JInt(string b, string key)
        {
            Match m = Regex.Match(b, "\"" + key + "\"\\s*:\\s*(-?\\d+)");
            int v;
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        void ShowInfo(int ms)
        {
            capInfo = true; capWaiting = false;
            capUntil = DateTime.Now.AddMilliseconds(ms);
            Kick();
        }

        string FpsText()
        {
            if (sNum <= 0 || sDen <= 0) return "";
            double f = (double)sNum / sDen;
            string t = Math.Abs(f - Math.Round(f)) < 0.005 ? Math.Round(f).ToString(CultureInfo.InvariantCulture) : f.ToString(f < 30 ? "0.000" : "0.00", CultureInfo.InvariantCulture);
            return t + (sIl != 0 ? "i" : "p");
        }

        string[][] InfoRows()
        {
            List<string[]> r = new List<string[]>();
            string pic = SizeRate(sW, sH, sNum, sDen, sIl);
            if (pic.Length > 0 && Ini("LastSignalFormat", "") != pic) SetIni("LastSignalFormat", pic);   // 2.71.0: for the Video Processor page
            if (sDepth > 0) pic += ", " + sDepth.ToString(CultureInfo.InvariantCulture) + "-bit";
            if (sChroma == 0) pic += " 4:2:2"; else if (sChroma == 1) pic += " RGB 4:4:4";
            r.Add(new[] { "Picture", pic });
            string dr = sDr == 1 ? "HDR10 (PQ)" : (sDr == 2 ? "HLG" : (sDr == 3 ? "Dolby Vision" : "SDR"));
            string cs = sCs == 2 ? "BT.2020" : (sCs == 1 ? "BT.709" : (sCs == 0 && sDr == 0 ? "BT.601" : ""));
            // 2.122.1: TV-led Dolby Vision arrives labelled as an SDR RGB signal; while the tunnel
            // decodes it, the row says what it is.
            if (sDvt == 2) r.Add(new[] { "HDR", "Dolby Vision (TV-led, in the RGB signal)" });
            else
            r.Add(new[] { "HDR", dr + (cs.Length > 0 ? ", " + cs : "") + (sDr == 1 || sDr == 2 ? "   (measured every frame)" : "") });
            r.Add(new[] { "Sound", SoundText() });
            r.Add(new[] { "Projector", ProjectorText() });
            int la = host.LookAheadFrames();
            int ms = sNum > 0 && sDen > 0 ? (int)Math.Round(la * 1000.0 * sDen / sNum) : 0;
            string gt = GpuTemp.Text();
            if (gt.Length > 0) r.Add(new[] { "GPU", gt });   // 2.123.0
            r.Add(new[] { "Look-ahead", la <= 0 ? "Off" : (la >= 48 ? "48 frames" : la >= 24 ? "Ultra High Performance" : la >= 12 ? "High Performance" : la.ToString(CultureInfo.InvariantCulture) + " frames" + (ms > 0 ? " (" + ms.ToString(CultureInfo.InvariantCulture) + " ms)" : "")) });
            // 2.121.0 (test): which HDMI capture formats the card supports, unconverted, at
            // 4K23.976 and at the current signal -- whether a Dolby Vision RGB tunnel could
            // reach the player. Shown until the Dolby Vision question is settled.
            if (sDvt >= 0)
            {
                // 2.122.0: the Dolby Vision tunnel
                string t = sDvt == 2 ? "Dolby Vision (TV-led), decoding" : (sDvt == 3 ? "Dolby Vision, waiting for metadata (black)" : (sDvt == 1 ? "On, RGB signal, no Dolby Vision in it" : "On, waiting for an RGB signal"));
                if (sDvt >= 1 && sDvFrames > 0) t += "   " + sDvFrames.ToString(CultureInfo.InvariantCulture) + " frames, " + sDvRejected.ToString(CultureInfo.InvariantCulture) + " without metadata, " + sDvMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms each";
                r.Add(new[] { "DV tunnel", t });
            }
            else if (sRgbProbe >= 0) r.Add(new[] { "DV probe", RgbProbeText(sRgbProbe) });
            return r.ToArray();
        }

        string SoundText()
        {
            int st = 0, act = 0, dev = 0;
            try
            {
                if (capAudioView != null) { st = capAudioView.ReadInt32(20); act = capAudioView.ReadInt32(24); dev = capAudioView.ReadInt32(28); }
            }
            catch (Exception) { }
            if (st == 2) return "Dolby / DTS bitstream on the card: muted (it plays from the source to the receiver)";
            if (st == 3) return "No sound on the card";
            if (st != 1) return "Not playing here (the source's sound goes to the receiver)";
            string ch = act == 2 ? "2.0" : (act == 6 ? "5.1" : (act == 8 ? "7.1" : act.ToString(CultureInfo.InvariantCulture) + " ch"));
            return "PCM " + ch + " playing" + (dev == 1 ? " (exclusive)" : (dev == 2 ? " (shared)" : "")) + ", held back with the picture";
        }

        string ProjectorText()
        {
            int hz = 0;
            try
            {
                DEVMODE cur = NewMode();
                if (EnumDisplaySettingsW(FrmDevice(), ENUM_CURRENT_SETTINGS, ref cur)) hz = (int)cur.dmDisplayFrequency;
            }
            catch (Exception) { }
            string t = hz > 0 ? HzName(hz) + " Hz" : "";
            if (frmChanged) t += "   (matched to the source)";
            else if (!FrmOn()) t += "   (frame rate matching Off)";
            return t;
        }

        const float ScopeTop = 138, ScopeBottom = 942;
        void DrawInfoCard(Graphics g, float W)
        {
            string[][] rows = InfoRows();
            SmoothingMode sm0 = g.SmoothingMode; InterpolationMode im0 = g.InterpolationMode;
            g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            const float w = 640, pad = 34, kw = 150;
            Font fk = FontC(17, true), fv = FontC(18, false), fCap = FontC(12, true), fHelp = FontC(14, false);
            float vw = w - pad * 2 - kw;
            float[] rh = new float[rows.Length];
            float body = 0;
            for (int i = 0; i < rows.Length; i++) { rh[i] = Math.Max(28, g.MeasureString(rows[i][1], fv, (int)vw).Height + 8); body += rh[i]; }
            bool ks = false;
            float head = ks ? 176 : 90;
            float h = Math.Min(ScopeBottom - ScopeTop - 40, pad + head + 18 + body + 20 + 50);
            float x = W - w - 60, y = ScopeTop + 28;
            RectangleF r = new RectangleF(x, y, w, h);
            SoftShadow(g, r, 10, 3f, 16, 12, Color.Black);
            using (GraphicsPath pp = RoundRect(r, 26))
            {
                using (LinearGradientBrush pb = new LinearGradientBrush(r, Color.FromArgb(232, 28, 36, 54), Color.FromArgb(240, 10, 13, 20), 70f)) g.FillPath(pb, pp);
                using (Pen bp = new Pen(Color.FromArgb(80, 120, 170, 255), 1.5f)) g.DrawPath(bp, pp);
            }
            float cy = y + pad;
            using (StringFormat cf = new StringFormat { Alignment = StringAlignment.Center })
            {
                {
                    using (SolidBrush tb = new SolidBrush(Color.White)) g.DrawString(capTitle.Length > 0 ? capTitle : "Info", FontC(28, true), tb, new RectangleF(x, cy, w, 40), cf);
                    cy += 44;
                }
                SpacedCaps(g, (capDevice ?? "").ToUpperInvariant(), fCap, Color.FromArgb(143, 160, 189), x + w / 2, cy, true);
                cy += 26;
            }
            using (SolidBrush lb = new SolidBrush(Color.FromArgb(30, 255, 255, 255))) g.FillRectangle(lb, x + pad, cy, w - pad * 2, 1);
            cy += 14;
            using (SolidBrush kb = new SolidBrush(Color.FromArgb(143, 160, 189)))
            using (SolidBrush vb = new SolidBrush(Color.White))
                for (int i = 0; i < rows.Length && cy + rh[i] < y + h - 50; i++)
                {
                    g.DrawString(rows[i][0], fk, kb, x + pad, cy);
                    g.DrawString(rows[i][1], fv, vb, new RectangleF(x + pad + kw, cy, vw, rh[i]));
                    cy += rh[i];
                }
            DrawHelpKeys(g, x + pad, y + h - 42, fHelp);
            g.SmoothingMode = sm0; g.InterpolationMode = im0;
        }

        // Small capitals with letter spacing; centred on cx when centre is set
        void SpacedCaps(Graphics g, string t, Font f, Color c, float x, float y, bool centre)
        {
            float tw = 0;
            foreach (char ch in t) tw += (ch == ' ' ? 5 : g.MeasureString(ch.ToString(), f, 100, StringFormat.GenericTypographic).Width) + 3.5f;
            float px = centre ? x - tw / 2 : x;
            using (SolidBrush b = new SolidBrush(c))
                foreach (char ch in t) { g.DrawString(ch.ToString(), f, b, px, y); px += (ch == ' ' ? 5 : g.MeasureString(ch.ToString(), f, 100, StringFormat.GenericTypographic).Width) + 3.5f; }
        }

        // The key hints as small key caps: "F7 ClipGuard   I Info ..."
        void DrawHelpKeys(Graphics g, float x, float y, Font f)
        {
            string[] parts = Regex.Split(CapHelp(), "\\s{3,}");
            float px = x;
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(155, 164, 180)))
            using (SolidBrush kb = new SolidBrush(Color.FromArgb(34, 255, 255, 255)))
            using (SolidBrush kt = new SolidBrush(Color.White))
                foreach (string part in parts)
                {
                    string p = part.Trim();
                    if (p.Length == 0) continue;
                    if (p.StartsWith("Remote:", StringComparison.Ordinal)) continue;   // the logo says which
                    int sp = p.IndexOf("  ", StringComparison.Ordinal);
                    string key = sp > 0 ? p.Substring(0, sp).Trim() : p, label = sp > 0 ? p.Substring(sp).Trim() : "";
                    Font fb = FontC(f.Size - 1, true);
                    SizeF ks2 = g.MeasureString(key, fb);
                    using (GraphicsPath kp = RoundRect(new RectangleF(px, y, ks2.Width + 8, ks2.Height + 2), 5)) g.FillPath(kb, kp);
                    g.DrawString(key, fb, kt, px + 4, y + 1);
                    px += ks2.Width + 14;
                    if (label.Length > 0) { g.DrawString(label, f, tb, px, y + 1); px += g.MeasureString(label, f).Width + 16; }
                }
        }

        void DrawWaitCard(Graphics g, float W) { DrawSourceSplash(g, W, true); }

        void DrawSourceSplash(Graphics g, float W, bool waiting)
        {
            SmoothingMode sm0 = g.SmoothingMode; InterpolationMode im0 = g.InterpolationMode;
            g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            bool ks = false;
            float cx = W / 2, top = ScopeTop + 150;
            // a soft dark glow behind, for the picture under it
            RectangleF glow = new RectangleF(cx - 520, top - 90, 1040, 560);
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(glow);
                using (PathGradientBrush pg = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(170, 6, 9, 15), SurroundColors = new[] { Color.FromArgb(0, 6, 9, 15) } }) g.FillPath(pg, gp);
            }
            float cy = top;
            using (StringFormat cf = new StringFormat { Alignment = StringAlignment.Center })
            {
                {
                    using (SolidBrush tb = new SolidBrush(Color.White)) g.DrawString(capTitle, FontC(46, true), tb, new RectangleF(cx - 600, cy + 60, 1200, 70), cf);
                    cy += 150;
                }
                SpacedCaps(g, ((capLine ?? "").Length > 0 ? capLine : capDevice ?? "").ToUpperInvariant(), FontC(15, true), Color.FromArgb(160, 172, 196), cx, cy, true);
                cy += 40;
                if (waiting)
                {
                    float bw = 240;
                    using (SolidBrush tr = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillRectangle(tr, cx - bw / 2, cy, bw, 3);
                    float seg = 90, pos = ((capWaitTick % 12) / 12f) * (bw + seg) - seg;
                    float s0 = Math.Max(0, pos), s1 = Math.Min(bw, pos + seg);
                    if (s1 > s0)
                        using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(cx - bw / 2 + s0, cy, s1 - s0 + 1, 3), NavCyan, NavBlue, 0f)) g.FillRectangle(lb, cx - bw / 2 + s0, cy, s1 - s0, 3);
                    using (SolidBrush wb = new SolidBrush(Color.FromArgb(155, 164, 180))) g.DrawString("Waiting for picture\u2026", FontC(17, false), wb, new RectangleF(cx - 300, cy + 14, 600, 30), cf);
                }
                else
                {
                    SizeF hs = MeasureHelp(g, FontC(14, false));
                    DrawHelpKeys(g, cx - hs.Width / 2, cy, FontC(14, false));
                }
            }
            g.SmoothingMode = sm0; g.InterpolationMode = im0;
        }

        SizeF MeasureHelp(Graphics g, Font f)
        {
            float w = 0, hgt = 0;
            foreach (string part in Regex.Split(CapHelp(), "\\s{3,}"))
            {
                string p = part.Trim();
                if (p.Length == 0 || p.StartsWith("Remote:", StringComparison.Ordinal)) continue;
                int sp = p.IndexOf("  ", StringComparison.Ordinal);
                string key = sp > 0 ? p.Substring(0, sp).Trim() : p, label = sp > 0 ? p.Substring(sp).Trim() : "";
                SizeF k = g.MeasureString(key, FontC(f.Size - 1, true));
                w += k.Width + 14 + (label.Length > 0 ? g.MeasureString(label, f).Width + 16 : 0);
                hgt = Math.Max(hgt, k.Height);
            }
            return new SizeF(w, hgt);
        }

        bool avrMenu;   // the receiver's own menu is open (its keys go there)

        const string CapPassNote = "";
        string CapHelp()
        {
            return "F7  ClipGuard      I  info      Back  library";
        }

        // The player's own notes ([RATE], [GAMUT], [FRINGE], [RECONNECT], [FOCUS]) are kept in player.log in the settings
        // folder (1 MB at most).
        static class PlayerLog
        {
            static readonly string LogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "MediaPlayer", "player.log");
            static readonly object logGate = new object();
            public static void Write(string line)
            {
                try
                {
                    lock (logGate)
                    {
                        FileInfo fi = new FileInfo(LogPath);
                        if (fi.Exists && fi.Length > 1000000) File.Delete(LogPath);
                        File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + line.Replace("\r", " ").Replace("\n", " | ") + "\r\n");
                    }
                }
                catch (Exception) { }
            }
        }


        void DrawCapCard(Graphics g, float W)
        {
            if (capWaiting) { DrawWaitCard(g, W); return; }
            if (capInfo) { DrawInfoCard(g, W); return; }
            DrawSourceSplash(g, W, false); return;   // 2.199.6
#pragma warning disable 162
            const float w = 900, h = 190;
            float x = (W - w) / 2, y = 1080 - h - 70;
            using (SolidBrush b = new SolidBrush(Card)) g.FillRectangle(b, x, y, w, h);
            using (SolidBrush yb = new SolidBrush(Yellow)) g.FillRectangle(yb, x, y, w, 5);
            Txt(g, capTitle, 34, true, Color.White, x + 40, y + 28);
            Txt(g, capLine, 26, false, Color.FromArgb(220, 222, 226), x + 40, y + 84);
            Txt(g, CapHelp(), 20, false, Grey, x + 40, y + 136);
        }

#pragma warning restore 162
        void CaptureTick()
        {
            if (unchecked(Environment.TickCount - capPubTick) > 1000) { capPubTick = Environment.TickCount; PublishCaptureAudio(); LogCapSound(); }   // 2.194.0: lip sync and RIFE changes follow
            int gen;
            long pos, dur;
            Engine.State(out gen, out pos, out dur);
            // A new graph (the source changed format) is given the picture settings again.
            if (gen >= 1 && gen != pushedGen) { pushedGen = gen; UnpluggedSettings.Push(); }
            int locked = -1;
            try
            {
                ReadSignal(Engine.Stats());
                LogSignal();   // 2.199.0
                CapWatch();    // 2.199.1
                if (sLocked >= 0) locked = sLocked == 0 ? 0 : 1;
            }
            catch (Exception) { }
            // 2.70.0: Waiting for signal stays up until the picture comes; then Info (and
            // again whenever the source changes format).
            // 2.82.0: no Info on its own (I or Home shows it); Waiting only after 3 s without a picture.
            if (locked == 0 && capNoSigSince == DateTime.MinValue) capNoSigSince = DateTime.Now;
            if (locked != 0) capNoSigSince = DateTime.MinValue;
            if (locked == 0 && (DateTime.Now - capStarted).TotalSeconds > 3 && (DateTime.Now - capNoSigSince).TotalSeconds > 3)
            {
                capWaiting = true; capInfo = false; capWaitTick++;
                capUntil = DateTime.Now.AddMilliseconds(2500);
                Kick();
            }
            else if (locked == 1)
            {
                if (capWaiting) { capWaiting = false; capUntil = DateTime.Now; Kick(); }
            }
            FrmCaptureTick();   // 2.65.0: frame rate matching
            PublishCaptureAudio();   // 2.69.0: follows look-ahead changes (F7)
        }

        bool CaptureKey(Keys k, bool ctrl)
        {
            if (ctrl && k == Keys.S) { StopCapture(); return true; }
            if (ctrl && k == Keys.M) { StopCapture(); return true; }               // 2.74.0: Media Player button
            if (ctrl && k == Keys.V) { if (capWaiting) Kick(); else ShowInfo(6000); return true; }   // already here
            if (ctrl) return false;
            switch (k)
            {
                case Keys.Escape: case Keys.F4: case Keys.Back: case Keys.BrowserBack: case Keys.MediaStop: StopCapture(); return true;   // 2.73.0: Esc is Back
                case Keys.I: if (capWaiting) Kick(); else if (capInfo) { capInfo = false; capUntil = DateTime.Now; Kick(); } else ShowInfo(6000); return true;   // 2.79.0: I again hides it   // 2.70.0: Info
            }
            return false;
        }

        bool capStopping;
        public void StopCapture()
        {
            if (!capturing || capStopping) return;   // 2.199.7: not again while the stop below lets the window run
            capStopping = true;
            playTimer.Stop();
            Thread stopT = new Thread(() =>
            {
                try { Engine.StartDevice(""); } catch (Exception) { }
                try { Engine.Cmd("{\"a\":\"stopgraph\"}"); } catch (Exception) { }
            }) { IsBackground = true, Name = "capture stop" };
            stopT.Start();
            DateTime stopBy = DateTime.Now.AddSeconds(8);
            while (stopT.IsAlive && DateTime.Now < stopBy) { Application.DoEvents(); stopT.Join(20); }
            if (stopT.IsAlive) PlayerProgram.LogCrash("capture stop: the engine had not stopped the capture after 8 s; going on", null);
            capStopping = false;
            capturing = false;
            PublishView();   // 2.118.1: back to the Media Player's lens scaling and chroma
            player = null;
            menuOpen = false;
            barUntil = msgUntil = capUntil = DateTime.MinValue;
            if (PHost != null) PHost.SetPlayerSource(0);
            FrmRestore();
            if (ovl != null) ovl.BlankHide();
            if (scr != Screen2.Busy && scr != Screen2.SignIn) { scr = Screen2.VP; tab = TabVP; navFocus = true; }
            ShowOverVideo();   // 2.70.0
        }

        // 2.70.0: back to the library with no desktop showing between: the library comes up
        // (painted) over the picture, and only then is the picture window hidden.
        void ShowOverVideo()
        {
            if (!Visible) Show();
            Activate();
            BringToFront();
            Invalidate();
            Refresh();
            if (video != null)
            {
                try { video.Host.Invalidate(); video.Host.Update(); video.Invalidate(); video.Update(); } catch (Exception) { }
                video.Hide();
            }
        }


        void DrawVP(Graphics g)
        {
            Txt(g, "Video Processor", 40, true, Color.White, 96, 170);
            Txt(g, "The capture card's picture, full screen, through ClipGuard and the Picture settings.", 26, false, Grey, 96, 240);
            Txt(g, "Card:  " + (vpCardName.Length > 0 ? vpCardName : CaptureDevice()), 28, false, Color.White, 96, 320);
            // 2.71.0: the input as it is now (read from the card without starting the capture).
            VpPoll(false);
            Txt(g, "Signal:  " + vpSigText, 24, false, vpSigOk ? Color.White : Grey, 96, 368);
            RectangleF r = new RectangleF(96, 450, 520, 80);
            FillCard(g, r);
            Txt(g, "Start   (Enter or F4)", 28, true, Color.White, 126, 472);
            if (!navFocus) Focus(g, r);
            Hit(r, delegate { StartCapture(); });
            Txt(g, "While it runs:  F7 ClipGuard menu,   I  info,   Media Player button (Ctrl+M) or F4  library.", 22, false, Grey, 96, 580);
        }


#if PLAYER
        DateTime volShownAt = DateTime.MinValue;





        // 2.83.0: the Home button is F6: ClipGuard's info banner at the top (films and Video Processor).
        void BannerKey()
        {
            try { if (player != null && PHost != null) PHost.ToggleClipGuardBanner(); } catch (Exception) { }
        }


        bool VolumeOn() { return false; }   // public edition: no volume card (the volume keys are Windows' own)
#endif

        // ---- 2.71.0: the card's input on the Video Processor page --------------------------
        [StructLayout(LayoutKind.Sequential)]
        struct VFSignalInfo { public int colorspace, dynamicRange, depth, chroma, locked; }
        [DllImport("decklink_monitor.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        static extern int vf_dl_open(string name);
        [DllImport("decklink_monitor.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int vf_dl_get_signal_info(ref VFSignalInfo s);
        [DllImport("decklink_monitor.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int vf_dl_get_input_format(out int w, out int h, out int num, out int den, out int il);
        [DllImport("decklink_monitor.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        static extern int vf_dl_card_info(StringBuilder name, int nameSz, StringBuilder state, int stateSz);

        string vpSigText = "...", vpCardName = "";
        bool vpSigOk, vpMonOpen, vpMonBroken;
        int vpBusy;   // 2.119.1 / 2.248.0: the card is read on a worker, never on the screen thread
        DateTime vpPolled = DateTime.MinValue;
        System.Windows.Forms.Timer vpTimer;

        void VpPoll(bool force)
        {
            if (vpTimer == null)
            {
                vpTimer = new System.Windows.Forms.Timer();
                vpTimer.Interval = 1000;
                vpTimer.Tick += delegate
                {
                    if (scr != Screen2.VP || capturing || !Visible) { vpTimer.Stop(); return; }
                    VpPoll(true);
                    Invalidate();
                };
            }
            if (!vpTimer.Enabled && !capturing) vpTimer.Start();
            if (!force && (DateTime.Now - vpPolled).TotalMilliseconds < 900) return;
            vpPolled = DateTime.Now;
            if (vpMonBroken || capturing) return;
            if (Interlocked.CompareExchange(ref vpBusy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { VpPollWork(); }
                finally
                {
                    Interlocked.Exchange(ref vpBusy, 0);
                    try { BeginInvoke((MethodInvoker)Invalidate); } catch (Exception) { }
                }
            });
        }

        void VpPollWork()
        {
            if (capturing) return;
            try
            {
                VFSignalInfo si = new VFSignalInfo();
                int rc = vpMonOpen ? vf_dl_get_signal_info(ref si) : -1;
                if (rc != 0)
                {
                    vpMonOpen = vf_dl_open(CaptureDevice()) == 0;
                    rc = vpMonOpen ? vf_dl_get_signal_info(ref si) : -1;
                }
                string mwState = "";
                try
                {
                    StringBuilder nb = new StringBuilder(160), sb = new StringBuilder(160);
                    int kind = vf_dl_card_info(nb, nb.Capacity, sb, sb.Capacity);
                    if (kind > 0 && nb.Length > 0) vpCardName = nb.ToString();
                    if (kind == 2) mwState = sb.ToString();
                }
                catch (EntryPointNotFoundException) { }
                if (rc != 0) { vpSigOk = false; vpSigText = "the card is not answering (is the card's driver installed?)"; return; }
                if (si.locked == 0)
                {
                    vpSigOk = false;
                    vpSigText = mwState.Length > 0 ? "none  (card: " + mwState + ")" : "none  (turn on or wake the source)";
                    return;
                }
                int w = 0, h = 0, num = 0, den = 0, il = 0;
                bool fmt = false;
                try { fmt = vf_dl_get_input_format(out w, out h, out num, out den, out il) == 0 && w > 0; } catch (EntryPointNotFoundException) { }
                string tail = "  \u00b7  " + HdrText(si.dynamicRange, si.colorspace) + "  \u00b7  " + si.depth.ToString(CultureInfo.InvariantCulture) + "-bit" + (si.chroma == 0 ? " 4:2:2" : (si.chroma == 1 ? " RGB 4:4:4" : ""));
                if (fmt) vpSigText = SizeRate(w, h, num, den, il) + tail;
                else
                {
                    string last = Ini("LastSignalFormat", "");
                    vpSigText = (last.Length > 0 ? last + " (last seen)" : "picture present") + tail;
                }
                vpSigOk = true;
            }
            catch (Exception) { vpMonBroken = true; vpSigOk = false; vpSigText = "not available"; }
        }

        static string SizeRate(int w, int h, int num, int den, int il)
        {
            string t = w > 0 ? w.ToString(CultureInfo.InvariantCulture) + " x " + h.ToString(CultureInfo.InvariantCulture) : "";
            if (num > 0 && den > 0)
            {
                double f = (double)num / den;
                string r = Math.Abs(f - Math.Round(f)) < 0.005 ? Math.Round(f).ToString(CultureInfo.InvariantCulture) : f.ToString(f < 30 ? "0.000" : "0.00", CultureInfo.InvariantCulture);
                t += (t.Length > 0 ? ", " : "") + r + (il != 0 ? "i" : "p");
            }
            return t;
        }

        static string HdrText(int dr, int cs)
        {
            string d = dr == 1 ? "HDR10 (PQ)" : (dr == 2 ? "HLG" : (dr == 3 ? "Dolby Vision" : "SDR"));
            string c = cs == 2 ? "BT.2020" : (cs == 1 ? "BT.709" : (cs == 0 && dr == 0 ? "BT.601" : ""));
            return d + (c.Length > 0 ? ", " + c : "");
        }

        // ---- 2.65.0: Picture: the player's own settings, in sections ----------------------
        int picIdx;            // the row in the open section, or the section in the list
        int picSec = -1;       // -1: the list of sections

        // The sections shown: Curve Settings only when the tone curve has settings (GT7 Adapt).
        static List<int> PicSections()
        {
            List<int> l = new List<int>();
            for (int i = 0; i < UnpluggedSettings.Sections.Length; i++)
            {
                if (i == SecTests) { l.Add(SecSound); l.Add(SecPlex); l.Add(SecRemote); l.Add(SecPlayer); l.Add(SecVpSet); }   // 2.183.0: the old Settings rows, before Tests & Info
                if ((i != 1 && !UnpluggedSettings.HasRows(i)) || UnpluggedSettings.SectionRows(i).Count > 0 || PicSetNames(i) != null) l.Add(i);   // 2.190.0: a section with nothing to show in Standard (Non-Linear Stretch) is hidden
                if (i == 4) { l.Add(SecCg); l.Add(SecCg2); }   // 2.174.0: ClipGuard's rows, after the picture sections
            }
            return l;
        }
        // 2.183.0: the old Settings tab's rows as sections of this page, and three of them at the end of two picture
        // sections. The rows stay the Settings list's own (SettingsRows / SettingsKey / SettingsHelp), found by name.
        const int SecSound = 110, SecPlex = 111, SecRemote = 112, SecPlayer = 113, SecVpSet = 114;
        static readonly int SecMotion = Array.IndexOf(UnpluggedSettings.Sections, "Motion & Frame Rate");
        static readonly int SecTests = Array.IndexOf(UnpluggedSettings.Sections, "Tests & Info");
        static readonly int SecGeneral = Array.IndexOf(UnpluggedSettings.Sections, "General");
        static string[] PicSetNames(int sec)
        {
            if (sec == SecSound) return new[] { "Audio delay", "Lip sync test", "Game audio delay", "Menu sounds" };
            if (sec == SecPlex) return new[] { "Plex server", "Sign out of Plex", "Next episode" };
            if (sec == SecRemote) return new[] { "Learn remote", "Clear learned buttons" };
            if (sec == SecPlayer) return new[] { "Start with Windows", "Windowed", "Theme", "About" };
            if (sec == SecVpSet) return new[] { "Capture sound", "Dolby Vision tunnel", "Low latency" };   // 1.14.0: + Capture sound
            if (sec >= 0 && sec == SecMotion) return new[] { "48 Hz for films", "Frame lock" };
            if (sec >= 0 && sec == SecTests) return new[] { "Test clips" };
            return null;
        }
        static bool PicIsSetSec(int sec) { return sec >= SecSound && sec <= SecVpSet; }
        // The Settings rows (their places in SettingsRows()) shown in this section, after its own rows.
        List<int> PicSetRows(int sec)
        {
            List<int> l = new List<int>();
            string[] names = PicSetNames(sec);
            if (names == null) return l;
            string[] rows = SettingsRows();
            foreach (string nm in names)
                for (int i = 0; i < rows.Length; i++)
                    if (rows[i].StartsWith(nm + "\t", StringComparison.Ordinal)) { l.Add(i); break; }
            return l;
        }
        // The section's own rows (none for a ClipGuard or Settings section).
        static List<int> PicOwnRows(int sec) { return sec >= SecCg ? new List<int>() : UnpluggedSettings.SectionRows(sec); }
        // The place in SettingsRows() of row idx of the section, or -1 when that row is one of the section's own.
        int PicSetIdx(int sec, int idx)
        {
            if (sec < 0 || PicSetNames(sec) == null) return -1;
            int own = PicOwnRows(sec).Count;
            if (idx < own) return -1;
            List<int> sr = PicSetRows(sec);
            return idx - own < sr.Count ? sr[idx - own] : -1;
        }
        // Opens the Settings page on the row with this name (after the lip sync test, a test clip).
        void PicGoRow(string name)
        {
            foreach (int sec in PicSections())
            {
                string[] names = PicSetNames(sec);
                if (names == null || Array.IndexOf(names, name) < 0) continue;
                List<int> sr = PicSetRows(sec);
                string[] rows = SettingsRows();
                for (int j = 0; j < sr.Count; j++)
                    if (rows[sr[j]].StartsWith(name + "\t", StringComparison.Ordinal)) { picSec = sec; picIdx = PicOwnRows(sec).Count + j; return; }
            }
            picSec = -1; picIdx = 0;
        }
        // 2.174.0: the ClipGuard tab's rows as two sections of Picture (the rows are the host's tab rows, by their place there)
        const int SecCg = 100, SecCg2 = 101;
        // 2.261.0: the row "Look-ahead (Video Processor)" is gone (nothing read its value since 2.194.0:
        // capture uses the Media Player look-ahead), so every row after it is one lower here, in ClipGuard.cs's TabRows and in CgHelp
        // public edition: the row "Look-ahead (Video Processor)" stays (ClipGuard.cs TabRows), so the public numbers
        static readonly int[] CgRowsA = { 0, 1, 2, 3, 16, 17 };                              // ClipGuard, Projector, the two look-aheads, Grid, Dither pattern
        static readonly int[] CgRowsB = { 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };      // Strength ... Dim fire
        int[] CgRows(int sec)
        {
            IPlayerHost h = PHost;
            int n = h != null ? h.TabRowCount() : 0;
            List<int> l = new List<int>();
            foreach (int i in (sec == SecCg ? CgRowsA : CgRowsB)) if (i < n) l.Add(i);
            return l.ToArray();
        }
        const string RemoteSecName = "Remote";   // public: no receiver rows in this section
        const string RemoteSecHelp = "Learning the remote's buttons.";
        static string PicSecName(int sec)
        {
            return sec == SecCg ? "ClipGuard" : sec == SecCg2 ? "Guard & Hot spot"
                : sec == SecSound ? "Sound" : sec == SecPlex ? "Plex" : sec == SecRemote ? RemoteSecName : sec == SecPlayer ? "Player" : sec == SecVpSet ? "Video Processor"
                : UnpluggedSettings.Sections[sec];
        }
        static string PicSecHelp(int sec)
        {
            return sec == SecCg ? "ClipGuard on or off, the projector model, the look-aheads, grid and dither."
                : sec == SecCg2 ? "The guard's strength and shape, and the hot spot rules."
                : sec == SecSound ? "The audio delay, the lip sync test, the capture card's sound and the menu sounds."
                : sec == SecPlex ? "The Plex server, signing out, and playing the next episode."
                : sec == SecRemote ? RemoteSecHelp
                : sec == SecPlayer ? "Starting with Windows, the colour theme, and about this player."
                : sec == SecVpSet ? "Video Processor's own switches."
                : UnpluggedSettings.SectionHelpOf(sec);
        }
        // 2.183.0: four headings: PICTURE (every picture section), SOUND, LIBRARY, SYSTEM
        static string PicGroup(int sec)
        {
            if (sec == SecSound) return "SOUND";
            if (sec == SecPlex) return "LIBRARY";
            if (sec == SecRemote || sec == SecPlayer || sec == SecVpSet || (sec >= 0 && (sec == SecTests || sec == SecGeneral))) return "SYSTEM";
            return "PICTURE";
        }

        bool PictureKey(Keys k)
        {
            if (picSec < 0)
            {
                List<int> secs = PicSections();
                int n = secs.Count;
                if (k == Keys.Up) { if (picIdx == 0) navFocus = true; else picIdx--; }
                else if (k == Keys.Down) picIdx = Math.Min(n - 1, picIdx + 1);
                else if (k == Keys.Enter || k == Keys.Right) { picSec = secs[Math.Max(0, Math.Min(n - 1, picIdx))]; picIdx = 0; }
                else return false;
                Invalidate();
                return true;
            }
            if (picSec == SecCg || picSec == SecCg2)   // 2.174.0: ClipGuard's rows
            {
                IPlayerHost h = PHost;
                int[] cr = CgRows(picSec);
                if (k == Keys.Up) { if (picIdx == 0) { picIdx = Math.Max(0, PicSections().IndexOf(picSec)); picSec = -1; } else picIdx--; }
                else if (k == Keys.Down) picIdx = Math.Min(Math.Max(0, cr.Length - 1), picIdx + 1);
                else if ((k == Keys.Left || k == Keys.Right || k == Keys.Enter) && h != null && picIdx < cr.Length) h.TabRowStep(cr[picIdx], k == Keys.Left ? -1 : 1);
                else return false;
                Invalidate();
                return true;
            }
            List<int> rows = PicOwnRows(picSec);
            List<int> setRows = PicSetRows(picSec);   // 2.183.0: the old Settings rows of this section, after its own
            if (k == Keys.Up) { if (picIdx == 0) { picIdx = Math.Max(0, PicSections().IndexOf(picSec)); picSec = -1; } else picIdx--; }
            else if (k == Keys.Down) picIdx = Math.Min(Math.Max(0, rows.Count + setRows.Count - 1), picIdx + 1);
            else if ((k == Keys.Left || k == Keys.Right || k == Keys.Enter) && picIdx >= rows.Count && picIdx - rows.Count < setRows.Count)
            {
                setIdx = setRows[picIdx - rows.Count];
                SettingsKey(k);
            }
            else if ((k == Keys.Left || k == Keys.Right || k == Keys.Enter) && picIdx < rows.Count)
            {
                PRowStep(UnpluggedSettings.PRows[rows[picIdx]].Key, k == Keys.Left ? -1 : 1, k, rows[picIdx]);
            }
            else return false;
            Invalidate();
            return true;
        }

        // 2.266.0: one Picture row's step, by its key (was inside PictureKey; the tablet app steps rows too). k: the key
        // pressed (Enter starts the rows that are an action); prow: its place in PRows, for the plain setting rows.
        void PRowStep(string key, int dir, Keys k, int prow)
        {
            {
                if (key == "!advbanner") { SetIni("AdvBanner", Ini("AdvBanner", "0") == "1" ? "0" : "1"); PublishView(); }   // 2.154.2
                else if (key == "!expert") { SetIni("MenuExpert", UnpluggedSettings.Expert() ? "0" : "1"); }   // 2.190.0
                else if (key == "!startin") SetIni("StartIn", Ini("StartIn", "Library") == "VideoProcessor" ? "Library" : "VideoProcessor");
                else if (key == "!frm") SetIni("MatchFrameRate", FrmOn() ? "0" : "1");
                else if (key == "!rife") { SetRifePct((RifePct() + (dir < 0 ? 100 : 5)) % 105); }   // 2.144.0 (2.150.0: 5% steps)
                else if (key == "!chroma") { if (k == Keys.Enter) ChromaTest.Open(this); }   // 2.151.0
                else if (key == "!laser") { SetIni("LaserOff", LaserMode() == 1 ? "0" : "1"); PublishView(); }   // 2.168.4: Media Player on / off   // 2.164.0
                else if (key == "!lasershort") { int[] st = LaserShortSteps; int i = Array.IndexOf(st, LaserShort()); if (i < 0) i = 2; i = (i + (dir < 0 ? st.Length - 1 : 1)) % st.Length; SetIni(LK("LaserShort"), st[i].ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.168.2 (2.168.8: per projector, up to 1.5 s)
                else if (key == "!laservp") { SetIni("LaserVp", LaserVp() ? "0" : "1"); PublishView(); }   // 1.9.0
                else if (key == "!laseroffvp") { SetIni(LK("LaserOffFramesVp"), Math.Max(-12, Math.Min(-1, LaserOffVp() + (dir < 0 ? -1 : 1))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 1.9.0
                else if ((key == "!dblecut" || key == "!dbledark") && DpOf(0)) { }   // 2.244.2: locked while DBLE+ is on (the saved setting stays)
                else if (key == "!dblecut") { SetIni("DbleCut", DbleCut() ? "0" : "1"); PublishView(); }   // 2.169.0
                else if (key == "!dblecutlead") { SetIni("DbleCutLead", Math.Max(0, Math.Min(22, DbleCutLead() + (dir < 0 ? -1 : 1))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.169.0 (2.170.0: up to 22)
                else if (key == "!dblecutback") { SetIni("DbleCutBack", Math.Max(0, Math.Min(72, DbleCutBack() + (dir < 0 ? -1 : 1))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.169.0
                else if (key == "!dbledark") { SetIni("DbleDark", DbleDark() ? "0" : "1"); PublishView(); }   // 2.171.0
                else if ((key == "!eblcut" || key == "!ebldark" || key == "!eblcustom") && DpOf(1)) { }   // 2.244.17: locked while EBL+ is on (the saved setting stays)
                else if (key == "!eblplus") { SetIni("DblePlusV", DpOf(1) ? "0" : "1"); PublishView(); }
                else if (key == "!ebllift") { SetIni("DpLiftV", ((DpLiftOf(1) + (dir < 0 ? 2 : 1)) % 3).ToString(CultureInfo.InvariantCulture)); PublishView(); }
                else if (key == "!ebldeep") DpDeepStep(1, dir);   // 2.258.0: one list for both, over 12x after the deep dimming color correction
                else if (key == "!ebldeepcal") { if (k == Keys.Enter) DeepCalBegin(1, 1); }
                else if (key == "!eblshiftcal") { if (k == Keys.Enter) DeepCalBegin(1, 2); }   // 2.259.0   // 2.258.0
                else if (key == "!eblstay") { SetIni("DpStayDarkV", Math.Max(0, Math.Min(3, DpDarkOf(1) + (dir < 0 ? -1 : 1))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.251.0
                else if (key == "!eblsmooth") { SetIni("DpSmoothV", Math.Max(0, Math.Min(2, DpSmoothOf(1) + (dir < 0 ? -1 : 1))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.252.0
                else if (key == "!eblignsubs") { SetIni("IgnoreSubsV", SubIgnOf(1) ? "0" : "1"); PublishView(); }   // 2.253.0
                else if (key == "!eblcut") { SetIni("EblCut", EblCut() ? "0" : "1"); PublishView(); }   // 2.201.0
                else if (key == "!eblcutlead") { SetIni("EblCutLead", Math.Max(0, Math.Min(22, EblCutLead() + (dir < 0 ? -1 : 1))).ToString(CultureInfo.InvariantCulture)); PublishView(); }
                else if (key == "!eblcutback") { SetIni("EblCutBack", Math.Max(0, Math.Min(72, EblCutBack() + (dir < 0 ? -1 : 1))).ToString(CultureInfo.InvariantCulture)); PublishView(); }
                else if (key == "!ebldark") { SetIni("EblDark", EblDark() ? "0" : "1"); PublishView(); }
                else if (key == "!ebldarkbelow") { SetIni("EblDarkBelow", Math.Max(5, Math.Min(250, EblDarkBelow() + (dir < 0 ? -5 : 5))).ToString(CultureInfo.InvariantCulture)); PublishView(); }
                else if (key == "!eblcustom") { SetIni("EblCustom", EblCustom() ? "0" : "1"); }
                else if (key.StartsWith("!eblv", StringComparison.Ordinal)) { int i = key[5] - '0'; if (i >= 0 && i < 6) SetIni(EblValKeys[i], Math.Max(0, Math.Min(EblValMax[i], EblVal(i) + (dir < 0 ? -EblValStep[i] : EblValStep[i]))).ToString(CultureInfo.InvariantCulture)); }
                else if (key == "!eblreset") { if (k == Keys.Enter) for (int i = 0; i < 6; i++) SetIni(EblValKeys[i], EblValHigh[i].ToString(CultureInfo.InvariantCulture)); }
                else if (key == "!irisdark") { SetIni("IrisDark", (((IrisDark() + (dir < 0 ? -1 : 1)) % 3 + 3) % 3).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.177.0
                else if (key == "!irisclose") { SetIni("IrisCloseBelow", Math.Max(2, Math.Min(60, IrisCloseBelow() + (dir < 0 ? -2 : 2))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.178.0
                else if (key == "!irisopen") { SetIni("IrisOpenAt", Math.Max(20, Math.Min(250, IrisOpenAt() + (dir < 0 ? -5 : 5))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.178.0
                else if (key == "!dplift") { SetIni("DpLift", ((DpLiftOf(0) + (dir < 0 ? 2 : 1)) % 3).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.244.2
                else if (key == "!dpdeep") DpDeepStep(0, dir);   // 2.244.15   // 2.258.0
                else if (key == "!deepcal") { if (k == Keys.Enter) DeepCalBegin(0, 1); }
                else if (key == "!shiftcal") { if (k == Keys.Enter) DeepCalBegin(0, 2); }   // 2.259.0   // 2.258.0
                else if (key == "!dpstay") { SetIni("DpStayDark", Math.Max(0, Math.Min(3, DpDarkOf(0) + (dir < 0 ? -1 : 1))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.251.0
                else if (key == "!dpsmooth") { SetIni("DpSmooth", Math.Max(0, Math.Min(2, DpSmoothOf(0) + (dir < 0 ? -1 : 1))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.252.0
                else if (key == "!dpignsubs") { SetIni("IgnoreSubs", SubIgnOf(0) ? "0" : "1"); PublishView(); }   // 2.253.0
                else if (key == "!dblplus") { SetIni("DblePlus", DpOf(0) ? "0" : "1"); PublishView(); }   // 2.240.0
                else if (key == "!dbledarkbelow") { SetIni("DbleDarkAvg", Math.Max(5, Math.Min(500, DbleDarkAvg() + (dir < 0 ? -5 : 5))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.242.0 (2.171.0: the DBLE level)
                else if (key == "!laserlead") { SetIni(LK("LaserOnFrames"), Math.Max(0, Math.Min(23, LaserOnFrames() + (dir < 0 ? -1 : 1))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.168.4: frames   // 2.164.0 (2.166.0: on early, ms)
                else if (key == "!lasermin") { SetIni(LK("LaserOffFramesMp"), Math.Max(-12, Math.Min(24, LaserOffSet() + (dir < 0 ? -1 : 1))).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.168.4
                else if (key == "!laserdev") { SetIni("LaserDevice", LaserDevice() == 1 ? "0" : "1"); laserState = ""; PublishView(); LaserSearchKey(true); }   // 2.168.7: and find it
                else if (key == "!pjip")   // 2.168.7   // 2.168.6   // 2.0.2: Right types the address, Left goes back to Auto
                {
                    if (k == Keys.Enter) LaserSearchKey(true);
                    else if (k == Keys.Right) PjIpBegin();
                    else if (k == Keys.Left && LaserManualIp().Length > 0) { SetIni(ManualKey, ""); laserState = ""; PublishView(); LaserSearchKey(true); }
                }
                else if (key == "!laserapp") LaserAppKey(dir);   // 2.232.0
                else if (key == "!laseradb") { if (k == Keys.Enter) LaserAdbKey(); else { SetIni("TitanTestMethod", ((TitanTestMethod() + (dir < 0 ? TitanLaser.MethodNames.Length - 1 : 1)) % TitanLaser.MethodNames.Length).ToString(CultureInfo.InvariantCulture)); laserState = ""; } }   // 2.163.0 (2.164.1: Left / Right: the method)
                else if (key == "!motion") { if (k == Keys.Enter) StartMotionTest(); else motionIdx = (motionIdx + MotionRates.Length + dir) % MotionRates.Length; }   // 2.156.0
                else if (key == "!rifemove") { SetIni("RifeWhenMoving", ((RifeMoveSetting() + (dir < 0 ? 3 : 1)) % 4).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.159.0 (2.159.1: Low = fewest)
                else if (key == "!rifeup") { SetIni("RifeUp", RifeUp() == 1 ? "0" : "1"); PublishView(); }   // 2.150.0   // 2.141.0
                else if (key == "!s3d") { SetIni("Stereo3D", ((S3d() + (dir < 0 ? 3 : 1)) % 4).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.139.0
                else if (key == "!ssr") { if (PHost != null) PHost.SetSsr(!PHost.Ssr()); }   // 2.85.0
                else if (key == "!gamma") { if (PHost != null) PHost.SetOutGamma((PHost.OutGamma() + (dir < 0 ? 2 : 1)) % 3); }   // 2.88.1
                else if (key == "!mlgen") { SetIni("MlGen", MlGen() == 1 ? "0" : "1"); PublishView(); }   // 2.256.0
                else if (key == "!gmcopy") { if (k == Keys.Enter) GameCopyKey(false); }   // 2.271.0 (2.269.0)
                else if (key == "!gmback") { if (k == Keys.Enter) GameCopyKey(true); }   // 2.271.0 (2.270.0)
                else if (key == "!depth") { if (PHost != null) PHost.SetDepthLevel(PHost.DepthLevel() + dir * 5); }   // 2.94.0
                else if (key == "!fel") { if (PHost != null) PHost.SetFel(!PHost.Fel()); }   // 2.87.0
                else if (key == "!calrun") { if (k == Keys.Enter) CalBegin(); }
#if PLAYER
                else if (key == "!clipbit") { SetIni("ClipBit", ((ClipBitMode() + 6 + dir) % 6).ToString(CultureInfo.InvariantCulture)); PublishView(); }   // 2.109.0
                else if (key == "!cbdetail") { SetIni("BitrateDetail", Math.Max(0, Math.Min(100, DetDetail() + dir * 5)).ToString(CultureInfo.InvariantCulture)); PublishView(); }
                else if (key == "!cbgrain") { SetIni("BitrateGrain", Math.Max(0, Math.Min(100, DetGrain() + dir * 5)).ToString(CultureInfo.InvariantCulture)); PublishView(); }
                else if (key == "!lens") { int i = Array.IndexOf(LensVals, scrProf.Lens); scrProf.Lens = LensVals[(Math.Max(0, i) + LensVals.Length + dir) % LensVals.Length]; SaveScreenProfile(); if (ovl != null) ovl.Invalidate(); }   // 2.105.0
                else if (key == "!scope") { scrProf.Screen = scrProf.Screen == 235 ? 240 : 235; SaveScreenProfile(); }
                else if (key == "!lensup")   // 2.110.0; 2.115.0: Lightweight / Standard / Neural 2x first
                {
                    int[] order = { 2, 0, 1 };
                    int at = Array.IndexOf(order, LensUp());
                    SetIni("LensUpscale", order[((at + dir) % 3 + 3) % 3].ToString(CultureInfo.InvariantCulture)); PublishView();
                }
                else if (key == "!ravu") { SetIni("Ravu", Ini("Ravu", "1") == "1" ? "0" : "1"); PublishView(); }   // 2.114.0
                else if (key == "!shape") { scrProf.Mode = (scrProf.Mode + 3 + dir) % 3; SaveScreenProfile(); }
                else if (key == "!geodef") { if (k == Keys.Enter) GeoEditStart(); }
                else if (key == "!geo") { scrProf.GeoOn = !scrProf.GeoOn; SaveScreenProfile(); }
                else if (key == "!cadef") { if (k == Keys.Enter) CaEditStart(); }   // 2.157.0
                else if (key == "!ca") { scrProf.CaOn = !scrProf.CaOn; SaveScreenProfile(); }
                else if (key == "!careset") { if (k == Keys.Enter) { scrProf.Ca = new int[60]; SaveScreenProfile(); message = "Colour fringe reset for " + ScreenProjector() + "."; } }
                else if (key == "!georeset") { if (k == Keys.Enter) { scrProf.Pt = new int[24]; SaveScreenProfile(); message = "Screen geometry reset for " + ScreenProjector() + "."; } }
#endif
                else if (key == "!lut") LutStep(dir);
                else if (key == "!lutgamut") { if (k == Keys.Enter) GamutView.Open(this, UnpluggedSettings.LutFile()); }   // 2.154.0
                else if (key == "!lutrebuild") { if (k == Keys.Enter) GamutRebuild(); }   // 2.154.0
                else if (key == "!caldir") { }
                else if (key == "!copy")
                {
                    if (k == Keys.Enter)
                        message = UnpluggedSettings.ImportFromUnplugged()
                            ? "Picture settings copied again from Unplugged."
                            : "Unplugged's settings were not found, so nothing was copied.";
                }
                else
                {
                    if (prow < 0) return;
                    UnpluggedSettings.PictureStep(prow, dir);
                    if (key == "hdr.outputGamut" && Ini("Bt2020Flag", "1") != "0")   // 2.108.0: the flag follows it at once
                    {
                        string dev = FrmDevice();
                        bool bt2020 = UnpluggedSettings.Output2020();
                        ThreadPool.QueueUserWorkItem(delegate { NvRange.SendColorimetry(dev, bt2020); });
                    }
                }
            }
        }

        // Back in a section goes to the list of sections.
        bool PictureBack()
        {
            if (scr != Screen2.Picture || picSec < 0 || navFocus) return false;
            picIdx = Math.Max(0, PicSections().IndexOf(picSec)); picSec = -1;
            Invalidate();
            return true;
        }

        string PlayerRowValue(string key)
        {
            if (key == "!advbanner") return Ini("AdvBanner", "0") == "1" ? "On" : "Off";   // 2.154.2
            if (key == "!expert") return UnpluggedSettings.Expert() ? "Expert" : "Standard";   // 2.190.0
            if (key == "!startin") return Ini("StartIn", "Library") == "VideoProcessor" ? "Video Processor" : "Library";
            if (key == "!frm") return FrmOn() ? "On" : "Off";
            if (key == "!lasergrey") return "Press Enter";   // 2.244.8
            if (key == "!chroma") return "Press Enter";   // 2.151.0
            if (key == "!laser") return LaserMode() == 1 ? "On (" + PjName + ")" : "Off";   // 2.168.4   // 2.164.0
            if (key == "!lasershort") return LaserShort() == 0 ? "Auto (long enough for on time)" : (LaserShort() / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s";   // 2.168.2
            if (key == "!laservp") return LaserVp() ? "On (" + PjName + ")" : "Off";   // 1.9.0
            if (key == "!laseroffvp") return LaserFramesText(LaserOffVp());   // 1.9.0
            if ((key == "!eblcut" || key == "!ebldark" || key == "!eblcustom") && DpOf(1)) return "Off (EBL+ is on)";   // 2.244.17
            if (key == "!eblplus") return !DpOf(1) ? "Off" : (LaserDevice() == 1 ? "On" : "On (needs Laser projector Valerion)");
            if (key == "!ebllift") return DpLifts[DpLiftOf(1)] + (DpOf(1) ? "" : " (needs EBL+ on)");
            if (key == "!ebldeep") return DpDeepOf(1) + "x" + (DpDeepOf(1) == 12 && !DeepHas(1) ? " (deeper: run the deep dimming color correction first)" : "") + (DpOf(1) ? "" : " (needs EBL+ on)");
            if (key == "!ebldeepcal") return DeepCalText(1, 1);
            if (key == "!eblshiftcal") return DeepCalText(1, 2);   // 2.259.0   // 2.258.0
            if (key == "!eblstay") return DpDarks[DpDarkOf(1)] + (DpOf(1) ? "" : " (needs EBL+ on)");   // 2.251.0
            if (key == "!eblsmooth") return DpSmooths[DpSmoothOf(1)] + (!DpOf(1) ? " (needs EBL+ on)" : DpSmoothOf(1) > 0 && DpLiftOf(1) == 0 ? " (no effect with Lift: Whole picture)" : "");   // 2.252.0
            if (key == "!eblignsubs") return !SubIgnOf(1) ? "Off" : (LaserDevice() == 1 ? "On" : "On (needs Laser projector Valerion)");   // 2.253.0
            if ((key == "!dblecut" || key == "!dbledark") && DpOf(0)) return "Off (DBLE+ is on)";   // 2.244.2
            if (key == "!dblecut") return !DbleCut() ? "Off" : (LaserDevice() == 0 ? "On" : "On (needs Laser projector TITAN)");   // 2.169.0
            if (key == "!dblecutlead") return FramesMs(DbleCutLead());   // 2.169.0
            if (key == "!dblecutback") return FramesMs(DbleCutBack());   // 2.169.0
            if (key == "!dbledark") return !DbleDark() ? "Off" : (LaserDevice() == 0 ? "On" : "On (needs Laser projector TITAN)");   // 2.171.0
            if (key == "!irisdark") return IrisDark() == 0 || LaserDevice() == 0 ? IrisDarkNames[IrisDark()] : IrisDarkNames[IrisDark()] + " (needs Laser projector TITAN)";   // 2.177.0
            if (key == "!irisclose") return "DBLE level " + IrisCloseBelow();   // 2.178.0
            if (key == "!irisopen") return "DBLE level " + IrisOpenAt() + (IrisOpenAt() < IrisCloseBelow() + 10 ? "  (used: " + (IrisCloseBelow() + 10) + ", 10 over the close line)" : "");   // 2.178.0
            if (key == "!eblinfoh") return "CP 10000 \u00B7 AP 32/0/254/0 \u00B7 SP 4";   // 2.202.1: one row per level (the single line ran off the panel)
            if (key == "!eblinfom") return "CP 2000 \u00B7 AP 64/0/254/0 \u00B7 SP 4";
            if (key == "!eblinfol") return "CP 2000 \u00B7 AP 32/0/254/0 \u00B7 SP 1";
            if (key == "!eblcut") return !EblCut() ? "Off" : (LaserDevice() == 1 ? "On" : "On (needs Laser projector Valerion)");
            if (key == "!eblcutlead") return FramesMs(EblCutLead());
            if (key == "!eblcutback") return FramesMs(EblCutBack());
            if (key == "!ebldark") return !EblDark() ? "Off" : (LaserDevice() == 1 ? "On" : "On (needs Laser projector Valerion)");
            if (key == "!ebldarkbelow") return "Level " + EblDarkBelow() + "  (" + Math.Round(EblDarkBelow() * 100 / 255.0).ToString(CultureInfo.InvariantCulture) + "%)";
            if (key == "!eblcustom") return !EblCustom() ? "Off" : (LaserDevice() == 1 ? "On (on top of EBL High)" : "On (needs Laser projector Valerion)");
            if (key.StartsWith("!eblv", StringComparison.Ordinal)) { int i = key[5] - '0'; if (i >= 0 && i < 6) return EblVal(i).ToString(CultureInfo.InvariantCulture) + "   (High: " + EblValHigh[i].ToString(CultureInfo.InvariantCulture) + ")"; }
            if (key == "!eblreset") return "Enter: back to High's values";
            if (key == "!dplift") return DpLifts[DpLiftOf(0)] + (DpOf(0) ? "" : " (needs DBLE+ on)");   // 2.244.2
            if (key == "!dpdeep") return DpDeepOf(0) + "x" + (DpDeepOf(0) == 5 ? " (as deep as stock)" : "") + (DpDeepOf(0) == 12 && !DeepHas(0) ? " (deeper: run the deep dimming color correction first)" : "") + (DpOf(0) ? "" : " (needs DBLE+ on)");
            if (key == "!deepcal") return DeepCalText(0, 1);
            if (key == "!shiftcal") return DeepCalText(0, 2);   // 2.259.0   // 2.258.0   // 2.244.15
            if (key == "!dpstay") return DpDarks[DpDarkOf(0)] + (DpOf(0) ? "" : " (needs DBLE+ on)");   // 2.251.0
            if (key == "!dpsmooth") return DpSmooths[DpSmoothOf(0)] + (!DpOf(0) ? " (needs DBLE+ on)" : DpSmoothOf(0) > 0 && DpLiftOf(0) == 0 ? " (no effect with Lift: Whole picture)" : "");   // 2.252.0
            if (key == "!dpignsubs") return !SubIgnOf(0) ? "Off" : (LaserDevice() == 0 ? "On" : "On (needs Laser projector TITAN)");   // 2.253.0
            if (key == "!dblplus") return !DpOf(0) ? "Off" : (LaserDevice() == 0 ? "On" : "On (needs Laser projector TITAN)");   // 2.244.0
            if (key == "!dbledarkbelow") return Avg10Text(DbleDarkAvg());   // 2.242.0
            if (key == "!laserlead") return LaserOnFrames() + (LaserOnFrames() == 1 ? " frame" : " frames") + "  (" + Math.Round(LaserOnFrames() * 1000 / 23.976).ToString(CultureInfo.InvariantCulture) + " ms at 24p)";   // 2.168.4: frames
            if (key == "!lasermin") return LaserFramesText(LaserOffSet());   // 2.168.4
            if (key == "!laserdev") return PjName + (TitanLaser.WrongPj.Length > 0 && pjSearch.Length == 0 ? "   (found a " + TitanLaser.WrongPj + " instead)" : "");   // 1.17.0
            if (key == "!pjip") { if (pjSearch.Length > 0) return "Looking for the " + PjName + "..."; if (LaserManualIp().Length > 0) return LaserManualIp() + "   (fixed; Right: change, Left: back to Auto)"; string f2 = Ini(FoundKey, ""); return f2.Length > 0 ? "Auto: " + f2 + "   (Enter: search again, Right: type it)" : "Auto   (Enter: search now, Right: type it)"; }   // 2.168.7   // 2.168.6
            if (key == "!laserapp") return LaserAppText();   // 2.232.0
            if (key == "!gmstate") return TitanLaser.GameStateText;   // 2.271.0
            if (key == "!gmcopy") return gameCopyMsg.Length > 0 && !gameCopyBack && (gameCopyRun || DateTime.Now < gameCopyShown) ? gameCopyMsg : TitanLaser.GameCopyText;
            if (key == "!gmback") return gameCopyMsg.Length > 0 && gameCopyBack && (gameCopyRun || DateTime.Now < gameCopyShown) ? gameCopyMsg : TitanLaser.GameBackText;
            if (key == "!gmfps") return TitanLaser.GameFpsText;
            if (key == "!laseradb") return laserState.Length > 0 ? laserState : LaserDevice() == 1 ? "Valerion: Audio Only off 2 s, then on   (Enter)" : TitanLaser.MethodNames[TitanTestMethod()] + "   (Enter: off 2 s, then on; Left / Right: method)";   // 2.163.0 (2.164.1)
            if (key == "!motion") return MotionRates[motionIdx] + " fps   (Enter plays)";   // 2.156.0
            if (key == "!rifemove") return RifeMoveNames[RifeMoveSetting()];   // 2.159.0
            if (key == "!rifeup") return RifeUp() == 1 ? "RAVU-Zoom-AR" : "Lanczos";   // 2.150.0
            if (key == "!rife") return RifePct() == 0 ? "Off" : RifePct().ToString(CultureInfo.InvariantCulture) + "%" + (RifePct() == 100 ? " (full)" : "");   // 2.144.0   // 2.141.0
            if (key == "!s3d") return new[] { "Auto (2D)", "Off", "Side-by-side (2D)", "Top-and-bottom (2D)" }[S3d()];   // 2.139.0
            if (key == "!ssr") return PHost != null && PHost.Ssr() ? "On" : "Off";   // 2.85.0
            if (key == "!gamma") return PHost == null ? "2.2" : new[] { "2.2", "2.4", "BT.1886" }[Math.Max(0, Math.Min(2, PHost.OutGamma()))];   // 2.88.1
            if (key == "!mlgen") return MlGen() == 1 ? "Gen 2" : "Gen 1";   // 2.256.0
            if (key == "!depth") return PHost == null ? "-" : (PHost.DepthLevel() == 0 ? "Off" : PHost.DepthLevel().ToString(CultureInfo.InvariantCulture));   // 2.94.0
            if (key == "!fel") return PHost != null && PHost.Fel() ? "On" : "Off";   // 2.87.0
            if (key == "!copy") return "Press Enter";
            if (key == "!calrun") return "Press Enter";
#if PLAYER
            if (key == "!clipbit") return ClipBitNames[ClipBitMode()];   // 2.109.0
            if (key == "!cbdetail") return DetDetail() == 0 ? "Off" : DetDetail().ToString(CultureInfo.InvariantCulture);
            if (key == "!cbgrain") return DetGrain() == 0 ? "Off" : DetGrain().ToString(CultureInfo.InvariantCulture);
            if (key == "!lens") return scrProf.Lens == 0 ? "Off" : (scrProf.Lens / 100.0).ToString("0.00", CultureInfo.InvariantCulture) + "\u00d7";   // 2.105.0
            if (key == "!scope") return (scrProf.Screen / 100.0).ToString("0.00", CultureInfo.InvariantCulture);
            if (key == "!lensup") { int lu = LensUp(); return lu == 1 ? "Neural 2\u00d7 first" : (lu == 2 ? "Lightweight" : "Standard"); }   // 2.110.0 / 2.115.0
            if (key == "!ravu") return Ini("Ravu", "1") == "1" ? "On" : "Off";   // 2.114.0
            if (key == "!shape") return new[] { "Auto", "Scope", "Not scope" }[scrProf.Mode];
            if (key == "!geodef") return "Press Enter";
            if (key == "!cadef") return "Press Enter";   // 2.157.0
            if (key == "!careset") return "Press Enter";
            if (key == "!ca") { bool anyCa = false; foreach (int v in scrProf.Ca) if (v != 0) anyCa = true; return (scrProf.CaOn ? "On" : "Off") + (anyCa ? "" : "  (not set)") + "  (" + ScreenProjector() + ")"; }
            if (key == "!geo") return (scrProf.GeoOn ? "On" : "Off") + "  (" + ScreenProjector() + ")";
            if (key == "!georeset") return "Press Enter";
#endif
            if (key == "!lut") return LutName(UnpluggedSettings.LutFile());
            if (key == "!lutgamut") return GamutRowText();   // 2.154.0
            if (key == "!lutrebuild") return "Press Enter";
            if (key == "!caldir") return CalDir;
            return "";
        }

        // 2.173.0: the sections stay down the left side; the rows of the section (the highlighted one while
        // the focus is in the list) are on the right. Keys as before: Enter / Right opens the section, Back
        // or Up from its first row returns to the list. 2.174.0: group headings in the list, ClipGuard's two
        // sections, labels in regular weight (semibold on the focused row), values right-aligned, the help in a panel.
        void DrawPicture(Graphics g)
        {
            const float rowH = 50, headH = 40;   // 2.191.0: headings bigger, underlined, with space above (was 26)
            const float listX = 96, listW = 360, paneX = 486, paneW = 1338;
            int vis = 12;
            List<int> secs = PicSections();
            bool inList = picSec < 0;
            int sec = inList ? secs[Math.Max(0, Math.Min(secs.Count - 1, picIdx))] : picSec;
            int heads = 0;
            for (int i = 0; i < secs.Count; i++) if (i == 0 || PicGroup(secs[i]) != PicGroup(secs[i - 1])) heads++;
            float pitch = Math.Min(rowH, (kHelpY - 20 - 124 - heads * headH - Math.Max(0, heads - 1) * 8) / Math.Max(1, secs.Count));
            float rh = pitch - 4;
            float ly = 124;
            for (int i = 0; i < secs.Count; i++)
            {
                if (i == 0 || PicGroup(secs[i]) != PicGroup(secs[i - 1]))
                {
                    // 2.191.0: the heading in the accent colour, larger, with a line under it across the list
                    float hy = ly + (i == 0 ? 0 : 8);
                    Txt(g, PicGroup(secs[i]), 16, true, Yellow, listX + 20, hy + 2);
                    using (Pen hp = new Pen(Color.FromArgb(150, Yellow), 2f)) g.DrawLine(hp, listX + 20, hy + 29, listX + listW - 8, hy + 29);
                    ly += headH + (i == 0 ? 0 : 8);
                }
                float y = ly;
                ly += pitch;
                RectangleF rr = new RectangleF(listX, y, listW, rh);
                bool cur = secs[i] == sec;
                if (cur)
                {
                    using (SolidBrush b = new SolidBrush(Dim)) using (GraphicsPath pth = RoundRect(rr, 9)) g.FillPath(b, pth);
                    using (SolidBrush b = new SolidBrush(Yellow)) g.FillRectangle(b, listX, y + Math.Min(7, rh / 4), 4, rh - 2 * Math.Min(7, rh / 4));
                }
                float sf = pitch >= 40 ? 19 : (pitch >= 33 ? 18 : 16.5f);   // 2.183.0: more sections: smaller when they are close together
                Txt(g, PicSecName(secs[i]), sf, cur, cur ? Color.White : Grey, listX + 20, y + (rh - sf * 1.32f) / 2);
                { int ii = i; Hit(rr, delegate { navFocus = false; picSec = -1; picIdx = ii; }); }
                if (!navFocus && inList && i == picIdx) Focus(g, rr);
            }
            bool cg = sec == SecCg || sec == SecCg2;
            IPlayerHost host2 = PHost;
            int[] cgRows = cg ? CgRows(sec) : new int[0];
            List<int> rows = cg ? new List<int>() : PicOwnRows(sec);
            // 2.183.0: the old Settings rows of this section, after its own
            List<int> setRows = cg ? new List<int>() : PicSetRows(sec);
            string[] setText = setRows.Count > 0 ? SettingsRows() : new string[0];
            int count = cg ? cgRows.Length : rows.Count + setRows.Count;
            Txt(g, PicSecName(sec), 28, true, Color.White, paneX + 4, 124);
            using (GraphicsPath hp = RoundRect(new RectangleF(96, kHelpY - 10, 1728, 106), 12)) using (SolidBrush hb = new SolidBrush(Card)) g.FillPath(hb, hp);
            RectangleF helpR = new RectangleF(122, kHelpY + 2, 1676, 90);
            if (count == 0)
            {
                TextBox(g, cg ? "ClipGuard's settings are not available." : PicIsSetSec(sec) ? "Nothing to set here in this build." : "The Unplugged tone curve has no settings of its own (GT7 Adapt has).", 20, false, Grey, helpR);
                return;
            }
            int at = inList ? 0 : Math.Min(picIdx, count - 1);
            int first = Math.Max(0, Math.Min(at - vis / 2, count - vis));
            Font vf = FontC(22, false);
            for (int r = 0; r < vis && first + r < count; r++)
            {
                int i = first + r;
                string label, val; bool rowOff = false;
                if (cg) { label = host2.TabRowName(cgRows[i]); val = host2.TabRowValue(cgRows[i]); }
                else if (i >= rows.Count)
                {
                    string[] sp = setText[setRows[i - rows.Count]].Split('\t');
                    label = sp[0]; val = sp.Length > 1 ? sp[1] : "";
                }
                else
                {
                    UnpluggedSettings.PRow p = UnpluggedSettings.PRows[rows[i]];
                    label = p.Label;
                    val = p.Key.StartsWith("!") ? PlayerRowValue(p.Key) : UnpluggedSettings.ValueOf(rows[i]);
                    rowOff = (p.Key == "!deepcal" || p.Key == "!ebldeepcal" || p.Key == "!shiftcal" || p.Key == "!eblshiftcal") && DeepCalWhy(p.Key == "!deepcal" || p.Key == "!shiftcal" ? 0 : 1) != null;   // 2.258.0: greyed out until it can run
                }
                float y = 180 + r * (rowH + 6);
                RectangleF rr = new RectangleF(paneX, y, paneW, rowH);
                FillCard(g, rr);
                bool focus = !inList && i == picIdx;
                Txt(g, label, 22, focus, rowOff ? Color.FromArgb(110, 112, 120) : Color.White, paneX + 26, y + 10);
                float vw = g.MeasureString(val, vf).Width;
                float vx = vw <= paneW - 640 ? paneX + paneW - 24 - vw : paneX + 580;   // right-aligned; a long value starts after the labels
                Txt(g, val, 22, false, rowOff ? Color.FromArgb(110, 112, 120) : focus ? Color.White : Grey, vx, y + 10);
                { int ii = i; int ss = sec; Hit(rr, delegate { navFocus = false; picSec = ss; picIdx = ii; }); }
                if (!navFocus && focus) Focus(g, rr);
            }
            if (count > vis) Txt(g, (first + 1) + " - " + Math.Min(count, first + vis) + " of " + count, 18, false, Grey, paneX + paneW - 150, 134);
            string help;
            if (inList) help = PicSecHelp(sec) + "   Enter opens the section; Back returns here. Changes are used when a film or Video Processor next starts.";
            else if (cg) help = (cgRows[at] < CgHelp.Length ? CgHelp[cgRows[at]] : "") + "   Left / Right changes it now; F7 shows the same settings while watching.";
            else if (at >= rows.Count) { setIdx = setRows[at - rows.Count]; help = SettingsHelp() + "   Back: sections."; }
            else help = UnpluggedSettings.PRows[rows[at]].Help + "   Left / Right changes it; Back: sections.";
            TextBox(g, help, 20, false, Grey, helpR);
        }

        // ---- 2.65.0: frame rate matching -----------------------------------------------------
        // The graphics card's refresh rate follows the film or the capture source (resolution
        // unchanged), as a temporary change (CDS_FULLSCREEN): back to the desktop rate in the
        // library, and Windows' own setting is never written.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields;
            public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string dev, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string dev, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string dev, IntPtr dm, IntPtr hwnd, int flags, IntPtr param);
        const int ENUM_CURRENT_SETTINGS = -1, CDS_FULLSCREEN = 4, DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYFREQUENCY = 0x400000;

        bool frmChanged;       // the rate was changed by us (restore it in the library)
        int frmHz;             // the rate we set
        bool frmDone;          // a film: matched once
        DateTime frmResumeAt = DateTime.MaxValue;
        long frmResumePos = -1;
        bool frmPause;         // 2.244.7: pause was pressed last: a film held for the rate change stays paused after it
        double capFpsLast;

        bool FrmOn() { return Ini("MatchFrameRate", "1") != "0"; }
        // 2.139.0: 3D films: 0 Auto (found from the picture), 1 Off, 2 side-by-side, 3 top-and-bottom
        // 2.141.0 (test): RIFE 24p -> 48p in the renderer (needs Set up RIFE.bat on this PC)
        bool RifeOn() { return RifePct() > 0; }
        // 2.144.0: 0 off, 10-100 in tens = how far toward the halfway picture (100 = halfway).
        // Older settings: 2.143.0's RifeLevel 1-4 (25-100%, rounded to tens), the first on/off = 100.
        int RifePct()
        {
            int n;
            if (int.TryParse(Ini("RifePct", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return Math.Max(0, Math.Min(100, n / 5 * 5));   // 2.150.0: 5% steps
            if (int.TryParse(Ini("RifeLevel", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return new[] { 0, 30, 50, 80, 100 }[Math.Max(0, Math.Min(4, n))];
            return Ini("Rife48", "0") == "1" ? 100 : 0;
        }
        int RifeUp() { return Ini("RifeUp", "0") == "1" ? 1 : 0; }   // 2.150.0
        // 2.256.0: which tone models the ML grade asks in Auto: 0 = Gen 1 (as before), 1 = Gen 2
        // (Unplugged DTM's "shipping candidate" heads for gamma, highlight and shadow; the renderer's MlGen2.h). Kept as MlGen in clipguard.ini.
        int MlGen() { return Ini("MlGen", "0") == "1" ? 1 : 0; }
        // 2.159.0: RIFE when moving (Media Player). 2.159.1: Low makes the fewest frames: the setting
        // (RifeWhenMoving) 0 Off (every frame), 1 Low (20 pixels a frame), 2 Medium (10), 3 High (4);
        // Low when nothing is set. 2.159.0's RifeMove (1 = 4 pixels ... 3 = 20) is turned round once.
        int RifeMoveSetting()
        {
            int n;
            string v = Ini("RifeWhenMoving", "");
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return Math.Max(0, Math.Min(3, n));
            if (int.TryParse(Ini("RifeMove", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
            {
                n = Math.Max(0, Math.Min(3, n));
                n = n == 0 ? 0 : 4 - n;
                SetIni("RifeWhenMoving", n.ToString(CultureInfo.InvariantCulture));
                return n;
            }
            return 1;
        }
        int RifeMove() { int u = RifeMoveSetting(); return u == 0 ? 0 : 4 - u; }   // the renderer's: 1 = 4 pixels, 2 = 10, 3 = 20
        static readonly string[] RifeMoveNames = { "Off (every frame)", "Low (fewest frames)", "Medium", "High (most frames)" };
        void SetRifePct(int v) { SetIni("RifePct", Math.Max(0, Math.Min(100, v)).ToString(CultureInfo.InvariantCulture)); PublishView(); }
        // 2.144.0: the RIFE row on the Up bar only once "Set up RIFE" has been run on this PC.
        static bool RifeSetUp()
        {
            try { return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "rife", "path.txt")); }
            catch (Exception) { return false; }
        }
        int DetRows() { return RifeSetUp() ? 3 : 2; }
        // 2.142.0: with RIFE 48p the frames are shown 3 refreshes later than without it (62.6 ms at
        // 47.952 Hz), so the sound is held back that much more: a 23.976 film with Windows at
        // 47.952 Hz and RIFE 48p on (not the Video Processor).
        int rifeDelay;
        int RifeAudioMs()
        {
            if (!RifeOn() || capturing) return 0;
            double fps = 0;
            try { fps = EngineFps(false); } catch (Exception) { }
            if (Math.Abs(fps - 23.976) > 0.02) return 0;
            DEVMODE cur = NewMode();
            if (!EnumDisplaySettingsW(FrmDevice(), ENUM_CURRENT_SETTINGS, ref cur) || cur.dmDisplayFrequency != 47) return 0;
            return 63;
        }
        int S3d() { int v; return int.TryParse(Ini("Stereo3D", "0"), out v) && v >= 0 && v <= 3 ? v : 0; }
        string FrmDevice() { return UnpluggedScreen().DeviceName; }

        static DEVMODE NewMode() { DEVMODE d = new DEVMODE(); d.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)); return d; }

        // Windows' whole-number rates: 23 = 23.976, 59 = 59.94.
        // 2.129.0: with 48 Hz for films, 23.976 and 24 go to 47.952 / 48 Hz first.
        int[] FrmTargets(double fps)
        {
            bool f48 = Ini("Films48", "0") == "1";
            if (Math.Abs(fps - 23.976) < 0.02) return f48 ? new[] { 47, 48, 23, 24 } : new[] { 23, 24 };
            if (Math.Abs(fps - 24.0) < 0.02) return f48 ? new[] { 48, 47, 24, 23 } : new[] { 24, 23 };
            if (Math.Abs(fps - 25.0) < 0.05) return new[] { 50, 25 };
            if (Math.Abs(fps - 29.97) < 0.05) return new[] { 59, 60 };
            if (Math.Abs(fps - 30.0) < 0.05) return new[] { 60, 59 };
            if (Math.Abs(fps - 50.0) < 0.1) return new[] { 50 };
            if (Math.Abs(fps - 59.94) < 0.05) return new[] { 59, 60 };
            if (Math.Abs(fps - 60.0) < 0.05) return new[] { 60, 59 };
            // 2.140.0: 120 fps films at half rate: every second frame shown
            if (Math.Abs(fps - 119.88) < 0.05) return new[] { 59, 60 };
            if (Math.Abs(fps - 120.0) < 0.05) return new[] { 60, 59 };
            return new int[0];
        }

        bool FrmApply(double fps)
        {
            if (!FrmOn() || fps <= 1) return false;
            int[] want = FrmTargets(fps);
            string dev = FrmDevice();
            DEVMODE cur = NewMode();
            if (!EnumDisplaySettingsW(dev, ENUM_CURRENT_SETTINGS, ref cur)) { PlayerLog.Write("[RATE] " + FpsName(fps) + " fps: the display's mode can't be read"); return false; }
            string head = "[RATE] " + FpsName(fps) + " fps, display " + cur.dmPelsWidth + "x" + cur.dmPelsHeight + " " + cur.dmBitsPerPel + "-bit " + HzName(cur.dmDisplayFrequency) + " Hz";
            if (want.Length == 0) { PlayerLog.Write(head + ": no rate set for this frame rate, left as it is"); return false; }
            List<string> names = new List<string>();
            foreach (int hz in want) names.Add(HzName(hz));
            string wants = string.Join(" / ", names.ToArray());
            foreach (int hz in want)
            {
                if (hz == cur.dmDisplayFrequency) { PlayerLog.Write(head + ": wanted " + wants + " Hz, already " + HzName(hz) + " Hz"); return false; }   // already a good match
                for (int i = 0; ; i++)
                {
                    DEVMODE m = NewMode();
                    if (!EnumDisplaySettingsW(dev, i, ref m)) break;
                    if (m.dmPelsWidth != cur.dmPelsWidth || m.dmPelsHeight != cur.dmPelsHeight || m.dmDisplayFrequency != hz) continue;
                    if (m.dmBitsPerPel != cur.dmBitsPerPel) continue;
                    DEVMODE set = cur;
                    set.dmDisplayFrequency = hz;
                    set.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
                    int rc = ChangeDisplaySettingsExW(dev, ref set, IntPtr.Zero, CDS_FULLSCREEN, IntPtr.Zero);
                    if (rc == 0) { PlayerLog.Write(head + ": wanted " + wants + " Hz, set " + HzName(hz) + " Hz"); frmChanged = true; frmHz = hz; Bt2020Later(dev); return true; }
                    PlayerLog.Write(head + ": wanted " + wants + " Hz, Windows refused " + HzName(hz) + " Hz (code " + rc + "), left at " + HzName(cur.dmDisplayFrequency) + " Hz");
                    RateMiss(HzName(hz) + " Hz refused: stays at " + HzName(cur.dmDisplayFrequency) + " Hz");
                    return false;
                }
            }
            PlayerLog.Write(head + ": wanted " + wants + " Hz, no such mode at " + cur.dmPelsWidth + "x" + cur.dmPelsHeight + " " + cur.dmBitsPerPel + "-bit, left at " + HzName(cur.dmDisplayFrequency) + " Hz");
            RateMiss("No " + wants + " Hz mode: stays at " + HzName(cur.dmDisplayFrequency) + " Hz");
            return false;
        }

        static string FpsName(double fps) { return fps.ToString("0.###", CultureInfo.InvariantCulture); }

        void FrmRestore()
        {
            if (!frmChanged) return;
            frmChanged = false; frmHz = 0;
            string dev = FrmDevice();
            try { ChangeDisplaySettingsExW(dev, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero); } catch (Exception) { }
            Bt2020Later(dev);   // 2.106.2
        }

        // 2.106.2: a mode change can reset the colour data: the BT.2020 flag again once the link is back.
        void Bt2020Later(string dev)
        {
            if (Ini("Bt2020Flag", "1") == "0") return;
            bool bt2020 = UnpluggedSettings.Output2020();   // 2.108.0
            ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(2500); NvRange.SendColorimetry(dev, bt2020); });
        }

        // 2.106.1: the refresh-rate card near the bottom of the picture: "Changing to 23.976 Hz"
        // while the projector re-locks, then the rate on its own for a moment once the film plays.
        string rateHz = "";
        bool rateChanging;
        DateTime rateUntil = DateTime.MinValue;
        static string HzLabel(int hz)
        {
            switch (hz)
            {
                case 23: return "23.976";
                case 29: return "29.97";
                case 59: return "59.94";
                default: return hz.ToString(CultureInfo.InvariantCulture) + ".00";
            }
        }
        // 2.140.0: the film's rate has no mode on this display: said on the card for 6 s
        bool rateMiss;
        void RateMiss(string text)
        {
            rateHz = text;
            rateMiss = true;
            rateChanging = false;
            rateUntil = DateTime.Now.AddMilliseconds(6000);
            Kick();
        }
        void RateCard(bool changing)
        {
            rateHz = HzLabel(frmHz);
            rateMiss = false;
            rateChanging = changing;
            rateUntil = DateTime.Now.AddMilliseconds(changing ? 6000 : 2500);
            Kick();
        }
        void DrawRateCard(Graphics g, float W)
        {
            string lead = rateChanging ? "Changing to " : "";
            Font fl = FontC(30, true), fv = FontC(30, true), ft = FontC(18, true);
            SizeF zl = lead.Length > 0 ? g.MeasureString(lead, fl) : SizeF.Empty;
            string val = rateMiss ? rateHz : rateHz + " Hz";   // 2.140.0
            SizeF zv = g.MeasureString(val, fv);
            float w = zl.Width + zv.Width + 72, h = 96;
            float x = (W - w) / 2, y = BarOn() ? 1080 - 250 - h - 24 : 1080 - h - 70;
            using (SolidBrush b = new SolidBrush(Bg)) g.FillRectangle(b, x, y, w, h);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(70, 73, 80))) g.FillRectangle(b, x, y, w, 2);
            using (Pen p = new Pen(Color.White, 2)) g.DrawRectangle(p, x, y, w, h);
            using (SolidBrush b = new SolidBrush(Grey)) g.DrawString("FRAME RATE", ft, b, x + 36, y + 12);
            float tx = x + 36, ty = y + 40;
            if (lead.Length > 0) using (SolidBrush b = new SolidBrush(Color.White)) g.DrawString(lead, fl, b, tx, ty);
            using (SolidBrush b = new SolidBrush(Yellow)) g.DrawString(val, fv, b, tx + zl.Width, ty);
        }

        static string HzName(int hz) { return hz == 23 ? "23.976" : (hz == 59 ? "59.94" : (hz == 47 ? "47.952" : (hz == 119 ? "119.88" : hz.ToString(CultureInfo.InvariantCulture)))); }   // 2.140.0: and 47.952

        // The film's or the source's frame rate, as the engine has it (0 = not known yet).
        static double EngineFps(bool capture)
        {
            string j = Engine.Stats();
            if (capture)
            {
                Match sg = Regex.Match(j, "\"signal\"\\s*:\\s*\\{\\s*\"locked\"\\s*:\\s*1\\s*,\\s*\"w\"\\s*:\\s*\\d+\\s*,\\s*\"h\"\\s*:\\s*\\d+\\s*,\\s*\"fpsNum\"\\s*:\\s*(\\d+)\\s*,\\s*\"fpsDen\"\\s*:\\s*(\\d+)");
                if (sg.Success)
                {
                    double n = double.Parse(sg.Groups[1].Value, CultureInfo.InvariantCulture), d = double.Parse(sg.Groups[2].Value, CultureInfo.InvariantCulture);
                    if (n > 0 && d > 0) return n / d;
                }
            }
            Match md = Regex.Match(j, "\"media\"\\s*:\\s*\\{\\s*\"valid\"\\s*:\\s*1[^}]*\"fps\"\\s*:\\s*([0-9.]+)");
            return md.Success ? double.Parse(md.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        }

        void FrmFilmTick(string st)
        {
            if (frmResumeAt != DateTime.MaxValue)
            {
                if (DateTime.Now >= frmResumeAt)
                {
                    frmResumeAt = DateTime.MaxValue;
                    RateCard(false);   // 2.106.1
                    if (frmResumePos >= 0) Engine.Cmd("{\"a\":\"seek\",\"pos\":" + (frmResumePos * 10000L).ToString(CultureInfo.InvariantCulture) + "}");
                    if (!frmPause) Engine.Cmd("{\"a\":\"play\"}");
                }
                return;
            }
            if (frmDone || (st != "playing" && st != "paused")) return;
            double fps = 0;
            try { fps = EngineFps(false); } catch (Exception) { }
            if (fps <= 1) return;
            frmDone = true;
            long at = Math.Max(0, lastPos);
            if (FrmApply(fps))
            {
                Engine.Cmd("{\"a\":\"pause\"}");
                frmResumePos = at;
                frmResumeAt = DateTime.Now.AddSeconds(4);
                RateCard(true);   // 2.106.1
            }
        }

        // Video Processor: follow the source when its frame rate changes.
        void FrmCaptureTick()
        {
            double fps = 0;
            try { fps = EngineFps(true); } catch (Exception) { }
            if (fps <= 1 || Math.Abs(fps - capFpsLast) < 0.01) return;
            capFpsLast = fps;
            FrmApply(fps);   // 2.82.0: no Info on its own   // 2.70.0: Info shows the projector's new rate
        }

        // ---- 2.66.0: Calibrate a projector (any projector, by name) --------------------------
        // The meter (ClipGuardMeter.exe in the Player folder) does the run with the player's own
        // ArgyllCMS; the .ccss, the LUT and the report are in the Calibration folder.
        public static string CalDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "Calibration"); } }
        static string PlayerDir { get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); } }
        int calState;            // 0 none, 1 typing the projector's name, 2 choosing the correction
        string calName = "";
        // 2.88.1: the correction is any .ccss in the Calibration folder, or none ("" last).
        List<string> calCcss = new List<string>();
        int calCcssIdx;

        void CalLoadCcss()
        {
            calCcss = new List<string>();
            try
            {
                foreach (string f in Directory.GetFiles(CalDir, "*.ccss")) calCcss.Add(Path.GetFileName(f));
                calCcss.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception) { }
            calCcss.Add("");   // none
            // the one named after the projector first, else the first file
            string mine = SafeName(calName) + ".ccss";
            int i = calCcss.FindIndex(n => string.Equals(n, mine, StringComparison.OrdinalIgnoreCase));
            calCcssIdx = i >= 0 ? i : 0;
        }

        string CalCcssChoice() { return calCcssIdx < calCcss.Count && calCcss[calCcssIdx].Length > 0 ? Path.Combine(CalDir, calCcss[calCcssIdx]) : ""; }

        static string SafeName(string n)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in n.Trim()) b.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            return b.ToString();
        }

        static char KeyChar(Keys k)
        {
            Keys c = k & Keys.KeyCode;
            bool shift = (k & Keys.Shift) != 0;
            if (c >= Keys.A && c <= Keys.Z) { char ch = (char)('a' + (c - Keys.A)); return shift ? char.ToUpperInvariant(ch) : ch; }
            if (c >= Keys.D0 && c <= Keys.D9 && !shift) return (char)('0' + (c - Keys.D0));
            if (c >= Keys.NumPad0 && c <= Keys.NumPad9) return (char)('0' + (c - Keys.NumPad0));
            if (c == Keys.Space) return ' ';
            if (c == Keys.OemMinus || c == Keys.Subtract) return shift ? '_' : '-';
            if (c == Keys.OemPeriod || c == Keys.Decimal) return '.';
            if (c == Keys.Oemplus && !shift) return '=';
            if (c == Keys.D9 && shift) return '(';
            if (c == Keys.D0 && shift) return ')';
            return '\0';
        }

        bool calStarting;   // 2.244.19: the laser dimming is being switched off for the run
        // 2.258.0:
        // the Deep dimming color correction's own row. It runs with what the chosen LUT's calibration ran with: its correction file,
        // meter mode and patterns, kept in the LUT's .txt by ClipGuard Meter (ccss= / meter= / patterns=). Null: it can run; else why not.
        string DeepCalWhy(int dev) { string a, b; int c, d; return DeepCalWhy(dev, out a, out b, out c, out d); }
        string DeepCalWhy(int dev, out string name, out string ccss, out int meter, out int patterns)
        {
            name = ""; ccss = ""; meter = -1; patterns = -1;
            const string first = "Run a 3D LUT calibration first";
            if (LaserDevice() != dev) return "Needs Laser projector " + (dev == 1 ? "Valerion" : "TITAN");
            string f = UnpluggedSettings.LutFile();
            if (string.IsNullOrEmpty(f)) return first + " (no LUT chosen)";
            string cs = null; bool patSeen = false;
            try
            {
                string t = Path.ChangeExtension(f, ".txt");
                if (!File.Exists(t)) return first;
                foreach (string raw in File.ReadAllLines(t))
                {
                    string l = raw.Trim();
                    if (l.StartsWith("ccss=")) cs = l.Substring(5).Trim();
                    else if (l.StartsWith("meter=")) { if (!int.TryParse(l.Substring(6).Trim(), out meter)) meter = -1; }
                    else if (l.StartsWith("patterns=")) { patSeen = true; if (!int.TryParse(l.Substring(9).Trim(), out patterns)) patterns = -1; }
                }
            }
            catch (Exception) { return first; }
            if (!string.IsNullOrEmpty(cs) && meter >= 0 && patterns == -1 && !patSeen) patterns = 0;   // made with 1.20.0: no patterns line, it always used the 10% window
            if (string.IsNullOrEmpty(cs) || meter < 0 || meter > 1 || patterns < 0 || patterns > 1) return first + " (this LUT's settings were not kept)";
            name = Path.GetFileNameWithoutExtension(f);
            if (!string.Equals(cs, "none", StringComparison.OrdinalIgnoreCase))
            {
                ccss = Path.Combine(CalDir, Path.GetFileName(cs));
                if (!File.Exists(ccss)) return Path.GetFileName(cs) + " is not in the Calibration folder";
            }
            return null;
        }
        bool ShiftHas(int dev) { return ShiftFix.HasColor(Ini(dev == 1 ? "ColorFixValerion" : "ColorFixTitan", "")); }   // 2.259.0
        string DeepCalText(int dev, int mode)   // mode 1 Deep dimming color correction, 2 Color shift correction
        {
            string why = DeepCalWhy(dev);
            if (why != null) return why;
            return (mode == 2 ? ShiftHas(dev) : DeepHas(dev)) ? "Done (Enter runs it again)" : "Press Enter";
        }
        bool calDeepRun; string calDeepCcss = "", calDeepArgs = "", calDeepName = "", calDeepWhat = "";
        void DeepCalBegin(int dev, int mode)
        {
            if (calStarting) return;
            string name, ccss; int meter, patterns;
            string why = DeepCalWhy(dev, out name, out ccss, out meter, out patterns);
            if (why != null) { message = why + "."; Invalidate(); return; }
            try { Directory.CreateDirectory(CalDir); } catch (Exception) { }
            calDeepRun = true; calDeepCcss = ccss; calDeepName = name;
            calDeepWhat = mode == 2 ? "Color shift correction" : "Deep dimming color correction";
            calDeepArgs = " --deep " + (mode == 2 ? "2" : "1") + " --meter " + meter.ToString(CultureInfo.InvariantCulture) + " --patterns " + patterns.ToString(CultureInfo.InvariantCulture);
            CalLaunch();
        }

        void CalBegin()
        {
            if (calStarting) return;
            calDeepRun = false;
            try { Directory.CreateDirectory(CalDir); } catch (Exception) { }
            calState = 1;
            Invalidate();
        }

        bool CalDlgKey(Keys k)
        {
            Keys c = k & Keys.KeyCode;
            if (c == Keys.Escape || c == Keys.BrowserBack) { calState = 0; Invalidate(); return true; }
            if (calState == 1)
            {
                if (c == Keys.Back) { if (calName.Length > 0) calName = calName.Substring(0, calName.Length - 1); }
                else if (c == Keys.Enter)
                {
                    if (SafeName(calName).Length == 0) return true;
                    calState = 2;
                    CalLoadCcss();
                }
                else
                {
                    char ch = KeyChar(k);
                    if (ch != '\0' && calName.Length < 48) calName += ch;
                }
            }
            else if (calState == 2)
            {
                int n = Math.Max(1, calCcss.Count);
                if (c == Keys.Right || c == Keys.Down) calCcssIdx = (calCcssIdx + 1) % n;
                else if (c == Keys.Left || c == Keys.Up) calCcssIdx = (calCcssIdx + n - 1) % n;
                else if (c == Keys.Back) calState = 1;
                else if (c == Keys.Enter)
                {
                    string f = CalCcssChoice();
                    if (f.Length > 0 && !File.Exists(f)) { CalLoadCcss(); Invalidate(); return true; }   // gone meanwhile
                    CalLaunch();
                }
            }
            Invalidate();
            return true;
        }

        void CalLaunch()
        {
            string exe = Path.Combine(PlayerDir, "ClipGuardMeter.exe");
            calState = 0;
            if (!File.Exists(exe)) { message = "The calibration program (ClipGuardMeter.exe) is not in the Player folder."; Invalidate(); return; }
            if (!File.Exists(Path.Combine(PlayerDir, "spotread.exe"))) { message = "ArgyllCMS (spotread.exe) is not in the Player folder, so the calibration can't run."; Invalidate(); return; }
            string ccssArg = calDeepRun ? calDeepCcss : CalCcssChoice();   // 2.258.0: the deep dimming row: the chosen LUT's own
#if PLAYER
            // 2.244.19: DBLE+ / EBL+ and the projector's own DBLE / EBL off first, then the run (it says what was switched off, or why not)
            string scr = UnpluggedScreen().DeviceName, pj = LaserDevice() == 1 ? "EBL+ and EBL" : "DBLE+ and DBLE", on = LaserDevice() == 1 ? "Valerion" : "TITAN";
            calStarting = true;
            message = "Switching " + pj + " off on the " + on + " for the calibration..."; Invalidate();
            Thread ct = new Thread(delegate()
            {
                string why;
                try { why = CalDimOff(); } catch (Exception ex) { why = ex.Message; }
                try { BeginInvoke((MethodInvoker)delegate { calStarting = false; CalLaunch2(exe, ccssArg, scr, " --dimmed \"" + (why == null ? "1" : "0") + "\" --dimtext \"" + (why == null ? pj + " are off on the " + on : pj + " on the " + on + ": " + why).Replace("\"", "") + "\""); }); }
                catch (Exception) { calStarting = false; calWant = false; }
            });
            ct.IsBackground = true;
            ct.Start();
#else
            CalLaunch2(exe, ccssArg, UnpluggedScreen().DeviceName, "");
#endif
        }

        void CalLaunch2(string exe, string ccssArg, string screen, string dim)
        {
            bool deep = calDeepRun; calDeepRun = false;
            string runName = deep ? calDeepName : calName;
            string args = "--cal \"" + runName.Replace("\"", "") + "\" --ccss \"" + (ccssArg.Length > 0 ? ccssArg : "none")
                + "\" --out \"" + CalDir + "\" --argyll \"" + PlayerDir + "\" --screen \"" + screen + "\"" + dim + (deep ? calDeepArgs : "");
            Process p;
            try { p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = PlayerDir }); }
            catch (Exception ex)
            {
#if PLAYER
                calWant = false;
#endif
                message = "The calibration could not start: " + ex.Message; Invalidate(); return;
            }
            Hide();
            string calTxt = Path.Combine(CalDir, SafeName(calName) + ".txt"); DateTime calFrom = DateTime.Now;
            Thread t = new Thread(delegate()
            {
                try { p.WaitForExit(); } catch (Exception) { }
#if PLAYER
                if (!deep) CalSaveTemp(calTxt, calFrom);   // 2.244.20   // 2.258.0: the deep dimming run writes no LUT
                calWant = false;   // 2.244.19: the loop puts DBLE / EBL back, then DBLE+ / EBL+ takes the laser again
#endif
                BeginInvoke((MethodInvoker)delegate
                {
                    Show();
                    Activate();
                    message = deep ? calDeepWhat + " closed." : "Calibration closed. A new LUT is chosen here: Calibration LUT > LUT.";
                    Invalidate();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        // 2.0.2: the projector's address typed in the menu (pjDlg 1), and the steps to do on the projector (pjDlg 2)
        void PjIpBegin() { pjDlgIp = LaserManualIp(); pjDlgWhy = ""; pjDlg = 1; Invalidate(); }
        static bool PjIpOk(string s)
        {
            string[] q = s.Split('.');
            if (q.Length != 4) return false;
            foreach (string p in q) { int v; if (p.Length == 0 || p.Length > 3 || !int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out v) || v > 255) return false; }
            return true;
        }
        bool PjDlgKey(Keys k)
        {
            Keys c = k & Keys.KeyCode;
            if (c == Keys.Escape || c == Keys.BrowserBack) { pjDlg = 0; Invalidate(); return true; }
            if (pjDlg == 2)
            {
                if (c == Keys.Enter || c == Keys.Back) pjDlg = 0;
                else if (c == Keys.Right) PjIpBegin();
                Invalidate();
                return true;
            }
            if (c == Keys.Back) { if (pjDlgIp.Length > 0) pjDlgIp = pjDlgIp.Substring(0, pjDlgIp.Length - 1); pjDlgWhy = ""; }
            else if (c == Keys.Enter)
            {
                if (pjDlgIp.Length > 0 && !PjIpOk(pjDlgIp)) { pjDlgWhy = "That is not an address like 192.168.1.50."; Invalidate(); return true; }
                SetIni(ManualKey, pjDlgIp);   // empty: back to Auto
                laserState = ""; pjDlg = 0;
                PublishView();
                LaserSearchKey(true);
            }
            else
            {
                char ch = KeyChar(k);
                if ((char.IsDigit(ch) || ch == '.') && pjDlgIp.Length < 15) { pjDlgIp += ch; pjDlgWhy = ""; }
            }
            Invalidate();
            return true;
        }
        void DrawPjDlg(Graphics g)
        {
            bool val = LaserDevice() == 1;
            RectangleF r = new RectangleF(300, pjDlg == 1 ? 300 : 220, 1320, pjDlg == 1 ? 420 : 600);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(250, 30, 32, 38))) g.FillRectangle(b, r);
            using (SolidBrush y = new SolidBrush(Yellow)) g.FillRectangle(y, r.X, r.Y, r.Width, 5);
            if (pjDlg == 1)
            {
                Txt(g, "The " + PjName + "'s address", 30, true, Color.White, r.X + 40, r.Y + 30);
                Txt(g, "Type it (numbers and dots, like 192.168.1.50), Enter when done:", 24, false, Grey, r.X + 40, r.Y + 100);
                RectangleF box = new RectangleF(r.X + 40, r.Y + 150, r.Width - 80, 64);
                using (SolidBrush b = new SolidBrush(Card)) g.FillRectangle(b, box);
                Txt(g, pjDlgIp + "_", 30, true, Color.White, box.X + 20, box.Y + 12);
                if (pjDlgWhy.Length > 0) Txt(g, pjDlgWhy, 22, false, Yellow, r.X + 40, box.Bottom + 16);
                TextBox(g, "Backspace deletes.   Enter with nothing typed: back to Auto (the search).   Esc cancels.", 20, false, Grey, new RectangleF(r.X + 40, r.Bottom - 70, r.Width - 80, 60));
                return;
            }
            Txt(g, "The " + PjName + " was not found", 30, true, Color.White, r.X + 40, r.Y + 30);
            TextBox(g, pjDlgWhy, 20, false, Grey, new RectangleF(r.X + 40, r.Y + 84, r.Width - 80, 56));
            float yy = r.Y + 160;
            Txt(g, "On the projector:", 24, true, Color.White, r.X + 40, yy); yy += 46;
            string[] steps = val
                ? new[] { "1.  Settings > Device Preferences > About: press OK on Build 7 times.", "2.  Developer options: turn USB debugging on.", "3.  The projector and this PC must be on the same network.", "4.  The first time the player connects, the projector asks to allow this PC: allow it." }
                : new[] { "1.  Turn on ADB over network.", "2.  The projector and this PC must be on the same network.", "3.  The first time the player connects, the projector asks to allow this PC: allow it." };
            foreach (string s in steps) { Txt(g, s, 22, false, Color.White, r.X + 60, yy); yy += 40; }
            yy += 14;
            TextBox(g, "Then: Settings > Laser off on black > Projector address, Enter searches again. Laser projector must be set to the projector you have (now: " + PjName + ").", 20, false, Grey, new RectangleF(r.X + 40, yy, r.Width - 80, 60));
            TextBox(g, "Enter or Esc: close.   Right: type the projector's address instead of searching.", 20, false, Grey, new RectangleF(r.X + 40, r.Bottom - 60, r.Width - 80, 50));
        }

        void DrawCalDlg(Graphics g)
        {
            RectangleF r = new RectangleF(300, 300, 1320, 420);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(250, 30, 32, 38))) g.FillRectangle(b, r);
            using (SolidBrush y = new SolidBrush(Yellow)) g.FillRectangle(y, r.X, r.Y, r.Width, 5);
            Txt(g, "Calibrate a projector", 30, true, Color.White, r.X + 40, r.Y + 30);
            if (calState == 1)
            {
                Txt(g, "The projector's name (type it, Enter when done):", 24, false, Grey, r.X + 40, r.Y + 100);
                RectangleF box = new RectangleF(r.X + 40, r.Y + 150, r.Width - 80, 64);
                using (SolidBrush b = new SolidBrush(Card)) g.FillRectangle(b, box);
                Txt(g, calName + "_", 30, true, Color.White, box.X + 20, box.Y + 12);
                Txt(g, "Backspace deletes.   Esc cancels.", 20, false, Grey, r.X + 40, r.Bottom - 60);
            }
            else
            {
                Txt(g, "Projector:  " + calName, 26, true, Color.White, r.X + 40, r.Y + 95);
                int nFiles = calCcss.Count - 1;
                Txt(g, nFiles > 0 ? "Correction (Left / Right: " + nFiles.ToString(CultureInfo.InvariantCulture) + (nFiles == 1 ? " file" : " files") + " in the folder, or none):"
                    : "Correction: no .ccss files in the folder", 24, false, Grey, r.X + 40, r.Y + 150);
                string cur = calCcssIdx < calCcss.Count ? calCcss[calCcssIdx] : "";
                RectangleF o = new RectangleF(r.X + 40, r.Y + 195, r.Width - 80, 64);
                using (SolidBrush b = new SolidBrush(Card)) g.FillRectangle(b, o);
                Txt(g, "<", 28, true, Grey, o.X + 18, o.Y + 12);
                Txt(g, cur.Length > 0 ? cur : "None (the meter's standard reading)", 26, true, Color.White, o.X + 56, o.Y + 12);
                Txt(g, ">", 28, true, Grey, o.Right - 40, o.Y + 12);
                Focus(g, o);
                Txt(g, (calCcssIdx + 1).ToString(CultureInfo.InvariantCulture) + " of " + calCcss.Count.ToString(CultureInfo.InvariantCulture), 20, false, Grey, o.X, o.Bottom + 10);
                string note = cur.Length > 0
                    ? "Enter starts the calibration with " + cur + ". More: put .ccss files in " + CalDir + "."
                    : "No .ccss: accuracy depends on how well the meter matches this projector's light. Enter starts. (.ccss files go in " + CalDir + ".)";
                TextBox(g, note + "   Backspace: name.   Esc cancels.", 20, false, Grey, new RectangleF(r.X + 40, r.Bottom - 70, r.Width - 80, 60));
            }
        }

        // The LUTs to choose from: none, every .cube in the Calibration folder, and the Titan /
        // Valerion LUTs from ClipGuard Meter's auto-cal.
        List<string> LutChoices()
        {
            List<string> l = new List<string>();
            l.Add("");
            try { foreach (string f in Directory.GetFiles(CalDir, "*.cube")) l.Add(f); } catch (Exception) { }
            foreach (string dir in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "Unplugged", "filters"), appDir })
                foreach (string n in new[] { "titan.cube", "valerion.cube" })
                {
                    string f = Path.Combine(dir, n);
                    if (File.Exists(f) && !l.Exists(delegate(string x) { return string.Equals(Path.GetFileName(x), n, StringComparison.OrdinalIgnoreCase); })) l.Add(f);
                }
            return l;
        }

        static string LutName(string f)
        {
            if (string.IsNullOrEmpty(f)) return "None";
            string n = Path.GetFileNameWithoutExtension(f);
            return n == "titan" ? "Titan (ClipGuard auto-cal)" : n == "valerion" ? "Valerion (ClipGuard auto-cal)" : n;
        }

        void LutStep(int dir)
        {
            List<string> l = LutChoices();
            string cur = UnpluggedSettings.LutFile();
            int i = l.FindIndex(delegate(string x) { return string.Equals(x, cur, StringComparison.OrdinalIgnoreCase); });
            if (i < 0) i = 0;
            i = ((i + dir) % l.Count + l.Count) % l.Count;
            UnpluggedSettings.SetLut(l[i]);
            RememberLutChoice(l[i]);   // 2.254.1: kept for the next start
            PublishView();   // 2.154.0: the gamut mapping follows the LUT
        }

        // 2.154.0: the selected LUT's measured primaries, and the gamut-mapped LUT from the last run.
        string GamutRowText()
        {
            string f = UnpluggedSettings.LutFile();
            if (string.IsNullOrEmpty(f)) return "No LUT chosen";
            LutGamut.Prims p = LutGamut.Read(f);
            if (p == null) return "Not in this LUT's file";
            return "BT.2020 " + (LutGamut.Coverage(p, LutGamut.B2020) * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%  (Enter)";
        }
        void GamutRebuild()
        {
            string f = UnpluggedSettings.LutFile();
            if (string.IsNullOrEmpty(f)) { message = "Choose the LUT first (the LUT row)."; Invalidate(); return; }
            string msg, made = null;
            try { made = LutGamut.Rebuild(Path.Combine(PlayerDir, "cal"), f, out msg); }
            catch (Exception ex) { msg = "Not built: " + ex.Message; }
            PlayerLog.Write("[GAMUT] rebuild: " + msg);
            message = made != null ? msg + " Choose it in the LUT row." : msg;   // the settings page's message box (Say only shows over a film)
            Invalidate();
        }

        // F5 while watching: the LUT off and on, for comparing (2.66.0, in the player).
        bool lutCompareOff;
        public void ToggleCubeLut()
        {
            if (player == null) return;
            lutCompareOff = !lutCompareOff;
            if (lutCompareOff) Engine.Cmd("{\"a\":\"lut\",\"file\":\"\",\"mode\":0}");
            else UnpluggedSettings.PushLut();
            string f = UnpluggedSettings.LutFile();
            string t = lutCompareOff ? "LUT off (F5 turns it back on)" : (f.Length > 0 ? "LUT on: " + LutName(f) : "No LUT chosen");
            if (capturing) CapCard("LUT", t, 2500); else Say(t, 2500);
        }

        // ---- 2.64.1: the ClipGuard tab: the F7 settings (shared with F7, live) ----------------
        int cgIdx;
        bool CgTabKey(Keys k)
        {
            IPlayerHost h = PHost;
            int n = h != null ? h.TabRowCount() : 0;
            if (k == Keys.Up) { if (cgIdx == 0) navFocus = true; else cgIdx--; }
            else if (k == Keys.Down) cgIdx = Math.Min(Math.Max(0, n - 1), cgIdx + 1);
            else if ((k == Keys.Left || k == Keys.Right || k == Keys.Enter) && h != null && cgIdx < n) h.TabRowStep(cgIdx, k == Keys.Left ? -1 : 1);
            else return false;
            Invalidate();
            return true;
        }

        static readonly string[] CgHelp = {
            "ClipGuard on or off (F8 while watching).",
            "Universal (Reactive) works with any laser projector. Titan Noir Max DBLE High / Low (Predictive) predict the Titan's DBLE; set the projector's DBLE to the same mode.",
            "Frames the picture is held back for films. The player delays the sound to match.",
            "Frames the picture is held back for Video Processor. Off for games. Sound through the receiver: set that input's delay there to match; game sound through the capture card follows it by itself.",
            "How strongly highlights are protected.", "Normal or Anchor.", "Picture brightness where the fix begins.", "Picture brightness at and under which it is full.",
            "Where highlights start.", "0 = strongest channel, 1 = brightness.", "Holds off when this much of the highlights is bright text on black.",
            "Local cut on small, very bright spots (F10 while watching turns it off and on).", "No hot spots above this picture brightness.", "Patch or Pixel (only the light, feathered).",
            "Gentle dimming of small graded highlights.", "Yes: clearly orange or red lights (flames, candles) are dimmed too.", "The measuring grid.",
            "Static keeps the fine dither pattern still; Temporal moves it every frame." };

        void DrawCgTab(Graphics g)
        {
            IPlayerHost h = PHost;
            int n = h != null ? h.TabRowCount() : 0;
            const float rowH = 50;
            int vis = 13;   // 2.135.0: was 14 (kHelpY)
            int first = Math.Max(0, Math.Min(cgIdx - vis / 2, n - vis));
            for (int r = 0; r < vis && first + r < n; r++)
            {
                int i = first + r;
                float y = 128 + r * (rowH + 6);
                RectangleF rr = new RectangleF(96, y, 1728, rowH);
                FillCard(g, rr);
                Txt(g, h.TabRowName(i), 22, true, Color.White, 126, y + 11);
                Txt(g, h.TabRowValue(i), 22, false, i == cgIdx ? Color.White : Grey, 820, y + 11);
                { int ii = i; Hit(rr, delegate { navFocus = false; cgIdx = ii; }); }
                if (!navFocus && i == cgIdx) Focus(g, rr);
            }
            string help = cgIdx < CgHelp.Length ? CgHelp[cgIdx] : "";
            TextBox(g, help + "   Left / Right changes it now; F7 shows the same settings while watching.", 20, false, Grey, new RectangleF(96, kHelpY, 1728, 90));
        }

        // ---- 2.68.0: TV shows: a show's seasons and episodes ----------------------------------
        Movie showCur;
        List<Movie> seasons = new List<Movie>(), episodes = new List<Movie>();
        int seasonIdx, epIdx, epScroll;
        bool onSeasons, showLoading;
        bool endedNat;
        Movie nextEp;
        DateTime nextAt = DateTime.MaxValue;
        System.Windows.Forms.Timer nextTimer;

        void OpenShow(Movie s)
        {
            showCur = s;
            seasons = new List<Movie>(); episodes = new List<Movie>();
            seasonIdx = 0; epIdx = 0; epScroll = 0; onSeasons = false;
            showLoading = true;
            scr = Screen2.Show;
            List<Movie> ss = new List<Movie>();
            Bg2(delegate
            {
                object mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(s.Srv, "/library/metadata/" + s.Key + "/children"), s.Srv.Token, 15000)), "MediaContainer");
                foreach (object m in Plex.Arr(mc, "Metadata"))
                {
                    if (Plex.Str(m, "type") != "season") continue;
                    Movie se = Plex.ToMovie(m); se.Srv = s.Srv; se.Type = "season"; se.ShowTitle = s.Title; se.ShowKey = s.Key;
                    ss.Add(se);
                }
                ss.Sort(delegate(Movie a, Movie b) { return a.SeasonNum.CompareTo(b.SeasonNum); });
            }, delegate
            {
                if (showCur != s) return;
                seasons = ss;
                // The first season with something left to watch (specials last).
                seasonIdx = 0;
                for (int i = 0; i < ss.Count; i++)
                    if (ss[i].SeasonNum > 0 && ss[i].ViewedLeafCount < ss[i].LeafCount) { seasonIdx = i; break; }
                if (ss.Count > 0 && ss[seasonIdx].SeasonNum == 0)
                    for (int i = 0; i < ss.Count; i++) if (ss[i].SeasonNum > 0) { seasonIdx = i; break; }
                showLoading = false;
                LoadEpisodes();
            }, delegate(Exception ex) { showLoading = false; message = ex.Message; Invalidate(); });
        }

        void LoadEpisodes()
        {
            if (showCur == null || seasonIdx < 0 || seasonIdx >= seasons.Count) { Invalidate(); return; }
            Movie se = seasons[seasonIdx];
            Movie show = showCur;
            List<Movie> eps = new List<Movie>();
            bool keepPos = episodes.Count > 0 && episodes[0].SeasonKey == se.Key;
            Bg2(delegate
            {
                object mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(se.Srv, "/library/metadata/" + se.Key + "/children"), se.Srv.Token, 15000)), "MediaContainer");
                foreach (object m in Plex.Arr(mc, "Metadata"))
                {
                    Movie e = Plex.ToMovie(m); e.Srv = se.Srv; e.Type = "episode";
                    if (e.ShowTitle.Length == 0) e.ShowTitle = show.Title;
                    if (e.ShowKey.Length == 0) e.ShowKey = show.Key;
                    if (e.SeasonKey.Length == 0) e.SeasonKey = se.Key;
                    if (e.ShowThumb.Length == 0) e.ShowThumb = show.Thumb;
                    if (e.SeasonNum == 0) e.SeasonNum = se.SeasonNum;
                    eps.Add(e);
                }
                eps.Sort(delegate(Movie a, Movie b) { return a.EpNum.CompareTo(b.EpNum); });
            }, delegate
            {
                if (showCur != show || seasonIdx >= seasons.Count || seasons[seasonIdx] != se) return;
                episodes = eps;
                if (!keepPos)
                {
                    // Where you are: a started episode, else the first one not watched.
                    epIdx = 0;
                    int started = eps.FindIndex(delegate(Movie e) { return e.Offset > 0; });
                    int unseen = eps.FindIndex(delegate(Movie e) { return e.ViewCount == 0; });
                    if (started >= 0) epIdx = started; else if (unseen >= 0) epIdx = unseen;
                }
                epIdx = Math.Min(epIdx, Math.Max(0, eps.Count - 1));
                Invalidate();
            }, delegate(Exception ex) { message = ex.Message; Invalidate(); });
        }

        bool ShowKey(Keys k, bool back)
        {
            if (back)
            {
                if (showFrom == Screen2.Home) { showFrom = Screen2.Shows; scr = Screen2.Home; tab = 0; navFocus = false; return true; }   // 2.71.0
                scr = Screen2.Shows; tab = TabTV; navFocus = false; return true;
            }
            if (onSeasons)
            {
                if ((k == Keys.Left || k == Keys.Right) && seasons.Count > 0)
                {
                    int n = Math.Max(0, Math.Min(seasons.Count - 1, seasonIdx + (k == Keys.Right ? 1 : -1)));
                    if (n != seasonIdx) { seasonIdx = n; episodes = new List<Movie>(); epIdx = 0; epScroll = 0; LoadEpisodes(); }
                }
                else if (k == Keys.Down || k == Keys.Enter) { if (episodes.Count > 0) onSeasons = false; }
                else if (k == Keys.Up) { }
                else return false;
                return true;
            }
            if (k == Keys.Up) { if (epIdx == 0) onSeasons = true; else epIdx--; }
            else if (k == Keys.Down) epIdx = Math.Min(Math.Max(0, episodes.Count - 1), epIdx + 1);
            else if (k == Keys.PageDown) epIdx = Math.Min(Math.Max(0, episodes.Count - 1), epIdx + 8);
            else if (k == Keys.PageUp) epIdx = Math.Max(0, epIdx - 8);
            else if (k == Keys.Left || k == Keys.Right) { onSeasons = true; return ShowKey(k, false); }
            else if (k == Keys.Enter && epIdx < episodes.Count) OpenDetails(episodes[epIdx], Screen2.Show);
            else return false;
            return true;
        }

        void DrawShowPage(Graphics g)
        {
            Movie s = showCur;
            if (s == null) return;
            Image art = Img(s, s.Art, 1920, 1080);
            if (art != null) DrawFit(g, art, new RectangleF(0, 0, 1920, 1080), 215, Bg);   // 2.104.0
            Poster(g, s, 0, 96, 120, 300, 450, false);
            float x = 460;
            TextBox(g, s.Title, 48, true, Color.White, new RectangleF(x, 110, 1360, 70));
            if (showLoading) { Txt(g, "Loading...", 24, false, Grey, x, 200); return; }
            // seasons
            float sx = x;
            using (Font f = F(24, true))
                for (int i = 0; i < seasons.Count; i++)
                {
                    string name = seasons[i].SeasonNum == 0 ? "Specials" : "Season " + seasons[i].SeasonNum.ToString(CultureInfo.InvariantCulture);
                    SizeF sz = g.MeasureString(name, f);
                    if (sx + sz.Width > 1840) break;
                    bool cur = i == seasonIdx;
                    using (SolidBrush b = new SolidBrush(cur ? Color.White : Grey)) g.DrawString(name, f, b, sx, 196);
                    if (cur) using (SolidBrush y = new SolidBrush(Yellow)) g.FillRectangle(y, sx + 4, 234, sz.Width - 8, 4);
                    { int ii = i; Hit(new RectangleF(sx - 4, 194, sz.Width + 8, 40), delegate { onSeasons = true; for (int n = 0; n < 64 && seasonIdx != ii; n++) ShowKey(ii > seasonIdx ? Keys.Right : Keys.Left, false); }); }
                    if (cur && onSeasons) Focus(g, new RectangleF(sx - 4, 194, sz.Width + 8, 40));
                    sx += sz.Width + 36;
                }
            // episodes
            const float rowH = 66;
            int vis = 9;
            if (epIdx < epScroll) epScroll = epIdx;
            if (epIdx >= epScroll + vis) epScroll = epIdx - vis + 1;
            if (episodes.Count == 0) Txt(g, "Loading episodes...", 22, false, Grey, x, 270);
            for (int r = 0; r < vis && epScroll + r < episodes.Count; r++)
            {
                int i = epScroll + r;
                Movie e = episodes[i];
                float y = 262 + r * (rowH + 6);
                RectangleF rr = new RectangleF(x, y, 1360, rowH);
                FillCard(g, rr);
                Txt(g, e.EpNum.ToString(CultureInfo.InvariantCulture), 24, true, Grey, x + 24, y + 17);
                TextBox(g, e.Title, 24, true, Color.White, new RectangleF(x + 96, y + 17, 900, 36));
                string right = e.ViewCount > 0 && e.Offset == 0 ? "Watched" : (e.Offset > 0 && e.Duration > 0 ? DurText(e.Duration - e.Offset) + " left" : (e.Duration > 0 ? DurText(e.Duration) : ""));
                TxtR(g, right, 20, false, e.ViewCount > 0 && e.Offset == 0 ? Grey : Color.FromArgb(220, 222, 226), rr.Right - 24, y + 21);
                if (e.Offset > 0 && e.Duration > 0)
                {
                    using (SolidBrush b = new SolidBrush(Dim)) g.FillRectangle(b, x + 96, y + rowH - 8, 900, 4);
                    using (SolidBrush b = new SolidBrush(Yellow)) g.FillRectangle(b, x + 96, y + rowH - 8, 900 * Math.Min(1f, (float)e.Offset / e.Duration), 4);
                }
                { int ii = i; Hit(rr, delegate { onSeasons = false; epIdx = ii; }); }
                if (!onSeasons && i == epIdx) Focus(g, rr);
            }
            if (!onSeasons && epIdx < episodes.Count)
                TextBox(g, episodes[epIdx].Summary, 20, false, Color.FromArgb(200, 203, 209), new RectangleF(x, 262 + vis * (rowH + 6) + 8, 1360, 90));
            Txt(g, "Up / Down: episode    Left / Right: season    Enter: open    Backspace: back", 18, false, Grey, 96, 1036);
        }

        // The episode after this one: the next in its season, else the first of the next season.
        void NextUp(Movie m)
        {
            Movie found = null;
            Bg2(delegate
            {
                object mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(m.Srv, "/library/metadata/" + m.SeasonKey + "/children"), m.Srv.Token, 15000)), "MediaContainer");
                foreach (object o in Plex.Arr(mc, "Metadata"))
                {
                    Movie e = Plex.ToMovie(o);
                    if (e.EpNum > m.EpNum && (found == null || e.EpNum < found.EpNum)) found = e;
                }
                if (found == null && m.ShowKey.Length > 0)
                {
                    object sc = Plex.Get(Plex.Json(Plex.Http("GET", Url(m.Srv, "/library/metadata/" + m.ShowKey + "/children"), m.Srv.Token, 15000)), "MediaContainer");
                    Movie nextSeason = null;
                    foreach (object o in Plex.Arr(sc, "Metadata"))
                    {
                        if (Plex.Str(o, "type") != "season") continue;
                        Movie se = Plex.ToMovie(o);
                        if (se.SeasonNum > m.SeasonNum && (nextSeason == null || se.SeasonNum < nextSeason.SeasonNum)) nextSeason = se;
                    }
                    if (nextSeason != null)
                    {
                        object ec = Plex.Get(Plex.Json(Plex.Http("GET", Url(m.Srv, "/library/metadata/" + nextSeason.Key + "/children"), m.Srv.Token, 15000)), "MediaContainer");
                        foreach (object o in Plex.Arr(ec, "Metadata"))
                        {
                            Movie e = Plex.ToMovie(o);
                            if (found == null || e.EpNum < found.EpNum) found = e;
                        }
                    }
                }
                if (found != null)
                {
                    found.Srv = m.Srv; found.Type = "episode";
                    if (found.ShowTitle.Length == 0) found.ShowTitle = m.ShowTitle;
                    if (found.ShowKey.Length == 0) found.ShowKey = m.ShowKey;
                    if (found.ShowThumb.Length == 0) found.ShowThumb = m.ShowThumb;
                }
            }, delegate
            {
                if (found == null || scr != Screen2.Details || det != m || CapNow) return;
                OpenDetails(found, detailsFrom);
                nextEp = found;
                nextAt = DateTime.Now.AddSeconds(10);
                if (nextTimer == null)
                {
                    nextTimer = new System.Windows.Forms.Timer();
                    nextTimer.Interval = 250;
                    nextTimer.Tick += delegate
                    {
                        if (nextAt == DateTime.MaxValue) { nextTimer.Stop(); return; }
                        if (scr != Screen2.Details || det != nextEp) { nextAt = DateTime.MaxValue; nextTimer.Stop(); return; }
                        Invalidate();
                        if (DateTime.Now >= nextAt) { nextAt = DateTime.MaxValue; nextTimer.Stop(); Play(det, 0); }
                    };
                }
                nextTimer.Start();
                Invalidate();
            }, delegate(Exception ex) { });
        }

        void Launch(string file, long startMs, Movie m, bool lip)
        {
            playing = m;
            playStarted = DateTime.Now;   // 2.89.0
            lipSync = lip;
            lipDelta = 0;
            lastPos = -1;
            lastDur = 0;
            sentDelay = int.MinValue;
            seekTarget = -1;
            curUrl = file;
            curVer = m != null && m.Versions.Count > 0 ? m.Versions[Math.Max(0, Math.Min(m.Versions.Count - 1, m.VerIdx))] : null;
            Plex.RememberVer(m, curVer);   // 2.92.0: next time it opens on this version
            clipBitFilm = false;   // 2.109.0: ClipBit decides again for each film
            PublishView();
            depthOpen = false;   // 2.94.0
            dbleOpen = false;    // 2.101.0
            eblOpen = false;     // 2.202.0
            // 2.57.0: start on the sound and subtitles Plex has chosen for this film.
            audioCur = PlexTrack(curVer == null ? null : curVer.Audios);
            subCur = PlexTrack(curVer == null ? null : curVer.Subs);
            // 1.4.0: or a separate subtitle file, when that is what Plex has chosen.
            extSubs = Externals(curVer == null ? null : curVer.Subs);
            extCur = -1; extFile = null;
            if (subCur < 0) for (int i = 0; i < extSubs.Count; i++) if (extSubs[i].Selected) { extCur = i; break; }
            audioNames = new List<string>(); subNames = new List<string>(); engAudio = -1; engSub = -1; tracksKnown = false;
            reconnects = 0; reconnecting = false; paused = false;
            lastMovePos = -1; lastMove = DateTime.Now;
            menuOpen = false;
            bif = null; bifImg = null; bifImgIdx = -1;
            logoImg = null;
            barUntil = DateTime.MinValue; msgUntil = DateTime.MinValue;
            capturing = false; PublishView();   // 2.118.1
            frmDone = false; rateUntil = DateTime.MinValue; frmResumeAt = DateTime.MaxValue; frmResumePos = -1; frmPause = false; lutCompareOff = false;
            if (PHost != null) PHost.SetPlayerSource(1);   // 2.64.1: the Media Player's look-ahead
            EnsureVideo();
            Hide();
            string f = file;
            pushedGen = -1;
            video.BeginInvoke((MethodInvoker)delegate
            {
                // 2.53.1: Unplugged's processing settings first (as Unplugged pushes them);
                // the renderer takes them while the graph is built.
                UnpluggedSettings.Push();
                ApplyDelay();   // 2.56.0: lip sync, kept by the engine for the graph it builds
                int rc = OpenUrl(f);
                if (rc != 0)
                {
                    player = null;
                    laserGrey = false;   // 2.244.8
                    caEdit = false;   // 2.157.1
                    scr = lip || m == null ? SetScreen : Screen2.Details;
                    message = "The player could not open " + (lip ? "the lip sync clip" : (m == null ? "\"" + Path.GetFileName(f) + "\"" : "\"" + m.Title + "\"")) + " (0x" + rc.ToString("X8") + "). The engine's log: " + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".unplugged", "logs", "engine.log");
                    ShowOverVideo();   // 2.70.0
                    return;
                }
                player = Process.GetCurrentProcess();   // "a film is playing"
                if (extCur >= 0) LoadExtSub(extCur, false);   // 1.4.0
                // 2.55.0: resume where Plex says you stopped.
                if (startMs > 0) Engine.Cmd("{\"a\":\"seek\",\"pos\":" + (startMs * 10000L).ToString(CultureInfo.InvariantCulture) + "}");
                lastPos = startMs > 0 ? startMs : 0;
                lastDur = m != null ? m.Duration : 0;
                tickN = 0;
                engState = "";
                playTimer.Interval = 500;
                playTimer.Start();
                if (lip) Say("Lip sync test:  where is the yellow marker at the beep?  Left / Right moves the sound 10 ms (beep on the left: Right),  Enter saves,  Esc leaves", 10000);
                else if (m != null)
                {
                    ShowBar(5000);
                    LoadArtwork(m, curVer);
                }
            });
        }

        // 2.57.0: "fresh": never resumes the last position of the same file (playing a film
        // again from the start used to land where it last stopped); the chosen tracks.
        int OpenUrl(string url)
        {
            StringBuilder j = new StringBuilder("{\"a\":\"open\",\"fresh\":1");
            if (audioCur >= 0) j.Append(",\"atrack\":").Append(audioCur.ToString(CultureInfo.InvariantCulture));
            if (subCur >= 0) j.Append(",\"strack\":").Append(subCur.ToString(CultureInfo.InvariantCulture));
            j.Append(",\"url\":\"").Append(Engine.Esc(url)).Append("\"}");
            int rc = Engine.Cmd(j.ToString());
            // 1.4.0: a new open starts without the separate subtitle file: give it back.
            if (rc == 0 && extCur >= 0 && extFile != null) SendExtSub(extFile);
            return rc;
        }

        // 1.4.0: separate subtitle files (SRT / ASS / SSA / VTT) Plex keeps next to the film.
        // They follow the film's own tracks in the Subtitles menu.
        List<PStream> extSubs = new List<PStream>();
        int extCur = -1;          // which of extSubs is showing (-1: none)
        string extFile;           // its downloaded copy

        static List<PStream> Externals(List<PStream> l)
        {
            List<PStream> e = new List<PStream>();
            if (l == null) return e;
            foreach (PStream p in l)
                if (p.External && p.Key.Length > 0 && ExtSubExt(p.Codec) != null) e.Add(p);
            return e;
        }

        static string ExtSubExt(string codec)
        {
            switch (codec)
            {
                case "srt": case "subrip": return ".srt";
                case "ass": return ".ass";
                case "ssa": return ".ssa";
                case "vtt": case "webvtt": return ".vtt";
                default: return null;   // picture subtitles (PGS, VobSub) as separate files are not supported
            }
        }

        static int SendExtSub(string path)
        {
            if (path.Length > 0) Engine.Cmd("{\"a\":\"subvisible\",\"on\":1}");
            return Engine.Cmd("{\"a\":\"subfile\",\"path\":\"" + Engine.Esc(path) + "\"}");
        }

        // Fetched from the Plex server as it is (no conversion), kept in %TEMP%\ClipGuard\subs.
        void LoadExtSub(int i, bool say)
        {
            Movie m = playing;
            if (m == null || m.Srv == null || i < 0 || i >= extSubs.Count) return;
            PStream p = extSubs[i];
            Server sv = m.Srv;
            string file = Path.Combine(Path.GetTempPath(), "ClipGuard", "subs", p.Id.ToString(CultureInfo.InvariantCulture) + ExtSubExt(p.Codec));
            Bg2(delegate
            {
                byte[] b = Plex.Bytes(sv.Uri + p.Key + (p.Key.Contains("?") ? "&" : "?") + "X-Plex-Token=" + Uri.EscapeDataString(sv.Token), 30000);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                System.IO.File.WriteAllBytes(file, b);
            }, delegate
            {
                if (playing != m || extCur != i || player == null) return;   // something else was picked meanwhile
                if (SendExtSub(file) != 0) { extCur = -1; extFile = null; Say("That subtitle file could not be read: " + p.Name, 5000); return; }
                extFile = file;
                if (say) Say("Subtitles: " + p.Name, 3000);
            }, delegate(Exception ex)
            {
                if (playing != m || extCur != i) return;
                extCur = -1; extFile = null;
                Say("The subtitle file could not be fetched from Plex: " + p.Name, 5000);
            });
        }

        // The engine's number (its place among the file's own streams of that kind) of the
        // stream Plex has selected; -1 when none is, or it is a separate file.
        static int PlexTrack(List<PStream> l)
        {
            List<PStream> e = Embedded(l);
            for (int i = 0; i < e.Count; i++) if (e[i].Selected) return i;
            return -1;
        }

        static List<PStream> Embedded(List<PStream> l)
        {
            List<PStream> e = new List<PStream>();
            if (l == null) return e;
            foreach (PStream p in l) if (!p.External && p.Index >= 0) e.Add(p);
            e.Sort(delegate(PStream a, PStream b) { return a.Index.CompareTo(b.Index); });
            return e;
        }

        int pushedGen = -1, tickN;
        string engState = "";
        void PlayTick()
        {
#if TEST
            // 2.89.0: remember whether a Dolby Vision P7 film's enhancement layer is full or minimal
            if (playing != null && playing.Hdr == "Dolby Vision" && PHost != null && (DateTime.Now - playStarted).TotalSeconds > 4)
            {
                int el = 0;
                try { el = PHost.DoviEl(); } catch (Exception) { }
                if (el == 2) DvElRemember(playing, "FEL");
                else if (el == 1) DvElRemember(playing, "MEL");
            }
#endif
            if (player == null) { playTimer.Stop(); return; }
            if (capturing) { CaptureTick(); return; }
            int gen;
            long pos, dur;
            string st = Engine.State(out gen, out pos, out dur);
            FrmFilmTick(st);   // 2.65.0: frame rate matching
            if ((tickN & 7) == 0) rifeDelay = RifeAudioMs();   // 2.142.0
            // Unplugged re-pushes its settings on every graph generation (a rebuild drops them).
            if (gen >= 1 && gen != pushedGen) { pushedGen = gen; UnpluggedSettings.Push(); }
            ApplyDelay();   // follows ClipGuard's look-ahead when it is changed in the F7 menu
            paused = st == "paused";
            if ((tickN & 3) == 0) RefreshTracks();
            Movie m = playing;
            // 2.57.0: network trouble: reconnect at the same spot instead of stopping.
            if (m != null && !lipSync)
            {
                if (reconnects > 0 && (DateTime.Now - lastReconnect).TotalSeconds > 120) reconnects = 0;
                bool early = st == "ended" && lastDur > 0 && lastPos < lastDur - 300000;   // the stream ended, the film didn't
                if (st == "error" || early) { Reconnect(st == "error" ? "the engine reported an error" : "the stream ended early (at " + (lastPos / 1000).ToString(CultureInfo.InvariantCulture) + " s of " + (lastDur / 1000).ToString(CultureInfo.InvariantCulture) + " s)"); return; }
                if (st == "playing")
                {
                    if (pos != lastMovePos)
                    {
                        if (lastMovePos >= 0 && reconnecting)
                        {
                            reconnecting = false; Say("Connected again", 2000);
                            PlayerLog.Write("[RECONNECT] playing again at " + (pos / 10000000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s, " + (DateTime.Now - lastReconnect).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s after the reconnect");   // 2.153.0
                        }
                        lastMovePos = pos;
                        lastMove = DateTime.Now;
                    }
                    else if ((DateTime.Now - lastMove).TotalSeconds > 30) { Reconnect("the position hasn't moved for 30 s"); return; }
                }
                else if (st == "opening") { if ((DateTime.Now - lastMove).TotalSeconds > 60) { Reconnect("still opening after 60 s"); return; } }
                else lastMove = DateTime.Now;   // paused: not a stall
            }
            if (st == "ended" || st == "error")
            {
                if (st == "ended" && lastDur > 0) lastPos = lastDur;
                endedNat = st == "ended";   // 2.68.0: for the next episode
                StopFilm(false);
                return;
            }
            // 2.55.0: the position, and Plex told every 10 s and at play / pause.
            if (pos >= 0 && (st == "playing" || st == "paused")) { lastPos = pos / 10000; if (dur > 0) lastDur = dur / 10000; }
            if (m == null || lipSync) { tickN++; return; }
            bool changed = (st == "playing" || st == "paused") && st != engState && engState.Length > 0;
            if (st == "playing" || st == "paused") engState = st;
            if (++tickN >= 20 || changed)
            {
                tickN = 0;
                string state = st == "paused" ? "paused" : "playing";
                Bg2(delegate { Timeline(m, state); }, delegate { });
            }
        }

        void Reconnect(string why)
        {
            reconnects++;
            // 2.153.0: why, and what the engine said, in the log (black for a few seconds, counters reset)
            try
            {
                string js = Engine.LastStats ?? "";
                if (js.Length > 700) js = js.Substring(0, 700) + "...";
                PlayerLog.Write("[RECONNECT] " + reconnects.ToString(CultureInfo.InvariantCulture) + " of 3: " + why
                    + "; position " + (lastPos / 1000).ToString(CultureInfo.InvariantCulture) + " s, last moved "
                    + (DateTime.Now - lastMove).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s ago; engine: " + js);
            }
            catch (Exception) { }
            lastReconnect = DateTime.Now;
            if (reconnects > 3)
            {
                Movie m = playing;
                StopFilm(false);
                if (m != null) message = "Playback stopped: the Plex server stopped sending \"" + m.Title + "\" (tried 3 times).";
                Invalidate();
                return;
            }
            long at = lastPos;
            Say("Connection lost: reconnecting (" + reconnects.ToString(CultureInfo.InvariantCulture) + " of 3)...", 8000);
            reconnecting = true;
            lastMovePos = -1;
            lastMove = DateTime.Now;
            pushedGen = -1;
            int rc = OpenUrl(curUrl);
            if (rc == 0 && at > 0) Engine.Cmd("{\"a\":\"seek\",\"pos\":" + (at * 10000L).ToString(CultureInfo.InvariantCulture) + "}");
        }

        // F4 / Back on the picture (or the film's end): stop and go back to the film's page.
        public void StopFilm(bool saveLip)
        {
            if (player == null) return;
            if (caEdit)
            {
                caEdit = false; SaveScreenProfile();   // 2.157.0: however the pattern ends, the colour fringe is kept
                viewAspect = scrProf.Mode == 1 ? 2400 : (scrProf.Mode == 2 ? -1 : 0);   // 2.157.2
                PlayerLog.Write("[FRINGE] pattern ended, kept");
            }
            playTimer.Stop();
            seekTimer.Stop();
            menuOpen = false;
            if (lipSync && saveLip)
            {
                unpluggedDelay = ClampDelay(unpluggedDelay + lipDelta);
                SetIni(DelayKey, unpluggedDelay.ToString(CultureInfo.InvariantCulture));
            }
            Engine.Cmd("{\"a\":\"stopgraph\"}");
            barUntil = msgUntil = DateTime.MinValue;
            if (ovl != null) ovl.BlankHide();
            FilmEnded();
            ShowOverVideo();   // 2.70.0: the film's page over the picture, then the picture goes
        }

        // ---- 2.56.0: playback controls and lip sync; 2.57.0: on-screen display, track lists ----
        int sentDelay = int.MinValue;
        long seekTarget = -1;
        DateTime seekHold = DateTime.MinValue;
        readonly System.Windows.Forms.Timer seekTimer = new System.Windows.Forms.Timer();

        // The sound is held back by ClipGuard's look-ahead plus the player delay (and the
        // lip sync test's change while it runs); LAV Audio does it, + = sound later.
        void ApplyDelay()
        {
            int d = TotalDelay() + rifeDelay + (lipSync ? lipDelta : 0);   // 2.142.0: + RIFE 48p's (2.167.0: the look-ahead part is the renderer's real hold)
            if (d == sentDelay) return;
            sentDelay = d;
            TitanLaser.Log("sound: held back " + d + " ms (picture held " + LookAheadMs() + (rendererHoldMs < 0 ? " worked out" : "") + ", Audio delay " + unpluggedDelay + ", RIFE " + rifeDelay + (lipSync ? ", lip sync test " + lipDelta : "") + ")");   // 2.244.22
            Engine.Cmd("{\"a\":\"set\",\"sets\":\"audio.delay=" + d.ToString(CultureInfo.InvariantCulture) + "\"}");
        }

        string msgText = "";
        DateTime msgUntil = DateTime.MinValue, barUntil = DateTime.MinValue;

        // 2.94.0: Depth while watching: Down opens a bar, Left / Right change it in steps of 5
        // (a paused frame is redrawn at once), Down / Back / Enter close it. 8 s untouched closes it.
        bool depthOpen;
        DateTime depthUntil;
        void DepthOpen()
        {
            if (PHost == null) return;
            depthOpen = true;
            DepthShow();
        }
        void DepthShow()
        {
            depthUntil = DateTime.Now.AddSeconds(8);
            msgUntil = DateTime.MinValue;
            Kick();
        }
        bool DepthKey(Keys k)
        {
            if (k == Keys.Left || k == Keys.Right)
            {
                PHost.SetDepthLevel(PHost.DepthLevel() + (k == Keys.Right ? 5 : -5));
                if (paused) UnpluggedSettings.Redraw();   // a paused frame is only redrawn when asked
                DepthShow();
                return true;
            }
            if (k == Keys.Down || k == Keys.Up || k == Keys.Enter || k == Keys.Escape || k == Keys.Back || k == Keys.BrowserBack)
            {
                depthOpen = false;   // 2.95.1: closes without a message
                Kick();
                return true;
            }
            depthOpen = false;   // any other key closes it and does what it does
            return PlayerKey(k, false, false);
        }

        // 2.101.0: DBLE strength while watching (Titan DBLE High / Low only): Up opens a bar,
        // Left / Right change it in steps of 5, Up / Down / Enter / Back close it; 8 s untouched closes it.
        bool dbleOpen;
        DateTime dbleUntil;
        // 2.107.0: Up opens Detail and Grain for low-bitrate films (was the DBLE strength bar,
        // 2.101.0; the saved DBLE strengths stay as they are). Up / Down pick the row,
        // Left / Right set it 0-100 in fives. Kept in clipguard.ini, the same for every film.
        int detRow;
        int DetDetail() { return Math.Max(0, Math.Min(100, IniInt("BitrateDetail", 80))); }   // 2.109.0: ClipBit defaults 80 / 50
        int DetGrain() { return Math.Max(0, Math.Min(100, IniInt("BitrateGrain", 50))); }
        // 2.109.0: ClipBit: Detail and Grain, on by itself for 4K films under the bitrate limit.
        // Mode: 0 Off, 1-4 under 15 / 20 / 25 / 30 Mbps, 5 Always (4K still required).
        static readonly int[] ClipBitLimits = { 0, 15, 20, 25, 30, 0 };
        static readonly string[] ClipBitNames = { "Off", "Under 15 Mbps", "Under 20 Mbps", "Under 25 Mbps", "Under 30 Mbps", "Always" };
        int ChromaCg() { return Math.Max(0, Math.Min(2, IniInt("ChromaGuided", 0))); }   // 2.111.0
        int SsimDown() { return IniInt("SsimDown", 0) == 1 ? 1 : 0; }   // 2.114.0
        int LensUp() { int v = IniInt("LensUpscale", 0); return v == 1 || v == 2 ? v : 0; }   // 2.115.0
        int ClipBitMode() { return Math.Max(0, Math.Min(5, IniInt("ClipBit", 3))); }
        bool clipBitFilm;      // this film turned on by hand from the bar
        long ClipBitKbps() { Ver v = curVer; return v == null ? 0 : (v.VBitrate > 0 ? v.VBitrate : v.Bitrate); }
        bool ClipBit4K() { Ver v = curVer; return v != null && v.Res == "4K"; }
        // 0 off, 1 on (under the limit / Always), 2 on for this film (by hand)
        int ClipBitState()
        {
            if (!ClipBit4K()) return 0;
            int m = ClipBitMode();
            if (m == 0) return 0;
            if (m == 5) return 1;
            long kb = ClipBitKbps();
            if (kb > 0 && kb < ClipBitLimits[m] * 1000L) return 1;
            return clipBitFilm ? 2 : 0;
        }
        string ClipBitWhy()
        {
            if (curVer == null) return "ClipBit off: no film information";
            if (!ClipBit4K()) return "ClipBit off: not 4K";
            int m = ClipBitMode(), st = ClipBitState();
            long kb = ClipBitKbps();
            string rate = kb > 0 ? Mbps(kb) : "bitrate unknown";
            if (m == 0) return "ClipBit off (Settings)";
            if (st == 1) return "ClipBit on: " + rate + (m == 5 ? " (Always)" : " (under " + ClipBitLimits[m] + ")");
            if (st == 2) return "ClipBit on for this film: " + rate;
            return "ClipBit off: " + rate + (kb > 0 ? " (" + ClipBitLimits[m] + " or more)" : "");
        }
        int IniInt(string k, int d)
        {
            int v;
            return int.TryParse(Ini(k, d.ToString(CultureInfo.InvariantCulture)), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : d;
        }
        void DbleOpen()
        {
            detRow = 0;
            depthOpen = false;
            dbleOpen = true;
            DbleShow();
        }
        void DbleShow()
        {
            dbleUntil = DateTime.Now.AddSeconds(8);
            msgUntil = DateTime.MinValue;
            Kick();
        }
        // 2.202.0: the EBL bar (Valerion, Custom EBL) while watching or paused: E opens it, Up / Down pick the value,
        // Left / Right change it (sent at once by the laser loop), Enter turns Custom EBL on or off, E / Esc / Back
        // close it. Drawn dim like the DBLE strength bar. The same values as the menu rows. 2.202.2: inside the
        // picture, no playback bar, and it stays until closed.
        bool eblOpen;
        DateTime eblUntil;
        int eblRow;
        static readonly string[] EblValNames = { "CLIPPIXEL", "APERTURE 1", "APERTURE 2", "APERTURE 3", "APERTURE 4", "SPEED" };
        void EblOpen() { depthOpen = false; dbleOpen = false; eblOpen = true; EblShow(); }
        void EblShow() { eblUntil = DateTime.MaxValue; msgUntil = DateTime.MinValue; Kick(); }   // 2.202.2: stays until closed
        bool EblKey(Keys k)
        {
            if (k == Keys.Left || k == Keys.Right)
            {
                int i = EblRows[Math.Max(0, Math.Min(EblRows.Length - 1, eblRow))];
                SetIni(EblValKeys[i], Math.Max(0, Math.Min(EblValMax[i], EblVal(i) + (k == Keys.Right ? EblValStep[i] : -EblValStep[i]))).ToString(CultureInfo.InvariantCulture));
                EblShow();
                return true;
            }
            if (k == Keys.Up || k == Keys.Down) { eblRow = (eblRow + (k == Keys.Down ? 1 : EblRows.Length - 1)) % EblRows.Length; EblShow(); return true; }
            if (k == Keys.Enter) { SetIni("EblCustom", EblCustom() ? "0" : "1"); EblShow(); return true; }
            if (k == Keys.E || k == Keys.Escape || k == Keys.Back || k == Keys.BrowserBack) { eblOpen = false; Kick(); return true; }
            eblOpen = false;
            return PlayerKey(k, false, false);
        }
        void DrawEblBar(Graphics g, float W)
        {
            const float BW = 1880, Scale = 0.5f;
            GraphicsState st = g.Save();
            try
            {
                // 2.202.2: inside the picture (its top edge, as the renderer reports it), not on the bar above it
                float pt = 0, pb = 1080;
                g.TranslateTransform((W - BW * Scale) / 2, pt + 16);
                g.ScaleTransform(Scale, Scale);
                const float H = 150;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(8, 8, 10))) g.FillRectangle(b, 0, 0, BW, H);
                using (SolidBrush b = new SolidBrush(DimWhite)) g.FillRectangle(b, 0, H - 4, BW, 4);
                int i = EblRows[Math.Max(0, Math.Min(EblRows.Length - 1, eblRow))];
                string head = "EBL  " + (EblCustom() ? "CUSTOM ON" : "CUSTOM OFF (Enter: on)") + (LaserDevice() == 1 ? "" : "   needs Laser projector Valerion");
                Txt(g, head, 26, true, DimWhite, 56, 16);
                Txt(g, "\u25c0 \u25b6  value     \u25b2 \u25bc  setting     OK  custom on / off     E  closes", 24, true, DimWhite, BW - 900, 18);
                Txt(g, EblValNames[i], 40, true, DimYellow, 56, 70);
                Txt(g, EblVal(i).ToString(CultureInfo.InvariantCulture), 40, true, DimWhite, 520, 70);
                Txt(g, "High " + EblValHigh[i].ToString(CultureInfo.InvariantCulture), 30, false, Color.FromArgb(40, 40, 42), 760, 78);
                StringBuilder all = new StringBuilder();
                foreach (int j in EblRows) all.Append(j == 0 ? "CP " : j == 5 ? "   SP " : j == 1 ? "   AP " : "/").Append(EblVal(j));
                Txt(g, all.ToString(), 26, false, Color.FromArgb(40, 40, 42), BW - 700, 82);
            }
            finally { g.Restore(st); }
        }
        bool DbleKey(Keys k)
        {
            if (k == Keys.Left || k == Keys.Right)
            {
                if (detRow == 2) { SetRifePct(RifePct() + (k == Keys.Right ? 5 : -5)); DbleShow(); return true; }   // 2.144.0 (2.150.0: 5% steps)
                string key = detRow == 0 ? "BitrateDetail" : "BitrateGrain";
                int v = (detRow == 0 ? DetDetail() : DetGrain()) + (k == Keys.Right ? 5 : -5);
                SetIni(key, Math.Max(0, Math.Min(100, v)).ToString(CultureInfo.InvariantCulture));
                if (ClipBitState() == 0 && ClipBit4K() && ClipBitMode() != 0) clipBitFilm = true;   // 2.109.0: on for this film
                PublishView();
                DbleShow();
                return true;
            }
            if (k == Keys.Up || k == Keys.Down)
            {
                int n = DetRows();
                detRow = (detRow + (k == Keys.Down ? 1 : n - 1)) % n;   // 2.144.0: 3 rows with RIFE
                DbleShow();
                return true;
            }
            if (k == Keys.Enter || k == Keys.Escape || k == Keys.Back || k == Keys.BrowserBack)
            {
                dbleOpen = false;
                Kick();
                return true;
            }
            dbleOpen = false;
            return PlayerKey(k, false, false);
        }

        void Say(string text) { Say(text, 2500); }
        void Say(string text, int ms)
        {
            msgText = text;
            msgUntil = DateTime.Now.AddMilliseconds(ms);
            Kick();
        }

        void ShowBar(int ms)
        {
            if (lipSync || playing == null) return;
            DateTime t = DateTime.Now.AddMilliseconds(ms);
            if (t > barUntil) barUntil = t;
            Kick();
        }

        void Kick() { if (ovl != null) ovl.Kick(); }

        // 2.102.0: while paused the renderer draws only when asked, so ClipGuard's banner,
        // F7 menu and Fix areas view are redrawn after their keys, then every second until
        // the menu has had time to close by itself.
#if PLAYER
        DateTime pausedRedrawUntil = DateTime.MinValue;
        public void PausedRedraw(int ms)
        {
            if (playing == null || !paused) return;
            UnpluggedSettings.Redraw();
            DateTime t = DateTime.Now.AddMilliseconds(ms);
            if (t > pausedRedrawUntil) pausedRedrawUntil = t;
        }
#endif

        bool PreviewOn() { return seekTarget >= 0 && DateTime.Now < seekHold; }
        bool BarOn() { return !lipSync && playing != null && (DateTime.Now < barUntil || PreviewOn()); }   // 2.102.0: not held up while paused
        // 2.244.0: a menu, panel or the playback bar is up (DBLE+: full laser, no lift). Short messages and the volume don't count
        bool PanelUp() { return player != null && (caEdit || (depthOpen && DateTime.Now < depthUntil) || (dbleOpen && DateTime.Now < dbleUntil) || (eblOpen && DateTime.Now < eblUntil) || avrMenu || BarOn() || menuOpen || (capturing && DateTime.Now < capUntil)); }
        bool OverlayWanted() { return player != null && (caEdit || (depthOpen && DateTime.Now < depthUntil) || (dbleOpen && DateTime.Now < dbleUntil) || (eblOpen && DateTime.Now < eblUntil) || DateTime.Now < msgUntil || DateTime.Now < rateUntil || VolumeOn() || avrMenu || BarOn() || menuOpen || (capturing && DateTime.Now < capUntil)); }

        long PosMs() { return PreviewOn() ? seekTarget / 10000 : Math.Max(0, lastPos); }
        long DurMs() { return Math.Max(lastDur, playing != null ? playing.Duration : 0); }

        // Keys on the picture. True when the key was used.
        public bool PlayerKey(Keys k, bool shift, bool ctrl)
        {
            if (player == null) return false;   // 2.73.0: Esc no longer closes the player
            if (caEdit) return CaEditKey(k);   // 2.157.0
            if (capturing) return CaptureKey(k, ctrl);
            if (menuOpen) return MenuKey(k);
            if (depthOpen && DateTime.Now > depthUntil) depthOpen = false;   // 2.94.0: closed itself after a while
            if (depthOpen && !ctrl) return DepthKey(k);
            if (dbleOpen && DateTime.Now > dbleUntil) dbleOpen = false;   // 2.101.0
            if (dbleOpen && !ctrl) return DbleKey(k);
            if (eblOpen && DateTime.Now > eblUntil) eblOpen = false;   // 2.202.0
            if (eblOpen && !ctrl) return EblKey(k);
            if (k == Keys.E && !ctrl && !shift) { EblOpen(); return true; }   // 2.202.2: the EBL bar, without the playback bar
            // 2.0.2: the compare key, before the bar's line: nothing may come on screen (the projector's own dimming would react to it)
            if (k == Keys.C && !ctrl && !shift && playing != null && paused && !FrmHolds() && !lipSync && (dpCmp || (DblePlus() && (dpIsOn || dpTaking))))
            {
                dpCmp = !dpCmp; dpCmpPlay = false;
                TitanLaser.Log("Compare (C on the paused frame): " + (dpCmp ? "the projector's own dimming is shown, the laser is given back" : "back to " + DpName(LaserDevice() == 1) + ", the laser is taken again"));
                return true;
            }
            if (paused) ShowBar(3000);   // 2.102.0: any key while paused brings the bar back for 3 s
            if (lipSync)
            {
                if (k == Keys.Left || k == Keys.Right)
                {
                    lipDelta = Math.Max(DelayMin - unpluggedDelay, Math.Min(1000 - unpluggedDelay, lipDelta + (k == Keys.Right ? 10 : -10)));
                    ApplyDelay();
                    Say("Sound " + Signed(lipDelta) + " ms   (audio delay would be " + (TotalDelay() + lipDelta).ToString(CultureInfo.InvariantCulture) + " ms;  Enter saves)", 4000);
                    return true;
                }
                if (k == Keys.Enter) { StopFilm(true); return true; }
                if (k == Keys.Escape || k == Keys.F4 || k == Keys.Back || k == Keys.BrowserBack) { StopFilm(false); return true; }
            }
            if (ctrl)
            {
                // Windows Media Center remote buttons arrive as these keys.
                switch (k)
                {
                    case Keys.P: if (shift) Play(true); else TogglePause(); return true;    // Play / Pause
                    case Keys.S: if (shift) { StopFilm(false); return true; } return false; // Stop
                    case Keys.F: if (shift) Skip(60); else ChapterJump(1); return true;     // Fast forward / Skip
                    case Keys.B: if (shift) Skip(-60); else ChapterJump(-1); return true;   // Rewind / Replay
                    case Keys.D: ToggleBar(); return true;                                   // More info
                    case Keys.G: OpenMenu(0); return true;                                   // Guide
                }
                return false;
            }
            switch (k)
            {
                case Keys.Escape: case Keys.F4: case Keys.Back: case Keys.BrowserBack: case Keys.MediaStop: StopFilm(false); return true;   // 2.73.0: Esc is Back
                case Keys.Space: case Keys.Enter: case Keys.MediaPlayPause: TogglePause(); return true;
                case Keys.Play: Play(true); return true;
                case Keys.Pause: Play(false); return true;
                case Keys.Left: case Keys.Right:
                    {
                        int dir = k == Keys.Right ? 1 : -1;
                        if (paused && !shift)
                        {
                            Engine.Cmd("{\"a\":\"step\",\"dir\":" + dir.ToString(CultureInfo.InvariantCulture) + "}");
                            ShowBar(3000);
                            return true;
                        }
                        Skip(dir * (shift ? 60 : 10));
                        return true;
                    }
                case Keys.Down: DepthOpen(); return true;   // 2.94.0: the Depth bar
                case Keys.Up: DbleOpen(); return true;   // 2.107.0: Detail and Grain (low-bitrate films)
                case Keys.E: EblOpen(); return true;   // 2.202.0: the EBL bar (Valerion, Custom EBL)
                case Keys.PageUp: case Keys.MediaPreviousTrack: ChapterJump(-1); return true;
                case Keys.PageDown: case Keys.MediaNextTrack: ChapterJump(1); return true;
                case Keys.Home: SeekTo(0); return true;
                case Keys.I: ToggleBar(); return true;
                case Keys.A: OpenMenu(0); return true;
                case Keys.S: OpenMenu(1); return true;
                case Keys.T: case Keys.Apps: OpenMenu(0); return true;
#if PLAYER
                case Keys.L:   // 2.117.0: Lens upscale: Lightweight > Standard > Neural 2x first (paused too, for A/B shots)
                    {
                        int[] order = { 2, 0, 1 };
                        int at = Array.IndexOf(order, LensUp());
                        int nv = order[(at + 1) % 3];
                        SetIni("LensUpscale", nv.ToString(CultureInfo.InvariantCulture));
                        PublishView();
                        PausedRedraw(1500);
                        Say("Lens upscale: " + (nv == 1 ? "Neural 2\u00d7 first" : (nv == 2 ? "Lightweight" : "Standard")), 1500);
                        return true;
                    }
#endif
                case Keys.OemOpenBrackets: case Keys.OemCloseBrackets:
                    unpluggedDelay = ClampDelay(unpluggedDelay + (k == Keys.OemCloseBrackets ? 5 : -5));
                    SetIni(DelayKey, unpluggedDelay.ToString(CultureInfo.InvariantCulture));
                    ApplyDelay();
                    Say("Audio delay " + TotalDelay().ToString(CultureInfo.InvariantCulture) + " ms", 3000);
                    return true;
            }
            if ((k >= Keys.D0 && k <= Keys.D9) || (k >= Keys.NumPad0 && k <= Keys.NumPad9))
            {
                int n = k >= Keys.NumPad0 ? k - Keys.NumPad0 : k - Keys.D0;
                long dur = DurMs();
                if (dur > 0) SeekTo(dur * 10000L / 10 * n);
                return true;
            }
            return false;
        }

        // Remote buttons that arrive as WM_APPCOMMAND.
        public bool PlayerAppCommand(int cmd)
        {
            if (player == null) return false;
            if (caEdit)   // 2.157.4: separate Play, Pause and Stop buttons work in the colour fringe editor
            {
                Keys t = cmd == 14 ? Keys.MediaPlayPause : cmd == 46 ? Keys.Play : cmd == 47 ? Keys.Pause : cmd == 13 ? Keys.MediaStop : cmd == 1 ? Keys.BrowserBack : Keys.None;
                if (t != Keys.None) return CaEditKey(t);
                PlayerLog.Write("[FRINGE] remote command " + cmd.ToString(CultureInfo.InvariantCulture) + " not used");
                return true;
            }
            if (cmd == 7) { BannerKey(); return true; }   // 2.83.0: Home (browser home) is F6
            if (capturing)
            {
                // 2.74.0: media buttons sent as WM_APPCOMMAND, in Video Processor.
                Keys t = cmd == 14 ? Keys.MediaPlayPause : cmd == 46 ? Keys.Play : cmd == 47 ? Keys.Pause : cmd == 13 ? Keys.MediaStop
                    : cmd == 11 ? Keys.MediaNextTrack : cmd == 12 ? Keys.MediaPreviousTrack : cmd == 1 ? Keys.BrowserBack : Keys.None;
                if (cmd == 49 || cmd == 50) return PlayerKey(cmd == 49 ? Keys.Right : Keys.Left, true, false);
                return t != Keys.None && CaptureKey(t, false);
            }
            switch (cmd)
            {
                case 14: return PlayerKey(Keys.MediaPlayPause, false, false);   // play / pause
                case 46: Play(true); return true;                               // play
                case 47: Play(false); return true;                              // pause
                case 13: StopFilm(false); return true;                          // stop
                case 11: ChapterJump(1); return true;                           // next track
                case 12: ChapterJump(-1); return true;                          // previous track
                case 49: Skip(60); return true;                                 // fast forward
                case 50: Skip(-60); return true;                                // rewind
                case 1: return PlayerKey(Keys.BrowserBack, false, false);       // back
            }
            return false;
        }

        void TogglePause() { Play(FrmHolds() ? frmPause : paused); }
        bool FrmHolds() { return frmResumeAt != DateTime.MaxValue; }   // the film is held while the refresh rate changes

        void Play(bool play)
        {
            // 2.0.2: play while compared: the laser is taken back first, the film goes on when it is held (at most 25 s later)
            if (play && dpCmp) { dpCmp = false; dpCmpPlay = true; dpCmpUntil = DateTime.Now.AddSeconds(25); TitanLaser.Log("Compare: play pressed, the laser is taken again first"); return; }
            dpCmpPlay = false;
            frmPause = !play;
            if (FrmHolds()) { ShowBar(3000); return; }   // 2.244.7: done when the wait ends (FrmFilmTick)
            Engine.Cmd(play ? "{\"a\":\"play\"}" : "{\"a\":\"pause\"}");
            paused = !play;
            ShowBar(3000);   // 2.102.0: paused, the bar goes after 3 s too (any key brings it back)
        }

        void ToggleBar()
        {
            if (BarOn()) { barUntil = DateTime.MinValue; Kick(); }
            else ShowBar(8000);
        }

        static string Signed(int v) { return (v > 0 ? "+" : "") + v.ToString(CultureInfo.InvariantCulture); }

        // Skips add up while a key is held; the seek itself goes once the presses stop.
        void Skip(int seconds)
        {
            SeekTo(PosMs() * 10000L + seconds * 10000000L);
        }

        void SeekTo(long t)
        {
            long dur = DurMs() * 10000L;
            if (dur > 0) t = Math.Min(t, Math.Max(0, dur - 50000000L));
            t = Math.Max(0, t);
            seekTarget = t;
            seekHold = DateTime.Now.AddMilliseconds(1500);
            if (seekTimer.Tag == null)
            {
                seekTimer.Tag = this;
                seekTimer.Interval = 300;
                seekTimer.Tick += delegate
                {
                    seekTimer.Stop();
                    if (player == null || seekTarget < 0) return;
                    Engine.Cmd("{\"a\":\"seek\",\"pos\":" + seekTarget.ToString(CultureInfo.InvariantCulture) + "}");
                    lastPos = seekTarget / 10000;
                    if (FrmHolds()) frmResumePos = lastPos;   // 2.244.7: the film goes on from where you skipped to
                    lastMove = DateTime.Now;
                    seekHold = DateTime.Now.AddMilliseconds(1500);
                    Kick();
                };
            }
            seekTimer.Stop();
            seekTimer.Start();
            ShowBar(4000);
        }

        // Chapters from Plex (with names and pictures); the file's own marks otherwise.
        // 2.93.1: one press of a remote's Skip button can arrive twice (as a key and as a
        // "next track" command): a second jump the same way within 0.4 s is that, and is
        // dropped. A press soon after a jump counts from where that jump went, not from
        // where the picture still is while the seek lands.
        DateTime chapLast = DateTime.MinValue;
        int chapLastDir;
        long chapLastTarget = -1;
        void ChapterJump(int dir)
        {
            double since = (DateTime.Now - chapLast).TotalMilliseconds;
            if (dir == chapLastDir && since < 400) return;
            chapLast = DateTime.Now; chapLastDir = dir;
            Movie m = playing;
            if (m == null || m.Chapters.Count < 2)
            {
                Engine.Cmd("{\"a\":\"chapter\",\"dir\":" + dir.ToString(CultureInfo.InvariantCulture) + "}");
                if (FrmHolds()) frmResumePos = -1;   // 2.244.7: from the chapter, not back to where it was
                Say(dir > 0 ? "Next chapter" : "Chapter back", 1500);
                ShowBar(4000);
                return;
            }
            long pos = PosMs();
            if (chapLastTarget >= 0 && since < 2500) pos = chapLastTarget + 3500;   // the last jump's chapter, as if just past its start
            int ci = ChapterAt(m, pos);
            long target;
            if (dir > 0)
            {
                if (ci + 1 >= m.Chapters.Count) { Say("Last chapter", 1500); return; }
                target = m.Chapters[ci + 1].Start;
            }
            else if (chapLastTarget >= 0 && since < 2500) target = ci > 0 ? m.Chapters[ci - 1].Start : 0;   // pressed again: one more back
            else target = (ci >= 0 && pos - m.Chapters[ci].Start > 3000) ? m.Chapters[ci].Start : (ci > 0 ? m.Chapters[ci - 1].Start : 0);
            chapLastTarget = target;
            SeekTo(target * 10000L);
        }

        static int ChapterAt(Movie m, long ms)
        {
            int ci = -1;
            for (int i = 0; i < m.Chapters.Count; i++) if (m.Chapters[i].Start <= ms + 500) ci = i;
            return ci;
        }

        // ---- sound and subtitle tracks --------------------------------------------------
        List<string> audioNames = new List<string>(), subNames = new List<string>();
        int engAudio = -1, engSub = -1;
        bool tracksKnown, audioPlex, subPlex;   // *Plex: the list is Plex's (names and ids line up with the file)

        void RefreshTracks()
        {
            int ca, cs;
            List<string> ea = Tracks("audio", out ca), es = Tracks("subtitle", out cs);
            List<PStream> pa = Embedded(curVer == null ? null : curVer.Audios), ps = Embedded(curVer == null ? null : curVer.Subs);
            audioPlex = pa.Count > 0 && (ea.Count == 0 || ea.Count == pa.Count);
            subPlex = ps.Count > 0 && (es.Count == 0 || es.Count == ps.Count);
            audioNames = audioPlex ? pa.ConvertAll(delegate(PStream p) { return p.Name; }) : ea;
            subNames = subPlex ? ps.ConvertAll(delegate(PStream p) { return p.Name; }) : es;
            if (ea.Count > 0) { tracksKnown = true; engAudio = ca; }
            engSub = es.Count > 0 ? cs : subCur;
            extSubs = Externals(curVer == null ? null : curVer.Subs);   // 1.4.0
        }

        int AudioNow() { return audioCur >= 0 ? audioCur : (engAudio >= 0 ? engAudio : 0); }
        // 1.4.0: menu position: the film's own tracks, then the separate files.
        int SubNow() { return extCur >= 0 ? subNames.Count + extCur : (tracksKnown ? engSub : subCur); }

        string SubName(int i)
        {
            if (i < 0) return "Off";
            if (i < subNames.Count) return subNames[i];
            int x = i - subNames.Count;
            return x < extSubs.Count ? extSubs[x].Name : "Track " + (i + 1).ToString(CultureInfo.InvariantCulture);
        }

        string AudioLabel()
        {
            int i = AudioNow();
            return i >= 0 && i < audioNames.Count ? audioNames[i] : (audioNames.Count == 0 ? "-" : "Track " + (i + 1).ToString(CultureInfo.InvariantCulture));
        }

        string SubLabelAt(int i) { return SubName(i); }
        int MenuSubCount() { return subNames.Count + extSubs.Count; }
        string SubLabel()
        {
            return SubName(SubNow());
        }

        bool menuOpen;
        int menuTab, menuIdx;
        bool menuOnTabs;   // 2.80.0: the highlight is on the Sound / Subtitles row

        void OpenMenu(int tab)
        {
            RefreshTracks();
            menuOpen = true;
            menuTab = tab;
            menuOnTabs = false;
            menuIdx = tab == 0 ? AudioNow() : SubNow() + 1;
            Kick();
        }

        // 2.63.5 (Player): the Sound list ends with the audio renderer's and LAV Audio's own
        // settings panels, for trying bitstream settings while the film plays.
#if PLAYER
        static readonly string[] AudioPanels = { "Audio renderer settings (MPC-BE)...", "LAV Audio settings..." };
#else
        static readonly string[] AudioPanels = new string[0];
#endif

        int MenuCount() { return menuTab == 0 ? audioNames.Count + AudioPanels.Length : subNames.Count + extSubs.Count + 1; }

        // 2.80.0: TV-style: Up from the first line goes to the Sound / Subtitles row, where
        // Left / Right picks the tab (Left = Sound, Right = Subtitles, so a doubled key press
        // cannot flip it back); Down or Enter goes back into the list.
        bool MenuKey(Keys k)
        {
            int n = MenuCount();
            if (menuOnTabs)
            {
                switch (k)
                {
                    case Keys.Left: case Keys.A: SetMenuTab(0); break;
                    case Keys.Right: case Keys.S: SetMenuTab(1); break;
                    case Keys.Down: case Keys.Enter: case Keys.Space: menuOnTabs = false; break;
                    case Keys.Escape: case Keys.Back: case Keys.BrowserBack: case Keys.F4: case Keys.T: case Keys.Apps:
                        menuOpen = false; break;
                    default: return true;
                }
                Kick();
                return true;
            }
            switch (k)
            {
                case Keys.Up: if (menuIdx > 0) menuIdx--; else menuOnTabs = true; break;
                case Keys.Down: if (menuIdx < n - 1) menuIdx++; break;
                case Keys.A: SetMenuTab(0); break;
                case Keys.S: SetMenuTab(1); break;
                case Keys.Enter: case Keys.Space: UseTrack(); menuOpen = false; ShowBar(4000); break;
                case Keys.Escape: case Keys.Back: case Keys.BrowserBack: case Keys.F4: case Keys.T: case Keys.Apps:
                    menuOpen = false; break;
                default: return true;   // nothing else while the list is up
            }
            Kick();
            return true;
        }

        void SetMenuTab(int t)
        {
            if (menuTab == t) return;
            menuTab = t;
            menuIdx = menuTab == 0 ? AudioNow() : SubNow() + 1;
        }

        void UseTrack()
        {
            Movie m = playing;
            if (menuTab == 0 && menuIdx >= audioNames.Count && menuIdx < audioNames.Count + AudioPanels.Length)
            {
                AudioPanel(menuIdx - audioNames.Count);
                return;
            }
            if (menuTab == 0)
            {
                if (menuIdx < 0 || menuIdx >= audioNames.Count || menuIdx == AudioNow()) return;
                audioCur = menuIdx;
                Engine.Cmd("{\"a\":\"track\",\"index\":" + menuIdx.ToString(CultureInfo.InvariantCulture) + "}");
                Say("Sound: " + audioNames[menuIdx], 3000);
                if (audioPlex && m != null && curVer != null && curVer.PartId > 0)
                    RememberInPlex(m, "audioStreamID=" + Embedded(curVer.Audios)[menuIdx].Id.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                int s = menuIdx - 1;
                if (s == SubNow()) return;
                if (s >= subNames.Count)
                {
                    // 1.4.0: a separate subtitle file. The film's own track (if one is on) goes
                    // off first; the file is fetched from Plex and shown when it arrives.
                    int x = s - subNames.Count;
                    if (x >= extSubs.Count) return;
                    if (extCur < 0 && SubNow() >= 0) Engine.Cmd("{\"a\":\"subtrack\",\"index\":-1}");
                    subCur = -1; engSub = -1;
                    extCur = x; extFile = null;
                    Say("Subtitles: loading " + extSubs[x].Name + "...", 3000);
                    LoadExtSub(x, true);
                    if (m != null && curVer != null && curVer.PartId > 0)
                        RememberInPlex(m, "subtitleStreamID=" + extSubs[x].Id.ToString(CultureInfo.InvariantCulture));
                    return;
                }
                if (extCur >= 0) { extCur = -1; extFile = null; SendExtSub(""); }
                subCur = s;
                if (s >= 0) Engine.Cmd("{\"a\":\"subvisible\",\"on\":1}");
                Engine.Cmd("{\"a\":\"subtrack\",\"index\":" + s.ToString(CultureInfo.InvariantCulture) + "}");
                engSub = s;
                Say(s < 0 ? "Subtitles Off" : "Subtitles: " + subNames[s], 3000);
                if (subPlex && m != null && curVer != null && curVer.PartId > 0)
                    RememberInPlex(m, "subtitleStreamID=" + (s < 0 ? "0" : Embedded(curVer.Subs)[s].Id.ToString(CultureInfo.InvariantCulture)));
            }
        }

        // 2.63.5: the filter's own panel (modal; the film keeps playing behind it). A change
        // to the renderer takes effect when the sound connects again, so the film is opened
        // again at the same spot after its panel closes. LAV Audio's changes are live.
        void AudioPanel(int f)
        {
            // 2.63.6: owned by the video window (the overlay never takes the keyboard) and
            // brought to the front with the keyboard while it is open.
            menuOpen = false;
            Kick();
            IntPtr owner = (video != null && video.IsHandleCreated) ? video.Handle : Handle;
            System.Windows.Forms.Timer front = new System.Windows.Forms.Timer();
            front.Interval = 150;
            int tries = 0;
            front.Tick += delegate
            {
                IntPtr h = OwnedPanel(owner);
                if (h != IntPtr.Zero && GetForegroundWindow() != h) { BringWindowToTop(h); SetForegroundWindow(h); }
                if ((h != IntPtr.Zero && GetForegroundWindow() == h) || ++tries > 40) front.Stop();
            };
            panelOpen = true;
            front.Start();
            int rc;
            try
            {
                rc = Engine.Cmd("{\"a\":\"props\",\"f\":" + f.ToString(CultureInfo.InvariantCulture) + ",\"hwnd\":" + owner.ToInt64().ToString(CultureInfo.InvariantCulture) + "}");
            }
            finally { front.Stop(); front.Dispose(); panelOpen = false; }
            if (owner == (video != null && video.IsHandleCreated ? video.Handle : IntPtr.Zero)) { SetForegroundWindow(owner); video.Activate(); }
            if (rc != 0) { Say("That settings panel could not be opened (0x" + rc.ToString("X8", CultureInfo.InvariantCulture) + ")", 4000); return; }
            if (f != 0 || player == null || string.IsNullOrEmpty(curUrl)) return;
            long at = lastPos;
            Say("Applying the audio renderer settings...", 3000);
            lastMovePos = -1;
            lastMove = DateTime.Now;
            pushedGen = -1;
            if (OpenUrl(curUrl) == 0 && at > 0) Engine.Cmd("{\"a\":\"seek\",\"pos\":" + (at * 10000L).ToString(CultureInfo.InvariantCulture) + "}");
        }

        // The choice is kept by Plex for this film (its own apps start on it too).
        void RememberInPlex(Movie m, string what)
        {
            long part = curVer.PartId;
            Bg2(delegate { Plex.Http("PUT", Url(m.Srv, "/library/parts/" + part.ToString(CultureInfo.InvariantCulture) + "?" + what + "&allParts=1"), m.Srv.Token, 8000); }, delegate { });
        }

        // The engine's track list ("audio" or "subtitle"): names, and the one in use.
        static List<string> Tracks(string group, out int current)
        {
            current = -1;
            List<string> names = new List<string>();
            string j = Engine.Stats();
            int a = j.IndexOf("\"" + group + "\":{", StringComparison.Ordinal);
            if (a < 0) return names;
            int b = j.IndexOf("]}", a, StringComparison.Ordinal);
            string part = b > a ? j.Substring(a, b - a) : j.Substring(a);
            Match cm = Regex.Match(part, "\"current\":(-?\\d+)");
            if (cm.Success) int.TryParse(cm.Groups[1].Value, out current);
            string str = "\"((?:[^\"\\\\]|\\\\.)*)\"";
            foreach (Match m in Regex.Matches(part, "\\{\"i\":(\\d+),\"name\":" + str + ",\"lang\":" + str + ",\"codec\":" + str + ",\"active\":(\\d)\\}"))
            {
                string name = Regex.Unescape(m.Groups[2].Value).Trim();
                string lang = Regex.Unescape(m.Groups[3].Value).Trim();
                string codec = Regex.Unescape(m.Groups[4].Value).Trim();
                if (name.Length == 0) name = lang.Length > 0 ? lang : "Track " + (names.Count + 1).ToString(CultureInfo.InvariantCulture);
                if (codec.Length > 0 && name.IndexOf(codec, StringComparison.OrdinalIgnoreCase) < 0) name += " (" + codec + ")";
                if (group == "audio" && m.Groups[5].Value == "1" && current < 0) current = names.Count;
                names.Add(name);
            }
            return names;
        }

        // ---- artwork: logo and preview thumbnails ------------------------------------------
        sealed class Bif { public long[] Ms; public int[] Off; public byte[] Data; }
        volatile Bif bif;
        Image bifImg;
        int bifImgIdx = -1;

        void LoadArtwork(Movie m, Ver v)
        {
            if (m == null || m.Srv == null) return;
            Server sv = m.Srv;
            string logo = m.Logo;
            long part = v != null && v.Indexes ? v.PartId : 0;
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (logo.Length > 0)
                {
                    try
                    {
                        byte[] b = Plex.Bytes(sv.Uri + "/photo/:/transcode?width=900&height=220&format=png&url=" + Uri.EscapeDataString(logo)
                            + "&X-Plex-Token=" + Uri.EscapeDataString(sv.Token), 15000);
                        Image im;
                        using (MemoryStream ms = new MemoryStream(b)) using (Image tmp = Image.FromStream(ms)) im = new Bitmap(tmp);
                        if (playing == m) logoImg = im;
                    }
                    catch (Exception) { }
                }
                if (part > 0)
                {
                    try
                    {
                        byte[] b = Plex.Bytes(sv.Uri + "/library/parts/" + part.ToString(CultureInfo.InvariantCulture) + "/indexes/sd?X-Plex-Token=" + Uri.EscapeDataString(sv.Token), 180000);
                        Bif x = ParseBif(b);
                        if (x != null && playing == m) bif = x;
                    }
                    catch (Exception) { }
                }
            });
        }

        static Bif ParseBif(byte[] b)
        {
            if (b == null || b.Length < 72 || b[0] != 0x89 || b[1] != (byte)'B' || b[2] != (byte)'I' || b[3] != (byte)'F') return null;
            int count = BitConverter.ToInt32(b, 12);
            long interval = BitConverter.ToUInt32(b, 16);
            if (interval == 0) interval = 1000;
            if (count <= 0 || 64L + (count + 1L) * 8 > b.Length) return null;
            Bif x = new Bif { Ms = new long[count], Off = new int[count + 1], Data = b };
            for (int i = 0; i <= count; i++)
            {
                long off = BitConverter.ToUInt32(b, 64 + i * 8 + 4);
                x.Off[i] = (int)Math.Min(off, b.Length);
                if (i < count) x.Ms[i] = BitConverter.ToUInt32(b, 64 + i * 8) * interval;
            }
            return x;
        }

        Image PreviewAt(long ms)
        {
            Bif x = bif;
            if (x == null) return null;
            int lo = 0, hi = x.Ms.Length - 1, i = 0;
            while (lo <= hi) { int mid = (lo + hi) / 2; if (x.Ms[mid] <= ms) { i = mid; lo = mid + 1; } else hi = mid - 1; }
            if (i == bifImgIdx) return bifImg;
            try
            {
                int len = x.Off[i + 1] - x.Off[i];
                if (len <= 0) return bifImg;
                using (MemoryStream s = new MemoryStream(x.Data, x.Off[i], len)) using (Image tmp = Image.FromStream(s))
                {
                    Image im = new Bitmap(tmp);
                    if (bifImg != null) bifImg.Dispose();
                    bifImg = im;
                    bifImgIdx = i;
                }
            }
            catch (Exception) { }
            return bifImg;
        }

        // ---- drawing the on-screen display (1920 x 1080 units) ---------------------------
        // 2.104.0: only the bottom bar is up (the overlay's once-a-second repaint can stay inside it)
        bool OverlayBarOnly()
        {
            DateTime now = DateTime.Now;
            return BarOn() && !caEdit && !menuOpen && now >= msgUntil && now >= rateUntil && !(depthOpen && now < depthUntil) && !(dbleOpen && now < dbleUntil) && !(eblOpen && now < eblUntil)
                && !(capturing && now < capUntil) && !avrMenu && !VolumeOn();
        }

        void DrawOverlay(Graphics g, Size size)
        {
            float sc = size.Height / 1080f;
            float scx = sc / LensSqueeze();   // 2.105.1: squeezed for the lens; the bar still spans the width
            float W = size.Width / scx;
            g.ScaleTransform(scx, sc);
            g.SmoothingMode = SmoothingMode.None;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            try
            {
                if (BarOn()) DrawBar(g, W);
                if (menuOpen) DrawMenu(g, W);
                if (DateTime.Now < msgUntil) DrawMsg(g, W);
                if (DateTime.Now < rateUntil) DrawRateCard(g, W);   // 2.106.1
                if (depthOpen && DateTime.Now < depthUntil && PHost != null) DrawBeeBar(g, W);   // 2.95.0
                if (dbleOpen && DateTime.Now < dbleUntil) DrawDbleBar(g, W);   // 2.101.0
                if (eblOpen && DateTime.Now < eblUntil) DrawEblBar(g, W);   // 2.202.0
                if (capturing && DateTime.Now < capUntil) DrawCapCard(g, W);
                if (caEdit) DrawCaEdit(g, W);   // 2.157.0
            }
            catch (Exception) { }
        }

        static void TxtR(Graphics g, string s, float size, bool bold, Color c, float right, float y)
        {
            Font f = FontC(size, bold);
            using (SolidBrush b = new SolidBrush(c))
            {
                SizeF z = g.MeasureString(s, f);
                g.DrawString(s, f, b, right - z.Width, y);
            }
        }

        void DrawBar(Graphics g, float W)
        {
            Movie m = playing;
            long pos = PosMs(), dur = DurMs();
            const float H = 250;
            float top = 1080 - H;
            using (SolidBrush b = new SolidBrush(Bg)) g.FillRectangle(b, 0, top, W, H);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(70, 73, 80))) g.FillRectangle(b, 0, top, W, 2);
            float x0 = 60, right = W - 60;
            // Poster
            RectangleF pr = new RectangleF(x0, top + 28, 126, 189);
            Image post = Img(m, m.Thumb, 252, 378);
            if (post != null) DrawFit(g, post, pr);
            else using (SolidBrush b = new SolidBrush(Card)) g.FillRectangle(b, pr);
            float x = pr.Right + 36;
            // Right block: state and end time, the chapter's picture left of it
            string state = paused ? "Paused" : (PreviewOn() ? "Going to " + Clock(seekTarget / 10000) : "Playing");
            TxtR(g, state, 30, true, paused ? Yellow : Color.White, right, top + 26);
            if (dur > 0) TxtR(g, "Ends at " + DateTime.Now.AddMilliseconds(Math.Max(0, dur - pos)).ToString("h:mm tt", CultureInfo.InvariantCulture), 24, false, Grey, right, top + 72);
            float titleRight = right - 330;
            int ci = ChapterAt(m, pos);
            if (ci >= 0)
            {
                Image ct = Img(m, m.Chapters[ci].Thumb, 384, 216);
                if (ct != null)
                {
                    RectangleF cr = new RectangleF(right - 330 - 192, top + 26, 192, 108);
                    DrawFit(g, ct, cr);
                    titleRight = cr.Left - 24;
                }
            }
            // Title: Plex's logo, or the name
            Image logo = logoImg;
            if (logo != null && logo.Height > 0)
            {
                float lh = 66, lw = lh * logo.Width / logo.Height;
                if (lw > Math.Min(560, titleRight - x)) { lw = Math.Min(560, titleRight - x); lh = lw * logo.Height / logo.Width; }
                DrawFit(g, logo, new RectangleF(x, top + 26 + (66 - lh) / 2, lw, lh));
            }
            else TextBox(g, m.Title + (m.Year > 0 ? "  (" + m.Year.ToString(CultureInfo.InvariantCulture) + ")" : ""), 34, true, Color.White, new RectangleF(x, top + 24, titleRight - x, 50));
            if (ci >= 0)
            {
                Chap c = m.Chapters[ci];
                string cl = "Chapter " + (ci + 1).ToString(CultureInfo.InvariantCulture) + " of " + m.Chapters.Count.ToString(CultureInfo.InvariantCulture);
                if (c.Title.Length > 0 && !c.Title.StartsWith("Chapter", StringComparison.OrdinalIgnoreCase)) cl += "   \u00b7   " + c.Title;
                TextBox(g, cl, 24, false, Grey, new RectangleF(x, top + 98, titleRight - x, 34));
            }
            // Progress bar with the chapter marks
            float by = top + 150, bx = x, bw = right - x;
            float frac = dur > 0 ? Math.Min(1f, (float)pos / dur) : 0f;
            using (SolidBrush b = new SolidBrush(Dim)) g.FillRectangle(b, bx, by, bw, 10);
            using (SolidBrush b = new SolidBrush(Yellow)) g.FillRectangle(b, bx, by, bw * frac, 10);
            if (dur > 0)
                using (SolidBrush b = new SolidBrush(Bg))
                    foreach (Chap c in m.Chapters)
                        if (c.Start > 0 && c.Start < dur) g.FillRectangle(b, bx + bw * c.Start / dur - 1, by, 3, 10);
            if (PreviewOn())
                using (SolidBrush b = new SolidBrush(Color.White)) g.FillRectangle(b, bx + bw * frac - 2, by - 8, 5, 26);
            Txt(g, Clock(pos), 26, true, Color.White, bx, by + 22);
            if (dur > 0) TxtR(g, "-" + Clock(Math.Max(0, dur - pos)), 26, true, Color.White, right, by + 22);
            using (Font f = F(22, false)) using (SolidBrush b = new SolidBrush(Grey)) using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                string rx = "";
                g.DrawString("Sound: " + AudioLabel() + "      Subtitles: " + SubLabel() + rx, f, b, new RectangleF(bx + 200, by + 26, bw - 400, 32), sf);
            }
            // The picture where a skip lands (Plex's preview thumbnails)
            if (PreviewOn())
            {
                Image pv = PreviewAt(seekTarget / 10000);
                if (pv != null && pv.Width > 0)
                {
                    float pw = 384, ph = pw * pv.Height / pv.Width;
                    float px = Math.Max(20, Math.Min(W - pw - 20, bx + bw * frac - pw / 2)), py = top - ph - 28;
                    g.DrawImage(pv, new RectangleF(px, py, pw, ph));
                    using (Pen p = new Pen(Color.White, 3)) g.DrawRectangle(p, px - 1.5f, py - 1.5f, pw + 3, ph + 3);
                }
            }
        }

        void DrawMenu(Graphics g, float W)
        {
            int n = MenuCount();
            const float mw = 980, row = 58;
            int vis = Math.Min(Math.Max(n, 1), 10);
            float mh = 150 + vis * row + 70;
            float mx = (W - mw) / 2, my = Math.Max(40, (1080 - 250 - mh) / 2);
            using (SolidBrush b = new SolidBrush(Bg)) g.FillRectangle(b, mx, my, mw, mh);
            using (Pen p = new Pen(Color.FromArgb(70, 73, 80), 2)) g.DrawRectangle(p, mx, my, mw, mh);
            string[] tabs = { "Sound", "Subtitles" };
            float tx = mx + 40;
            using (Font f = F(30, true))
                for (int i = 0; i < 2; i++)
                {
                    SizeF z = g.MeasureString(tabs[i], f);
                    using (SolidBrush b = new SolidBrush(i == menuTab ? Color.White : Grey)) g.DrawString(tabs[i], f, b, tx, my + 30);
                    if (i == menuTab) using (SolidBrush y = new SolidBrush(Yellow)) g.FillRectangle(y, tx + 4, my + 74, z.Width - 8, 4);
                    if (menuOnTabs && i == menuTab) Focus(g, new RectangleF(tx - 14, my + 22, z.Width + 28, 64));   // 2.80.0
                    tx += z.Width + 48;
                }
            int cur = menuTab == 0 ? AudioNow() : SubNow() + 1;
            int first = Math.Max(0, Math.Min(menuIdx - vis / 2, n - vis));
            for (int r = 0; r < vis && first + r < n; r++)
            {
                int i = first + r;
                string name = menuTab == 0 ? (i < audioNames.Count ? audioNames[i] : AudioPanels[i - audioNames.Count]) : (i == 0 ? "Off" : SubLabelAt(i - 1));
                float ry = my + 110 + r * row;
                RectangleF rr = new RectangleF(mx + 30, ry, mw - 60, row - 8);
                bool sel = i == menuIdx && !menuOnTabs;
                if (sel) FillCard(g, rr);
                if (i == cur) Txt(g, "\u25CF", 22, false, Yellow, rr.X + 12, ry + 10);
                TextBox(g, name, 26, i == cur, sel ? Color.White : Color.FromArgb(220, 222, 226), new RectangleF(rr.X + 48, ry + 6, rr.Width - 60, row - 10));
                if (sel) Focus(g, rr);
            }
            if (n == 0) Txt(g, "No tracks found yet", 26, false, Grey, mx + 78, my + 116);
            Txt(g, menuOnTabs ? "Left / Right: Sound / Subtitles    Down: the list    Back: close" : "Up / Down: choose    Enter: use    Up at the top: Sound / Subtitles    Back: close", 20, false, Grey, mx + 40, my + mh - 50);
        }

        // 2.95.0: the ClipBee logo: a bee in a yellow honeycomb cell with a white edge (h = its height)
        static readonly Color BeeYellow = Color.FromArgb(255, 198, 26), BeeInk = Color.FromArgb(21, 20, 23);
        internal static void DrawBee(Graphics g, float x, float y, float h)
        {
            float R = h / 2, cx = x + 0.866f * R, cy = y + R;
            Func<float, PointF[]> hex = delegate(float r)
            {
                PointF[] p = new PointF[6];
                for (int i = 0; i < 6; i++) { double a = Math.PI / 180 * (60 * i - 90); p[i] = new PointF(cx + r * (float)Math.Cos(a), cy + r * (float)Math.Sin(a)); }
                return p;
            };
            using (SolidBrush w = new SolidBrush(Color.White)) g.FillPolygon(w, hex(R));
            using (SolidBrush yb = new SolidBrush(BeeYellow)) g.FillPolygon(yb, hex(R * 0.84f));
            using (SolidBrush w = new SolidBrush(Color.White))
            {
                g.FillEllipse(w, cx - R * 0.66f, cy - R * 0.56f, R * 0.56f, R * 0.38f);
                g.FillEllipse(w, cx + R * 0.10f, cy - R * 0.56f, R * 0.56f, R * 0.38f);
            }
            using (SolidBrush k = new SolidBrush(BeeInk))
            {
                g.FillEllipse(k, cx - R * 0.30f, cy - R * 0.22f, R * 0.60f, R * 0.92f);
                g.FillEllipse(k, cx - R * 0.15f, cy - R * 0.50f, R * 0.30f, R * 0.30f);
            }
            using (SolidBrush yb = new SolidBrush(BeeYellow))
            {
                g.FillRectangle(yb, cx - R * 0.34f, cy + R * 0.06f, R * 0.68f, R * 0.11f);
                g.FillRectangle(yb, cx - R * 0.34f, cy + R * 0.30f, R * 0.68f, R * 0.11f);
            }
        }

        // 2.95.0: the ClipBee bar while watching, in the info banner's look: a dark panel along
        // the top with a red line under it, the logo, a red heading, the level in a white-edged
        // badge, a yellow track with 25 marked as recommended, and the keys.
        // 2.95.1: half size, centred at the top (drawn at full size into a half-size transform)
        void DrawBeeBar(Graphics g, float W)
        {
            const float BW = 1880, Scale = 0.5f;
            GraphicsState st = g.Save();
            try
            {
                g.TranslateTransform((W - BW * Scale) / 2, 0);
                g.ScaleTransform(Scale, Scale);
                DrawBeeBarFull(g, BW);
            }
            finally { g.Restore(st); }
        }
        void DrawBeeBarFull(Graphics g, float W)
        {
            int v = PHost.DepthLevel();
            const float H = 150;
            // 2.120.0: the panel and accent follow the theme (the ClipBee yellow stays)
            using (SolidBrush b = new SolidBrush(Bg)) g.FillRectangle(b, 0, 0, W, H);
            using (SolidBrush b = new SolidBrush(Yellow)) g.FillRectangle(b, 0, H - 5, W, 5);
            float x = 56;
            DrawBee(g, x, 30, 86);
            x += 100 + 30;
            using (SolidBrush b = new SolidBrush(Yellow)) g.FillPolygon(b, new[] { new PointF(x, 60), new PointF(x + 14, 70), new PointF(x, 80) });
            Txt(g, "CLIPBEE", 30, true, Yellow, x + 24, 49);
            x += 24 + 170;
            // the level, in a badge like the banner's
            string vt = v == 0 ? "Off" : v.ToString(CultureInfo.InvariantCulture);
            RectangleF bd = new RectangleF(x, 34, 130, 76);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(74, 79, 92))) g.FillRectangle(b, bd);
            using (Pen p = new Pen(Color.White, 4)) g.DrawRectangle(p, bd.X, bd.Y, bd.Width, bd.Height);
            using (Font f = F(44, true)) using (SolidBrush b = new SolidBrush(Color.White)) using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(vt, f, b, bd, sf);
            x += 130 + 50;
            // the track
            float tw = Math.Max(300, W - x - 560), ty = 62, th = 20;
            using (SolidBrush b = new SolidBrush(Color.FromArgb(45, 46, 53))) g.FillRectangle(b, x, ty, tw, th);
            using (SolidBrush b = new SolidBrush(BeeYellow)) g.FillRectangle(b, x, ty, tw * v / 100f, th);
            using (Pen p = new Pen(Color.White, 3)) g.DrawRectangle(p, x, ty, tw, th);
            float kx = x + tw * v / 100f;
            using (SolidBrush b = new SolidBrush(Color.White)) g.FillEllipse(b, kx - 18, ty + th / 2 - 18, 36, 36);
            using (SolidBrush b = new SolidBrush(BeeInk)) g.FillEllipse(b, kx - 11, ty + th / 2 - 11, 22, 22);
            using (SolidBrush b = new SolidBrush(Color.White)) g.FillEllipse(b, kx - 8, ty + th / 2 - 8, 16, 16);
            // marks under it: Off, 25 recommended, 50, 100
            float rx = x + tw * 0.25f;
            using (SolidBrush b = new SolidBrush(BeeYellow)) g.FillPolygon(b, new[] { new PointF(rx, ty + th + 6), new PointF(rx - 9, ty + th + 18), new PointF(rx + 9, ty + th + 18) });
            Txt(g, "Off", 20, false, Grey, x - 4, ty + th + 14);
            Txt(g, "25 recommended", 20, true, BeeYellow, rx - 70, ty + th + 20);
            Txt(g, "50", 20, false, Grey, x + tw * 0.5f - 12, ty + th + 14);
            Txt(g, "100", 20, false, Grey, x + tw - 34, ty + th + 14);
            x += tw + 50;
            Txt(g, "\u25c0 \u25b6  adjust", 28, true, Color.White, x, 52);
            Txt(g, "Down closes", 28, true, Color.White, x + 230, 52);
        }

        // 2.101.0: the DBLE strength bar, in the ClipBee bar's look (half size, centred at the top).
        void DrawDbleBar(Graphics g, float W)
        {
            const float BW = 1880, Scale = 0.5f;
            GraphicsState st = g.Save();
            try
            {
                g.TranslateTransform((W - BW * Scale) / 2, 0);
                g.ScaleTransform(Scale, Scale);
                DrawDbleBarFull(g, BW);
            }
            finally { g.Restore(st); }
        }
        // 2.102.0: drawn dim (nothing above about 20% signal), so the bar's own pixels don't
        // count toward the Titan's DBLE and move the laser while it is being adjusted.
        static readonly Color DimWhite = Color.FromArgb(52, 52, 52), DimYellow = Color.FromArgb(54, 44, 6);
        void DrawDbleBarFull(Graphics g, float W)
        {
            int rows = DetRows();
            if (detRow >= rows) detRow = 0;
            float H = 250 + (rows - 2) * 86;   // 2.144.0
            using (SolidBrush b = new SolidBrush(Color.FromArgb(8, 8, 10))) g.FillRectangle(b, 0, 0, W, H);
            using (SolidBrush b = new SolidBrush(DimYellow)) g.FillRectangle(b, 0, H - 5, W, 5);
            Txt(g, ClipBitWhy().ToUpperInvariant(), 26, true, ClipBitState() != 0 ? DimYellow : DimWhite, 56, 16);
            Txt(g, "◀ ▶  adjust     ▲ ▼  row     OK closes", 24, true, DimWhite, W - 620, 18);
            for (int r = 0; r < rows; r++)
            {
                int v = r == 0 ? DetDetail() : r == 1 ? DetGrain() : RifePct();
                bool sel = r == detRow;
                float y = 70 + r * 86, x = 56;
                Color ink = sel ? DimWhite : Color.FromArgb(34, 34, 36);
                if (sel) using (SolidBrush b = new SolidBrush(DimYellow)) g.FillPolygon(b, new[] { new PointF(x, y + 24), new PointF(x + 14, y + 34), new PointF(x, y + 44) });
                Txt(g, r == 0 ? "DETAIL" : r == 1 ? "GRAIN" : "RIFE", 30, true, sel ? DimYellow : ink, x + 24, y + 13);
                x += 24 + 200;
                RectangleF bd = new RectangleF(x, y, 120, 66);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(24, 25, 30))) g.FillRectangle(b, bd);
                using (Pen p = new Pen(ink, sel ? 4 : 2)) g.DrawRectangle(p, bd.X, bd.Y, bd.Width, bd.Height);
                using (Font f = F(40, true)) using (SolidBrush b = new SolidBrush(ink)) using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(v == 0 ? "Off" : v.ToString(CultureInfo.InvariantCulture) + (r == 2 ? "%" : ""), f, b, bd, sf);
                x += 120 + 50;
                float tw = W - x - 80, ty = y + 23, th = 20;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(18, 18, 22))) g.FillRectangle(b, x, ty, tw, th);
                using (SolidBrush b = new SolidBrush(sel ? DimYellow : Color.FromArgb(30, 26, 8))) g.FillRectangle(b, x, ty, tw * v / 100f, th);
                using (Pen p = new Pen(ink, 3)) g.DrawRectangle(p, x, ty, tw, th);
                if (sel)
                {
                    float kx = x + tw * v / 100f;
                    using (SolidBrush b = new SolidBrush(DimWhite)) g.FillEllipse(b, kx - 18, ty + th / 2 - 18, 36, 36);
                    using (SolidBrush b = new SolidBrush(BeeInk)) g.FillEllipse(b, kx - 11, ty + th / 2 - 11, 22, 22);
                    using (SolidBrush b = new SolidBrush(DimWhite)) g.FillEllipse(b, kx - 8, ty + th / 2 - 8, 16, 16);
                }
            }
        }

        void DrawMsg(Graphics g, float W)
        {
            using (Font f = F(30, false))
            {
                SizeF z = g.MeasureString(msgText, f);
                float w = Math.Min(W - 80, z.Width + 64), h = z.Height + 28;
                float x = (W - w) / 2, y = 60;
                using (SolidBrush b = new SolidBrush(Bg)) g.FillRectangle(b, x, y, w, h);
                using (Pen p = new Pen(laserGrey ? Color.FromArgb(45, 45, 45) : Color.FromArgb(150, 150, 150), 2)) g.DrawRectangle(p, x, y, w, h);
                using (SolidBrush b = new SolidBrush(laserGrey ? Color.FromArgb(90, 90, 90) : Color.FromArgb(242, 242, 242))) using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.Trimming = StringTrimming.EllipsisCharacter;
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    g.DrawString(msgText, f, b, new RectangleF(x, y, w, h), sf);
                }
            }
        }

        // The on-screen display: a see-through window over the picture, shown only while
        // there is something on it (so the picture is presented on its own the rest of the time).
        sealed class Overlay : Form
        {
            static readonly Color KeyColor = Color.FromArgb(1, 0, 1);
            readonly MediaPlayer owner;
            readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
            bool owned;
            public Overlay(MediaPlayer owner)
            {
                this.owner = owner;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                TopMost = true;
                BackColor = KeyColor;
                TransparencyKey = KeyColor;
                DoubleBuffered = true;
                tick.Interval = 250;
                tick.Tick += delegate { Tick(); };
                tick.Start();
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x20; return cp; }   // no activate, tool window, clicks pass through
            }
            // 2.157.2: the colour fringe panel takes mouse clicks; otherwise clicks pass through
            [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
            [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
            bool clickable;
            void SetClickable(bool on)
            {
                if (on == clickable || !IsHandleCreated) return;
                clickable = on;
                int ex = GetWindowLong(Handle, -20);
                SetWindowLong(Handle, -20, on ? (ex & ~0x20) : (ex | 0x20));
            }
            PointF Layout(Point p)
            {
                float sc = Math.Max(1, ClientSize.Height) / 1080f;
                return new PointF(p.X / (sc / owner.LensSqueeze()), p.Y / sc);
            }
            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                if (owner.caEdit) owner.CaClick(Layout(e.Location), e.Button == MouseButtons.Right);
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (owner.caEdit) owner.CaHover(Layout(e.Location));
            }
            static Rectangle Picture(Form v) { return v.RectangleToScreen(v.ClientRectangle); }
            public void Kick()
            {
                Form v = owner.video;
                SetClickable(owner.caEdit);
                if (v == null || !v.Visible || !owner.OverlayWanted()) { if (Visible) BlankHide(); return; }
                Rectangle vr = Picture(v);   // 1.4.0: the picture area (inside the frame when windowed)
                if (Bounds != vr) Bounds = vr;
                if (TopMost != v.TopMost) TopMost = v.TopMost;   // 1.4.0: windowed, it stays with its window only
                bool shown = false;
                if (!owned) { owned = true; Show(v); shown = true; } else if (!Visible) { Show(); shown = true; }
                // 2.63.7: showing a TopMost form can still activate it, and the overlay never
                // takes keys: the keyboard goes back to the video window.
                if (shown && IsHandleCreated && GetForegroundWindow() == Handle) { SetForegroundWindow(v.Handle); v.Activate(); }
                Invalidate();
                if (shown) Update();   // 2.199.7: painted at once, not after the window is already up
            }
            // 2.199.7: the window keeps its last picture while hidden, and showing it again put that up for a moment
            // (the first volume press in Video Processor flashed the last card shown, e.g. Info or the source card,
            // before the volume card): it is cleared to see-through before it hides
            bool blanking;
            public void BlankHide()
            {
                try { blanking = true; Invalidate(); Update(); } catch (Exception) { }
                finally { blanking = false; }
                Hide();
            }
            // 2.104.0: the 250 ms tick only keeps it shown or hidden; it repaints once a second
            // (the clock and position), and only the bottom bar's strip when that is all that
            // shows. Keys (Kick) still repaint at once. Before, the whole 4K window was cleared
            // and drawn four times a second.
            int tickN;
            void Tick()
            {
                Form v = owner.video;
                if (v == null || !v.Visible || !owner.OverlayWanted()) { if (Visible) BlankHide(); return; }
                if (!Visible || Bounds != Picture(v)) { Kick(); return; }
                if (++tickN % 4 != 0) return;
                if (owner.OverlayBarOnly() && owner.GeoPts() == null && owner.CaPts() == null)   // 2.108.0: bent (2.157.4: or fringe-corrected), it repaints whole
                {
                    float sc = ClientSize.Height / 1080f;
                    int top = (int)Math.Floor((1080 - 252) * sc);
                    Invalidate(new Rectangle(0, top, ClientSize.Width, ClientSize.Height - top));
                }
                else Invalidate();
            }
            protected override void OnPaintBackground(PaintEventArgs e) { }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (blanking) { e.Graphics.Clear(KeyColor); return; }   // 2.199.7
                int[] gp = owner.GeoPts();   // 2.108.0: bent like the film under it
                int[] cp = owner.CaPts();   // 2.157.4: and the lens colour fringe
                if ((gp != null || cp != null) && ClientSize.Width > 16 && ClientSize.Height > 16)
                {
                    try
                    {
                        using (Bitmap flat = new Bitmap(ClientSize.Width, ClientSize.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                        {
                            using (Graphics fg = Graphics.FromImage(flat)) { fg.Clear(KeyColor); owner.DrawOverlay(fg, ClientSize); }
                            Bitmap bent = gp != null ? GeoBend(flat, gp, KeyColor.ToArgb()) : null;
                            try
                            {
                                Bitmap shown = bent ?? flat;
                                if (cp != null) using (Bitmap sh = CaShift(shown, cp, KeyColor.ToArgb())) e.Graphics.DrawImageUnscaled(sh, 0, 0);
                                else e.Graphics.DrawImageUnscaled(shown, 0, 0);
                            }
                            finally { if (bent != null) bent.Dispose(); }
                        }
                        return;
                    }
                    catch (Exception) { }
                }
                e.Graphics.Clear(KeyColor);   // honours the clip: only the area being repainted
                owner.DrawOverlay(e.Graphics, ClientSize);
            }
        }

        public void ExitToProcessor() { Quit(); }

        // 2.53.1: shutting down never hangs: the engine gets 3 seconds to stop, then the
        // process ends regardless.
        bool quitting;
        // 2.196.0: each close step with its time (crash.log, and the marker for the next start if this one never ends)
        static void CloseStep(string step)
        {
        }
        public void Quit()
        {
            if (quitting) return;
            quitting = true;
            CloseStep("start");
#if PLAYER
            // 2.70.0: why the player closed (Esc, the window closed, the source row...), in crash.log.
            try
            {
                System.Diagnostics.StackTrace tr = new System.Diagnostics.StackTrace(1, false);
                List<string> callers = new List<string>();
                for (int i = 0; i < tr.FrameCount && callers.Count < 6; i++)
                {
                    System.Reflection.MethodBase mb = tr.GetFrame(i).GetMethod();
                    if (mb != null) callers.Add(mb.DeclaringType.Name + "." + mb.Name);
                }
                PlayerProgram.LogCrash("closed (normal quit) from " + string.Join(" < ", callers.ToArray()), null);
            }
            catch (Exception) { }
#endif
#if PLAYER
            CloseStep("display mode back (frame rate matching)");
            try { FrmRestore(); } catch (Exception) { }
#endif
            CloseStep("hide the windows");
            try { if (video != null) video.Hide(); Hide(); } catch (Exception) { }
#if PLAYER
            try { if (backdrop != null) backdrop.Hide(); } catch (Exception) { }
#endif
            Thread dog = new Thread(delegate() { Thread.Sleep(5000); CloseStep("5 s close watchdog: exit"); Environment.Exit(0); });
            dog.IsBackground = true;
            dog.Start();
            // 2.72.0: if even that cannot finish (a driver call that never returns), the process
            // is ended outright, so it never stays behind holding the capture card or the sound.
            Thread dog2 = new Thread(delegate() { Thread.Sleep(9000); CloseStep("9 s close watchdog: the process is ended"); try { Process.GetCurrentProcess().Kill(); } catch (Exception) { } });
            dog2.IsBackground = true;
            dog2.Start();
#if PLAYER
            CloseStep("the projector's laser back");
            LaserOnAtExit();   // 2.244.7
#endif
            // 2.55.0: tell Plex where you stopped (and watched at 90%).
            CloseStep("tell Plex where the film stopped");
            Movie m = playing;
            if (m != null && !lipSync && lastPos >= 0)
            {
                try
                {
                    long dur = Math.Max(lastDur, m.Duration);
                    Timeline(m, "stopped");
                    if (dur > 0 && lastPos >= dur * 0.9)
                        Plex.Http("GET", Url(m.Srv, "/:/scrobble?identifier=com.plexapp.plugins.library&key=" + m.Key), m.Srv.Token, 3000);
                }
                catch (Exception) { }
            }
            CloseStep("stop the film's graph");
            try { if (player != null) Engine.Cmd("{\"a\":\"stopgraph\"}"); } catch (Exception) { }
            CloseStep("engine shutdown");
            Engine.Shutdown();
            CloseStep("save ClipGuard settings");
            try { host.MediaClosed(); } catch (Exception) { }   // 2.54.0: ClipGuard saves its settings
            CloseStep("exit");
            try
            {
                string me = Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture);
                ProcessStartInfo si = new ProcessStartInfo("cmd.exe", "/c ping -n 5 127.0.0.1 >nul & taskkill /F /PID " + me + " >nul 2>&1") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
                Process.Start(si);
            }
            catch (Exception) { }
            Environment.Exit(0);
        }


        // ---- Unplugged's processing settings (2.53.1) ------------------------------------
        // A port of Unplugged's LoadSettingsIni + PushAll + PushLut (native_ui.cpp): the
        // rail values from %LOCALAPPDATA%\Unplugged\s3_shell.ini (and the active preset in
        // presets\*.ini), each row's built-in default where the file has none, sent to the
        // engine in one "set" the way Unplugged sends them. Read-only: nothing of
        // Unplugged's is written. The row table is generated from Unplugged's g_rows.
        static class UnpluggedSettings
        {
            sealed class R
            {
                public int Grp, Kind, Opt, NOpts, NoEng; public string Key; public double Mn, Mx, Val; public bool On; public int[] OptVals;
                public R(int grp, int kind, string key, double mn, double mx, double val, bool on, int opt, int nopts, int[] optvals, int noeng)
                { Grp = grp; Kind = kind; Key = key; Mn = mn; Mx = mx; Val = val; On = on; Opt = opt; NOpts = nopts; OptVals = optvals; NoEng = noeng; }
                public R Copy() { return (R)MemberwiseClone(); }
                public string File = "";
                public bool FromLut;   // 2.91.0: the value comes from the LUT's measured levels
            }

            static readonly R[] Rows = {
            new R(0,5,"pb.audioTrack",0.0,0.0,0.0,false,0,0,null,0),
            new R(0,2,"audio.mode",0.0,0.0,0.0,false,0,2,new[]{1,0},0),
            new R(0,1,"pb.audioDelay",-500.0,500.0,0.0,false,0,0,null,1),
            new R(0,7,"pb.subTrack",0.0,0.0,0.0,false,0,0,null,0),
            new R(1,3,"src.rescan",0.0,0.0,0.0,false,0,0,null,1),
            new R(1,3,"src.rename",0.0,0.0,0.0,false,0,0,null,1),
            new R(1,3,"src.setup",0.0,0.0,0.0,false,0,0,null,1),
            new R(2,0,"hdr.preferDoVi",0.0,0.0,0.0,true,0,0,null,0),
            new R(2,0,"hdr.convertToSdr",0.0,0.0,0.0,true,0,0,null,0),
            new R(2,1,"hdr.sdrNits",25.0,400.0,80.0,false,0,0,null,0),
            new R(2,2,"hdr.toneMapCurve",0.0,0.0,0.0,false,0,2,new[]{7,10},0),
            new R(2,1,"hdr.exposureTrim",-5.0,5.0,0.0,false,0,0,null,0),
            new R(2,1,"hdr.shadowLift",-5.0,5.0,0.0,false,0,0,null,0),
            new R(2,1,"hdr.punch",-5.0,5.0,0.0,false,0,0,null,0),
            new R(2,2,"hdr.outputGamut",0.0,0.0,0.0,false,0,2,new[]{0,1},0),
            new R(2,1,"hdr.gamutCap",0.2,1.0,1.0,false,0,0,null,0),
            new R(2,1,"hdr.hiDesat",0.0,1.0,0.0,false,0,0,null,0),
            new R(2,1,"hdr.titlePeak",100.0,4000.0,1000.0,false,0,0,null,0),
            new R(2,1,"hdr.softKnee",0.0,4.0,0.21,false,0,0,null,0),
            new R(2,1,"hdr.softKneeRatio",1.0,5.0,2.48,false,0,0,null,0),
            new R(2,1,"hdr.softKneeWidth",0.05,1.0,0.42,false,0,0,null,0),
            new R(2,0,"hdr.autoRefW",0.0,0.0,0.0,false,0,0,null,0),
            new R(2,1,"hdr.refWTgt",0.2,0.7,0.42,false,0,0,null,0),
            new R(2,1,"hdr.highlightNeutral",0.0,1.0,0.9,false,0,0,null,0),
            new R(2,1,"hdr.chromaExp",-1.0,3.5,1.35,false,0,0,null,0),
            new R(2,1,"hdr.gtBlend",0.0,1.0,0.6,false,0,0,null,0),
            new R(2,1,"hdr.gtFade",0.3,2.0,0.98,false,0,0,null,0),
            new R(2,1,"hdr.gtAdapt",0.0,1.0,0.25,false,0,0,null,0),
            new R(2,2,"hdr.gt7Dbg",0.0,0.0,0.0,false,0,5,null,0),
            new R(2,1,"hdr.gtAlpha",0.02,0.9,0.25,false,0,0,null,0),
            new R(2,1,"hdr.gtDesat",0.0,1.0,0.0,false,0,0,null,0),
            new R(2,1,"hdr.tmContrast",0.0,1.5,0.5,false,0,0,null,0),
            new R(2,1,"hdr.tmPivot",0.0,1.0,1.0,false,0,0,null,0),
            new R(2,2,"hdr.toggleDisplay",0.0,0.0,0.0,false,0,5,null,0),
            new R(2,1,"hdr.maxNits",10.0,1000.0,1000.0,false,0,0,null,0),
            new R(2,1,"hdr.blackNits",0.0,2.0,0.0,false,0,0,null,0),
            new R(2,1,"hdr.osdBright",0.0,100.0,0.0,false,0,0,null,0),
            new R(2,0,"postfx.sharpen",0.0,0.0,0.0,false,0,0,null,0),
            new R(2,1,"postfx.sharpenStr",0.3,1.5,1.0,false,0,0,null,0),
            new R(2,0,"postfx.deband",0.0,0.0,0.0,true,0,0,null,0),
            new R(2,1,"postfx.debandThresh",0.0,256.0,32.0,false,0,0,null,0),
            new R(2,1,"postfx.debandRange",1.0,64.0,16.0,false,0,0,null,0),
            new R(2,1,"postfx.debandIter",1.0,4.0,1.0,false,0,0,null,0),
            new R(2,1,"postfx.debandGrain",0.0,128.0,24.0,false,0,0,null,0),
            new R(3,0,"zion.enabled",0.0,0.0,0.0,true,0,0,null,0),
            new R(3,3,"zion.reset",0.0,0.0,0.0,false,0,0,null,1),
            new R(3,0,"zion.ctl",0.0,0.0,0.0,true,0,0,null,0),
            new R(3,2,"zion.toneMode",0.0,0.0,0.0,false,0,3,new[]{2,1,0},0),
            new R(3,1,"zion.shadowToe",0.0,0.4,0.0,false,0,0,null,0),
            new R(3,1,"zion.shadowDehaze",0.0,1.0,0.0,false,0,0,null,0),
            new R(3,1,"zion.gamma",0.5,1.5,1.0,false,0,0,null,0),
            new R(3,1,"zion.gammaTopUp",-0.5,0.5,0.0,false,0,0,null,0),
            new R(3,1,"zion.tgtMid",0.0,0.95,0.0,false,0,0,null,0),
            new R(3,1,"zion.highlight",-0.3,0.4,0.0,false,0,0,null,0),
            new R(3,1,"zion.highlightRolloffCtrl",-0.2,0.2,0.0,false,0,0,null,0),
            new R(3,2,"zion.chromaMode",0.0,0.0,0.0,false,0,3,null,1),
            new R(3,1,"zion.chN",1.0,1.3,1.08,false,0,0,null,0),
            new R(3,1,"zion.chF",1.0,1.3,1.15,false,0,0,null,0),
            new R(3,1,"zion.knee",0.1,0.9,0.45,false,0,0,null,0),
            new R(3,1,"zion.skin",0.5,1.0,0.95,false,0,0,null,0),
            new R(3,0,"zion.contrast",0.0,0.0,0.0,true,0,0,null,0),
            new R(3,1,"zion.contrastStrength",0.0,0.5,0.15,false,0,0,null,0),
            new R(3,1,"zion.contrastZoneLo",0.0,0.6,0.15,false,0,0,null,0),
            new R(3,1,"zion.contrastRatioCap",1.0,2.0,1.4,false,0,0,null,0),
            new R(3,1,"zion.contrastSkinProtect",0.0,1.0,0.65,false,0,0,null,0),
            new R(3,0,"hdr.hdrPass",0.0,0.0,0.0,false,0,0,null,0),
            new R(3,0,"zion.debugCopyShaders",0.0,0.0,0.0,false,0,0,null,0),
            new R(3,0,"zion.debugFrameLog",0.0,0.0,0.0,false,0,0,null,0),
            new R(3,0,"zion.contrastDebugVis",0.0,0.0,0.0,false,0,0,null,0),
            new R(3,0,"zion.barsRepaint",0.0,0.0,0.0,false,0,0,null,0),
            new R(3,0,"zion.barsHighlight",0.0,0.0,0.0,false,0,0,null,0),
            new R(3,0,"zion.skyEnabled",0.0,0.0,0.0,false,0,0,null,0),
            new R(3,1,"zion.skyStrength",0.0,1.0,0.6,false,0,0,null,0),
            new R(3,0,"zion.skyOverlay",0.0,0.0,0.0,false,0,0,null,0),
            new R(3,0,"zion.personEnabled",0.0,0.0,0.0,false,0,0,null,0),
            new R(3,1,"zion.personStrength",0.0,1.0,1.0,false,0,0,null,0),
            new R(3,0,"zion.personOverlay",0.0,0.0,0.0,false,0,0,null,0),
            new R(3,1,"zion.skinPreserve",0.0,1.0,0.0,false,0,0,null,0),
            new R(4,0,"out.useD3D11",0.0,0.0,0.0,true,0,0,null,0),
            new R(4,2,"out.texFormat",0.0,0.0,0.0,false,2,3,new[]{8,10,16},0),   // 2.246.0: no Auto any more: missing or 0 (Auto, also copied from Unplugged) = 16-bit float
            new R(4,0,"out.vpNV12",0.0,0.0,0.0,true,0,0,null,0),
            new R(4,0,"out.vpP01x",0.0,0.0,0.0,true,0,0,null,0),
            new R(4,0,"out.vpYUY2",0.0,0.0,0.0,true,0,0,null,0),
            new R(4,0,"out.vpOther",0.0,0.0,0.0,true,0,0,null,0),
            new R(4,2,"out.deinterlace",0.0,0.0,0.0,false,1,3,null,0),
            new R(4,0,"out.deintDouble",0.0,0.0,0.0,true,0,0,null,0),
            new R(4,0,"out.deintBlend",0.0,0.0,0.0,false,0,0,null,0),
            new R(4,0,"out.shaderVP",0.0,0.0,0.0,true,0,0,null,0),
            new R(4,0,"out.superRes",0.0,0.0,0.0,false,0,0,null,0),
            new R(4,0,"out.rtxVideoHdr",0.0,0.0,0.0,false,0,0,null,0),
            new R(4,2,"out.chromaScaling",0.0,0.0,0.0,false,1,2,new[]{2,3},0),
            new R(4,2,"out.upscaling",0.0,0.0,0.0,false,1,2,new[]{4,5},0),
            new R(4,2,"out.downscaling",0.0,0.0,0.0,false,0,2,new[]{5,4},0),
            new R(4,0,"out.interpolate50",0.0,0.0,0.0,true,0,0,null,0),
            new R(4,0,"out.useDither",0.0,0.0,0.0,true,0,0,null,0),
            new R(4,2,"geo.mode",0.0,0.0,0.0,false,0,3,new[]{0,1,2},0),
            new R(4,1,"geo.aspect",1.0,3.0,1.78,false,0,0,null,0),
            new R(4,1,"geo.zoom",50.0,200.0,100.0,false,0,0,null,0),
            new R(4,1,"geo.panX",-100.0,100.0,0.0,false,0,0,null,0),
            new R(4,1,"geo.panY",-100.0,100.0,0.0,false,0,0,null,0),
            new R(4,0,"geo.nls",0.0,0.0,0.0,false,0,0,null,0),
            new R(4,1,"geo.nlsBars",0.0,100.0,100.0,false,0,0,null,0),
            new R(4,2,"geo.nlsAxis",0.0,0.0,0.0,false,0,3,new[]{1,2,3},0),
            new R(4,1,"geo.nlsStrength",0.0,100.0,100.0,false,0,0,null,0),
            new R(4,1,"geo.nlsCenter",0.0,90.0,45.0,false,0,0,null,0),
            new R(4,1,"geo.nlsCurve",1.0,2.9,1.2,false,0,0,null,0),
            new R(4,1,"geo.nlsSplit",0.0,100.0,50.0,false,0,0,null,0),
            new R(4,1,"geo.nlsMax",100.0,200.0,140.0,false,0,0,null,0),
            new R(4,1,"geo.nlsCropX",0.0,45.0,0.0,false,0,0,null,0),
            new R(4,1,"geo.nlsCropY",0.0,45.0,0.0,false,0,0,null,0),
            new R(4,2,"geo.nlsFillMode",0.0,0.0,0.0,false,0,4,new[]{0,1,2,3},0),
            new R(4,0,"geo.nlsLock",0.0,0.0,0.0,false,0,0,null,0),
            new R(4,2,"out.swapEffect",0.0,0.0,0.0,false,1,2,null,0),
            new R(4,0,"out.exclusiveFS",0.0,0.0,0.0,false,0,0,null,0),
            new R(4,0,"out.vBlank",0.0,0.0,0.0,false,0,0,null,0),
            new R(4,0,"out.adjustPresent",0.0,0.0,0.0,true,0,0,null,0),
            new R(4,0,"out.reinitDisplay",0.0,0.0,0.0,false,0,0,null,0),
            new R(4,0,"out.showStats",0.0,0.0,0.0,false,0,0,null,0),
            new R(4,3,"__capFrame",0.0,0.0,0.0,false,0,0,null,1),
            new R(4,4,"out.cubeLut",0.0,0.0,0.0,false,0,0,null,0),
            new R(4,2,"out.cubeLutMode",0.0,0.0,0.0,false,3,4,null,0),
            new R(4,2,"out.lutLevels",0.0,0.0,0.0,false,0,2,null,1),
            new R(5,0,"sys.trayIcon",0.0,0.0,0.0,false,0,0,null,0),
            new R(5,0,"sys.updateCheck",0.0,0.0,0.0,true,0,0,null,1),
            new R(5,3,"sys.updateNow",0.0,0.0,0.0,false,0,0,null,1),
            new R(5,3,"__report",0.0,0.0,0.0,false,0,0,null,1),
            new R(5,0,"ui.helpBanner",0.0,0.0,0.0,true,0,0,null,1),
            new R(5,0,"ui.autoNext",0.0,0.0,0.0,true,0,0,null,1),
            new R(5,0,"ui.showImdbRating",0.0,0.0,0.0,true,0,0,null,1),
            new R(5,3,"sys.resetRenderer",0.0,0.0,0.0,false,0,0,null,1),
            new R(5,3,"src.setup",0.0,0.0,0.0,false,0,0,null,1),
            new R(2,1,"sub.size",25.0,150.0,75.0,false,0,0,null,0),                 // 1.17.2: subtitle style (SRT), fed to the engine   // 1.18.1: down to 25 % (was 50)
            new R(2,2,"sub.colour",0.0,0.0,0.0,false,0,5,new[]{0,1,2,3,4},0),
            new R(2,2,"sub.font",0.0,0.0,0.0,false,0,6,new[]{0,1,2,3,4,5},0),
            new R(2,2,"sub.place",0.0,0.0,0.0,false,0,4,new[]{0,1,2,3},0),
            new R(2,2,"sub.ovr",0.0,0.0,0.0,false,0,2,new[]{0,1},0),                 // 1.18.1: MPC-HC's Override placement (Off / On)
            new R(2,1,"sub.hpos",0.0,100.0,50.0,false,0,0,null,0),                  // 1.18.1: its horizontal position, % (MPC-HC default 50)
            new R(2,1,"sub.vpos",0.0,100.0,90.0,false,0,0,null,0),                  // 1.18.1: its vertical position, % (MPC-HC default 90)
            };

            static readonly Dictionary<string, string> EngineKeys = new Dictionary<string, string> {
                {"hdr.convertToSdr","hdr.convSdr"},{"hdr.toneMapCurve","hdr.curve"},{"hdr.toggleDisplay","hdr.toggle"},{"hdr.maxNits","hdr.dispNits"},
                {"hdr.outputGamut","hdr.gamut"},{"hdr.osdBright","hdr.osdBrt"},{"hdr.exposureTrim","hdr.expTrim"},{"hdr.shadowLift","hdr.shLift"},
                {"hdr.hdrPass","hdr.raw"},{"postfx.debandThresh","postfx.dbThresh"},{"postfx.debandRange","postfx.dbRange"},
                {"postfx.debandIter","postfx.dbIter"},{"postfx.debandGrain","postfx.dbGrain"},{"zion.enabled","ml.enable"},{"zion.toneMode","ml.mode"},
                {"zion.shadowToe","ml.shadow"},{"zion.shadowDehaze","ml.shDehaze"},{"zion.gamma","ml.gamma"},{"zion.highlight","ml.highlight"},
                {"zion.highlightRolloffCtrl","ml.hiRoll"},{"zion.gammaTopUp","ml.gammaTopUp"},{"zion.tgtMid","ml.tgtMid"},{"zion.ctl","ml.ctl"},
                {"zion.ctlWhite","ml.ctlWhite"},{"zion.chN","ml.chN"},{"zion.chF","ml.chF"},{"zion.knee","ml.knee"},{"zion.skin","ml.skin"},
                {"zion.contrast","ml.contrastEnable"},{"zion.contrastStrength","ml.contrast"},{"zion.contrastZoneLo","ml.csZoneLo"},
                {"zion.contrastRatioCap","ml.csCap"},{"zion.contrastSkinProtect","ml.csSkin"},{"zion.contrastDebugVis","ml.contrastVis"},
                {"zion.barsRepaint","ml.bars"},{"zion.barsHighlight","ml.barsHighlight"},{"zion.debugCopyShaders","ml.debugCopy"},
                {"zion.debugFrameLog","ml.debugLog"},{"zion.skyEnabled","ml.sky"},{"zion.skyStrength","ml.skyStr"},{"zion.skyOverlay","ml.skyVis"},
                {"zion.personEnabled","ml.person"},{"zion.personStrength","ml.persStr"},{"zion.personOverlay","ml.personOv"},
                {"zion.skinPreserve","ml.skinPres"},{"out.useD3D11","out.d3d11"},{"out.texFormat","out.tex"},{"out.vpNV12","out.nv12"},
                {"out.vpP01x","out.p010"},{"out.vpYUY2","out.yuy2"},{"out.vpOther","out.other"},{"out.deinterlace","out.deint"},
                {"out.deintDouble","out.deintDb"},{"out.deintBlend","out.deintBl"},{"out.chromaScaling","out.chroma"},{"out.upscaling","out.upsc"},
                {"out.downscaling","out.downsc"},{"out.useDither","out.dither"},{"out.vBlank","out.vblank"},{"out.adjustPresent","out.adjust"},
                {"out.reinitDisplay","out.reinit"},{"out.swapEffect","out.swapEffect"},{"sys.trayIcon","out.tray"}
            };
            static readonly string[] Hundredths = { "geo.zoom", "geo.panX", "geo.panY", "geo.nlsStrength", "geo.nlsCenter", "geo.nlsSplit", "geo.nlsBars", "geo.nlsMax", "geo.nlsCropX", "geo.nlsCropY" };
            static readonly int[] AllCurves = { 1, 2, 3, 4, 5, 7, 8, 9, 10, 11 };

            static string EngineKey(string k) { string e; return EngineKeys.TryGetValue(k, out e) ? e : k; }
            static bool IsSettingsKey(string ek)
            {
                if (ek == "out.cubeLut" || ek == "out.cubeLutMode") return false;
                if (ek.StartsWith("sub.")) return true;   // 1.17.2
                return ek.StartsWith("hdr.") || ek.StartsWith("ml.") || ek.StartsWith("out.") || ek.StartsWith("geo.") || ek.StartsWith("postfx.");
            }
            static bool IniBool(string v)
            {
                v = v.Trim();
                return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase);
            }
            static double Num(string v, double def)
            {
                double d;
                return double.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : def;
            }
            static int Int(string v, int def)
            {
                int i;
                return int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out i) ? i : def;
            }

            // 2.64.0: the player's own picture settings. The first time, Unplugged's are copied
            // (Picture > Copy from Unplugged copies them again); after that Unplugged is not read.
            public static string UnpluggedIni { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unplugged", "s3_shell.ini"); } }
            public static string OwnIni { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "player_picture.ini"); } }

            static void EnsureOwn()
            {
                if (File.Exists(OwnIni)) return;
                if (!ImportFromUnplugged())
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(OwnIni));
                    File.WriteAllText(OwnIni, "# ClipGuard+ Player picture settings\r\n");
                }
            }

            public static bool ImportFromUnplugged()
            {
                try
                {
                    if (!File.Exists(UnpluggedIni)) return false;
                    Directory.CreateDirectory(Path.GetDirectoryName(OwnIni));
                    File.Copy(UnpluggedIni, OwnIni, true);
                    return true;
                }
                catch (Exception) { return false; }
            }

            // One value written to the player's own file (the line replaced, or added).
            public static void SetValue(string key, string val)
            {
                try
                {
                    EnsureOwn();
                    List<string> lines = new List<string>(File.ReadAllLines(OwnIni));
                    bool done = false;
                    for (int i = 0; i < lines.Count; i++)
                    {
                        string t = lines[i].Trim();
                        int eq = t.IndexOf('=');
                        if (eq > 0 && t.Substring(0, eq).Trim() == key) { lines[i] = key + "=" + val; done = true; break; }
                    }
                    if (!done) lines.Add(key + "=" + val);
                    File.WriteAllLines(OwnIni, lines.ToArray());
                }
                catch (Exception) { }
            }

            // ---- 2.65.0: the Picture tab: Unplugged's own settings, by section ----
            // Names, sections, ranges and steps follow Unplugged's menu (native_ui.cpp g_rows).
            // Left out: the video-processor rows (always off in the player), Direct3D 11
            // (always on), Unplugged's debug views and its app / source rows.
            // Keys starting with "!" are the player's own rows (handled by the player).
            public sealed class PRow
            {
                public int Sec; public string Key, Label, Help; public string[] Names; public double Step; public string Unit; public bool Gt7Only;
                public PRow(int sec, string key, string label, string[] names, double step, string unit, string help)
                { Sec = sec; Key = key; Label = label; Names = names; Step = step; Unit = unit; Help = help;
                }
                public PRow Gt7() { Gt7Only = true; return this; }
                public bool ExpertOnly;   // 2.190.0: shown only with Menu: Expert
            }
            public static readonly string[] Sections = { "HDR & Tone Mapping", "Curve Settings", "Zion ML Grade", "Enhancement", "Scaling",
                "Geometry", "Non-Linear Stretch", "Calibration LUT", "Laser off on black", "DBLE (TITAN)", "EBL (Valerion)",
                "Game mode (TITAN)",   // 2.271.0
                "Motion & Frame Rate", "Output", "Tests & Info", "General"   // 2.172.0: Display & Output split into five
                , "Subtitles"   // 1.17.2
                };
            static readonly string[] SectionHelp = {
                "Convert to SDR, tone curve, display target, exposure, gamut.",
                "The tone curve's own settings (GT7 Adapt has them; the Unplugged curve has none).",
                "Unplugged's machine-learning grade: tone curve, chroma, micro contrast, sky and skin.",
                "Sharpen and deband.",
                "Upscaler (FSRCNNX, ArtCNN), SSimSuperRes, downscaler, chroma, deinterlacing, processing format, dither.",
                "Fit mode, fixed aspect, zoom and pan.",
                "Non-linear stretch: fills a 2.39 picture onto the screen, for your anamorphic setup.",
                "Calibrate a projector, and the LUT the picture uses.",
                "The projector connection, and the light off on black for films and the Video Processor.",
                "DBLE off at cuts, and DBLE only in dark scenes.",
                "The Valerion's EBL: off at cuts, only in dark scenes, and custom EBL values.",
                "Full 4:4:4 chroma: your picture settings and Original frame rate in the TITAN's Game mode.",   // 2.271.0
                "RIFE 48p, frame rate matching, the motion test.",
                "Output gamma, 3D films, and how frames are presented.",
                "Chroma test, statistics, the advanced banner.",
                "What the player opens in; copy the settings from Unplugged again."
                , "Size, colour, font and position for subtitles that have no style of their own (SRT)."
                };
            const int S_HDR = 0, S_CURVE = 1, S_ZION = 2, S_ENH = 3, S_SCALE = 4, S_GEO = 5, S_NLS = 6, S_LUT = 7, S_LASER = 8, S_DBLE = 9, S_EBL = 10, S_GAME = 11, S_MOTION = 12, S_OUT = 13, S_TEST = 14, S_GEN = 15;   // 2.271.0: + Game mode (TITAN)
            const int S_SUB = 16;   // 1.17.2: + Subtitles
            public static readonly PRow[] PRows = {
                new PRow(S_HDR, "hdr.convertToSdr", "Convert to SDR", null, 0, "", "On: HDR is tone mapped to SDR for the projector. Off: HDR is sent as HDR."),
                new PRow(S_HDR, "hdr.toneMapCurve", "Tone curve", new[] { "Unplugged", "GT7 Adapt" }, 0, "", "The HDR to SDR curve. GT7 Adapt has its own settings under Curve Settings."),
                new PRow(S_HDR, "hdr.sdrNits", "SDR display nits", null, 1, " nits", "The brightness SDR white is mapped to."),
                new PRow(S_HDR, "hdr.exposureTrim", "Exposure", null, 1, "", "Overall HDR brightness trim."),
                new PRow(S_HDR, "hdr.shadowLift", "Shadow detail", null, 1, "", "Lifts or deepens the dark parts of HDR."),
                new PRow(S_HDR, "hdr.punch", "Contrast", null, 1, "", "Mid-tone contrast for HDR."),
                new PRow(S_HDR, "hdr.outputGamut", "Output gamut", new[] { "BT.709 (standard)", "BT.2020 (wide)" }, 0, "", "The colour gamut sent to the projector."),
                new PRow(S_HDR, "hdr.gamutCap", "Gamut capacity (709)", null, 0.01, "", "How much of BT.709 the gamut mapping may use."),
                new PRow(S_HDR, "hdr.hiDesat", "Highlight desat", null, 0.01, "", "Desaturates the brightest highlights."),
                new PRow(S_HDR, "hdr.preferDoVi", "Prefer DV over PQ/HLG", null, 0, "", "On: Dolby Vision metadata is used when the file has it (P5, P8, P7 MEL)."),
                new PRow(S_HDR, "!fel", "Dolby Vision FEL", null, 0, "", "Test: P7 FEL files are shown with the enhancement layer added to the base (the full Dolby Vision picture). Off: the HDR10 base."),
                new PRow(S_HDR, "hdr.toggleDisplay", "Windows HDR", new[] { "Do not change", "On (fullscreen)", "On", "On/off (fullscreen)", "On/off" }, 0, "", "Whether Windows HDR is switched for HDR sources."),
                new PRow(S_HDR, "hdr.maxNits", "Static nits (max)", null, 5, " nits", "The brightest the projector shows (tone mapping target)."),
                // 2.70.0: for every curve (was GT7 Adapt only): capture never carries HDR metadata.
                new PRow(S_HDR, "hdr.titlePeak", "Title peak (nits)", null, 1, " nits", "The signal's peak when it has no HDR metadata: always with capture, and some files. MaxCLL wins when a film has it."),
                new PRow(S_HDR, "hdr.blackNits", "Display black (nits)", null, 0.001, " nits", "The projector's black level for tone mapping."),
                new PRow(S_HDR, "hdr.osdBright", "Subtitle/OSD brightness", null, 1, "", "The brightness of subtitles and on-screen text in HDR."),
                new PRow(S_CURVE, "hdr.softKnee", "Soft knee (0=off)", null, 0.01, "", "The curve's soft knee.").Gt7(),
                new PRow(S_CURVE, "hdr.softKneeRatio", "Soft knee ratio", null, 0.01, "", "The soft knee's ratio.").Gt7(),
                new PRow(S_CURVE, "hdr.softKneeWidth", "Soft knee width", null, 0.01, "", "The soft knee's width.").Gt7(),
                new PRow(S_CURVE, "hdr.autoRefW", "Auto exposure", null, 0, "", "Sets the exposure from the scene.").Gt7(),
                new PRow(S_CURVE, "hdr.refWTgt", "Exposure target", null, 0.01, "", "The auto exposure's target.").Gt7(),
                new PRow(S_CURVE, "hdr.gtBlend", "GT7 blend (ch<->UCS)", null, 0.01, "", "GT7's blend between per-channel and UCS.").Gt7(),
                new PRow(S_CURVE, "hdr.gtFade", "GT7 chroma fade from", null, 0.01, "", "Where GT7 starts fading chroma.").Gt7(),
                new PRow(S_CURVE, "hdr.gtAdapt", "GT7 adapt to scene peak", null, 0.01, "", "How much GT7 adapts to the scene's peak.").Gt7(),
                new PRow(S_CURVE, "hdr.gtAlpha", "GT7 shoulder reach", null, 0.01, "", "GT7's shoulder reach.").Gt7(),
                new PRow(S_CURVE, "hdr.gtDesat", "GT7 desaturation", null, 0.01, "", "GT7's highlight desaturation.").Gt7(),
                new PRow(S_ZION, "zion.enabled", "Enable ML grade", null, 0, "", "Unplugged's machine-learning grade for HDR."),
                new PRow(S_ZION, "!mlgen", "Tone models", null, 0, "", "Which models set the tone curve's gamma, highlight and shadow in Tone mode Auto: Gen 1 (as before) or Gen 2 (Unplugged DTM's newer models, a candidate, not yet in Unplugged's own release). Works while a film plays. laser.log gets one line a second with the three numbers."),
                new PRow(S_ZION, "zion.ctl", "Band controller", null, 0, "", "Tone curve: the band controller."),
                new PRow(S_ZION, "zion.toneMode", "Tone mode", new[] { "Auto", "Manual", "Off" }, 0, "", "Tone curve: Auto, Manual (the rows below) or Off."),
                new PRow(S_ZION, "zion.shadowToe", "Shadow", null, 0.01, "", "Tone curve: shadow toe."),
                new PRow(S_ZION, "zion.shadowDehaze", "Shadow dehaze", null, 0.01, "", "Tone curve: shadow dehaze."),
                new PRow(S_ZION, "zion.gamma", "Gamma", null, 0.01, "", "Tone curve: gamma."),
                new PRow(S_ZION, "zion.gammaTopUp", "Gamma top-up", null, 0.01, "", "Tone curve: gamma top-up."),
                new PRow(S_ZION, "zion.tgtMid", "Mid-tone target", null, 0.01, "", "Tone curve: mid-tone target (0 = auto)."),
                new PRow(S_ZION, "zion.highlight", "Highlight", null, 0.01, "", "Tone curve: highlight."),
                new PRow(S_ZION, "zion.highlightRolloffCtrl", "Highlight shoulder", null, 0.01, "", "Tone curve: highlight shoulder."),
                new PRow(S_ZION, "zion.chN", "Chroma normal", null, 0.01, "", "Chroma: normal."),
                new PRow(S_ZION, "zion.chF", "Chroma fire", null, 0.01, "", "Chroma: fire."),
                new PRow(S_ZION, "zion.knee", "Chroma knee", null, 0.01, "", "Chroma: knee."),
                new PRow(S_ZION, "zion.skin", "Chroma skin", null, 0.01, "", "Chroma: skin."),
                new PRow(S_ZION, "zion.contrast", "Micro contrast", null, 0, "", "Micro contrast on or off."),
                new PRow(S_ZION, "zion.contrastStrength", "Micro contrast strength", null, 0.01, "", "Micro contrast: strength."),
                new PRow(S_ZION, "zion.contrastZoneLo", "Micro contrast zone lo", null, 0.01, "", "Micro contrast: zone low."),
                new PRow(S_ZION, "zion.contrastRatioCap", "Micro contrast ratio cap", null, 0.01, "", "Micro contrast: ratio cap."),
                new PRow(S_ZION, "zion.contrastSkinProtect", "Micro contrast skin protect", null, 0.01, "", "Micro contrast: skin protect."),
                new PRow(S_ZION, "zion.skyEnabled", "Sky", null, 0, "", "Sky segmentation on or off."),
                new PRow(S_ZION, "zion.skyStrength", "Sky strength", null, 0.01, "", "Sky segmentation strength."),
                new PRow(S_ZION, "zion.personEnabled", "Person skin", null, 0, "", "Person skin on or off."),
                new PRow(S_ZION, "zion.personStrength", "Person skin strength", null, 0.01, "", "Person skin strength."),
                new PRow(S_ZION, "zion.skinPreserve", "Skin tone preserve", null, 0.01, "", "Person skin: tone preserve."),
#if PLAYER
                new PRow(S_ENH, "!clipbit", "ClipBit", null, 0, "", "Brings back fine texture lost to a low bitrate: Detail raises the finest texture (no halos, flat areas left alone) and Grain adds fine film grain. 4K films only. On by itself for films under the limit; Always for every 4K film; Off never. While watching: Up opens it and shows why it is on or off; changing a level there on a film above the limit turns it on for that film."),
                new PRow(S_ENH, "!cbdetail", "ClipBit detail", null, 0, "", "How much finest texture ClipBit brings back (0-100, 80 recommended)."),
                new PRow(S_ENH, "!cbgrain", "ClipBit grain", null, 0, "", "How much fine grain ClipBit adds (0-100, 50 recommended). Black and highlights stay clean."),
#endif
                new PRow(S_ENH, "!depth", "ClipBee", null, 0, "", "Adds snap and depth: texture, outlines and the separation of foreground from background, on brightness only (0-100, 0 is off, 25 recommended). Grain in flat areas, near-black and highlights are left alone. While watching: Down opens it, Left / Right change it. With ClipBee on, Unplugged's micro contrast is turned off."),
                new PRow(S_ENH, "postfx.sharpen", "Adaptive sharpen", null, 0, "", "Adaptive sharpening on or off."),
                new PRow(S_ENH, "postfx.sharpenStr", "Sharpen strength", null, 0.01, "", "How strong the sharpening is."),
                new PRow(S_ENH, "postfx.deband", "Deband", null, 0, "", "Smooths banding in gradients."),
                new PRow(S_ENH, "postfx.debandThresh", "Deband threshold", null, 1, "", "Deband: threshold."),
                new PRow(S_ENH, "postfx.debandRange", "Deband range", null, 1, "", "Deband: range."),
                new PRow(S_ENH, "postfx.debandIter", "Deband iterations", null, 1, "", "Deband: iterations."),
                new PRow(S_ENH, "postfx.debandGrain", "Deband grain", null, 1, "", "Deband: grain."),
                new PRow(S_SCALE, "out.upscaling", "Upscaling", new[] { "Lanczos3", "Jinc2", "FSRCNNX", "ArtCNN C4F32" }, 0, "", "FSRCNNX and ArtCNN C4F32 are neural upscalers for about 2x (1080p on 4K); other sizes use Jinc2. ArtCNN is sharper and heavier on the graphics card. Also in F7."),
                new PRow(S_SCALE, "!ssr", "SSimSuperRes", null, 0, "", "After the picture is scaled to the screen, compares it with the source and corrects halos and softness. Works with any upscaler."),
                new PRow(S_SCALE, "out.downscaling", "Downscaling", new[] { "Lanczos", "BicubicSharp", "SSimDownscaler" }, 0, "", "How the picture is downscaled. SSimDownscaler keeps the source's fine detail and contrast that a plain downscale softens."),
                new PRow(S_SCALE, "!ravu", "RAVU-Zoom-AR", null, 0, "", "Upscales pictures that are not about 2x (where FSRCNNX runs), the lens's taller-only stretch included: sharper edges than Jinc2 or Lanczos, with no ringing. Off: the Upscaling setting."),
                new PRow(S_SCALE, "out.chromaScaling", "Chroma upsampling", new[] { "CatmullRom", "KrigBilateral", "JointBilateral", "CfL" }, 0, "", "How the colour (chroma) is upscaled to the picture's full size. JointBilateral and CfL use the full-size brightness picture as a guide, for sharper colour edges with no ringing; CfL (chroma from luma) is the sharpest."),
                new PRow(S_SCALE, "out.superRes", "Super Resolution", null, 0, "", "The graphics card's video super resolution."),
                new PRow(S_SCALE, "out.rtxVideoHdr", "RTX Video HDR", null, 0, "", "NVIDIA RTX Video HDR (SDR to HDR)."),
                new PRow(S_SCALE, "out.deinterlace", "Deinterlacing", new[] { "Disable", "Enable", "Hack future frames" }, 0, "", "For interlaced sources (1080i)."),
                new PRow(S_SCALE, "out.deintDouble", "Double frame rate", null, 0, "", "Deinterlaces to the field rate (1080i60 to 60 frames)."),
                new PRow(S_SCALE, "out.deintBlend", "Blend deint 4:2:0", null, 0, "", "Blend deinterlacing for 4:2:0."),
                new PRow(S_SCALE, "out.texFormat", "Texture format", new[] { "8-bit", "10-bit", "16-bit float" }, 0, "", "The precision the picture is processed in. 16-bit float keeps the highlights with DBLE+ / EBL+."),
                new PRow(S_SCALE, "out.useDither", "Use dithering", null, 0, "", "Dithers the output to the display's bit depth."),
                new PRow(S_GEO, "geo.mode", "Fit mode", new[] { "Source", "Fixed aspect", "Fill screen" }, 0, "", "How the picture is fitted to the screen."),
                new PRow(S_GEO, "geo.aspect", "Fixed aspect", null, 0.01, "", "The aspect for Fit mode = Fixed aspect."),
                new PRow(S_GEO, "geo.zoom", "Zoom", null, 1, " %", "Zoom."),
                new PRow(S_GEO, "geo.panX", "Pan X", null, 1, "", "Pan sideways."),
                new PRow(S_GEO, "geo.panY", "Pan Y", null, 1, "", "Pan up and down."),
#if PLAYER
                new PRow(S_GEO, "!lens", "Anamorphic lens", null, 0, "", "The lens's factor, or Off. With a lens, a scope film (2.2 or wider) fills the screen with its letterbox cut off; any other film fills the screen's height with black at the sides, squeezed for the lens. Decided once per film. Kept per projector, like its LUT. Leave Fit mode on Source."),
                new PRow(S_GEO, "!scope", "Scope screen", null, 0, "", "The screen's shape: 2.35 or 2.40."),
                new PRow(S_GEO, "!lensup", "Lens upscale", null, 0, "", "How a scope film is stretched to fill the screen's height for the lens. Lightweight: Lanczos3 (easiest on the GPU). Standard: RAVU-Zoom-AR (the Upscaling setting with RAVU off). Neural 2x first: the letterbox is cut off, the picture is doubled by FSRCNNX, then brought down to the exact size by SSimDownscaler. If frames keep being skipped, it switches itself off for that film. 4K films too. A powerful GPU is required; watch the dropped frames on the banner (F6)."),
                new PRow(S_GEO, "!shape", "Film shape", null, 0, "", "Auto: read from the picture at the film's start (a scope letterbox in the first few seconds of picture makes it scope for the whole film; it never switches back). Scope or Not scope: always that."),
                new PRow(S_GEO, "!geodef", "Define screen...", null, 0, "", "12-point screen geometry, all on the edges: 4 along the top, 4 along the bottom, 2 on each side. Arrows move the point, OK goes to the next one round the edge, Back saves, Stop undoes. Saved for this projector and loaded with it."),
                new PRow(S_GEO, "!geo", "Screen geometry", null, 0, "", "The defined screen geometry on or off (this projector's)."),
                new PRow(S_GEO, "!georeset", "Reset geometry", null, 0, "", "Puts all 12 points back where they started (this projector's)."),
                new PRow(S_GEO, "!cadef", "Colour fringe (lens)...", null, 0, "", "Corrects the lens's colour fringes (lateral chromatic aberration: red and blue edges beside white lines, more towards the sides). Plays a test pattern; in each of 15 zones (5 x 3) move red and blue until the white lines have no coloured edges. Arrows move, OK: next zone, Play/Pause: red or blue, Stop: undo all, Back: save. Done after the screen geometry, at the lens position you watch with."),   // 2.157.0
                new PRow(S_GEO, "!ca", "Colour fringe correction", null, 0, "", "The colour fringe correction on or off (this projector's)."),   // 2.157.0
                new PRow(S_GEO, "!careset", "Reset colour fringe", null, 0, "", "Puts red and blue back in every zone (this projector's)."),   // 2.157.0
#endif
                new PRow(S_NLS, "geo.nls", "Enable NLS", null, 0, "", "Non-linear stretch on or off."),
                new PRow(S_NLS, "geo.nlsBars", "Bars removed", null, 1, " %", "How much of the letterbox the fill takes (100 fills the screen)."),
                new PRow(S_NLS, "geo.nlsAxis", "Axis", new[] { "Horizontal", "Vertical", "Split" }, 0, "", "Which axis carries the correction. Horizontal never stretches height."),
                new PRow(S_NLS, "geo.nlsStrength", "Strength", null, 1, " %", "NLS strength."),
                new PRow(S_NLS, "geo.nlsCenter", "Centre protection", null, 1, " %", "How much of the centre stays undistorted."),
                new PRow(S_NLS, "geo.nlsCurve", "Curve", null, 0.05, "", "How the stretch grows towards the edges."),
                new PRow(S_NLS, "geo.nlsSplit", "Split", null, 1, " %", "With Axis = Split: the horizontal share of the correction."),
                new PRow(S_NLS, "geo.nlsMax", "Max distortion", null, 1, " %", "The most the picture may be distorted."),
                new PRow(S_NLS, "geo.nlsCropX", "Post NLS X-Crop", null, 1, " %", "Crop after the stretch, sideways."),
                new PRow(S_NLS, "geo.nlsCropY", "Post NLS Y-Crop", null, 1, " %", "Crop after the stretch, up and down."),
                new PRow(S_NLS, "geo.nlsFillMode", "Fill mode", new[] { "Auto", "Stretch", "Crop", "Off" }, 0, "", "What to do when the picture must be fitted."),
                new PRow(S_NLS, "geo.nlsLock", "Lock band", null, 0, "", "Keeps the detected black band from moving."),
                new PRow(S_LUT, "!calrun", "Calibrate a projector...", null, 0, "", "Measures the projector with the meter and builds a 3D LUT around your white, with a check and a PDF report. Enter starts: the projector's name, then a .ccss correction from the Calibration folder, or none."),
                new PRow(S_LUT, "!lut", "LUT", null, 0, "", "The calibration LUT the picture uses: None, or a projector you calibrated. F5 while watching turns it off and on for comparing."),
                new PRow(S_LUT, "!lutgamut", "Measured primaries", null, 0, "", "Where the chosen LUT's projector reaches: its red, green and blue as measured by the calibration (x, y and brightness), on a chart against BT.2020 and BT.709, with the coverage. Enter shows the chart."),   // 2.154.0
                new PRow(S_LUT, "!lutrebuild", "Make gamut-mapped LUT", null, 0, "", "From the chosen LUT's last calibration run (no measuring): the same LUT without its edge fade, saved as '<name> gamut-mapped'. With that LUT (BT.2020 output, Full 3D), colours the projector can't reach are pulled onto its measured primaries just before the LUT, keeping hue and brightness, instead of the LUT leaving the edge native."),   // 2.154.0
                new PRow(S_LUT, "out.cubeLutMode", "LUT mode", new[] { "Off", "Gamma only", "Greyscale", "Full 3D" }, 0, "", "How the calibration LUT is applied (Full 3D for a calibration)."),
                new PRow(S_LUT, "out.lutLevels", "Display levels", new[] { "From LUT", "Manual" }, 0, "", "From LUT: SDR display nits, Static nits and Display black are the white and black the calibration measured. Manual: your own values. Changing one of those rows switches to Manual."),
                new PRow(S_LUT, "!caldir", "Calibration folder", null, 0, "", "Put .ccss corrections here (any name; the calibration lets you pick one). The LUTs and reports are saved here too."),
                new PRow(S_OUT, "!gamma", "Output gamma", null, 0, "", "Set it to your projector's gamma. 2.2 is Unplugged's own; 2.4 and BT.1886 re-encode the picture at the very end. With a calibration LUT on, the LUT sets the gamma and this is not used."),
                // 2.271.0: the 2.269.0 / 2.270.0 row as a section of plain rows
                new PRow(S_GAME, "!gmstate", "Game mode on the projector", null, 0, "", "TITAN (stock firmware V1.3.38 only). What the projector says right now: On or Off. Information only: Game mode is switched with the projector's own remote, in its menu; the player doesn't switch it. The TITAN gives full 4:4:4 chroma only in Game mode, and Game mode has its own picture values and 60 Hz; the rows below bring your own picture and Original frame rate into it."),
                new PRow(S_GAME, "!gmcopy", "Use my picture settings in Game mode", null, 0, "", "Set the picture up with Game mode off as always; the player reads those values from the projector and keeps them. Then turn Game mode on with the projector's remote and press Enter here: every value that differs is written into the Game picture and all are read back (brightness, contrast, saturation, sharpness, hue, colour temperature, colour space, the three gains and three offsets, gamma, colour optimisation, noise reduction, dynamic contrast, AI contrast, super resolution). The projector stores them, so once is enough until you change your picture. Not copied: 11-point white balance and colour management. Every step is in laser.log."),
                new PRow(S_GAME, "!gmback", "Put the Game picture back to stock", null, 0, "", "Enter, with Game mode on: writes the Game picture's own values back (the player kept them just before the first copy), reads them back, and stops sending Original frame rate. Switch Game mode off and on once afterwards and the projector is as it was, at its own 60 Hz."),
                new PRow(S_GAME, "!gmfps", "Original frame rate in Game mode", null, 0, "", "Information only. While your picture settings are in use in Game mode, the player sends the projector its film timing by itself whenever Game mode is on and a film signal (24 or 48 Hz) comes in, within about 5 seconds; the projector doesn't keep it, so it is sent again each time Game mode comes on. After Put the Game picture back to stock nothing is sent."),
                new PRow(S_MOTION, "!rife", "RIFE 48p (test)", null, 0, "", "Test: 23.976 films at 47.952 Hz get a new picture in between each pair of frames (RIFE v4.6 on the NVIDIA GPU with TensorRT), so 48 different pictures a second instead of each frame shown twice. Needs \"Set up RIFE.bat\" run once on this PC, Windows at the custom 3840 x 2160 47.952 Hz mode with Match frame rate off, Frame lock on and 10-bit output. The sound is held back 63 ms to match; at a scene cut the earlier frame is shown again. Lower settings (5% to 100%, in 5% steps) put the new picture closer to the earlier frame, so motion keeps more of the film look; 100% is the smoothest. Also on the Up bar while a film plays. The banner shows what it made."),
                new PRow(S_MOTION, "!rifemove", "RIFE when moving", null, 0, "", "RIFE only where the picture moves; still and slow shots show each real frame twice (no made pictures, so nothing warps). The look-ahead's frames are measured as they come in, so it switches on a few frames before a pan and off a few after. Off: every frame, as before. Low (the fewest made frames): at least 20% of the picture moving about 20 pixels a frame (at 3840 wide; a pan taking about 8 seconds across the screen), Medium about 10 (16 seconds), High (the most made frames) about 4 (40 seconds). Your RIFE strength is used as it is. Media Player: needs its look-ahead on (2 or more frames; 6 gives it the most warning). Video Processor: works with no look-ahead too, but each frame is measured as it is shown, so RIFE switches on a frame or two after a pan starts and off a frame or two after it ends."),   // 2.159.0 (2.168.5: Video Processor)
                new PRow(S_MOTION, "!rifeup", "RIFE upscale", null, 0, "", "How RIFE's made pictures (worked out at 1080p) are scaled up to the screen: Lanczos (light) or RAVU-Zoom-AR (sharper edges, more GPU). The real frame's fine detail is added either way. The log's frame lock line shows which ran (up=) and its GPU time (after=)."),   // 2.150.0
                new PRow(S_LASER, "!laserdev", "Laser projector", null, 0, "", "Which projector laser off on black switches: TITAN (XGIMI, screen off DisplayManager 168; address TitanAdbIp in clipguard.ini) or Valerion (VisionMaster Max, Audio Only through its video service; address ValerionAdbIp; Settings > Device Preferences > About > Build 7 times, then Developer options > USB debugging on). Laser on early by and both Laser off timing rows are kept for each projector; the switches and Shortest black are shared."),   // 2.168.6
                new PRow(S_LASER, "!pjip", "Projector address", null, 0, "", "Laser off on black: the chosen projector's network address. Auto finds it on this PC's network (port 5555, then its model: XGIMI for the TITAN, VALERION for the Valerion) and remembers it; at each start the remembered address is checked and searched again if it changed. Enter searches again. Right: type a fixed address, used instead of the search (Left goes back to Auto); it is kept in clipguard.ini as TitanAdbIp / ValerionAdbIp. When a search from here finds nothing, the steps to do on the projector are shown."),   // 2.168.7
                new PRow(S_LASER, "!laserapp", "Laser app on the projector", null, 0, "", "TITAN: a small app on the projector that takes the player's TITAN commands over the home network in place of ADB: Laser off on black's screen off / on, DBLE off / on and the iris. Each command reaches the app ahead and is carried out when it is due, so a slow moment on the network doesn't make it late; the decisions and timings are the player's own, as over ADB. Right: install (or reinstall) it (needs the ADB connection once); Left: remove it. It only answers this PC; if it doesn't answer, ADB is used as before. Every step is in laser.log."),   // 2.232.0
                new PRow(S_LASER, "!laseradb", "Laser off (ADB test)", null, 0, "", "Test: turns the TITAN's laser off for 2 seconds and back on over the network, with the projector's own video mute (setVideoMute 1 0 / setVideoUnmute 1, through adb). Needs ADB over network on, on the projector; the first time the projector asks to allow this PC. The address is TitanAdbIp in clipguard.ini. Shows how long each step took; every step goes to laser.log (in the logs)."),   // 2.163.0
                new PRow(S_LASER, "!laser", "Laser off on black", null, 0, "", "Films and the Video Processor: the TITAN's laser goes off on black and back on before the first frame with picture. Works best with Look-ahead (Media Player) at Ultra High Performance (24 frames): the picture is held so the light can be told early. Uses the TITAN's screen off (DisplayManager 168) over adb; needs ADB over network on, on the projector (the first time the projector asks to allow this PC); address TitanAdbIp in clipguard.ini. The laser is always back on for pause, menus, seeking and stop, and when the player closes. Every switch goes to laser.log (in the logs)."),   // 2.164.0 (2.168.4: Media Player only)
                new PRow(S_LASER, "!laserlead", "Laser on early by", null, 0, "", "How many frames before the first frame with picture the light is told to come back on. Default 8 frames (about 0.33 s at 24p). Raise it if the first moment of picture after a black is dark; lower it if the light comes back before the picture. Needs that many frames of look-ahead."),   // 2.164.0 (2.168.4: frames)
                new PRow(S_LASER, "!lasermin", "Laser off timing", null, 0, "", "When the light is told to go off, in whole frames against the first black frame (Right = earlier, Left = later). Default 1 frame early on the TITAN (its switch takes about 0.1 s), 0 (on the first black frame) on the Valerion. Make it later if the end of a shot goes dark just before a black; earlier if the black starts with the light still on."),   // 2.164.0 (2.168.4: Media Player)
                new PRow(S_LASER, "!lasershort", "Shortest black to switch", null, 0, "", "Blacks shorter than this keep the light on (0.2 to 1.5 s). Default 0.3 s. Kept for each projector: a slower projector (Valerion) can skip short blacks between shots (about 1 s) while the TITAN still switches them. Auto switches only blacks long enough for the light to be back for the picture. Media Player only."),   // 2.168.2 (2.168.4)
                new PRow(S_LASER, "!laservp", "Laser off on black (Video Processor)", null, 0, "", "Video Processor: the TITAN's light goes off on black and comes back on when the picture returns. Separate from the Media Player setting. The Video Processor shows each frame as it arrives (no look-ahead), so it can't tell the light early: the first half second or so after a black can be dark, and it switches on every black. The Video Processor needs an unencrypted HDMI signal."),   // 1.9.0
                new PRow(S_LASER, "!laseroffvp", "Laser off timing (Video Processor)", null, 0, "", "When the light is told to go off for the Video Processor, in frames after the first black frame. Default and earliest: 1 frame late (each frame's black check is ready a frame after it is shown). Left = later."),   // 1.9.0
                new PRow(S_DBLE, "!dblecut", "DBLE off at cuts (TITAN)", null, 0, "", "Test. With Projector Titan Noir Max DBLE High (Predictive): when a brighter shot is coming that needs more laser than DBLE will have ready, DBLE is switched off just before it and back on once the shot is running, so its start is not clipped while the laser climbs. Everywhere else DBLE stays on (dark scenes with small lights too). Films with Look-ahead on, and the Video Processor. Uses the same TITAN connection as laser off on black (Laser projector TITAN, ADB over network on); the DBLE level set in the projector (High) is not changed. DBLE is switched back on for pause, menus, seeking and stop, when the player closes, and once each time the player connects to the TITAN. The banner shows DBLE off (cut) while it is off; every switch goes to laser.log. While DBLE+ is on this is off; your setting comes back when DBLE+ is off."),   // 2.169.0
                new PRow(S_DBLE, "!dblecutlead", "DBLE off early by", null, 0, "", "DBLE off at cuts: how many frames before the brighter shot DBLE is switched off (0 to 22). Default 14. Raise it if the start of the bright shot still clips; lower it if the black lifts before the cut. More than 10 needs Look-ahead (Media Player) at Ultra High Performance (24 frames): each frame is then checked as it enters the 24-frame hold. With a shorter look-ahead at most 10 are used."),   // 2.169.0 (2.170.0: up to 22)
                new PRow(S_DBLE, "!dblecutback", "DBLE back on after", null, 0, "", "DBLE off at cuts: how many frames into the brighter shot DBLE is switched back on (0 to 72). Default 32 frames (1.3 s at 24p, the time DBLE itself takes to bring the laser up). Raise it if the picture dips when DBLE comes back."),   // 2.169.0
                new PRow(S_DBLE, "!dbledark", "DBLE only in dark scenes (TITAN)", null, 0, "", "Test. With Projector Titan Noir Max DBLE High (Predictive): DBLE is kept on only in dark scenes and switched off everywhere else. A scene is dark while the banner's Average level (the whole picture's average, so a dark scene with a few lights stays dark) stays under Dark scene below. The level has to stay at or over the line for 3 seconds before DBLE is switched off (so a dark scene passing a window keeps it on), and under it for about a second before it comes back on; the switch itself takes the projector a bit over half a second. While DBLE is off there is no clipping to fight, so ClipGuard is idle and nothing is squeezed. Films with Look-ahead on, and the Video Processor. Uses the TITAN connection (Laser projector TITAN, ADB over network on). DBLE is switched back on for pause, menus, seeking and stop and when the player closes. The banner shows DBLE on (dark) or DBLE off (not dark). While DBLE+ is on this is off; your setting comes back when DBLE+ is off."),   // 2.171.0
                new PRow(S_DBLE, "!dbledarkbelow", "Dark scene below", null, 0, "", "DBLE only in dark scenes: the average level under which a scene counts as dark (0.5% to 50% in steps of 0.5%). Default 10%. To set it: play scenes you call dark and scenes you do not, read Average level on the banner for each, and put this between them. Lower = DBLE on in fewer scenes. Needs Look-ahead over 12 frames (else ClipGuard's own average is used)."),   // 2.171.0
                new PRow(S_DBLE, "!dblplus", "DBLE+", null, 0, "", "TITAN. On: the laser app takes the laser when the player opens and keeps it until it closes; DBLE is off for that time. Every frame gets its own laser level the way DBLE would give it (the bright area by its size, DBLE's fall speed), but it may go deeper (Deepest dimming below; DBLE stops at about 5x). From one frame to the next it changes by at most 10%; a bigger change is spread over the frames it needs (about a second at most), after a cut, and ending on the frame that needs it inside a shot. The picture is lifted to match and its highlights roll off toward the frame's brightest pixel instead of clipping. Every level has its own red, green and blue, metered to keep the colour of the full white, and is corrected for the laser's temperature with the projector's own formula. Paused: the frame keeps its level. Menus: full laser, within a second. DBLE+ goes by its own rule in every scene: DBLE off at cuts and DBLE only in dark scenes are off while it is on. Off: stock DBLE with ClipGuard; switching during a film can show for a few seconds. Needs laser app 2.9.1 (reinstall it) and Look-ahead over 12 frames. After changing the laser level, zoom or iris on the projector, close and open the player."),   // 2.244.0
                new PRow(S_DBLE, "!dpdeep", "Deepest dimming", null, 0, "", "DBLE+: how far the laser may go down in dark scenes: 5x (as deep as stock DBLE), 8x, 10x, 12x, 16x or 20x. Default 8x. Deeper gives darker blacks, but the picture is lifted more to make up for it, small bright spots in a very dark scene get dimmer (nothing can be brighter than the laser), and the laser takes a little longer back up after a cut (20x to full: 32 frames, 12x: 27, 8x: 22). 16x and 20x need the deep dimming color correction (two rows below) run first. Only dark scenes get there; bright scenes stay about the same. A change shows within a few seconds."),   // 2.244.15   // 2.257.0: 16x, 20x
                new PRow(S_DBLE, "!shiftcal", "Color shift correction", null, 0, "", "DBLE+ (TITAN): Corrects the colour shift of the lasers through the laser levels: reads the white and red, green and blue at 1.5x, 2x, 3x, 4x, 5x, 6x, 7x, 8x, 10x and 12x dimming with the meter and corrects each laser, so the dimmed white keeps the full-laser white's colour. Separate from the 3D LUT: no LUT is built or changed, only the correction is saved, in the player's settings. Uses the same correction file (.ccss), meter mode and patterns as the chosen LUT's calibration. Greyed out until a 3D LUT calibration has been run and that LUT is chosen. Enter starts: aim the meter, Enter again, about 10 minutes. Enough for Deepest dimming up to 12x; 16x and 20x need the Deep dimming color correction (the row below) as well. Both read 8x and 12x: the run made last decides those two."),   // 2.259.0
                new PRow(S_DBLE, "!deepcal", "Deep dimming color correction", null, 0, "", "DBLE+ (TITAN): Reads the white and red, green and blue at 8x, 12x, 16x and 20x dimming with the meter and corrects each laser, so the dimmed white keeps the full-laser white's colour. No LUT is built or changed: only the correction is saved, in the player's settings. Uses the same correction file (.ccss), meter mode and patterns as the chosen LUT's calibration. Greyed out until a 3D LUT calibration has been run (Calibration LUT, Calibrate a projector) and that LUT is chosen. Enter starts: aim the meter, Enter again, about 10 minutes. Deepest dimming goes past 12x only after this has been run."),   // 2.258.0
                new PRow(S_DBLE, "!dpstay", "Stay dark", null, 0, "", "DBLE+: how much small bright areas (a lamp, a window, a flash) may lift the laser. Off: as before, halfway between DBLE 2.0's area rule and the light the brightest 0.05% of the picture needs. Mild: the area rule alone. Strong: the area rule, and a bright area must be 3x bigger to lift the laser as much. Max: 10x bigger. Darker blacks, but small highlights are shown dimmer. Measured on all of Thunderbolts* with Deepest dimming 12x (laser in dark scenes / blacks darker / small highlights dimmer, worst 10% of dark frames): Off 49%; Mild 45% / 9% / 0.3 stop; Strong 37.5% / 23% / 1 stop; Max 27% / 44% / 2 stops. Default Off. It counts for the frames measured from then on."),   // 2.251.0
                new PRow(S_DBLE, "!dpsmooth", "Smooth deep scenes", null, 0, "", "DBLE+: with Lift Per area or AI per area, the deeper the dimming, the more evenly the lift is spread: the dark areas get a share of the lift the bright ones get, so neighbouring areas differ less. Fewer halos and less flicker, a less processed look; the cost is some depth (dark areas sit a little brighter) and a little more visible grain in them. Nothing changes up to 2x dimming; the most at 12x. Off: as before. Mild: dark areas get up to half the lift. Strong: up to three quarters. Tested on 450 films at 8-12x (halos / contrast / grain against Off): Mild 18.9 -> 9.8 / -0.22 stop / +13%; Strong 18.9 -> 5.7 / -0.37 stop / +20%. Default Off."),   // 2.252.0
                new PRow(S_DBLE, "!dpignsubs", "Ignore subtitles", null, 0, "", "DBLE+ and DBLE (TITAN): subtitles that are part of the picture (burned into the film, or put in by a source before ClipGuard gets it) can lift the laser. On: the measurements the dimming goes by leave out the black bars and the bottom 14% of the picture (the part DBLE+'s lift per area already left out): DBLE+'s laser level and roll-off, the level DBLE off at cuts and DBLE only in dark scenes go by, and ClipGuard's estimate of DBLE's laser. Bright things there (a lamp at the bottom of the picture) don't lift the laser either. Laser off on black still counts them, so a subtitle on a black screen stays readable. The TITAN's own DBLE (without DBLE+) still measures the whole picture it receives. Subtitles ClipGuard draws itself (from Plex or a file) never counted. Default Off."),   // 2.253.0
                new PRow(S_DBLE, "!dplift", "Lift", null, 0, "", "How DBLE+ lifts the picture while the laser is down. Whole picture: everything gets the same lift. Per area: the scene's darkest real content gets no lift, everything from the scene's average light up gets all of it, and everything between rises evenly with how bright its area is. More depth, but dark and middle areas are darker than in the film. AI per area: as Per area, but faces get all of the lift (AI finds them, over the whole look-ahead), and the detail in the dark areas is made stronger to make up for what the eye loses there; the areas themselves stay dark. Every way pure black stays black, highlights roll off instead of clipping, and the laser does the same. Changing to Per area takes about 2 seconds of playing (the frames already held have no areas worked out); back is at once. Per area uses about 150 MB more video memory, AI per area about 30 MB on top."),   // 2.244.2
                // 2.236.0: DBLE 2.0 taken out (its rows: DBLE 2.0, Deepest dimming, Roll-off knee)
                new PRow(S_DBLE, "!irisdark", "Iris in dark scenes", null, 0, "", "Test. Closes the iris to F7.0 in really dark scenes and opens it again for a clearly brighter one. Two positions only: the iris as it is when the film starts, and F7.0; the laser is never touched. Darker picture: the whole scene gets darker (F7.0 lets through about 37% of the light at every level, measured). Deeper blacks: the picture is brightened to match, so only the blacks get darker. It closes when 20 frames in a row under Iris closes below are coming (40 with Look-ahead 48 frames), just before that scene starts, and never within 5 seconds of the last time it opened. Black frames (the ones laser off on black acts on) are no scene: a fade to black alone never closes it, and after a black the scene that follows is judged on its own; when that scene is dark the iris closes during the black. It opens only when half a second of picture at Iris opens at or more is coming, sent early so it is open when that scene shows; anything between the two lines leaves it where it is. Needs Projector Titan Noir Max DBLE High (Predictive), ClipGuard on, Look-ahead (Media Player) over 12, and the TITAN connection (Laser projector TITAN, ADB over network on). Films only. While paused the iris stays as it is; it opens again on stop, on a seek and when the player closes. The banner counts how often it closed and opened in this film."),   // 2.177.0 / 2.178.0
                new PRow(S_DBLE, "!irisclose", "Iris closes below", null, 0, "", "Iris in dark scenes: the iris closes to F7.0 when the scene's DBLE level (on the banner; with Look-ahead over 12 it now reads the real level, also under 100) is under this. 2 to 60 in steps of 2, default 10. To set it: play scenes you call really dark and read DBLE level on the banner."),   // 2.178.0
                new PRow(S_DBLE, "!irisopen", "Iris opens at", null, 0, "", "Iris in dark scenes: once closed, the iris opens again only when the DBLE level reaches this or more for half a second. 20 to 250 in steps of 5, default 60; always at least 10 over Iris closes below. Higher = steadier, and a medium-dark scene after a dark one stays dim for longer."),   // 2.178.0
                new PRow(S_EBL, "!eblcut", "EBL off at cuts (Valerion)", null, 0, "", "Test. The same as DBLE off at cuts, for the Valerion's EBL: when a brighter shot is coming that needs more laser than the dimming will have ready, EBL is switched off just before it and back on once the shot is running. Decided the same way as for the TITAN (the TITAN's DBLE High model stands in), in any Projector mode; the picture itself is not changed. Uses the Valerion connection (Laser projector Valerion, ADB over network on). EBL off is the projector's own Off; back on is the EBL level the projector had when the player connected (Low, Medium or High). Its own values, taken from the DBLE rows the first time."),   // 2.201.0
                new PRow(S_EBL, "!eblcutlead", "EBL off early by", null, 0, "", "EBL off at cuts: how many frames before the brighter shot EBL is switched off (0 to 22). Starts at your DBLE value."),
                new PRow(S_EBL, "!eblcutback", "EBL back on after", null, 0, "", "EBL off at cuts: how many frames into the brighter shot EBL is switched back on (0 to 72). Starts at your DBLE value."),
                new PRow(S_EBL, "!ebldark", "EBL only in dark scenes (Valerion)", null, 0, "", "Test. The same as DBLE only in dark scenes, for the Valerion's EBL: EBL is kept on only while the scene's level (the brightest 0.05% of the picture, the banner's DBLE level) stays under Dark scene below, and switched off everywhere else."),
                new PRow(S_EBL, "!ebldarkbelow", "Dark scene below", null, 0, "", "EBL only in dark scenes: the level under which a scene counts as dark (5 to 250 in steps of 5). Starts at your DBLE value."),
                new PRow(S_EBL, "!eblplus", "EBL+", null, 0, "", "The Valerion's own DBLE+: the same as DBLE+ on the TITAN. On: a small program of ours takes the laser when the player opens and keeps it until it closes; the projector's own EBL is off for that time and goes back to what it was. Every frame gets its own laser level by the same rule as DBLE+, down to Deepest dimming; from one frame to the next it changes by at most 10%. The picture is lifted to match and its highlights roll off instead of clipping. Every level has its own red, green and blue, metered on the Valerion to keep the colour of the full white, and follows the laser's temperature (the projector itself doesn't). Nothing is installed: the player starts the program each time it connects, over the projector's USB debugging, which has to stay on. At 53 C the laser is given back, before the projector's own heat protection at 55 C. While it is on, EBL off at cuts, EBL only in dark scenes and Custom EBL are off; your settings come back with it off. The banner shows the level and the currents, or why it doesn't hold. Needs Laser projector Valerion and Look-ahead over 12 frames."),   // 2.244.17
                new PRow(S_EBL, "!ebldeep", "Deepest dimming", null, 0, "", "EBL+: how far the laser may go down in dark scenes: 5x, 8x, 10x, 12x, 16x or 20x, as for DBLE+. 16x and 20x need the deep dimming color correction (two rows below) run first. Starts at your DBLE+ value. The projector's own menu levels only go down to about 3x. A change shows within a few seconds."),
                new PRow(S_EBL, "!eblshiftcal", "Color shift correction", null, 0, "", "EBL+ (Valerion): Corrects the colour shift of the lasers through the laser levels: reads the white and red, green and blue at 1.5x, 2x, 3x, 4x, 5x, 6x, 7x, 8x, 10x and 12x dimming with the meter and corrects each laser, so the dimmed white keeps the full-laser white's colour. Separate from the 3D LUT: no LUT is built or changed, only the correction is saved, in the player's settings. Uses the same correction file (.ccss), meter mode and patterns as the chosen LUT's calibration. Greyed out until a 3D LUT calibration has been run and that LUT is chosen. Enter starts: aim the meter, Enter again, about 10 minutes. Enough for Deepest dimming up to 12x; 16x and 20x need the Deep dimming color correction (the row below) as well. Both read 8x and 12x: the run made last decides those two."),   // 2.259.0
                new PRow(S_EBL, "!ebldeepcal", "Deep dimming color correction", null, 0, "", "EBL+ (Valerion): Reads the white and red, green and blue at 8x, 12x, 16x and 20x dimming with the meter and corrects each laser, so the dimmed white keeps the full-laser white's colour. No LUT is built or changed: only the correction is saved, in the player's settings. Uses the same correction file (.ccss), meter mode and patterns as the chosen LUT's calibration. Greyed out until a 3D LUT calibration has been run (Calibration LUT, Calibrate a projector) and that LUT is chosen. Enter starts: aim the meter, Enter again, about 10 minutes. Deepest dimming goes past 12x only after this has been run."),   // 2.258.0
                new PRow(S_EBL, "!eblstay", "Stay dark", null, 0, "", "EBL+: how much small bright areas (a lamp, a window, a flash) may lift the laser: Off, Mild, Strong or Max, as for DBLE+. Off: as before. Mild: DBLE 2.0's area rule alone, without the brightest 0.05% half. Strong: and a bright area must be 3x bigger to lift the laser as much. Max: 10x bigger. Darker blacks, but small highlights are shown dimmer. Its own setting, default Off. Its numbers were measured on the TITAN's DBLE+, not on a Valerion. It counts for the frames measured from then on."),   // 2.251.0
                new PRow(S_EBL, "!eblsmooth", "Smooth deep scenes", null, 0, "", "EBL+: with Lift Per area or AI per area, the deeper the dimming, the more evenly the lift is spread, as for DBLE+: fewer halos and less flicker, some depth and a little more grain in dark areas the cost. Nothing changes up to 2x dimming; the most at the deepest. Off: as before. Mild: dark areas get up to half the lift. Strong: up to three quarters. Its own setting, default Off. Its numbers were measured with the TITAN's rules, not on a Valerion."),   // 2.252.0
                new PRow(S_EBL, "!eblignsubs", "Ignore subtitles", null, 0, "", "EBL+ and EBL (Valerion): as Ignore subtitles for DBLE+, its own setting: the measurements the dimming goes by leave out the black bars and the bottom 14% of the picture; laser off on black still counts subtitles. The Valerion's own EBL (without EBL+) still measures the whole picture it receives. Default Off."),   // 2.253.0
                new PRow(S_EBL, "!ebllift", "Lift", null, 0, "", "How EBL+ lifts the picture while the laser is down, as DBLE+'s Lift: Whole picture, Per area or AI per area (faces keep their light, the dark areas' detail is made stronger). Starts at your DBLE+ value."),
                new PRow(S_EBL, "!eblinfoh", "High values", null, 0, "", "The Valerion's own EBL High values (its DLP_SSI.ini, confirmed in its log): CP ClipPixel, AP Aperture (4 numbers), SP Speed."),   // 2.202.1
                new PRow(S_EBL, "!eblinfom", "Medium values", null, 0, "", "The Valerion's own EBL Medium values: CP ClipPixel, AP Aperture (4 numbers), SP Speed."),
                new PRow(S_EBL, "!eblinfol", "Low values", null, 0, "", "The Valerion's own EBL Low values: CP ClipPixel, AP Aperture (4 numbers), SP Speed."),
                new PRow(S_EBL, "!eblcustom", "Custom EBL", null, 0, "", "Test. On: EBL is set to High and the player sends the values below to the Valerion's laser board instead of High's own, at start, on every change and again every 5 seconds (the projector puts its own back whenever it applies EBL itself). Off: the projector's own values again. What each value does is not known yet; that is what this is for. Needs Laser projector Valerion and its connection."),
                new PRow(S_EBL, "!eblv0", "ClipPixel", null, 0, "", "Custom EBL: ClipPixel (0 to 30000, steps of 500). Starts at 5000. High 10000, Low and Medium 2000."),
                new PRow(S_EBL, "!eblv1", "Aperture 1", null, 0, "", "Custom EBL: the first Aperture number (0 to 254, steps of 4). Starts at 16. High and Low 32, Medium 64."),
                new PRow(S_EBL, "!eblv3", "Aperture 3", null, 0, "", "Custom EBL: the third Aperture number (0 to 254, steps of 4). Starts at 126. 254 at every level."),
                new PRow(S_EBL, "!eblv5", "Speed", null, 0, "", "Custom EBL: Speed (0 to 16). Starts at 16. High and Medium 4, Low 1."),
                new PRow(S_EBL, "!eblreset", "Reset to High", null, 0, "", "Custom EBL: Enter puts all six values back to High's."),
                new PRow(S_TEST, "!chroma", "Chroma test (4:4:4)", null, 0, "", "Test patterns drawn pixel for pixel (not through the video renderer), to check that colour reaches the screen at full resolution (4:4:4) and isn't cut to 4:2:2 or 4:2:0 on the way (Windows' output format, the cable, a processor, the projector). Enter shows them; Left / Right change the pattern; Back or OK closes. Each pattern has a reference beside it showing what 4:2:2 / 4:2:0 would look like. Projectors that shift pixels for 4K can soften 1-pixel lines themselves: then the text pattern is the better guide."),   // 2.151.0
                new PRow(S_MOTION, "!motion", "Motion test", null, 0, "", "Plays a test clip at the chosen frame rate (Left / Right: 23.976 to 60) through the normal playback path: 24 squares, one lit per frame. Photograph the screen with a 1-2 second exposure: all squares equally bright = every frame shown for the same time; uneven squares = a cadence problem (frame rate not matched, dropped or repeated frames). Tests frame rate matching, frame lock and RIFE 48p."),   // 2.156.0
                new PRow(S_OUT, "!s3d", "3D films", null, 0, "", "Plays 3D films in 2D: one eye, stretched back to the film's shape. Auto finds side-by-side and top-and-bottom films from the picture in about 2 seconds (films only, not the Video Processor). Off shows the frame as it is."),
                new PRow(S_MOTION, "!frm", "Match frame rate", null, 0, "", "Switches the graphics card's refresh rate to the film's or the capture source's (23.976, 24, 50, 59.94, 60) and back in the library."),
                new PRow(S_MOTION, "out.interpolate50", "Interpolate at 50%", null, 0, "", "Frame interpolation at 50 %."),
                new PRow(S_OUT, "out.swapEffect", "Swap effect", new[] { "Discard", "Flip" }, 0, "", "How frames are handed to Windows."),
                new PRow(S_OUT, "out.exclusiveFS", "Exclusive fullscreen", null, 0, "", "Exclusive fullscreen."),
                new PRow(S_OUT, "out.vBlank", "Wait for VBlank", null, 0, "", "Waits for the display's vertical blank."),
                new PRow(S_OUT, "out.adjustPresent", "Adjust present time", null, 0, "", "Adjusts when frames are presented."),
                new PRow(S_OUT, "out.reinitDisplay", "Reinit on display change", null, 0, "", "Rebuilds the output when the display changes."),
                new PRow(S_TEST, "out.showStats", "Show statistics", null, 0, "", "The renderer's statistics on the picture."),
                new PRow(S_TEST, "!advbanner", "Advanced banner", null, 0, "", "Adds a row under the info banner (the Home button / F6): the tone curve of the scene playing (measured from the tone mapping, source nits against the nits sent to the projector, with the display white and the film's MaxCLL), and the LUT's measured primaries on the xy chart against BT.2020 and BT.709, with the coverage and whether gamut mapping is on."),   // 2.154.2
                new PRow(S_GEN, "!expert", "Menu", null, 0, "", "Standard (default) hides the expert rows: HDR exposure, shadow detail, contrast, highlight desat, Prefer DV, Windows HDR; Zion tone mode, shadow, dehaze, gamma, gamma top-up, mid-tone target, highlight, highlight shoulder, chroma normal / fire; Deband and its four rows; RTX Video HDR, deinterlacing, double frame rate, blend deint 4:2:0, texture format, dithering; Pan X / Y; all of Non-Linear Stretch; Wait for VBlank, Adjust present time, Reinit on display change. Expert shows everything. Hidden rows keep their settings."),   // 2.190.0
                new PRow(S_GEN, "!startin", "Start in", null, 0, "", "What the player opens in: the library, or the capture card's picture (the library is then Back / F4 away)."),
                new PRow(S_GEN, "!copy", "Copy from Unplugged", null, 0, "", "Replaces these settings with Unplugged's current ones (they were copied once, when the player first started)."),
                new PRow(S_SUB, "sub.size", "Subtitle size", null, 5, "%", "How big subtitles are, as a percent of the standard size, 25 to 150. Lower is smaller. Affects subtitles that have no size of their own (SRT)."),
                new PRow(S_SUB, "sub.colour", "Subtitle colour", new[]{ "White", "Yellow", "Cyan", "Light grey", "Green" }, 0, "", "The fill colour of subtitles that have no colour of their own (SRT)."),
                new PRow(S_SUB, "sub.font", "Subtitle font", new[]{ "Calibri", "Arial", "Verdana", "Tahoma", "Segoe UI", "Georgia" }, 0, "", "The font of subtitles that have no font of their own (SRT)."),
                new PRow(S_SUB, "sub.place", "Subtitle position", new[]{ "Bottom", "Bottom (higher)", "Middle", "Top" }, 0, "", "Where subtitles that have no position of their own (SRT) sit on screen. Override placement, when On, takes over from this."),
                new PRow(S_SUB, "sub.ovr", "Override placement", new[]{ "Off", "On" }, 0, "", "As in MPC-HC (Options > Subtitles): On puts text subtitles (SRT and ASS/SSA, even ones with their own position) and DVD subtitles at the horizontal and vertical position below. Useful to keep subtitles off the black bars. Blu-ray (PGS) subtitles are not moved (MPC-HC doesn't move them either)."),
                new PRow(S_SUB, "sub.hpos", "Horizontal position", null, 1, "%", "With Override placement On: where the middle of the subtitles sits across the picture. 0 = left edge, 50 = centre (default), 100 = right edge."),
                new PRow(S_SUB, "sub.vpos", "Vertical position", null, 1, "%", "With Override placement On: where the bottom of the subtitles sits, from the top of the picture. 0 = top, 100 = bottom, default 90. Lower it to lift subtitles off a bottom black bar."),
            };

            public static string SectionHelpOf(int sec) { return sec >= 0 && sec < SectionHelp.Length ? SectionHelp[sec] : ""; }

            static R Find(List<R> rows, string key) { foreach (R r in rows) if (r.Key == key) return r; return null; }

            static bool Gt7Selected(List<R> rows)
            {
                R c = Find(rows, "hdr.toneMapCurve");
                return c != null && c.OptVals != null && c.Opt >= 0 && c.Opt < c.OptVals.Length && c.OptVals[c.Opt] == 10;
            }

            // 2.190.0: Menu: Standard / Expert. These rows show only in Expert (their settings work either way).
            public static Func<bool> ExpertOn;
            static readonly HashSet<string> ExpertKeys = new HashSet<string> {
                "hdr.exposureTrim", "hdr.shadowLift", "hdr.punch", "hdr.hiDesat", "hdr.preferDoVi", "hdr.toggleDisplay",
                "zion.toneMode", "zion.shadowToe", "zion.shadowDehaze", "zion.gamma", "zion.gammaTopUp", "zion.tgtMid", "zion.highlight", "zion.highlightRolloffCtrl", "zion.chN", "zion.chF",
                "postfx.deband", "postfx.debandThresh", "postfx.debandRange", "postfx.debandIter", "postfx.debandGrain",
                "out.rtxVideoHdr", "out.deinterlace", "out.deintDouble", "out.deintBlend", "out.texFormat", "out.useDither",
                "geo.panX", "geo.panY", "out.vBlank", "out.adjustPresent", "out.reinitDisplay" };
            static bool IsExpertRow(PRow p) { return p.ExpertOnly || ExpertKeys.Contains(p.Key) || p.Sec == S_NLS; }
            public static bool Expert() { try { return ExpertOn != null && ExpertOn(); } catch (Exception) { return false; } }
            public static bool HasRows(int sec) { foreach (PRow p in PRows) if (p.Sec == sec) return true; return false; }

            // The rows a section shows now (Curve Settings only for GT7 Adapt; 2.190.0: Expert rows only with Menu: Expert).
            public static List<int> SectionRows(int sec)
            {
                List<R> rows;
                try { rows = Load(); } catch (Exception) { rows = new List<R>(); }
                bool gt7 = Gt7Selected(rows), ex = Expert();
                List<int> l = new List<int>();
                for (int i = 0; i < PRows.Length; i++) if (PRows[i].Sec == sec && (!PRows[i].Gt7Only || gt7) && (ex || !IsExpertRow(PRows[i]))) l.Add(i);
                return l;
            }

            static string Show(R r, PRow p)
            {
                if (r == null) return "-";
                if (r.Kind == 4) return string.IsNullOrEmpty(r.File) ? "None" : Path.GetFileName(r.File);
                if (r.Kind == 0) return r.On ? "On" : "Off";
                if (r.Key == "out.upscaling" && GetFsr != null && GetFsr() > 0) return GetFsr() == 2 ? "ArtCNN C4F32" : "FSRCNNX";
                if (r.Key == "out.chromaScaling" && GetCg != null && GetCg() > 0) return GetCg() == 2 ? "CfL" : "JointBilateral";   // 2.111.0
                if (r.Key == "out.downscaling" && GetSsim != null && GetSsim() > 0) return "SSimDownscaler";   // 2.114.0
                if (r.Kind == 2) return p.Names != null && r.Opt >= 0 && r.Opt < p.Names.Length ? p.Names[r.Opt] : r.Opt.ToString(CultureInfo.InvariantCulture);
                return r.Val.ToString(p.Step < 0.01 ? "0.000" : (p.Step < 0.1 ? "0.00" : (p.Step < 1 ? "0.0" : "0")), CultureInfo.InvariantCulture) + p.Unit + (r.FromLut ? " (LUT)" : "");
            }

            // A row's value as shown ("" for the player's own rows).
            public static string ValueOf(int i)
            {
                List<R> rows;
                try { rows = Load(); } catch (Exception) { return "-"; }
                PRow p = PRows[i];
                if (p.Key.StartsWith("!")) return "";
                return Show(Find(rows, p.Key), p);
            }

            // 2.108.0: Output gamut is BT.2020 (the colorimetry flag follows it)
            public static bool Output2020()
            {
                try { R r = Find(Load(), "hdr.outputGamut"); return r != null && r.Opt == 1; }
                catch (Exception) { return false; }
            }

            public static Func<int> GetFsr;      // 2.85.0: 0 none, 1 FSRCNNX, 2 ArtCNN C4F32
            public static Func<int> GetCg;       // 2.111.0: chroma: 0 Unplugged's, 1 JointBilateral, 2 CfL
            public static Action<int> SetCg;
            public static Func<int> GetSsim;     // 2.114.0: downscaling: 1 SSimDownscaler (over Unplugged's choice)
            public static Action<int> SetSsim;
            public static Action<int> SetFsr;

            public static void PictureStep(int i, int dir)
            {
                if (i < 0 || i >= PRows.Length) return;
                PRow p = PRows[i];
                if (p.Key.StartsWith("!")) return;
                List<R> rows;
                try { rows = Load(); } catch (Exception) { return; }
                R r = Find(rows, p.Key);
                if (r == null || r.Kind == 4) return;
                if (r.FromLut) SetValue("out.lutLevels", "1");   // 2.91.0: a hand change wins over the LUT's levels
                if (r.Kind == 0) SetValue(r.Key, r.On ? "false" : "true");
                else if (r.Kind == 1)
                {
                    double v = Math.Max(r.Mn, Math.Min(r.Mx, Math.Round((r.Val + dir * p.Step) / p.Step) * p.Step));
                    SetValue(r.Key, v.ToString("G6", CultureInfo.InvariantCulture));
                }
                else if (r.Key == "out.upscaling" && SetFsr != null)
                {
                    // Lanczos3, Jinc2, FSRCNNX, ArtCNN C4F32 (the neural ones with Jinc2 for other sizes).
                    int nn = GetFsr != null ? GetFsr() : 0;
                    int cur = nn > 0 ? 1 + nn : r.Opt;
                    int o = ((cur + dir) % 4 + 4) % 4;
                    SetValue(r.Key, (o == 0 ? r.OptVals[0] : r.OptVals[1]).ToString(CultureInfo.InvariantCulture));
                    SetFsr(o >= 2 ? o - 1 : 0);
                }
                else if (r.Key == "out.downscaling" && SetSsim != null)
                {
                    // 2.114.0: Lanczos, BicubicSharp, SSimDownscaler (through ClipGuard; Unplugged's
                    // choice stays set underneath it).
                    int cur = (GetSsim != null && GetSsim() > 0) ? 2 : r.Opt;
                    int o = ((cur + dir) % 3 + 3) % 3;
                    if (o < 2) SetValue(r.Key, r.OptVals[o].ToString(CultureInfo.InvariantCulture));
                    SetSsim(o == 2 ? 1 : 0);
                }
                else if (r.Key == "out.chromaScaling" && SetCg != null)
                {
                    // 2.111.0: CatmullRom, KrigBilateral, JointBilateral, CfL. The last two go to the
                    // renderer through ClipGuard (Unplugged knows only the first two; KrigBilateral
                    // stays set underneath them).
                    int cg = GetCg != null ? GetCg() : 0;
                    int cur = cg > 0 ? 1 + cg : r.Opt;
                    int o = ((cur + dir) % 4 + 4) % 4;
                    SetValue(r.Key, (o == 0 ? r.OptVals[0] : r.OptVals[1]).ToString(CultureInfo.InvariantCulture));
                    SetCg(o >= 2 ? o - 1 : 0);
                }
                else if (r.Kind == 2 && r.NOpts > 0)
                {
                    int o = ((r.Opt + dir) % r.NOpts + r.NOpts) % r.NOpts;
                    int val = r.OptVals != null ? r.OptVals[o] : o;
                    SetValue(r.Key, val.ToString(CultureInfo.InvariantCulture));
                    if (r.Key == "hdr.toneMapCurve") SetValue("ui.curveValueIsEngine", "true");
                }
            }

            static List<R> Load()
            {
                Dictionary<string, string> ini = new Dictionary<string, string>();
                try
                {
                    EnsureOwn();
                    foreach (string raw in File.ReadAllLines(OwnIni))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line[0] == '#') continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        ini[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                }
                catch (Exception) { }
                bool curveEngine = ini.ContainsKey("ui.curveValueIsEngine") && IniBool(ini["ui.curveValueIsEngine"]);
                List<R> rows = new List<R>();
                foreach (R d in Rows)
                {
                    R r = d.Copy();
                    string v;
                    if (ini.TryGetValue(r.Key, out v))
                    {
                        if (r.Kind == 0)
                        {
                            r.On = IniBool(v);
                            if (r.Key == "out.superRes" && Int(v, 0) != 0) r.On = true;
                        }
                        else if (r.Kind == 4) r.File = v;
                        else if (r.Kind == 1) r.Val = Num(v, r.Val);
                        else if (r.Kind == 2)
                        {
                            if (r.Key == "hdr.toneMapCurve")
                            {
                                int raw = Int(v, 0), engine = 0;
                                if (curveEngine) { foreach (int cv in AllCurves) if (raw == cv) engine = raw; }
                                else if (raw >= 0 && raw < AllCurves.Length) engine = AllCurves[raw];
                                else { foreach (int cv in AllCurves) if (raw == cv) engine = raw; }
                                r.Opt = 0;
                                for (int j = 0; j < r.OptVals.Length; j++) if (r.OptVals[j] == engine) r.Opt = j;
                            }
                            else
                            {
                                int o = Int(v, -1);
                                if (r.OptVals != null) { for (int j = 0; j < r.NOpts; j++) if (r.OptVals[j] == o) r.Opt = j; }
                                else if (o >= 0 && o < r.NOpts) r.Opt = o;
                            }
                        }
                    }
                    rows.Add(r);
                }
                // 2.55.0: no preset file is laid over these: Unplugged starts from s3_shell.ini
                // too (a preset's file is applied only when one is picked, and edits keep
                // s3_shell.ini current), so its saved values are exactly what Unplugged shows.
                foreach (R r in rows)
                {
                    // 2.63.3: the graphics card's video processor is never used in the player (it
                    // would replace the renderer's chroma upscaling and shader path)...
                    if (r.Key == "out.vpNV12" || r.Key == "out.vpP01x" || r.Key == "out.vpYUY2" || r.Key == "out.vpOther")
                        r.On = false;
                    // ...and the sound is always bitstreamed (Dolby / DTS to the receiver as they
                    // are), through MPC-BE's MPC Audio Renderer in WASAPI exclusive mode.
                    if (r.Key == "audio.mode") r.Opt = 0;   // option 0 = Bitstream (value 1)
                }
                ApplyLutLevels(rows);
                return rows;
            }

            // 2.91.0: a calibration LUT's .txt carries the white and black it measured
            // (white_nits= / black_nits=). With Display levels on From LUT and a LUT in use,
            // they replace SDR display nits, Static nits and Display black.
            static readonly string[] LevelRows = { "hdr.sdrNits", "hdr.maxNits", "hdr.blackNits" };
            public static bool LutLevels(string cube, out double white, out double black)
            {
                white = 0; black = -1;
                try
                {
                    if (string.IsNullOrEmpty(cube)) return false;
                    string t = Path.ChangeExtension(cube, ".txt");
                    if (!File.Exists(t)) return false;
                    foreach (string raw in File.ReadAllLines(t))
                    {
                        string line = raw.Trim();
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
                        if (k == "white_nits") white = Num(v, 0);
                        else if (k == "black_nits") black = Num(v, -1);
                    }
                }
                catch (Exception) { return false; }
                return white >= 10 && black >= 0;
            }
            static void ApplyLutLevels(List<R> rows)
            {
                R lv = Find(rows, "out.lutLevels"), lp = Find(rows, "out.cubeLut"), lm = Find(rows, "out.cubeLutMode");
                if (lv == null || lp == null || lm == null || lv.Opt != 0 || lm.Opt == 0) return;
                double w, b;
                if (!LutLevels(lp.File, out w, out b)) return;
                foreach (R r in rows)
                {
                    if (Array.IndexOf(LevelRows, r.Key) < 0) continue;
                    double v = r.Key == "hdr.blackNits" ? Math.Round(b, 3) : Math.Round(w);
                    r.Val = Math.Max(r.Mn, Math.Min(r.Mx, v));
                    r.FromLut = true;
                }
            }
            static string LevelSets(List<R> rows)
            {
                StringBuilder sb = new StringBuilder();
                foreach (string k in LevelRows)
                {
                    R r = Find(rows, k);
                    if (r == null) continue;
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(EngineKey(k)).Append('=').Append(r.Val.ToString("G6", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }

            // 2.66.0: the calibration LUT (the renderer's own 3D LUT, set by the player).
            public static string LutFile()
            {
                try { foreach (R r in Load()) if (r.Key == "out.cubeLut") return r.File ?? ""; } catch (Exception) { }
                return "";
            }
            public static void SetLut(string file)
            {
                SetValue("out.cubeLut", file ?? "");
                List<R> rows;
                try { rows = Load(); } catch (Exception) { return; }
                R m = Find(rows, "out.cubeLutMode");
                if (m == null) return;
                if (string.IsNullOrEmpty(file)) SetValue("out.cubeLutMode", "0");
                else if (m.Opt == 0) SetValue("out.cubeLutMode", "3");
            }
            public static void PushLut()
            {
                List<R> rows;
                try { rows = Load(); } catch (Exception) { return; }
                R lutPath = Find(rows, "out.cubeLut"), lutMode = Find(rows, "out.cubeLutMode");
                if (lutPath == null || lutMode == null) return;
                int m = lutMode.Opt;
                string file = m > 0 ? lutPath.File : "";
                Engine.Cmd("{\"a\":\"lut\",\"file\":\"" + Engine.Esc(file) + "\",\"mode\":" + m.ToString(CultureInfo.InvariantCulture) + "}");
                string lv = LevelSets(rows);   // 2.91.0: the display levels follow the LUT
                if (lv.Length > 0) Engine.Cmd("{\"a\":\"set\",\"sets\":\"" + lv + "\"}");
            }

            // 2.93.2: a paused frame is only redrawn when the engine is sent settings: the
            // display levels are sent again as they are, which asks for that redraw.
            public static void Redraw()
            {
                List<R> rows;
                try { rows = Load(); } catch (Exception) { return; }
                string lv = LevelSets(rows);
                if (lv.Length > 0) Engine.Cmd("{\"a\":\"set\",\"sets\":\"" + lv + "\"}");
            }

            public static void Push()
            {
                List<R> rows;
                try { rows = Load(); } catch (Exception) { return; }
                StringBuilder sb = new StringBuilder();
                R lutPath = null, lutMode = null;
                foreach (R r in rows)
                {
                    if (r.Key == "out.cubeLut") lutPath = r;
                    if (r.Key == "out.cubeLutMode") lutMode = r;
                    if (r.NoEng != 0) continue;
                    if (r.Kind != 0 && r.Kind != 1 && r.Kind != 2) continue;
                    string ek = EngineKey(r.Key);
                    if (!IsSettingsKey(ek)) continue;
                    string v;
                    if (r.Kind == 0 && r.Key == "out.superRes") v = r.On ? "4" : "0";
                    else if (r.Kind == 0) v = r.On ? "true" : "false";
                    else if (r.Kind == 1) v = (Array.IndexOf(Hundredths, r.Key) >= 0 ? r.Val / 100.0 : r.Val).ToString("G6", CultureInfo.InvariantCulture);
                    else v = (r.OptVals != null ? r.OptVals[r.Opt] : r.Opt).ToString(CultureInfo.InvariantCulture);
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(ek).Append('=').Append(v);
                }
                if (sb.Length > 0) Engine.Cmd("{\"a\":\"set\",\"sets\":\"" + sb + "\"}");
                if (lutPath != null && lutMode != null)
                {
                    int m = lutMode.Opt;
                    string file = m > 0 ? lutPath.File : "";
                    Engine.Cmd("{\"a\":\"lut\",\"file\":\"" + Engine.Esc(file) + "\",\"mode\":" + m.ToString(CultureInfo.InvariantCulture) + "}");
                }
            }
        }

#if PLAYER
        // 2.151.0: chroma test patterns, drawn pixel for pixel full screen on the player's screen.
        // 1: 1-pixel coloured columns (4:2:2 halves colour across: they blur), 2: rows (4:2:0
        // halves it down too), 3: coloured text. Beside each, what 4:2:2 / 4:2:0 would show
        // (BT.709 colour averaged over 2 x 1 / 2 x 2 pixels), and black / white lines for the
        // 1:1 check (grey there: the picture is being scaled, not a chroma problem).
        // 2.154.0: the chosen LUT's measured primaries on the xy chart (against BT.2020 and BT.709),
        // listed, with the coverage. Red = the projector, blue = BT.2020, yellow = BT.709, each
        // with a white outline. Any key closes.
        sealed class GamutView : Form
        {
            readonly LutGamut.Prims g;
            readonly string name;
            GamutView(Rectangle r, LutGamut.Prims p, string n)
            {
                g = p; name = n;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = r;
                BackColor = Color.FromArgb(20, 20, 24);
                TopMost = true; KeyPreview = true; ShowInTaskbar = false; DoubleBuffered = true;
            }
            public static void Open(Form owner, string cube)
            {
                LutGamut.Prims p = LutGamut.Read(cube);
                Rectangle r = Screen.FromControl(owner).Bounds;
                using (GamutView f = new GamutView(r, p, string.IsNullOrEmpty(cube) ? "" : Path.GetFileNameWithoutExtension(cube))) f.ShowDialog(owner);
                try { owner.Activate(); } catch (Exception) { }
            }
            protected override void OnKeyDown(KeyEventArgs e) { Close(); e.Handled = true; }
            protected override void OnMouseClick(MouseEventArgs e) { Close(); }
            static string F(double v, string f) { return v.ToString(f, CultureInfo.InvariantCulture); }
            protected override void OnPaint(PaintEventArgs e) { LutGamut.Draw(e.Graphics, g, name, ClientSize.Width, ClientSize.Height, "Any key closes.", true); }
        }

        sealed class ChromaTest : Form
        {
            int page;
            Bitmap bmp;
            readonly Rectangle area;
            ChromaTest(Rectangle r)
            {
                area = r;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = r;
                BackColor = Color.Black;
                TopMost = true;
                KeyPreview = true;
                ShowInTaskbar = false;
                DoubleBuffered = true;
                Make();
            }
            public static void Open(Form owner)
            {
                Rectangle r = Screen.FromControl(owner).Bounds;
                using (ChromaTest f = new ChromaTest(r)) f.ShowDialog(owner);
                try { owner.Activate(); } catch (Exception) { }
            }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) { page = (page + (e.KeyCode == Keys.Right ? 1 : 2)) % 3; Make(); Invalidate(); }
                else if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Back || e.KeyCode == Keys.BrowserBack || e.KeyCode == Keys.Enter) Close();
                e.Handled = true;
            }
            protected override void OnMouseClick(MouseEventArgs e) { Close(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (bmp != null) e.Graphics.DrawImageUnscaled(bmp, 0, 0);
            }
            protected override void Dispose(bool disposing) { if (disposing && bmp != null) { bmp.Dispose(); bmp = null; } base.Dispose(disposing); }

            // BT.709 (full range here: only the colour averaging matters)
            static void ToYcc(int r, int g, int b, out double y, out double cb, out double cr)
            {
                double R = r / 255.0, G = g / 255.0, B = b / 255.0;
                y = 0.2126 * R + 0.7152 * G + 0.0722 * B;
                cb = (B - y) / 1.8556; cr = (R - y) / 1.5748;
            }
            static int Clamp(double v) { int i = (int)Math.Round(v * 255.0); return i < 0 ? 0 : i > 255 ? 255 : i; }
            static int FromYcc(double y, double cb, double cr)
            {
                double R = y + 1.5748 * cr, B = y + 1.8556 * cb, G = (y - 0.2126 * R - 0.0722 * B) / 0.7152;
                return (Clamp(R) << 16) | (Clamp(G) << 8) | Clamp(B);
            }
            // what subsampling does to px (rgb ints, w x h): colour averaged over sx x sy pixels
            static void Sub(int[] px, int w, int h, int x0, int y0, int x1, int y1, int sx, int sy)
            {
                for (int y = y0; y < y1; y += sy)
                    for (int x = x0; x < x1; x += sx)
                    {
                        double cbs = 0, crs = 0; int n = 0;
                        for (int j = 0; j < sy && y + j < y1; j++)
                            for (int i = 0; i < sx && x + i < x1; i++)
                            {
                                int c = px[(y + j) * w + x + i]; double yy, cb, cr;
                                ToYcc((c >> 16) & 255, (c >> 8) & 255, c & 255, out yy, out cb, out cr);
                                cbs += cb; crs += cr; n++;
                            }
                        for (int j = 0; j < sy && y + j < y1; j++)
                            for (int i = 0; i < sx && x + i < x1; i++)
                            {
                                int c = px[(y + j) * w + x + i]; double yy, cb, cr;
                                ToYcc((c >> 16) & 255, (c >> 8) & 255, c & 255, out yy, out cb, out cr);
                                px[(y + j) * w + x + i] = FromYcc(yy, cbs / n, crs / n);
                            }
                    }
            }
            void Make()
            {
                int w = area.Width, h = area.Height;
                if (bmp != null) bmp.Dispose();
                bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                string[] names = { "1/3  Columns (4:2:2 test)", "2/3  Rows (4:2:0 test)", "3/3  Coloured text" };
                string[] refs = { "right half: what 4:2:2 would show", "right half: what 4:2:0 would show", "right half: what 4:2:2 would show" };
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Black);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
                    using (Font f = new Font("Segoe UI", Math.Max(14, h / 60), FontStyle.Bold, GraphicsUnit.Pixel))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(150, 150, 150)))
                        g.DrawString("Chroma test  " + names[page] + "   |   left half: the pattern, " + refs[page] + "   |   \u25C0 \u25B6 next   OK closes", f, b, w / 40, h / 60);
                    if (page == 2)
                    {
                        Color[,] pairs = { { Color.FromArgb(255, 0, 0), Color.FromArgb(0, 0, 255) }, { Color.FromArgb(0, 0, 255), Color.FromArgb(255, 0, 0) },
                            { Color.FromArgb(255, 0, 255), Color.FromArgb(0, 255, 0) }, { Color.FromArgb(0, 255, 0), Color.FromArgb(255, 0, 255) },
                            { Color.FromArgb(255, 255, 0), Color.FromArgb(0, 0, 255) }, { Color.White, Color.Black } };
                        int top = h / 10, rh = (h - top - h / 20) / 6, hw = w / 2;
                        for (int i = 0; i < 6; i++)
                        {
                            for (int side = 0; side < 2; side++)   // the same text on both halves (the right one is then subsampled)
                            {
                                Rectangle rr = new Rectangle(w / 40 + side * hw, top + i * rh, hw - w / 20, rh - 6);
                                using (SolidBrush bg = new SolidBrush(pairs[i, 1])) g.FillRectangle(bg, rr);
                                using (SolidBrush fg = new SolidBrush(pairs[i, 0]))
                                {
                                    int y = rr.Y + 4;
                                    foreach (int sz in new[] { 12, 16, 22 })
                                        using (Font f = new Font("Arial", sz, FontStyle.Regular, GraphicsUnit.Pixel))
                                        { g.DrawString("Chroma 4:4:4 test Ag 0123456789", f, fg, rr.X + 6, y); y += sz + 8; }
                                }
                            }
                        }
                    }
                }
                System.Drawing.Imaging.BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                try
                {
                    int[] px = new int[w * h];
                    System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, px, 0, px.Length);
                    for (int i = 0; i < px.Length; i++) px[i] &= 0xFFFFFF;
                    int top = h / 10, hw = w / 2;
                    if (page < 2)
                    {
                        int[,] cols = { { 0xFF0000, 0x0000FF }, { 0xFF00FF, 0x00FF00 }, { 0xFFFF00, 0x0000FF }, { 0xFFFFFF, 0x000000 } };
                        int bh = (h - top - h / 20) / 4;
                        for (int k = 0; k < 4; k++)
                            for (int y = top + k * bh; y < top + (k + 1) * bh - 8; y++)
                                for (int x = w / 40; x < w - w / 40; x++)
                                {
                                    int ph = page == 0 ? (x & 1) : (y & 1);
                                    px[y * w + x] = cols[k, ph];
                                }
                        // the reference: the right half as 4:2:2 (columns) or 4:2:0 (rows), colour bands only
                        for (int k = 0; k < 3; k++)
                        {
                            int y0 = top + k * bh, y1 = top + (k + 1) * bh - 8;
                            int x0 = (hw / 2) * 2;
                            if (((y0 - top) & 1) != 0) y0++;
                            Sub(px, w, h, x0, y0, w - w / 40, y1, 2, page == 0 ? 1 : 2);
                        }
                    }
                    else
                    {
                        int rh = (h - top - h / 20) / 6;
                        for (int i = 0; i < 5; i++)
                        {
                            int y0 = top + i * rh; if ((y0 & 1) != 0) y0++;
                            Sub(px, w, h, (hw + w / 40) / 2 * 2, y0, w - w / 40, top + (i + 1) * rh - 6, 2, 1);
                        }
                    }
                    System.Runtime.InteropServices.Marshal.Copy(px, 0, bd.Scan0, px.Length);
                }
                finally { bmp.UnlockBits(bd); }
            }
        }

        // 2.70.0: a black screen behind the player for as long as it runs, so a switch between
        // the library and the picture never shows the Windows desktop or taskbar. It never
        // takes the focus (and gives it back to the player if clicked).
        sealed class Backdrop : Form
        {
            readonly Form owner;
            public Backdrop(Form owner, Rectangle bounds)
            {
                this.owner = owner;
                Text = "ClipGuard Media Player backdrop";
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
                BackColor = Color.Black;
                TopMost = true;
                ShowInTaskbar = false;
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; }   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            }
            protected override void OnActivated(EventArgs e)
            {
                base.OnActivated(e);
                try { if (owner.Visible) owner.Activate(); } catch (Exception) { }
            }
        }
        Backdrop backdrop;
#endif

        sealed class VideoForm : Form
        {
            readonly MediaPlayer owner;
            public readonly Panel Host;
            public VideoForm(MediaPlayer owner, Rectangle bounds)
            {
                this.owner = owner;
                Text = "ClipGuard+ Player";
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
                BackColor = Color.Black;
                TopMost = true;
                KeyPreview = true;
                ShowInTaskbar = false;
                // 2.56.0: the picture fills the whole screen, so a 3840 x 2160 film is shown
                // 1:1 with no scaling. (2.53.1 kept it 6 px inside the screen, the way
                // Unplugged's host sits; the renderer's full-screen flag that avoided only
                // matters with the HDR display toggle, and the choppiness was CPU decoding.)
                Host = new Panel();
                Host.BackColor = Color.Black;
                Host.Bounds = new Rectangle(0, 0, Math.Max(16, bounds.Width), Math.Max(16, bounds.Height));
                Controls.Add(Host);
            }
            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; owner.Quit(); return; }
                base.OnFormClosing(e);
            }
            // 2.56.0: every key on the picture goes to the player's controls first (arrows
            // included, which a form would otherwise use to move between controls).
            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                keyData = owner.MapKey(keyData);   // 2.63.0: learned remote buttons
                if ((keyData & Keys.Alt) == 0 && owner.PlayerKey(keyData & Keys.KeyCode, (keyData & Keys.Shift) != 0, (keyData & Keys.Control) != 0))
                    return true;
                return base.ProcessCmdKey(ref msg, keyData);
            }
            // 2.57.0: remote buttons sent as WM_APPCOMMAND (play, pause, stop, skip, back).
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0319)
                {
                    int cmd = (int)(((long)m.LParam >> 16) & 0x0FFF);
                    Keys t = owner.MapApp(cmd);   // 2.63.0: a learned remote button first
                    if (t != Keys.None && owner.PlayerKey(t & Keys.KeyCode, (t & Keys.Shift) != 0, (t & Keys.Control) != 0)) { m.Result = (IntPtr)1; return; }
                    if (owner.PlayerAppCommand(cmd)) { m.Result = (IntPtr)1; return; }
                }
                base.WndProc(ref m);
            }
            protected override void OnResize(EventArgs e) { base.OnResize(e); if (Engine.Attached) Engine.Cmd("{\"a\":\"resize\"}"); }
            protected override void OnResizeEnd(EventArgs e) { base.OnResizeEnd(e); owner.WindowMoved(this); }   // 1.4.0
            protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); owner.WindowMoved(this); }
            protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Color.Black); }
        }

        static class Engine
        {
            [DllImport("s3engine.dll", CallingConvention = CallingConvention.Cdecl)] static extern int s3_attach(long hwnd);
            [DllImport("s3engine.dll", CallingConvention = CallingConvention.Cdecl)] static extern int s3_cmd(byte[] jsonUtf8);
            [DllImport("s3engine.dll", CallingConvention = CallingConvention.Cdecl)] static extern int s3_start_device(byte[] deviceUtf8);
            // 2.64.0: DeckLink capture by the card's name; "" stops it.
            public static int StartDevice(string name) { return s3_start_device(Encoding.UTF8.GetBytes((name ?? "") + "\0")); }
            [DllImport("s3engine.dll", CallingConvention = CallingConvention.Cdecl)] static extern int s3_stats(byte[] buf, int cap);
            [DllImport("s3engine.dll", CallingConvention = CallingConvention.Cdecl)] static extern void s3_shutdown();

            public static bool Attached;
            public static void Attach(IntPtr hwnd) { s3_attach(hwnd.ToInt64()); Attached = true; }

            public static int Cmd(string json)
            {
                byte[] b = Encoding.UTF8.GetBytes(json + "\0");
                return s3_cmd(b);
            }

            public static string State() { int g; long p, d; return State(out g, out p, out d); }

            // 2.56.0: the whole status (track lists included).
            public static string Stats()
            {
                byte[] buf = new byte[65536];
                int n = s3_stats(buf, buf.Length);
                return n > 0 ? Encoding.UTF8.GetString(buf, 0, Math.Min(n, buf.Length)) : "";
            }

            // pos / dur in 100 ns units (-1 when not known).
            public static string LastStats = "";
            public static string State(out int gen, out long pos, out long dur)
            {
                gen = -1; pos = -1; dur = -1;
                byte[] buf = new byte[16384];
                int n = s3_stats(buf, buf.Length);
                if (n <= 0) return "";
                string j = Encoding.UTF8.GetString(buf, 0, Math.Min(n, buf.Length));   // 2.261.0: never past the buffer, as Stats() above
                LastStats = j;   // 2.153.0: for the reconnect log line
                Match g = Regex.Match(j, "\"gen\":(\\d+)");
                if (g.Success) int.TryParse(g.Groups[1].Value, out gen);
                Match pm = Regex.Match(j, "\"pos\":(-?\\d+)");
                if (pm.Success) long.TryParse(pm.Groups[1].Value, out pos);
                Match dm = Regex.Match(j, "\"dur\":(-?\\d+)");
                if (dm.Success) long.TryParse(dm.Groups[1].Value, out dur);
                Match m = Regex.Match(j, "\"state\":\"([a-z]+)\"");
                return m.Success ? m.Groups[1].Value : "";
            }

            public static string Esc(string v) { return v.Replace("\\", "\\\\").Replace("\"", "\\\""); }

            public static void Shutdown() { if (Attached) { Attached = false; try { s3_shutdown(); } catch (Exception) { } } }
        }
#endif

        void Timeline(Movie m, string state)
        {
            if (m == null || lastPos < 0) return;
            try
            {
                Plex.Http("GET", Url(m.Srv, "/:/timeline?ratingKey=" + m.Key + "&key=%2Flibrary%2Fmetadata%2F" + m.Key + "&state=" + state
                    + "&time=" + lastPos.ToString(CultureInfo.InvariantCulture) + "&duration=" + Math.Max(lastDur, m.Duration).ToString(CultureInfo.InvariantCulture)), m.Srv.Token, 8000);
            }
            catch (Exception) { }
        }

#if !PLAYER
        // F4 / Esc / Enter (lip sync): stop here and go back to the library.
        void StopFilm(bool saveLip)
        {
            if (player == null) return;
            playTimer.Stop();
            if (lipSync && saveLip)
            {
                unpluggedDelay = ClampDelay(TotalDelay() + lipDelta - LookAheadMs());
                SetIni(DelayKey, unpluggedDelay.ToString(CultureInfo.InvariantCulture));
            }
            Show();
            Activate();
            Busy("Stopping...");
            Bg2(delegate
            {
                try
                {
                    string h = WebGet("/variables.html", 1500);
                    long pos = Var(h, "position"), dur = Var(h, "duration");
                    if (pos >= 0 && dur > 0) { lastPos = pos; lastDur = dur; }
                }
                catch (Exception) { }
                CloseUnplugged();
            }, delegate { FilmEnded(); });
        }

#endif
        void FilmEnded()
        {
            playTimer.Stop();
#if PLAYER
            FrmRestore();   // 2.65.0: the desktop's refresh rate in the library
            frmResumeAt = DateTime.MaxValue;
#endif
            UnregisterHotKey(Handle, HK_F4);
            for (int id = HK_L; id <= HK_ESC; id++) UnregisterHotKey(Handle, id);
            Movie m = playing;
            bool lip = lipSync;
            bool fel = false;
            bool grey = laserGrey;   // 2.244.8
            laserGrey = false;
            player = null;
            playing = null;
            lipSync = false;
            if (!Visible) { Show(); Activate(); }
#if PLAYER
            if (grey) PublishView();
#endif
            if (lip || fel || grey)
            {
                scr = SetScreen; tab = TabSettings; navFocus = false;
#if PLAYER
                setIdx = fel ? 12 : 1;   // Lip sync test (2.71.0: one row higher); 2.87.1: FEL test clips
                PicGoRow(grey ? "Grey laser test" : fel ? "Test clips" : "Lip sync test");   // 2.183.0: its row on the Settings page
#else
                setIdx = 2;
#endif
                Invalidate();
                return;
            }
#if PLAYER
            // 2.57.0: back to the film's page (marked watched when it was seen to the end).
            if (m != null) { det = m; scr = Screen2.Details; detBtn = 0; detOnVersion = false; }
            else scr = detailsFrom == Screen2.Movies ? Screen2.Movies : Screen2.Home;
            // 2.68.0: an episode seen to the end: the next one, after a countdown.
            if (m != null && endedNat && m.Type == "episode" && Ini("NextEpisode", "1") != "0") NextUp(m);
            endedNat = false;
#else
            scr = detailsFrom == Screen2.Movies ? Screen2.Movies : Screen2.Home;
#endif
            tab = detailsFrom == Screen2.Movies ? 1 : ((detailsFrom == Screen2.Show || detailsFrom == Screen2.Shows) && TabTV >= 0 ? TabTV : 0);
            navFocus = false;
            Invalidate();
            if (m == null) return;
            long pos = lastPos, dur = Math.Max(lastDur, m.Duration);
            Bg2(delegate
            {
                bool done = pos < 0 && dur > 0 ? false : dur > 0 && pos >= dur * 0.9;
                if (pos < 0) pos = 0;
                Timeline(m, "stopped");
                if (done) Plex.Http("GET", Url(m.Srv, "/:/scrobble?identifier=com.plexapp.plugins.library&key=" + m.Key), m.Srv.Token, 10000);
                m.Offset = done ? 0 : pos;
                if (done) m.ViewCount = Math.Max(1, m.ViewCount);
            }, delegate { RefreshContinue(); Invalidate(); });
            libNextCheck = DateTime.Now.AddSeconds(5);   // 2.152.0: anything added while the film played
        }

#if !PLAYER
        // ---- leaving: Unplugged back to the Video Processor ------------------------------------
        bool exiting;
        public void ExitToProcessor()
        {
            if (exiting) return;
            exiting = true;
            if (pinTimer != null) pinTimer.Stop();
            Show();
            Busy("Back to Video Processor...");
            Movie m = playing;
            bool hadFilm = player != null;
            playTimer.Stop();
            UnregisterHotKey(Handle, HK_F4);
            for (int id = HK_L; id <= HK_ESC; id++) UnregisterHotKey(Handle, id);
            Bg2(delegate
            {
                if (hadFilm)
                {
                    try
                    {
                        string h = WebGet("/variables.html", 1500);
                        long pos = Var(h, "position"), dur = Var(h, "duration");
                        if (pos >= 0 && dur > 0) { lastPos = pos; lastDur = dur; }
                    }
                    catch (Exception) { }
                    if (m != null) Timeline(m, "stopped");
                }
                CloseUnplugged();
                RestoreUnplugged();
                ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(workRoot, "Unplugged.exe"));
                psi.WorkingDirectory = workRoot;
                psi.UseShellExecute = false;
                Process.Start(psi);
            }, delegate { Close(); });
        }

#endif
        // Leave the host's way (F7 Source row, ClipGuard closing).
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closing = true;
#if PLAYER
            try { if (backdrop != null) { backdrop.Close(); backdrop = null; } } catch (Exception) { }
#endif
            if (cursorHidden) { Cursor.Show(); cursorHidden = false; }
            if (mouseTimer != null) mouseTimer.Stop();
            lock (imgLock) Monitor.PulseAll(imgLock);
            playTimer.Stop();
            if (pinTimer != null) pinTimer.Stop();
            UnregisterHotKey(Handle, HK_F4);
            for (int id = HK_L; id <= HK_ESC; id++) UnregisterHotKey(Handle, id);
            if (savedMode != null) { try { RestoreUnplugged(); } catch (Exception) { } }
#if PLAYER
            Quit();
#endif
            lock (imgLock) { foreach (Image im in imgs.Values) im.Dispose(); imgs.Clear(); }
            base.OnFormClosed(e);
            host.MediaClosed();
        }

        // ---- 0.9.2: mouse. Whatever is drawn as a choice registers where it is (Hit); the
        // pointer selects it, a click selects and opens it (OK), right-click is Back, the wheel
        // is Up / Down. Dialogs and menus still take their keys (a click there is OK).
        sealed class HitZone { public RectangleF R; public Action Select; }
        readonly List<HitZone> hits = new List<HitZone>();
        Point lastMouse = new Point(-1, -1);
        DateTime mouseQuietUntil = DateTime.MinValue;

        float hitDy;
        void Hit(RectangleF r, Action select)
        {
            if (DialogOpen()) return;   // a dialog over the page has the mouse
            r.Y -= hitDy;   // 2.99.0: the details screen scrolls
            hits.Add(new HitZone { R = r, Select = select });
        }

        bool DialogOpen()
        {
#if PLAYER
            if (calState != 0 || pjDlg != 0 || aboutOn || greetOn || geoEdit) return true;
#endif
            return learning;
        }

        // 2.105.1: with an anamorphic lens the player's own screens are drawn squeezed sideways
        // by its factor (centred), so through the lens they come out the right shape.
        float LensSqueeze()
        {
#if PLAYER
            return scrProf.Lens > 100 ? scrProf.Lens / 100f : 1f;
#else
            return 1f;
#endif
        }

        PointF ToLayout(Point p)
        {
            float sx = ClientSize.Width / 1920f, sy = ClientSize.Height / 1080f, sc = Math.Min(sx, sy);
            float scx = sc / LensSqueeze();
            return new PointF((p.X - (ClientSize.Width - 1920 * scx) / 2) / scx, (p.Y - (ClientSize.Height - 1080 * sc) / 2) / sc);
        }

        HitZone HitAt(Point p)
        {
            PointF q = ToLayout(p);
            for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].R.Contains(q)) return hits[i];
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Math.Abs(e.X - lastMouse.X) + Math.Abs(e.Y - lastMouse.Y) < 3) return;   // only a real move selects
            lastMouse = e.Location;
            if (DateTime.Now < mouseQuietUntil) return;
            HitZone z = HitAt(e.Location);
            if (z != null) { z.Select(); Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
#if PLAYER
            if (SsInput()) return;   // 2.249.0: this click only ends the screensaver
#endif
            if (e.Button == MouseButtons.Right) { OnKey(Keys.Escape); Invalidate(); return; }
            if (e.Button != MouseButtons.Left) return;
            if (DialogOpen() || sortOpen) { OnKey(Keys.Enter); Invalidate(); return; }
            HitZone z = HitAt(e.Location);
            if (z == null) return;
            z.Select();
            // a settings row with a value: a click steps it, like Right; everything else opens
            Keys k = Keys.Enter;
            if (scr == Screen2.Settings && !navFocus)
            {
                string[] rows = SettingsRows();
                if (setIdx >= 0 && setIdx < rows.Length && rows[setIdx].Contains("Left / Right")) k = Keys.Right;
            }
#if PLAYER
            else if (scr == Screen2.Picture && !navFocus && picSec >= 0)   // 2.183.0: the same for the old Settings rows on the Settings page
            {
                int si = PicSetIdx(picSec, picIdx);
                string[] rows = si >= 0 ? SettingsRows() : null;
                if (rows != null && si < rows.Length && rows[si].Contains("Left / Right")) k = Keys.Right;
            }
#endif
            mouseQuietUntil = DateTime.Now.AddMilliseconds(400);   // what opens can sit under the pointer
            OnKey(k);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
#if PLAYER
            if (SsInput()) return;   // 2.249.0
#endif
            int n = Math.Max(1, Math.Abs(e.Delta) / 120);
            Keys k = e.Delta > 0 ? Keys.Up : Keys.Down;
            // a row of posters scrolls sideways
            if ((scr == Screen2.Home) && !navFocus && (ModifierKeys & Keys.Shift) != 0) k = e.Delta > 0 ? Keys.Left : Keys.Right;
            for (int i = 0; i < n; i++) OnKey(k);
            mouseQuietUntil = DateTime.Now.AddMilliseconds(300);
            Invalidate();
        }

        // The pointer shows while the mouse moves and hides after 3 s still. During a film
        // (whose picture belongs to the engine's window) the mouse is read here: a move shows
        // the playback bar, a left click is Play / Pause, a right click is Back.
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        System.Windows.Forms.Timer mouseTimer;
        Point mousePos = new Point(int.MinValue, 0);
        DateTime mouseMoved = DateTime.MinValue;
        bool mouseL, mouseR;

        void StartMouseTimer()
        {
            if (mouseTimer != null) return;
            mouseTimer = new System.Windows.Forms.Timer();
            mouseTimer.Interval = 60;
            mouseTimer.Tick += delegate { MouseTick(); };
            mouseTimer.Start();
        }

        static bool OursInFront()
        {
            try
            {
                uint pid;
                GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                return pid == (uint)Process.GetCurrentProcess().Id;
            }
            catch (Exception) { return false; }
        }

        void MouseTick()
        {
            if (closing) return;
            bool front = OursInFront();
            Point p = Cursor.Position;
            bool moved = mousePos.X != int.MinValue && (Math.Abs(p.X - mousePos.X) + Math.Abs(p.Y - mousePos.Y) >= 3);
            mousePos = p;
            if (moved && front)
            {
                mouseMoved = DateTime.Now;
#if PLAYER
                ssOurInput = DateTime.Now;
                if (ssOn) SsWake();   // 2.249.0: a mouse move ends the screensaver
#endif
                if (cursorHidden) { Cursor.Show(); cursorHidden = false; }
#if PLAYER
                if (playing != null && player != null && !capturing) ShowBar(3000);
#endif
            }
            else if (!cursorHidden && (DateTime.Now - mouseMoved).TotalSeconds > 3) { Cursor.Hide(); cursorHidden = true; }
#if PLAYER
            bool l = (GetAsyncKeyState(0x01) & 0x8000) != 0, r = (GetAsyncKeyState(0x02) & 0x8000) != 0;
            if (front && playing != null && player != null && !capturing)
            {
                if (l && !mouseL) PlayerKey(menuOpen ? Keys.Enter : Keys.MediaPlayPause, false, false);
                if (r && !mouseR) PlayerKey(Keys.Escape, false, false);
            }
            mouseL = l; mouseR = r;
            SsTick();
#endif
        }

#if PLAYER
        // ---- 2.249.0: screensaver ------------------------------------------------------------
        // After 3 minutes with no key, remote button or mouse input, on the menus only (never
        // while a film plays, the capture card runs, or a test / dialog is up), a random film's
        // backdrop from the Plex library fills the screen, a new one every 30 s. Any key, click
        // or mouse move ends it; that first key only wakes it. Its own two 4K pictures (the one
        // shown and the next), not the shared image cache, so a night of it doesn't fill memory;
        // the files on disk are the same ones the start screen uses.
        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
        const int SsIdleSec = 180, SsEverySec = 30;
        bool ssOn, ssLoading;
        DateTime ssOurInput = DateTime.Now, ssShownAt = DateTime.MinValue, ssWokeAt = DateTime.MinValue;
        Bitmap ssCur, ssNext;
        readonly Random ssRnd = new Random();

        static double SysIdleSec()
        {
            LASTINPUTINFO li = new LASTINPUTINFO();
            li.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref li)) return 0;
            return unchecked((uint)Environment.TickCount - li.dwTime) / 1000.0;
        }

        bool SsAllowed()
        {
            if (closing || learning || capturing || player != null || playing != null) return false;
            if (calState != 0 || geoEdit) return false;
            if (scr == Screen2.Busy || scr == Screen2.SignIn || scr == Screen2.Starting) return false;
            return OursInFront();
        }

        void SsTick()
        {
            if (ssOn)
            {
                if (!SsAllowed()) { SsWake(); return; }
                if (ssNext != null && (ssCur == null || (DateTime.Now - ssShownAt).TotalSeconds >= SsEverySec)) SsAdvance();
                else if (ssNext == null && !ssLoading) SsFetch();
                return;
            }
            double idle = Math.Min(SysIdleSec(), (DateTime.Now - ssOurInput).TotalSeconds);
            if (idle < SsIdleSec || !SsAllowed()) return;
            ssOn = true;
            if (ssNext != null) SsAdvance();
            else if (!ssLoading) SsFetch();
        }

        // the picture waiting becomes the one shown; the one after it starts loading
        void SsAdvance()
        {
            if (ssNext == null) return;
            if (ssCur != null) ssCur.Dispose();
            ssCur = ssNext; ssNext = null;
            ssShownAt = DateTime.Now;
            Invalidate();
            if (!ssLoading) SsFetch();
        }

        void SsFetch()
        {
            List<Movie> withArt = movies.FindAll(delegate(Movie mm) { return mm.Art.Length > 0 && mm.Srv != null; });
            if (withArt.Count == 0) return;
            Movie m = withArt[ssRnd.Next(withArt.Count)];
            ssLoading = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Bitmap bm = null;
                try
                {
                    string key = m.Srv.Id + "|" + m.Art + "@3840x2160";   // the same file the start screen keeps
                    string file = Path.Combine(cacheDir, Hash(key) + ".jpg");
                    byte[] b = File.Exists(file) ? File.ReadAllBytes(file) : null;
                    if (b == null)
                    {
                        b = Plex.Bytes(m.Srv.Uri + "/photo/:/transcode?width=3840&height=2160&minSize=1&upscale=1&url=" + Uri.EscapeDataString(m.Art)
                            + "&X-Plex-Token=" + Uri.EscapeDataString(m.Srv.Token), 15000);
                        try { File.WriteAllBytes(file, b); } catch (Exception) { }
                    }
                    using (MemoryStream ms = new MemoryStream(b))
                    using (Image tmp = Image.FromStream(ms))
                        bm = new Bitmap(tmp);
                }
                catch (Exception) { }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        ssLoading = false;
                        if (bm == null) return;   // the next tick tries another film
                        if (closing) { bm.Dispose(); return; }
                        if (ssNext != null) ssNext.Dispose();
                        ssNext = bm;
                    });
                }
                catch (Exception) { if (bm != null) bm.Dispose(); }
            });
        }

        void SsWake()
        {
            ssOn = false;
            ssWokeAt = DateTime.Now;
            ssOurInput = DateTime.Now;
            if (ssCur != null) { ssCur.Dispose(); ssCur = null; }   // the next one stays loaded for next time
            Invalidate();
        }

        // a key, remote button or click: true when it only woke the screensaver (swallowed)
        bool SsInput()
        {
            ssOurInput = DateTime.Now;
            if (ssOn) { SsWake(); return true; }
            return (DateTime.Now - ssWokeAt).TotalMilliseconds < 300;   // a key right behind the waking one
        }
#endif

        // ---- drawing (a 1920 x 1080 layout, scaled to the screen) -------------------------------
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
#if PLAYER
            // 2.108.0: with screen geometry on, drawn whole off screen, then bent to the screen
            int[] gp = GeoPts();
            int[] cp = CaPts();   // 2.157.4
            if ((gp != null || cp != null) && ClientSize.Width > 16 && ClientSize.Height > 16)
            {
                try
                {
                    using (Bitmap flat = new Bitmap(ClientSize.Width, ClientSize.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        using (Graphics fg = Graphics.FromImage(flat)) PaintFlat(fg);
                        Bitmap bent = gp != null ? GeoBend(flat, gp, 0) : null;
                        try
                        {
                            Bitmap shown = bent ?? flat;
                            if (cp != null) using (Bitmap sh = CaShift(shown, cp, 0)) e.Graphics.DrawImageUnscaled(sh, 0, 0);
                            else e.Graphics.DrawImageUnscaled(shown, 0, 0);
                        }
                        finally { if (bent != null) bent.Dispose(); }
                    }
                    return;
                }
                catch (Exception) { }
            }
#endif
            PaintFlat(e.Graphics);
        }
        void PaintFlat(Graphics g)
        {
            g.Clear(Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;   // 2.174.0: smooth, not snapped to the pixel grid (was AntiAliasGridFit)
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float sx = ClientSize.Width / 1920f, sy = ClientSize.Height / 1080f, sc = Math.Min(sx, sy);
            float scx = sc / LensSqueeze();   // 2.105.1
            g.TranslateTransform((ClientSize.Width - 1920 * scx) / 2, (ClientSize.Height - 1080 * sc) / 2);
            g.ScaleTransform(scx, sc);
            hits.Clear();   // 0.9.2: the mouse targets, as drawn
#if PLAYER
            if (ssOn && ssCur != null) { try { DrawFit(g, ssCur, new RectangleF(0, 0, 1920, 1080)); } catch (Exception) { } return; }   // 2.249.0: screensaver
#endif
            try
            {
                switch (scr)
                {
                    case Screen2.Busy: Center(g, busyText, 34, Color.White, 520); break;
                    case Screen2.SignIn: DrawSignIn(g); break;
                    case Screen2.Details: DrawDetails(g); break;
#if PLAYER
                    case Screen2.Show: DrawShowPage(g); break;
                    case Screen2.Starting: DrawStarting(g); break;
#endif
                    default:
                        DrawNav(g);
                        if (scr == Screen2.Home) DrawHome(g);
                        else if (scr == Screen2.Movies || scr == Screen2.Shows) DrawGrid(g);
#if PLAYER
                        else if (scr == Screen2.VP) DrawVP(g);
                        else if (scr == Screen2.Picture) DrawPicture(g);
                        else if (scr == Screen2.ClipGuard) DrawCgTab(g);
                        else if (scr == Screen2.Power) DrawPower(g);
#endif
                        else DrawSettings(g);
                        break;
                }
                if (sortOpen && (scr == Screen2.Movies || scr == Screen2.Shows)) DrawSortMenu(g);   // 2.86.1
                if (message.Length > 0) DrawMessage(g);
                if (learning) DrawLearn(g);
#if PLAYER
                if (calState != 0) DrawCalDlg(g);
                if (pjDlg != 0) DrawPjDlg(g);   // 2.0.2
                if (aboutOn) DrawAbout(g);   // 2.89.1
                if (greetOn) DrawGreet(g);   // 2.100.0
                if (geoEdit) DrawGeoEdit(g);   // 2.105.0
#endif
            }
            catch (Exception) { }
        }

        // ---- 2.104.0: speed: images and fonts ------------------------------------------
        // Every image is kept a second time at the exact size it is drawn on the screen
        // (4K pixels), made once with high-quality scaling, then drawn 1:1. A backdrop's dim
        // layer is baked into its copy. Before, every redraw rescaled every poster and the
        // 4K backdrop with the slowest scaling GDI+ has, on each remote key.
        sealed class ScaledKey : IEquatable<ScaledKey>
        {
            public Image Src; public int W, H, Dim; public Color DimC;
            public bool Equals(ScaledKey o) { return o != null && ReferenceEquals(Src, o.Src) && W == o.W && H == o.H && Dim == o.Dim && DimC.ToArgb() == o.DimC.ToArgb(); }
            public override bool Equals(object o) { return Equals(o as ScaledKey); }
            public override int GetHashCode() { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Src) ^ (W * 397) ^ (H * 7919) ^ (Dim << 24) ^ DimC.ToArgb(); }
        }
        static readonly Dictionary<ScaledKey, LinkedListNode<KeyValuePair<ScaledKey, Bitmap>>> scaled = new Dictionary<ScaledKey, LinkedListNode<KeyValuePair<ScaledKey, Bitmap>>>();
        static readonly LinkedList<KeyValuePair<ScaledKey, Bitmap>> scaledLru = new LinkedList<KeyValuePair<ScaledKey, Bitmap>>();
        static long scaledBytes;
        const long ScaledMax = 320L << 20;   // about 320 MB of ready-sized images

        static Bitmap Scaled(Image src, int w, int h, int dim, Color dimC)
        {
            ScaledKey k = new ScaledKey { Src = src, W = w, H = h, Dim = dim, DimC = dimC };
            LinkedListNode<KeyValuePair<ScaledKey, Bitmap>> node;
            if (scaled.TryGetValue(k, out node)) { scaledLru.Remove(node); scaledLru.AddFirst(node); return node.Value.Value; }
            Bitmap b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics bg = Graphics.FromImage(b))
            {
                bg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                bg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                bg.CompositingQuality = CompositingQuality.HighQuality;
                using (System.Drawing.Imaging.ImageAttributes ia = new System.Drawing.Imaging.ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);   // clean edges
                    bg.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }
                if (dim > 0) using (SolidBrush db = new SolidBrush(Color.FromArgb(dim, dimC))) bg.FillRectangle(db, 0, 0, w, h);
            }
            node = scaledLru.AddFirst(new KeyValuePair<ScaledKey, Bitmap>(k, b));
            scaled[k] = node;
            scaledBytes += (long)w * h * 4;
            while (scaledBytes > ScaledMax && scaledLru.Count > 1)
            {
                LinkedListNode<KeyValuePair<ScaledKey, Bitmap>> last = scaledLru.Last;
                scaledLru.RemoveLast();
                scaled.Remove(last.Value.Key);
                scaledBytes -= (long)last.Value.Value.Width * last.Value.Value.Height * 4;
                last.Value.Value.Dispose();
            }
            return b;
        }

        // Draws src into r (screen units) through its ready-sized copy. dim: a layer of dimC
        // at that alpha baked on top (0 = none).
        static void DrawFit(Graphics g, Image src, RectangleF r, int dim = 0, Color dimC = default(Color))
        {
            if (src == null || r.Width <= 0 || r.Height <= 0) return;
            float s, sy;
            using (Matrix mt = g.Transform) { s = Math.Abs(mt.Elements[0]); sy = Math.Abs(mt.Elements[3]); }
            if (s <= 0) s = 1;
            if (sy <= 0) sy = s;
            int w = Math.Max(1, (int)Math.Round(r.Width * s)), h = Math.Max(1, (int)Math.Round(r.Height * sy));   // 2.105.1: x and y apart (the lens squeeze)
            Bitmap b;
            try { b = Scaled(src, w, h, dim, dimC); }
            catch (Exception) { g.DrawImage(src, r); return; }   // e.g. out of memory: draw it the old way
            InterpolationMode im = g.InterpolationMode;
            PixelOffsetMode po = g.PixelOffsetMode;
            CompositingQuality cq = g.CompositingQuality;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;   // 1:1: nothing to scale
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.DrawImage(b, r);
            g.InterpolationMode = im; g.PixelOffsetMode = po; g.CompositingQuality = cq;
        }

        // Fonts made once per size and kept (Txt, TextBox and the like made a new one for
        // every line of text on every redraw).
        static readonly Dictionary<long, Font> fontCache = new Dictionary<long, Font>();
        static Font FontC(float size, bool bold)
        {
            long k = ((long)Math.Round(size * 100) << 1) | (bold ? 1L : 0L);
            Font f;
            if (!fontCache.TryGetValue(k, out f)) { f = F(size, bold); fontCache[k] = f; }
            return f;
        }
        static readonly Dictionary<long, Font> fontCacheC = new Dictionary<long, Font>();

        // 2.174.0: the menus' font is Inter (shipped in the fonts folder: Inter-Regular.ttf, Inter-SemiBold.ttf; SIL Open
        // Font License); "bold" is its SemiBold. Without the files, or if they do not load, Segoe UI as before.
        static System.Drawing.Text.PrivateFontCollection uiFonts;
        static FontFamily uiRegular, uiSemi;
        static bool uiFontsTried;
        static void LoadUiFonts()
        {
            uiFontsTried = true;
            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fonts");
                string fr = Path.Combine(dir, "Inter-Regular.ttf"), fs = Path.Combine(dir, "Inter-SemiBold.ttf");
                if (!File.Exists(fr) || !File.Exists(fs)) return;
                System.Drawing.Text.PrivateFontCollection pfc = new System.Drawing.Text.PrivateFontCollection();
                pfc.AddFontFile(fr);
                pfc.AddFontFile(fs);
                FontFamily reg = null, semi = null;
                foreach (FontFamily ff in pfc.Families)
                {
                    if (ff.Name == "Inter") reg = ff;
                    else if (ff.Name == "Inter SemiBold") semi = ff;
                }
                if (reg != null && semi != null && reg.IsStyleAvailable(FontStyle.Regular) && semi.IsStyleAvailable(FontStyle.Regular))
                { uiFonts = pfc; uiRegular = reg; uiSemi = semi; }
            }
            catch (Exception) { uiRegular = null; uiSemi = null; }
        }
        static Font F(float size, bool bold)
        {
            if (!uiFontsTried) LoadUiFonts();
            if (uiRegular != null && uiSemi != null)
            {
                try { return new Font(bold ? uiSemi : uiRegular, size, FontStyle.Regular, GraphicsUnit.Pixel); } catch (Exception) { }
            }
            return new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }

        static void Txt(Graphics g, string s, float size, bool bold, Color c, float x, float y)
        {
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, FontC(size, bold), b, x, y);
        }

        static void TextBox(Graphics g, string s, float size, bool bold, Color c, RectangleF r)
        {
            Font f = FontC(size, bold);
            using (SolidBrush b = new SolidBrush(c))
            using (StringFormat sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.EllipsisWord;
                g.DrawString(s, f, b, r, sf);
            }
        }

        static void Center(Graphics g, string s, float size, Color c, float y)
        {
            Font f = FontC(size, false);
            using (SolidBrush b = new SolidBrush(c))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                g.DrawString(s, f, b, new RectangleF(160, y, 1600, 400), sf);
            }
        }

        // The selection: yellow with a white outline.
        // 2.173.0: the new look: rounded cards, and the focus is one rounded outline in the theme's highlight
        static void FillCard(Graphics g, RectangleF r)
        {
            using (SolidBrush b = new SolidBrush(Card)) using (GraphicsPath p = RoundRect(r, 10)) g.FillPath(b, p);
        }
        static void Focus(Graphics g, RectangleF r)
        {
            using (GraphicsPath p = RoundRect(new RectangleF(r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6), 12)) using (Pen y = new Pen(Yellow, 4)) g.DrawPath(y, p);
        }

#if PLAYER
        static readonly Color NavBlue = Color.FromArgb(92, 155, 255), NavCyan = Color.FromArgb(56, 214, 224), NavIdle = Color.FromArgb(143, 152, 170);
        static void NavShield(Graphics g, float x, float y, float size)
        {
            float k = size / 48f;
            Func<float, float, PointF> P = (px, py) => new PointF(x + px * k, y + py * k);
            using (GraphicsPath sh = new GraphicsPath())
            {
                sh.AddLine(P(24, 3), P(42, 9)); sh.AddLine(P(42, 9), P(42, 23));
                sh.AddBezier(P(42, 23), P(42, 34), P(34, 41), P(24, 45));
                sh.AddBezier(P(24, 45), P(14, 41), P(6, 34), P(6, 23));
                sh.AddLine(P(6, 23), P(6, 9)); sh.CloseFigure();
                using (LinearGradientBrush lb = new LinearGradientBrush(P(0, 0), P(48, 48), NavBlue, NavCyan)) g.FillPath(lb, sh);
            }
            using (Pen ln = new Pen(Color.FromArgb(11, 16, 32), 3.2f * k) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(ln, new PointF[] { P(11, 31), P(17, 22), P(21, 27), P(26, 14), P(30, 14), P(33, 22), P(37, 18) });
            using (Pen cl = new Pen(Color.White, 3.2f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(cl, P(24.2f, 14), P(31.8f, 14));
        }
        static void NavIcon(Graphics g, string name, float x, float y, float size, Color c)
        {
            float k = size / 24f;
            Func<float, float, PointF> P = (px, py) => new PointF(x + px * k, y + py * k);
            using (Pen p = new Pen(c, 2.1f * k) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (name == "Home")
                {
                    g.DrawLines(p, new PointF[] { P(3, 11), P(12, 4), P(21, 11) });
                    g.DrawLines(p, new PointF[] { P(5, 10), P(5, 20), P(10, 20), P(10, 14), P(14, 14), P(14, 20), P(19, 20), P(19, 10) });
                }
                else if (name == "Movies")
                {
                    using (GraphicsPath r = RoundRect(new RectangleF(x + 3 * k, y + 4 * k, 18 * k, 16 * k), 2 * k)) g.DrawPath(p, r);
                    g.DrawLine(p, P(7, 4), P(7, 20)); g.DrawLine(p, P(17, 4), P(17, 20));
                    foreach (float yy in new float[] { 8, 12, 16 }) { g.DrawLine(p, P(3, yy), P(7, yy)); g.DrawLine(p, P(17, yy), P(21, yy)); }
                }
                else if (name == "TV Shows")
                {
                    using (GraphicsPath r = RoundRect(new RectangleF(x + 3 * k, y + 6 * k, 18 * k, 12 * k), 2 * k)) g.DrawPath(p, r);
                    g.DrawLine(p, P(8, 21), P(16, 21)); g.DrawLine(p, P(12, 18), P(12, 21));
                    g.DrawLines(p, new PointF[] { P(9, 2), P(12, 6), P(15, 2) });
                }
                else if (name == "Settings")
                {
                    g.DrawEllipse(p, x + 9 * k, y + 9 * k, 6 * k, 6 * k);
                    g.DrawEllipse(p, x + 5.5f * k, y + 5.5f * k, 13 * k, 13 * k);
                    using (Pen t = new Pen(c, 3.2f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            float cx = (float)Math.Cos(a), sy = (float)Math.Sin(a);
                            g.DrawLine(t, P(12 + 6.6f * cx, 12 + 6.6f * sy), P(12 + 9.4f * cx, 12 + 9.4f * sy));
                        }
                }
                else if (name == "Video Processor")
                {
                    using (GraphicsPath r = RoundRect(new RectangleF(x + 3 * k, y + 5 * k, 18 * k, 13 * k), 2 * k)) g.DrawPath(p, r);
                    g.DrawLine(p, P(8, 21), P(16, 21));
                    g.DrawLine(p, P(7, 11.5f), P(15, 11.5f));
                    g.DrawLines(p, new PointF[] { P(12, 8.5f), P(15, 11.5f), P(12, 14.5f) });
                }
                else if (name == "Power")
                {
                    g.DrawLine(p, P(12, 3), P(12, 12));
                    g.DrawArc(p, x + 4 * k, y + 5 * k, 16 * k, 16 * k, -50, 280);
                }
            }
        }
        void DrawNav(Graphics g)
        {
            SmoothingMode sm0 = g.SmoothingMode; TextRenderingHint th0 = g.TextRenderingHint;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            const float barH = 112;
            using (LinearGradientBrush bb = new LinearGradientBrush(new RectangleF(0, 0, 1920, barH + 1), Color.FromArgb(21, 26, 38), Color.FromArgb(14, 17, 25), LinearGradientMode.Vertical))
                g.FillRectangle(bb, 0, 0, 1920, barH);
            using (SolidBrush lb = new SolidBrush(Color.FromArgb(45, 95, 184))) g.FillRectangle(lb, 0, barH - 2, 1920, 2);
            // the logo and the name
            NavShield(g, 96, 24, 62);
            string word = AppName.EndsWith(" Media Player") ? AppName.Substring(0, AppName.Length - 13) : AppName;
            Font wf = FontC(42, true);
            SizeF ws = g.MeasureString(word, wf);
            using (LinearGradientBrush gb = new LinearGradientBrush(new RectangleF(170, 18, ws.Width, 50), Color.FromArgb(127, 176, 255), NavCyan, LinearGradientMode.Horizontal))
                g.DrawString(word, wf, gb, 170, 16);
            float mx = 174, mw = 0;
            using (Font mf = F(17, false)) using (SolidBrush mb = new SolidBrush(Color.FromArgb(155, 164, 180)))
                foreach (char ch in "MEDIA PLAYER")
                {
                    string cs = ch.ToString();
                    g.DrawString(cs, mf, mb, mx, 68);
                    mx += (ch == ' ' ? 6 : g.MeasureString(cs, mf, 100, StringFormat.GenericTypographic).Width) + 6.5f;
                }
            mw = Math.Max(ws.Width, mx - 170);
            // the tabs
            float x = 170 + mw + 60;
            using (Font f = F(22, true))
            using (StringFormat cf = new StringFormat { Alignment = StringAlignment.Center })
                for (int i = 0; i < TabNames.Length; i++)
                {
                    float lw = g.MeasureString(TabNames[i], f).Width;
                    float w = Math.Max(lw, 36) + 52;
                    bool on = i == tab;
                    Color c = on ? Color.White : NavIdle;
                    NavIcon(g, TabNames[i], x + w / 2 - 17, 20, 34, c);
                    using (SolidBrush b = new SolidBrush(c)) g.DrawString(TabNames[i], f, b, new RectangleF(x, 58, w, 32), cf);
                    if (on) NavUnderline(g, x + 18, w - 36, barH);
                    { int ii = i; Hit(new RectangleF(x, 12, w, 88), delegate { navFocus = true; if (tab != ii) { tab = ii; scr = TabScreen(tab); } }); }
                    if (navFocus && on) Focus(g, new RectangleF(x + 4, 14, w - 8, 80));
                    x += w;
                }
            g.SmoothingMode = sm0; g.TextRenderingHint = th0;
            Txt(g, "Arrows: move    Enter: open    Esc: back    F4: Video Processor", 18, false, Grey, 96, 1036);
        }
        static void NavUnderline(Graphics g, float x, float w, float barH)
        {
            for (int j = 4; j >= 1; j--)   // the glow
                using (SolidBrush gb = new SolidBrush(Color.FromArgb(22, NavBlue)))
                using (GraphicsPath gp = RoundRect(new RectangleF(x - j * 3, barH - 12 - j * 3, w + j * 6, 4 + j * 6), 2 + j * 3)) g.FillPath(gb, gp);
            using (SolidBrush ub = new SolidBrush(NavBlue)) using (GraphicsPath up = RoundRect(new RectangleF(x, barH - 12, w, 4), 2)) g.FillPath(ub, up);
        }
#else
        void DrawNav(Graphics g)
        {
            Txt(g, AppName, 30, true, Color.White, 96, 40);
            string[] tabs = TabNames;
            float x = TabNames.Length > 6 ? 470 : 560;
            using (Font f = F(26, true))
                for (int i = 0; i < tabs.Length; i++)
                {
                    SizeF sz = g.MeasureString(tabs[i], f);
                    if (i == tab) using (SolidBrush pb = new SolidBrush(Dim)) using (GraphicsPath pp = RoundRect(new RectangleF(x - 14, 38, sz.Width + 28, 52), 26)) g.FillPath(pb, pp);   // 2.173.0: the open tab is a pill (was an underline)
                    using (SolidBrush b = new SolidBrush(i == tab ? Color.White : Grey)) g.DrawString(tabs[i], f, b, x, 44);
                    { int ii = i; Hit(new RectangleF(x - 4, 44, sz.Width + 8, 40), delegate { navFocus = true; if (tab != ii) { tab = ii; scr = TabScreen(tab); } }); }
                    if (navFocus && i == tab) Focus(g, new RectangleF(x - 4, 44, sz.Width + 8, 40));
                    x += sz.Width + 40;
                }
            Txt(g, "Arrows: move    Enter: open    Esc: back    F4: Video Processor", 18, false, Grey, 96, 1036);
        }
#endif

        // 2.131.0: depth on the covers: a soft shadow under each; the chosen one comes forward
        // (6% bigger, growing upwards so its title stays clear, with a deeper shadow and a soft
        // glow); the others step back a little (dimmed) while one in the same row or grid is
        // chosen; rounded corners and a faint light along the top edge, as if lit from above.
        void Poster(Graphics g, Movie m, int idx, float x, float y, float w, float h, bool sel, bool dimmed = false)
        {
            if (sel) { x -= w * 0.03f; y -= h * 0.06f; w *= 1.06f; h *= 1.06f; }
            RectangleF r = new RectangleF(x, y, w, h);
            float rad = Math.Max(6f, w * 0.035f);
            if (sel) SoftShadow(g, r, 12, 2.2f, 24, h * 0.035f, Color.Black);
            else SoftShadow(g, r, 8, 1.6f, 20, h * 0.02f, Color.Black);
            if (sel) SoftShadow(g, r, 8, 2.5f, 10, 0, Color.White);   // the glow
            GraphicsState gs = g.Save();
            using (GraphicsPath clip = RoundRect(r, rad)) g.SetClip(clip, CombineMode.Intersect);
            Image im = Img(m, m.Poster, w > 300 ? 720 : 440, w > 300 ? 1080 : 660);   // 2.52.1: sharp on a 4K screen; 2.68.0: an episode shows its show's poster
            if (im != null) DrawFit(g, im, r);
            else
            {
                using (SolidBrush b = new SolidBrush(Tones[Math.Abs(idx) % Tones.Length])) g.FillRectangle(b, r);
                TextBox(g, m.Title, 22, true, Color.White, new RectangleF(x + 14, y + h - 120, w - 28, 110));
            }
            if (m.Offset > 0 && m.Duration > 0)
            {
                using (SolidBrush b = new SolidBrush(Dim)) g.FillRectangle(b, x, y + h - 6, w, 6);
                using (SolidBrush b = new SolidBrush(Yellow)) g.FillRectangle(b, x, y + h - 6, w * Math.Min(1f, (float)m.Offset / m.Duration), 6);
            }
            if (w < 330) { float yb = ResBadge(g, m.Res, x + w - 7, y + 7); yb = HdrTag(g, m, x + w - 7, yb + 4); if (IsHfr(m)) GoldTag(g, "HFR", FpsText(m.Fps), x + w - 7, yb + 4); }   // 2.139.0: and HFR   // 2.88.0; 2.89.0: and the HDR tag
            using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(x, y, w, h * 0.22f + 1), Color.FromArgb(46, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical))
                g.FillRectangle(lb, x, y, w, h * 0.22f);
            if (dimmed) using (SolidBrush b = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillRectangle(b, r);
            g.Restore(gs);
            SmoothingMode sm = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (!sel) using (GraphicsPath edge = RoundRect(r, rad)) using (Pen p = new Pen(Color.FromArgb(60, 255, 255, 255), 1.2f)) g.DrawPath(p, edge);
            else
            {
                // the focus outline (white outside, yellow inside), rounded like the cover
                RectangleF o = r; o.Inflate(6, 6);
                RectangleF i2 = r; i2.Inflate(2.5f, 2.5f);
                using (GraphicsPath po = RoundRect(o, rad + 6)) using (Pen pw = new Pen(Color.White, 3)) g.DrawPath(pw, po);
                using (GraphicsPath pi = RoundRect(i2, rad + 2.5f)) using (Pen py = new Pen(Yellow, 5)) g.DrawPath(py, pi);
            }
            g.SmoothingMode = sm;
        }

        // 2.131.0: a soft shadow (or glow) around a cover: rounded rectangles growing outwards,
        // each faint, so the middle builds up and the edge fades.
        static void SoftShadow(Graphics g, RectangleF r, int layers, float step, int alpha, float dropY, Color c)
        {
            SmoothingMode sm = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, c)))
                for (int i = layers; i >= 1; i--)
                {
                    RectangleF s = r;
                    s.Offset(0, dropY);
                    s.Inflate(i * step, i * step);
                    using (GraphicsPath p = RoundRect(s, Math.Max(6f, r.Width * 0.035f) + i * step)) g.FillPath(b, p);
                }
            g.SmoothingMode = sm;
        }

        // 2.88.0: the film's resolution on its cover: a small chrome-rimmed plate in the top
        // right, silver lettering over a light bar in the resolution's colour (4K red, 1080p
        // blue, 720p and below yellow).
        static readonly string BadgeFamily = PickBadgeFamily();
        static string PickBadgeFamily()
        {
            try
            {
                foreach (FontFamily f in FontFamily.Families)
                    if (f.Name == "Bahnschrift SemiBold Condensed") return f.Name;
                foreach (FontFamily f in FontFamily.Families)
                    if (f.Name == "Bahnschrift") return f.Name;
            }
            catch (Exception) { }
            return "Segoe UI";
        }

        static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---- 2.89.0: HDR tags on the covers. Plex's library lists have no stream details, so
        // the HDR type (and Dolby Vision profile) of films without them is fetched in the
        // background, 40 at a time (/library/metadata/<k1>,<k2>,...), and kept in the cache.
        // Whether a Dolby Vision enhancement layer is full or minimal is not in Plex: the
        // renderer reads it from the RPU while the film plays, and it is remembered here.
        volatile bool hdrFilling;
        // 2.92.0: the home rows keep their own copies of a film; each copy gets the HDR
        // details another copy of it already has, so Continue Watching and Recently Added
        // show the tags too.
        void ShareMedia()
        {
            Dictionary<string, Movie> have = new Dictionary<string, Movie>();
            List<Movie>[] lists = { movies, recent, cont };
            foreach (List<Movie> l in lists)
                if (l != null) foreach (Movie m in l)
                    if (m != null && m.Srv != null && m.Hdr.Length > 0 && !have.ContainsKey(m.Srv.Id + ":" + m.Key)) have[m.Srv.Id + ":" + m.Key] = m;
            foreach (List<Movie> l in lists)
                if (l != null) foreach (Movie m in l)
                {
                    Movie h;
                    if (m == null || m.Srv == null || m.Hdr.Length > 0 || !have.TryGetValue(m.Srv.Id + ":" + m.Key, out h)) continue;
                    m.Hdr = h.Hdr; m.Dovi = h.Dovi;
                    if (m.Fps <= 0) m.Fps = h.Fps;   // 2.139.0
                    if (m.Res.Length == 0) m.Res = h.Res;
                    if (m.Audio.Length == 0) m.Audio = h.Audio;
                }
        }

        void HdrFill()
        {
            ShareMedia();
            if (hdrFilling) return;
            List<Movie> want = new List<Movie>();
            HashSet<string> seen = new HashSet<string>();
            foreach (List<Movie> l in new[] { movies, recent, cont })
                foreach (Movie m in l)
                    if (m != null && m.Srv != null && m.Hdr.Length == 0 && m.Type != "show" && seen.Add(m.Srv.Id + ":" + m.Key)) want.Add(m);
            if (want.Count == 0) return;
            hdrFilling = true;
            Bg2(delegate
            {
                Dictionary<string, List<Movie>> bySrv = new Dictionary<string, List<Movie>>();
                foreach (Movie m in want) { if (!bySrv.ContainsKey(m.Srv.Id)) bySrv[m.Srv.Id] = new List<Movie>(); bySrv[m.Srv.Id].Add(m); }
                int batchGot = 0, singleGot = 0, singleTried = 0, failed = 0;
                foreach (List<Movie> l in bySrv.Values)
                    for (int i = 0; i < l.Count; i += 40)
                    {
                        List<Movie> part = l.GetRange(i, Math.Min(40, l.Count - i));
                        Dictionary<string, Movie> byKey = new Dictionary<string, Movie>();
                        foreach (Movie m in part) byKey[m.Key] = m;
                        try
                        {
                            object mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(part[0].Srv, "/library/metadata/" + string.Join(",", new List<string>(byKey.Keys).ToArray())), part[0].Srv.Token, 30000)), "MediaContainer");
                            foreach (object md in Plex.Arr(mc, "Metadata"))
                            {
                                Movie m;
                                if (!byKey.TryGetValue(Plex.Str(md, "ratingKey"), out m)) continue;
                                bool was = m.Detailed;
                                Plex.FillMedia(m, md);
                                m.Detailed = was;   // only the media: opening the film still fetches the rest
                                if (m.Hdr.Length > 0) batchGot++;
                            }
                        }
                        catch (Exception) { failed++; }
                    }
                // 2.89.1: a request for many films can come back without their streams; the
                // rest one at a time, as the details screen asks (a short pause between them)
                foreach (Movie m in want)
                {
                    if (m.Hdr.Length > 0) continue;
                    singleTried++;
                    try
                    {
                        object mc = Plex.Get(Plex.Json(Plex.Http("GET", Url(m.Srv, "/library/metadata/" + m.Key), m.Srv.Token, 15000)), "MediaContainer");
                        object[] md = Plex.Arr(mc, "Metadata");
                        if (md.Length > 0)
                        {
                            bool was = m.Detailed;
                            Plex.FillMedia(m, md[0]);
                            m.Detailed = was;
                            if (m.Hdr.Length > 0) singleGot++;
                        }
                    }
                    catch (Exception) { failed++; }
                    Thread.Sleep(30);
                }
                try
                {
                    File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "MediaPlayer", "hdrfill.log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  wanted " + want.Count + ", from batches " + batchGot
                        + ", one by one " + singleGot + " of " + singleTried + ", failed requests " + failed + "\r\n");
                }
                catch (Exception) { }
            }, delegate { hdrFilling = false; ShareMedia(); SaveLibraryCache(); Invalidate(); }, delegate(Exception ex) { hdrFilling = false; });
        }

        // Full / minimal enhancement layers seen while playing, by server and film.
        static Dictionary<string, string> dvElSeen;
        static string DvElPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "MediaPlayer", "dvel.txt"); } }
        static string DvElOf(Movie m)
        {
            if (m.DvEl.Length > 0 || m.Srv == null) return m.DvEl;
            if (dvElSeen == null)
            {
                dvElSeen = new Dictionary<string, string>();
                try { foreach (string l in File.ReadAllLines(DvElPath)) { string[] f = l.Split('\t'); if (f.Length == 2) dvElSeen[f[0]] = f[1]; } } catch (Exception) { }
            }
            string v;
            if (dvElSeen.TryGetValue(m.Srv.Id + ":" + m.Key, out v)) m.DvEl = v;
            return m.DvEl;
        }
        static void DvElRemember(Movie m, string v)
        {
            if (m == null || m.Srv == null || DvElOf(m) == v) return;
            m.DvEl = v;
            dvElSeen[m.Srv.Id + ":" + m.Key] = v;
            try
            {
                List<string> lines = new List<string>();
                foreach (KeyValuePair<string, string> kv in dvElSeen) lines.Add(kv.Key + "\t" + kv.Value);
                File.WriteAllLines(DvElPath, lines.ToArray());
            }
            catch (Exception) { }
        }

        // The tag under the resolution badge: DV with its profile (and FEL / MEL once known),
        // HDR10, HLG; nothing for SDR. Public: HDR for Dolby Vision and HDR10.
        static float HdrTag(Graphics g, Movie m, float right, float top)
        {
            string t = "", chip = "";
            if (m.Hdr == "Dolby Vision")
            {
                t = "DV";
                string prof = m.Dovi.Length > 0 ? m.Dovi.Split('.')[0] : "";
                chip = prof.Length > 0 ? "P" + prof : "";
                string el = prof == "7" ? DvElOf(m) : "";
                if (el.Length > 0) chip += " " + el;
            }
            else if (m.Hdr == "HDR10") t =
                "HDR";
            else if (m.Hdr == "HLG") t = "HLG";
            if (t.Length == 0) return top - 4;
            return GoldTag(g, t, chip, right, top);
        }

        // 2.139.0: high frame rate: above 30 frames a second (48, 60, 120)
        static bool IsHfr(Movie m) { return m.Fps > 30.5; }
        static string FpsText(double fps) { return Math.Round(fps).ToString(CultureInfo.InvariantCulture); }

        // The gold tag (2.89.0's HDR tag): gold name on black in a white outline, an optional gold chip;
        // returns its bottom edge.
        static float GoldTag(Graphics g, string t, string chip, float right, float top)
        {
            SmoothingMode sm = g.SmoothingMode;
            TextRenderingHint th = g.TextRenderingHint;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (Font f = new Font(BadgeFamily, 11.5f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font fc = new Font(BadgeFamily, 9f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                SizeF ts = g.MeasureString(t, f, PointF.Empty, StringFormat.GenericTypographic);
                SizeF cs = chip.Length > 0 ? g.MeasureString(chip, fc, PointF.Empty, StringFormat.GenericTypographic) : SizeF.Empty;
                const float h = 18, padX = 6;
                float chipW = chip.Length > 0 ? cs.Width + 7 : 0;
                float w = padX + ts.Width + (chip.Length > 0 ? 5 + chipW : 0) + padX;
                RectangleF r = new RectangleF(right - w, top, w, h);
                using (GraphicsPath sp = RoundRect(new RectangleF(r.X + 1, r.Y + 2.5f, r.Width, r.Height), 3.5f))
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(140, 0, 0, 0))) g.FillPath(sb, sp);
                using (GraphicsPath op = RoundRect(r, 3.5f)) using (SolidBrush wb = new SolidBrush(Color.White)) g.FillPath(wb, op);
                RectangleF inner = new RectangleF(r.X + 1.5f, r.Y + 1.5f, r.Width - 3, r.Height - 3);
                using (GraphicsPath ip = RoundRect(inner, 2.5f)) using (SolidBrush kb = new SolidBrush(Color.FromArgb(21, 20, 23))) g.FillPath(kb, ip);
                float tx = r.X + padX, ty = r.Y + (h - ts.Height) / 2 + 0.5f;
                using (LinearGradientBrush nb = new LinearGradientBrush(new PointF(0, ty + 1), new PointF(0, ty + ts.Height - 1), Color.Gold, Color.Gold))
                {
                    ColorBlend cb = new ColorBlend(4);
                    cb.Colors = new[] { Color.FromArgb(255, 246, 200), Color.FromArgb(255, 210, 58), Color.FromArgb(201, 138, 0), Color.FromArgb(255, 226, 122) };
                    cb.Positions = new[] { 0f, 0.4f, 0.7f, 1f };
                    nb.InterpolationColors = cb;
                    g.DrawString(t, f, nb, tx, ty, StringFormat.GenericTypographic);
                }
                if (chip.Length > 0)
                {
                    RectangleF c = new RectangleF(tx + ts.Width + 5, inner.Y + 2, chipW, inner.Height - 4);
                    using (GraphicsPath cp = RoundRect(c, 2))
                    using (LinearGradientBrush gb = new LinearGradientBrush(new PointF(c.X, c.Y), new PointF(c.Right, c.Bottom), Color.Gold, Color.Gold))
                    {
                        ColorBlend cb = new ColorBlend(3);
                        cb.Colors = new[] { Color.FromArgb(255, 243, 176), Color.FromArgb(255, 210, 58), Color.FromArgb(217, 154, 0) };
                        cb.Positions = new[] { 0f, 0.4f, 1f };
                        gb.InterpolationColors = cb;
                        g.FillPath(gb, cp);
                    }
                    using (SolidBrush lb = new SolidBrush(Color.FromArgb(21, 20, 23)))
                        g.DrawString(chip, fc, lb, c.X + (c.Width - cs.Width) / 2, c.Y + (c.Height - cs.Height) / 2 + 0.5f, StringFormat.GenericTypographic);
                }
            }
            g.SmoothingMode = sm;
            g.TextRenderingHint = th;
            return top + 18;
        }

        // 2.88.9: a small gold badge: gold frame, gold numerals on a black panel, the name
        // in black on the gold below, a colour edge on the left (4K red, 1080p blue,
        // 720p / SD yellow) and a white outline.
        static float ResBadge(Graphics g, string res, float right, float top)
        {
            if (string.IsNullOrEmpty(res)) return top;
            string t, sub; Color c;
            if (res == "4K") { t = "4K"; sub = "ULTRA HD"; c = Color.FromArgb(227, 38, 60); }
            else if (res == "1080p") { t = "1080p"; sub = "FULL HD"; c = Color.FromArgb(30, 99, 200); }
            else if (res == "720p") { t = "720p"; sub = "HD"; c = Color.FromArgb(245, 196, 0); }
            else { t = "SD"; sub = "SD"; c = Color.FromArgb(245, 196, 0); }
            SmoothingMode sm = g.SmoothingMode;
            TextRenderingHint th = g.TextRenderingHint;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (Font f = new Font(BadgeFamily, 20, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font fs = new Font(BadgeFamily, 7.5f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                SizeF sz = g.MeasureString(t, f, PointF.Empty, StringFormat.GenericTypographic);
                SizeF ss = g.MeasureString(sub, fs, PointF.Empty, StringFormat.GenericTypographic);
                const float pad = 2.5f, edge = 4, panelH = 21, labelH = 9.5f;
                float panelW = (float)Math.Ceiling(Math.Max(sz.Width + 10, ss.Width + 6));
                float bw = 1.5f + edge + pad + panelW + pad + 1.5f, bh = 1.5f + pad + panelH + labelH + pad - 1 + 1.5f;
                RectangleF outer = new RectangleF(right - bw, top, bw, bh);
                // shadow, white outline
                using (GraphicsPath sp = RoundRect(new RectangleF(outer.X + 1, outer.Y + 3, outer.Width, outer.Height), 4))
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(140, 0, 0, 0))) g.FillPath(sb, sp);
                using (GraphicsPath op = RoundRect(outer, 4)) using (SolidBrush wb = new SolidBrush(Color.White)) g.FillPath(wb, op);
                RectangleF inner = new RectangleF(outer.X + 1.5f, outer.Y + 1.5f, outer.Width - 3, outer.Height - 3);
                GraphicsState st = g.Save();
                using (GraphicsPath ip = RoundRect(inner, 3))
                {
                    g.SetClip(ip);
                    // gold frame, lit from the top left
                    using (LinearGradientBrush gb = new LinearGradientBrush(new PointF(inner.X, inner.Y), new PointF(inner.Right, inner.Bottom), Color.Gold, Color.Gold))
                    {
                        ColorBlend cb = new ColorBlend(5);
                        cb.Colors = new[] { Color.FromArgb(255, 243, 176), Color.FromArgb(255, 210, 58), Color.FromArgb(217, 154, 0), Color.FromArgb(255, 226, 122), Color.FromArgb(168, 111, 0) };
                        cb.Positions = new[] { 0f, 0.22f, 0.48f, 0.7f, 1f };
                        gb.InterpolationColors = cb;
                        g.FillRectangle(gb, inner);
                    }
                    // the colour edge
                    using (SolidBrush eb = new SolidBrush(c)) g.FillRectangle(eb, inner.X, inner.Y, edge, inner.Height);
                    using (Pen ep = new Pen(Color.FromArgb(180, 255, 255, 255), 1)) g.DrawLine(ep, inner.X + edge, inner.Y, inner.X + edge, inner.Bottom);
                }
                g.Restore(st);
                // black panel with gold numerals
                RectangleF panel = new RectangleF(inner.X + edge + pad, inner.Y + pad, panelW, panelH);
                using (GraphicsPath pp = RoundRect(panel, 1.5f)) using (SolidBrush kb = new SolidBrush(Color.FromArgb(21, 20, 23))) g.FillPath(kb, pp);
                float tx = panel.X + (panel.Width - sz.Width) / 2, ty = panel.Y + (panel.Height - sz.Height) / 2 + 0.5f;
                using (LinearGradientBrush nb = new LinearGradientBrush(new PointF(0, ty + 2), new PointF(0, ty + sz.Height - 2), Color.Gold, Color.Gold))
                {
                    ColorBlend cb = new ColorBlend(5);
                    cb.Colors = new[] { Color.FromArgb(255, 246, 200), Color.FromArgb(255, 210, 58), Color.FromArgb(201, 138, 0), Color.FromArgb(255, 226, 122), Color.FromArgb(176, 120, 0) };
                    cb.Positions = new[] { 0f, 0.35f, 0.62f, 0.85f, 1f };
                    nb.InterpolationColors = cb;
                    g.DrawString(t, f, nb, tx, ty, StringFormat.GenericTypographic);
                }
                // the name in black on the gold
                float sx = panel.X + (panel.Width - ss.Width) / 2, sy = panel.Bottom + (labelH - ss.Height) / 2 + 0.5f;
                using (SolidBrush lb = new SolidBrush(Color.FromArgb(21, 20, 23))) g.DrawString(sub, fs, lb, sx, sy, StringFormat.GenericTypographic);
            }
            g.SmoothingMode = sm;
            g.TextRenderingHint = th;
            return top + 37.5f;
        }

        void PosterRow(Graphics g, List<Movie> l, int row, float y, bool active)
        {
            const float w = 210, h = 315, gap = 32;
            int vis = 7;
            int col = Math.Min(homeCol[row], Math.Max(0, l.Count - 1));
            if (col < homeScroll[row]) homeScroll[row] = col;
            if (col >= homeScroll[row] + vis) homeScroll[row] = col - vis + 1;
            bool chosen = active && !navFocus;   // 2.131.0: a cover in this row is chosen: the others step back, it is drawn last (on top)
            float selX = 0;
            for (int i = homeScroll[row], k = 0; i < l.Count && k < vis; i++, k++)
            {
                float x = 96 + k * (w + gap);
                Movie m = l[i];
                { int ii = i, rw = row; Hit(new RectangleF(x, y, w, h + 60), delegate { navFocus = false; homeRow = rw; homeCol[rw] = ii; }); }   // 0.9.2: mouse
                if (chosen && i == col) selX = x;
                else Poster(g, m, i + row * 3, x, y, w, h, false, chosen);
                bool ep = m.Type == "episode";
                TextBox(g, ep ? m.ShowTitle : m.Title, 20, true, Color.White, new RectangleF(x, y + h + 10, w, 28));
                string sub = row == 0 && m.Duration > 0 && m.Offset > 0 ? DurText(m.Duration - m.Offset) + " left" : (m.Year > 0 && !ep ? m.Year.ToString(CultureInfo.InvariantCulture) : "");
                if (ep) sub = m.Code + (sub.Length > 0 ? "  \u00b7  " + sub : "");
                if (m.Type == "show" && row == 3) sub = m.SeasonNum > 0 ? "Season " + m.SeasonNum.ToString(CultureInfo.InvariantCulture) + " added" : "New episodes";   // 2.71.0
                Txt(g, sub, 18, false, Grey, x, y + h + 38);
            }
            if (chosen && col >= homeScroll[row] && col < homeScroll[row] + vis && col < l.Count) Poster(g, l[col], col + row * 3, selX, y, w, h, true);
        }

        static string DurText(long ms)
        {
            long min = ms / 60000;
            return min >= 60 ? string.Format(CultureInfo.InvariantCulture, "{0}h {1}m", min / 60, min % 60) : min.ToString(CultureInfo.InvariantCulture) + "m";
        }

        // 2.176.0: the panel at the top of Home, Movies and TV Shows: it stays in place and shows the chosen title
        // (its backdrop on the right, title, details and summary on the left); only the covers under it move.
        const float HeroTop = 120, HeroH = 380;
        void DrawHero(Graphics g, Movie m, string label, bool timeLeft)
        {
            RectangleF hr = new RectangleF(96, HeroTop, 1728, HeroH);
            using (GraphicsPath hp = RoundRect(hr, 18))
            {
                using (SolidBrush b = new SolidBrush(Card)) g.FillPath(b, hp);
                if (m == null) return;
                Image art = Img(m, m.Art, 1920, 1080);
                if (art != null)
                {
                    const float aw = 968, ah = 544.5f;   // 16:9, as wide as the art side; the panel's rounded shape crops it
                    System.Drawing.Drawing2D.GraphicsState gs = g.Save();
                    g.SetClip(hp, CombineMode.Intersect);
                    DrawFit(g, art, new RectangleF(hr.Right - aw, hr.Y - (ah - hr.Height) / 2, aw, ah));
                    using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(hr.Right - aw - 2, hr.Y, 304, hr.Height), Card, Color.FromArgb(0, Card), LinearGradientMode.Horizontal))
                        g.FillRectangle(lg, hr.Right - aw - 1, hr.Y, 300, hr.Height);   // the art fades in from the text side
                    g.Restore(gs);
                }
            }
            float x = hr.X + 48, y = hr.Y + 40;
            Txt(g, label, 16, true, Yellow, x, y);
            y += 36;
            bool ep = m.Type == "episode";
            TextBox(g, ep ? m.ShowTitle : m.Title, 50, true, Color.White, new RectangleF(x, y, 700, 68));
            y += 78;
            List<string> meta = new List<string>();
            if (ep) meta.Add(m.Code + "  " + m.Title);
            if (m.Year > 0 && !ep) meta.Add(m.Year.ToString(CultureInfo.InvariantCulture));
            if (m.Type == "show" && m.LeafCount > 0) meta.Add(m.ViewedLeafCount >= m.LeafCount ? "Watched" : (m.LeafCount - m.ViewedLeafCount).ToString(CultureInfo.InvariantCulture) + " unwatched");
            if (m.Duration > 0) meta.Add(DurText(m.Duration));
            if (timeLeft && m.Duration > 0 && m.Offset > 0) meta.Add(DurText(m.Duration - m.Offset) + " left");
            // 2.183.0: the resolution and the video type as badges after the text: a picture from the badges
            // folder when there is one for it (4k, dolbyvision, hdr10, sdr .png), else a plain outlined label
            string metaText = string.Join("  \u00b7  ", meta.ToArray());
            List<string> badges = new List<string>();
            if (m.Res.Length > 0) badges.Add(m.Res);
            if (m.Hdr.Length > 0) badges.Add(m.Hdr);
            const float bh = 34, bgap = 14;
            float tw = metaText.Length > 0 ? g.MeasureString(metaText, F(22, false)).Width : 0;
            float bw = 0;
            foreach (string bs in badges) bw += BadgeWidth(g, bs, bh) + bgap;
            bool inline = tw + 20 + bw <= 730;
            TextBox(g, metaText, 22, false, Grey, new RectangleF(x, y, 700, 32));
            float bx = inline ? x + (tw > 0 ? tw + 20 : 0) : x, by = inline ? y - 1 : y + 40;
            foreach (string bs in badges) { DrawBadge(g, bs, bx, by, bh); bx += BadgeWidth(g, bs, bh) + bgap; }
            y += inline || badges.Count == 0 ? 46 : 46 + 42;
            if (m.Summary.Length > 0) TextBox(g, m.Summary, 20, false, Grey, new RectangleF(x, y, 690, hr.Bottom - 28 - y));
        }

        // 2.183.0: badge pictures. Looked for first in %LOCALAPPDATA%\ClipGuard\MediaPlayer\badges (yours: kept across
        // updates), then in the badges folder next to the player. Read once; a missing one is drawn as a label.
        static readonly Dictionary<string, Image> badgeImgs = new Dictionary<string, Image>();
        static string BadgeKey(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in s.ToLowerInvariant()) if (char.IsLetterOrDigit(c)) b.Append(c);
            return b.ToString();
        }
        Image BadgeImg(string s)
        {
            string key = BadgeKey(s);
            Image im;
            if (badgeImgs.TryGetValue(key, out im)) return im;
            im = null;
            try
            {
                string[] dirs = {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "MediaPlayer", "badges"),
                    Path.Combine(appDir, "badges") };
                foreach (string d in dirs)
                {
                    string f = Path.Combine(d, key + ".png");
                    if (!File.Exists(f)) continue;
                    using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(f)))
                    using (Image t = Image.FromStream(ms))
                        im = new Bitmap(t);
                    break;
                }
            }
            catch (Exception) { im = null; }
            badgeImgs[key] = im;
            return im;
        }
        float BadgeWidth(Graphics g, string s, float h)
        {
            Image im = BadgeImg(s);
            if (im != null && im.Height > 0) return h * im.Width / im.Height;
            return g.MeasureString(s.ToUpperInvariant(), F(15, true)).Width + 22;
        }
        void DrawBadge(Graphics g, string s, float x, float y, float h)
        {
            Image im = BadgeImg(s);
            float w = BadgeWidth(g, s, h);
            if (im != null && im.Height > 0)
            {
                InterpolationMode was = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(im, new RectangleF(x, y, w, h));
                g.InterpolationMode = was;
                return;
            }
            RectangleF r = new RectangleF(x, y + 3, w, h - 6);
            using (GraphicsPath pth = RoundRect(r, 7)) using (Pen pen = new Pen(Grey, 2)) g.DrawPath(pen, pth);
            Txt(g, s.ToUpperInvariant(), 15, true, Color.White, x + 10, y + 3 + (h - 6 - 20) / 2);
        }

        void DrawHome(Graphics g)
        {
            // 2.71.0: up to four rows. 2.176.0: the panel on top stays; one row of covers at a time under it
            // (Down / Up changes the row).
            List<int> rows = HomeRows();
            int pos = Math.Max(0, rows.IndexOf(homeRow));
            string[] names = { "Continue Watching", "Recently Added Movies", "Next Up", "Recently Added TV" };
            int curRow = rows[pos];
            List<Movie> cur = HomeList(curRow);
            Movie fm = cur.Count > 0 ? cur[Math.Min(homeCol[curRow], cur.Count - 1)] : null;
            DrawHero(g, fm, names[curRow].ToUpperInvariant(), true);
            System.Drawing.Drawing2D.GraphicsState gs = g.Save();
            g.SetClip(new RectangleF(0, 508, 1920, 512));
            float y = 520 - pos * 500;
            foreach (int r in rows)
            {
                if (y >= 508 && y < 980)
                {
                    Txt(g, names[r], 26, true, Color.White, 96, y);
                    if (rows.Count > 1) Txt(g, (pos + 1) + " of " + rows.Count + (pos < rows.Count - 1 ? "   \u00b7   Down: " + names[rows[pos + 1]] : ""), 18, false, Grey, 1240, y + 8);
                    List<Movie> l = HomeList(r);
                    if (l.Count > 0) PosterRow(g, l, r, y + 48, homeRow == r);
                    else Txt(g, "Nothing yet.", 22, false, Grey, 96, y + 60);
                }
                y += 500;
            }
            g.Restore(gs);
        }

        void DrawGrid(Graphics g)
        {
            List<Movie> movies = GL();
            int gridIdx = GIdx, gridScroll = GScroll;
            DrawGrid2(g, movies, gridIdx, ref gridScroll);
            GScroll = gridScroll;
        }

        void DrawAz(Graphics g, List<Movie> movies, int gridIdx)   // 2.176.0
        {
            const string letters = "#ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            bool[] has = new bool[27];
            foreach (Movie mm in movies) has[AzOf(mm)] = true;
            bool byTitle = SortMode() == 0;
            int curL = azFocus ? azIdx : (byTitle ? AzOf(movies[Math.Min(gridIdx, movies.Count - 1)]) : -1);
            float cw = 1728f / 27;
            for (int i = 0; i < 27; i++)
            {
                RectangleF r = new RectangleF(96 + i * cw, 512, cw - 6, 40);
                bool cur = i == curL;
                if (cur) using (SolidBrush b = new SolidBrush(Dim)) using (GraphicsPath pth = RoundRect(r, 10)) g.FillPath(b, pth);
                string ch = letters.Substring(i, 1);
                float tw = g.MeasureString(ch, FontC(22, cur)).Width;
                Txt(g, ch, 22, cur, !has[i] ? Color.FromArgb(80, Grey) : (cur ? Color.White : Grey), r.X + (r.Width - tw) / 2, r.Y + 6);
                if (has[i]) { int ii = i; Hit(r, delegate { navFocus = false; AzJump(ii); }); }
                if (azFocus && !navFocus && i == azIdx) Focus(g, r);
            }
        }

        void DrawGrid2(Graphics g, List<Movie> movies, int gridIdx, ref int gridScroll)
        {
            const float w = 210, h = 315, gapX = 32, rowH = 410, top = 566;   // 2.176.0: under the panel and the A to Z strip
            int rows = 1;
            DrawHero(g, movies.Count > 0 ? movies[Math.Min(gridIdx, movies.Count - 1)] : null, scr == Screen2.Shows ? "TV SHOWS" : "MOVIES", false);
            if (movies.Count > 0) DrawAz(g, movies, gridIdx);
            int r = gridIdx / Cols;
            if (r < gridScroll) gridScroll = r;
            if (r >= gridScroll + rows) gridScroll = r - rows + 1;
            if (movies.Count == 0) { Txt(g, scr == Screen2.Shows ? "No TV shows found." : "No movies found.", 24, false, Grey, 96, top); return; }
            bool chosen = !navFocus && !azFocus;   // 2.131.0: the others step back; the chosen cover is drawn last (on top)
            float selX = -1, selY = 0;
            for (int i = gridScroll * Cols; i < movies.Count && i < (gridScroll + rows + 1) * Cols; i++)
            {
                int rr = i / Cols - gridScroll, cc = i % Cols;
                float x = 96 + cc * (w + gapX), y = top + rr * rowH;
                if (y > 960) break;   // 2.176.0: one row of covers under the panel
                Movie m = movies[i];
                { int ii = i; Hit(new RectangleF(x, y, w, h + 60), delegate { navFocus = false; GIdx = ii; }); }   // 0.9.2: mouse
                if (chosen && i == gridIdx) { selX = x; selY = y; }
                else Poster(g, m, i, x, y, w, h, false, chosen);
                TextBox(g, m.Title, 20, true, Color.White, new RectangleF(x, y + h + 10, w, 28));
                string sub = m.Type == "show" && m.LeafCount > 0
                    ? (m.ViewedLeafCount >= m.LeafCount ? "Watched" : (m.LeafCount - m.ViewedLeafCount).ToString(CultureInfo.InvariantCulture) + " unwatched")
                    : (m.Year > 0 ? m.Year.ToString(CultureInfo.InvariantCulture) : "");
                Txt(g, sub, 18, false, Grey, x, y + h + 38);
            }
            if (selX >= 0 && gridIdx < movies.Count) Poster(g, movies[gridIdx], gridIdx, selX, selY, w, h, true);
            using (SolidBrush fb = new SolidBrush(Bg)) g.FillRectangle(fb, 0, 1024, 1920, 56);   // 2.88.0: the footer on its own band (the third row ran under it)
            Txt(g, string.Format(CultureInfo.InvariantCulture, "{0}   \u00b7   {1} of {2}   (OK on the tab: sort)", SortLabel(), gridIdx + 1, movies.Count), 18, false, Grey, 1240, 1036);   // 2.86.1
        }

        // 2.98.0: ratings as small badges (colour-blind friendly: red / blue / yellow, white outlines).
        static readonly Color ScRed = Color.FromArgb(220, 40, 40), ScBlue = Color.FromArgb(40, 110, 230), ScYellow = Color.FromArgb(240, 200, 30);
        void DrawScores(Graphics g, Movie m, float x, float y)
        {
            using (Font f = F(20, true)) using (Font sf = F(15, true))
            using (Pen w = new Pen(Color.White, 2))
            using (SolidBrush wb = new SolidBrush(Color.White))
                foreach (Score s in m.Scores)
                {
                    float iw = 30;
                    if (s.Kind == "rt" || s.Kind == "rta")
                    {
                        // critics: a round mark, red when fresh, blue when rotten; audience: a tub, yellow when upright, blue when spilled
                        Color c = s.Kind == "rt" ? (s.Good ? ScRed : ScBlue) : (s.Good ? ScYellow : ScBlue);
                        using (SolidBrush cb = new SolidBrush(c))
                        {
                            if (s.Kind == "rt") { g.FillEllipse(cb, x, y + 4, 28, 28); g.DrawEllipse(w, x, y + 4, 28, 28); }
                            else
                            {
                                PointF[] tub = { new PointF(x + 2, y + 6), new PointF(x + 26, y + 6), new PointF(x + 21, y + 33), new PointF(x + 7, y + 33) };
                                g.FillPolygon(cb, tub); g.DrawPolygon(w, tub);
                            }
                        }
                        string lab = s.Kind == "rt" ? "Critics" : "Audience";
                        g.DrawString(lab, sf, wb, x + iw + 6, y - 4);
                        g.DrawString(s.Text, f, wb, x + iw + 6, y + 12);
                        x += iw + 6 + Math.Max(g.MeasureString(lab, sf).Width, g.MeasureString(s.Text, f).Width) + 26;
                    }
                    else
                    {
                        string tag = s.Kind == "imdb" ? "IMDb" : "TMDB";
                        SizeF ts = g.MeasureString(tag, sf);
                        RectangleF r = new RectangleF(x, y + 6, ts.Width + 12, 26);
                        using (SolidBrush cb = new SolidBrush(s.Kind == "imdb" ? ScYellow : ScBlue)) g.FillRectangle(cb, r);
                        g.DrawRectangle(w, r.X, r.Y, r.Width, r.Height);
                        using (SolidBrush tb = new SolidBrush(s.Kind == "imdb" ? Color.Black : Color.White)) g.DrawString(tag, sf, tb, x + 6, y + 9);
                        g.DrawString(s.Text, f, wb, r.Right + 8, y + 4);
                        x = r.Right + 8 + g.MeasureString(s.Text, f).Width + 26;
                    }
                }
        }

        // 2.98.0: director / writers, then the version's sound and subtitles.
        void DrawCredits(Graphics g, Movie m, float x)
        {
            List<string> c = new List<string>();
            if (m.Directors.Length > 0) c.Add("Directed by " + m.Directors);
            if (m.Writers.Length > 0) c.Add("Written by " + m.Writers);
            float y = 474;
            if (c.Count > 0) { TextBox(g, string.Join("    ·    ", c.ToArray()), 21, false, Color.White, new RectangleF(x, y, 1300, 30)); y += 34; }
            Ver v = m.Versions.Count > 0 ? m.Versions[Math.Min(m.VerIdx, m.Versions.Count - 1)] : null;
            if (v == null) return;
            if (v.Audios.Count > 0)
            {
                PStream a = v.Audios.Find(delegate(PStream p) { return p.Selected; }) ?? v.Audios[0];
                string s = a.Name + (v.Audios.Count > 1 ? "    +" + (v.Audios.Count - 1).ToString(CultureInfo.InvariantCulture) + " more" : "");
                Txt(g, "Audio", 21, true, Grey, x, y);
                TextBox(g, s, 21, false, Color.White, new RectangleF(x + 130, y, 1170, 30));
                y += 32;
            }
        }

        // 2.99.0: the version's bitrate and file size, as a badge
        static string FileBadge(Movie m)
        {
            Ver v = m.Versions.Count > 0 ? m.Versions[Math.Min(m.VerIdx, m.Versions.Count - 1)] : null;
            if (v == null) return "";
            List<string> p = new List<string>();
            if (v.Bitrate > 0) p.Add((v.Bitrate / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " Mbps");
            if (v.Size > 0) p.Add((v.Size / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB");
            return string.Join("  \u00b7  ", p.ToArray());
        }

        static int RowStart(int sel, int count, int visible) { return Math.Max(0, Math.Min(sel - visible / 2, count - visible)); }

        // 2.99.0: chapter thumbnails; Enter plays from that chapter.
        void DrawChapters(Graphics g, Movie m, float y)
        {
            if (m.Chapters.Count == 0) return;
            Txt(g, "Chapters", 26, true, Color.White, 96, y);
            const float W = 300, H = 169, step = 346;
            int vis = 5, first = RowStart(detChap, m.Chapters.Count, vis);
            for (int i = first; i < m.Chapters.Count && i < first + vis; i++)
            {
                Chap c = m.Chapters[i];
                RectangleF r = new RectangleF(96 + (i - first) * step, y + 42, W, H);
                Image im = c.Thumb.Length > 0 ? Img(m, c.Thumb, 600, 338) : null;
                if (im != null) DrawFit(g, im, r);
                else using (SolidBrush b = new SolidBrush(Dim)) g.FillRectangle(b, r);
                string t = (i + 1).ToString(CultureInfo.InvariantCulture) + "  " + (c.Title.Length > 0 && !c.Title.StartsWith("Chapter", StringComparison.OrdinalIgnoreCase) ? c.Title : Clock(c.Start));
                TextBox(g, t, 18, true, Color.White, new RectangleF(r.X, r.Bottom + 8, W, 26));
                { int ii = i; Hit(r, delegate { detOnVersion = false; detLow = 2; detChap = ii; }); }
                if (detLow == 2 && i == detChap) Focus(g, r);
            }
        }

        // 2.99.0: More like this: posters; Enter opens that film.
        void DrawSimilar(Graphics g, Movie m, float y)
        {
            if (m.Similar == null || m.Similar.Count == 0) return;
            Txt(g, "More like this", 26, true, Color.White, 96, y);
            const float W = 180, H = 270, step = 214;
            int vis = 8, first = RowStart(detSim, m.Similar.Count, vis);
            bool chosen = detLow == 3;   // 2.131.0
            for (int i = first; i < m.Similar.Count && i < first + vis; i++)
            {
                float px = 96 + (i - first) * step;
                if (!(chosen && i == detSim)) Poster(g, m.Similar[i], i, px, y + 42, W, H, false, chosen);
                { int ii = i; Hit(new RectangleF(px, y + 42, W, H), delegate { detOnVersion = false; detLow = 3; detSim = ii; }); }
            }
            if (chosen && detSim >= first && detSim < first + vis && detSim < m.Similar.Count)
                Poster(g, m.Similar[detSim], detSim, 96 + (detSim - first) * step, y + 42, W, H, true);
        }

        // 2.98.0: up to eight cast members: round photo, name, character.
        void DrawCast(Graphics g, Movie m, float x, float y)
        {
            if (m.Cast.Count == 0) return;
            const float D = 100, step = 162;
            using (StringFormat cf = new StringFormat())
            using (Pen w = new Pen(Color.White, 2))
            {
                cf.Alignment = StringAlignment.Center;
                cf.Trimming = StringTrimming.EllipsisCharacter;
                cf.FormatFlags = StringFormatFlags.NoWrap;
                for (int i = 0; i < m.Cast.Count && i < 8; i++)
                {
                    CastM c = m.Cast[i];
                    float cx = x + i * step + (step - D) / 2;
                    RectangleF r = new RectangleF(cx, y, D, D);
                    Image im = c.Thumb.Length > 0 ? Img(m, c.Thumb, 200, 200) : null;
                    if (im != null)
                    {
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            gp.AddEllipse(r);
                            GraphicsState st = g.Save();
                            g.SetClip(gp);
                            float s = Math.Max(D / im.Width, D / im.Height);
                            DrawFit(g, im, new RectangleF(cx + (D - im.Width * s) / 2, y + (D - im.Height * s) / 4, im.Width * s, im.Height * s));
                            g.Restore(st);
                        }
                    }
                    else
                    {
                        using (SolidBrush b = new SolidBrush(Dim)) g.FillEllipse(b, r);
                        string ini = "";
                        foreach (string p in c.Name.Split(' ')) if (p.Length > 0 && ini.Length < 2) ini += char.ToUpperInvariant(p[0]);
                        using (Font f = F(30, true)) using (SolidBrush b = new SolidBrush(Grey))
                        using (StringFormat mf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString(ini, f, b, r, mf);
                    }
                    g.DrawEllipse(w, r);
                    RectangleF nr = new RectangleF(x + i * step + 4, y + D + 8, step - 8, 26);
                    using (Font f = F(18, true)) using (SolidBrush b = new SolidBrush(Color.White)) g.DrawString(c.Name, f, b, nr, cf);
                    if (c.Role.Length > 0)
                        using (Font f = F(16, false)) using (SolidBrush b = new SolidBrush(Grey))
                            g.DrawString(c.Role, f, b, new RectangleF(nr.X, nr.Y + 26, nr.Width, 24), cf);
                }
            }
        }

        void DrawDetails(Graphics g)
        {
            Movie m = det;
            Image art = Img(m, m.Art, 1920, 1080);
            if (art != null) DrawFit(g, art, new RectangleF(0, 0, 1920, 1080), 200, Bg);   // 2.104.0
            // 2.99.0: rows below the cast scroll into view
            float castY = m.Versions.Count > 1 ? 846 : 760;
            float chapY = (m.Cast.Count > 0 ? castY + 160 : castY - 20) + 34;
            float simY = chapY + (m.Chapters.Count > 0 ? 286 : 0);
            float want = detLow == 2 ? chapY + 280 - 1010 : (detLow == 3 ? simY + 340 - 1010 : 0);
            detScroll = Math.Max(0, want);
            g.TranslateTransform(0, -detScroll);
            hitDy = detScroll;
            Poster(g, m, 0, 96, 140, 360, 540, false);
            float x = 520;
            // 2.98.0: the film's own title logo when Plex has one
            Image logo = m.Logo.Length > 0 ? Img(m, m.Logo, 1400, 320) : null;
            if (logo != null && logo.Width > 0 && logo.Height > 0)
            {
                float sc = Math.Min(700f / logo.Width, 110f / logo.Height);
                float lw = logo.Width * sc, lh = logo.Height * sc;
                DrawFit(g, logo, new RectangleF(x, 216 - lh, lw, lh));
            }
            else TextBox(g, m.Title, 56, true, Color.White, new RectangleF(x, 140, 1300, 80));
            List<string> meta = new List<string>();
            if (m.Type == "episode") meta.Add(m.ShowTitle + "  " + m.Code);   // 2.68.0
            if (m.Year > 0 && m.Type != "episode") meta.Add(m.Year.ToString(CultureInfo.InvariantCulture));
            if (m.Duration > 0) meta.Add(DurText(m.Duration));
            if (m.Rating.Length > 0) meta.Add(m.Rating);
            if (m.Genres.Length > 0) meta.Add(m.Genres);   // 2.99.0
            if (m.Studio.Length > 0) meta.Add(m.Studio);
            TextBox(g, string.Join("  ·  ", meta.ToArray()), 24, false, Grey, new RectangleF(x, 228, 1300, 34));
            float bx = x;
            using (Font f = F(18, true))
                foreach (string b in new[] { m.Res, m.Hdr, IsHfr(m) ? "HFR " + FpsText(m.Fps) : null, m.Audio, FileBadge(m) })   // 2.139.0: HFR
                {
                    if (string.IsNullOrEmpty(b)) continue;
                    SizeF sz = g.MeasureString(b, f);
                    using (Pen p = new Pen(Grey, 2)) g.DrawRectangle(p, bx, 276, sz.Width + 24, 36);
                    using (SolidBrush br = new SolidBrush(Color.White)) g.DrawString(b, f, br, bx + 12, 282);
                    bx += sz.Width + 40;
                }
            if (m.Scores.Count > 0) DrawScores(g, m, bx + (bx > x ? 12 : 0), 276);
            TextBox(g, m.Summary, 24, false, Color.FromArgb(213, 216, 222), new RectangleF(x, 336, 1300, 128));
            DrawCredits(g, m, x);
            List<string> btns = DetailButtons();
            float px = x;
            using (Font f = F(26, true))
                for (int i = 0; i < btns.Count; i++)
                {
                    SizeF sz = g.MeasureString(btns[i], f);
                    RectangleF r = new RectangleF(px, 610, sz.Width + 64, 70);
                    { int ii = i; Hit(r, delegate { detOnVersion = false; detBtn = ii; }); }   // 0.9.2: mouse
                    bool sel = i == detBtn && !detOnVersion;
                    using (SolidBrush b = new SolidBrush(sel ? Yellow : Card)) g.FillRectangle(b, r);
                    using (SolidBrush b = new SolidBrush(sel ? Bg : Color.White)) g.DrawString(btns[i], f, b, px + 32, 628);
                    if (sel) using (Pen w = new Pen(Color.White, 3)) g.DrawRectangle(w, r.X - 4, r.Y - 4, r.Width + 8, r.Height + 8);
                    px += r.Width + 28;
                }
            if (m.Offset > 0 && m.Duration > 0)
            {
                using (SolidBrush b = new SolidBrush(Dim)) g.FillRectangle(b, x, 712, 600, 6);
                using (SolidBrush b = new SolidBrush(Yellow)) g.FillRectangle(b, x, 712, 600 * Math.Min(1f, (float)m.Offset / m.Duration), 6);
            }
            if (m.Versions.Count > 1)
            {
                // 2.55.0: which version Play uses.
                RectangleF r = new RectangleF(x, 750, 1300, 70);
                FillCard(g, r);
                Txt(g, "Version", 24, true, Color.White, x + 28, 769);
                Txt(g, "\u2039  " + m.Versions[m.VerIdx].Label() + "  \u203a", 24, false, Color.White, x + 200, 769);
                Txt(g, (m.VerIdx + 1).ToString(CultureInfo.InvariantCulture) + " of " + m.Versions.Count.ToString(CultureInfo.InvariantCulture), 22, false, Grey, x + 1160, 771);
                Hit(r, delegate { detOnVersion = true; });
                if (detOnVersion) Focus(g, r);
            }
#if PLAYER
            if (!(nextAt != DateTime.MaxValue && det == nextEp))
#endif
                DrawCast(g, m, x, castY);
            DrawChapters(g, m, chapY);
            DrawSimilar(g, m, simY);
            g.TranslateTransform(0, detScroll);   // 2.244.7: only the scroll undone (was everything: what is drawn after this was half size, top left, at 4K)
            hitDy = 0;
            // 2.100.0: no key-hint line here
#if PLAYER
            if (nextAt != DateTime.MaxValue && det == nextEp)
            {
                int left = Math.Max(0, (int)Math.Ceiling((nextAt - DateTime.Now).TotalSeconds));
                RectangleF r = new RectangleF(520, 860, 1300, 110);
                FillCard(g, r);
                using (SolidBrush yb = new SolidBrush(Yellow)) g.FillRectangle(yb, r.X, r.Y, r.Width, 5);
                Txt(g, "Next episode in " + left.ToString(CultureInfo.InvariantCulture) + " s", 30, true, Color.White, r.X + 32, r.Y + 22);
                Txt(g, "Enter: play now     Back: stop", 22, false, Grey, r.X + 32, r.Y + 68);
            }
#endif
        }

#if PLAYER
        // 2.73.0: Start with Windows: the player in this user's sign-in startup list
        // (HKCU ...\Run), so no administrator rights are needed.
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "ClipGuard Media Player";
        static bool StartWithWindows()
        {
            try { using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(RunKey)) return rk != null && rk.GetValue(RunName) != null; }
            catch (Exception) { return false; }
        }
        void SetStartWithWindows(bool on)
        {
            try
            {
                using (RegistryKey rk = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) rk.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                    else if (rk.GetValue(RunName) != null) rk.DeleteValue(RunName);
                }
            }
            catch (Exception ex) { message = "Windows did not accept the change: " + ex.Message; }
            Invalidate();
        }
#endif

        string HelpDelay()
        {
#if PLAYER
            int fr = host.LookAheadFrames();
            return "How far the sound is held back, so it matches the picture. It includes the look-ahead ("
                + (fr <= 0 ? "Off" : (fr >= 48 ? "48 frames" : fr >= 24 ? "Ultra High Performance" : fr >= 12 ? "High Performance" : fr.ToString(CultureInfo.InvariantCulture) + " frames")) + ", "
                + LookAheadMs().ToString(CultureInfo.InvariantCulture) + " ms) and follows it when the look-ahead is changed. Lip sync test sets it for you.";
#else
            return "";
#endif
        }

        // 2.135.0: the help line under the long setting pages sat at y 924, below the part of
        // the picture visible on his screen (its lower half was cut off). It now sits at
        // kHelpY, with one row fewer above it on the Picture, ClipGuard and
        // Settings pages.
        const float kHelpY = 866;

        int setTop;   // 2.130.1: the first settings row shown
        void DrawSettings(Graphics g)
        {
            string[] rows = SettingsRows();
            // 2.130.1: at most 15 rows show (50 apart, above the help line); more rows scroll with the focus.
            const int kShow = 14;   // 2.135.0: was 15 (kHelpY)
            if (rows.Length <= kShow) setTop = 0;
            else
            {
                if (setIdx < setTop) setTop = setIdx;
                if (setIdx >= setTop + kShow) setTop = setIdx - kShow + 1;
                setTop = Math.Max(0, Math.Min(setTop, rows.Length - kShow));
                if (setTop > 0) Txt(g, "\u25B2 more", 18, false, Grey, 1700, 108);
                if (setTop + kShow < rows.Length) Txt(g, "\u25BC more", 18, false, Grey, 1700, 136 + kShow * 50 - 2);
            }
            for (int i = setTop; i < rows.Length && i < setTop + kShow; i++)
            {
                string[] p = rows[i].Split('\t');
                float y = 136 + (i - setTop) * (rows.Length > 13 ? 50 : 54);   // 2.135.0: 50 apart from 14 rows   // 2.87.1: fourteen rows (2.86.0: 58 apart, 2.75.0: 64); 2.89.1: fifteen, 50 apart
                RectangleF r = new RectangleF(96, y, 1728, 48);
                FillCard(g, r);
                Txt(g, p[0], 24, true, Color.White, 126, y + 9);
                TextBox(g, p.Length > 1 ? p[1] : "", 22, false, Grey, new RectangleF(720, y + 11, 1090, 34));
                { int ii = i; Hit(r, delegate { navFocus = false; setIdx = ii; }); }   // 0.9.2: mouse
                if (!navFocus && i == setIdx) Focus(g, r);
            }
            string help = SettingsHelp();
            TextBox(g, help, 20, false, Grey, new RectangleF(96, kHelpY, 1728, 90));   // 2.135.0: was one line at y 926 (wraps now)
        }

        // 2.183.0: the help of the Settings row setIdx (also shown on the Settings page's sections)
        string SettingsHelp()
        {
#if PLAYER && PUBLIC
            if (IsFrameLockRow()) return "Films from the library are timed to the display's refreshes: each frame is aimed at its own refresh instead of landing on whichever comes first, so motion stays even. The picture is about 11 ms later. Off: the old timing. Works at once.";
            if (IsFilms48Row()) return "23.976 films and the Video Processor at 23.976 play at 47.952 Hz, each frame shown twice, so a late frame slips half a frame instead of a whole one. Needs an NVIDIA graphics card and a display that accepts 48 Hz. Enter tries it for 15 s: OK keeps it. Left / Right turns it off.";
            if (IsLowLatencyRow()) return "Video Processor shows each captured frame as soon as it is ready instead of on a schedule set when the capture starts, so the picture is less behind the sound (about 35 ms in the PC instead of about 150). No frame is dropped. The banner's Latency line shows the time. Off: as before. Works at once (the picture may pause for a moment when it changes).";
            if (IsWindowedRow()) return "The player in a normal window that can be moved, resized and maximised (the close button closes the player), instead of full screen. Its place and size are kept. Frame rate matching and 48 Hz for films work the same as full screen. Off: full screen again. Works at once.";
            if (IsCapSoundRow()) return CapFiles()
                ? "This PC: your source goes straight into the capture card and sends 7.1 or 5.1 PCM (multichannel PCM, not bitstream). This PC plays the capture card's sound, held back exactly as long as the picture spends in the PC, so the Video Processor works like files: the full 24-frame look-ahead (Ultra High Performance), laser off on black, DBLE off at cuts and DBLE only in dark scenes, with the files' settings, and one lip sync for both. Leave your receiver on the PC's input. Capture cards cannot take Dolby or DTS bitstream, so your source decodes the sound: Atmos height channels are given up for the full look-ahead."
                : "Receiver: the capture card is after your receiver, which plays the sound (bitstream and Atmos included). The Video Processor keeps its own look-ahead (at most 12 frames, as your receiver's lip-sync delay has to cover it) and its own laser off on black switch. Choose This PC when your source goes straight into the capture card and sends PCM.";
#endif
            return IsFrameLockRow() ? "Test: films from the library are timed to the display's refreshes: each frame is aimed at its own refresh (two apart at 47.952 Hz) instead of landing on whichever comes first, so they no longer flip between two. When the film's clock and the display drift a refresh apart, one frame stays up a refresh longer, once. Off: the old timing. The banner shows the holds. Works at once."
                : IsFilms48Row() ? "Test: 23.976 films and the Video Processor at 23.976 play at 47.952 Hz, each frame shown twice, so a late frame slips half a frame instead of a whole one. Enter tries it for 15 s: OK keeps it."
                : IsLowLatencyRow() ? "Test: Video Processor shows each frame as soon as it is ready instead of on a schedule set at the start, so the picture is less behind the sound. No frame is dropped. The banner's Latency line shows the time in this PC. Works at once (the picture may pause for a moment when it changes)."
                : IsDvTunnelRow() ? "Test: Video Processor takes TV-led Dolby Vision (the HDMI RGB tunnel) from a source that sends it, and the renderer applies it. Needs an EDID offering standard Dolby Vision. Off leaves capture as before. Takes effect when the signal changes or Video Processor starts."
                : RemoteClearRow() ? "Clears every button Learn remote stored, so the remote is back to not learned. Press Enter, then Enter again to confirm. To clear only some, run Learn remote and press Delete on the keyboard at those buttons." : IsAboutRow() ? "The player's version and build, this PC and its connections. Enter shows them; Copy puts them on the clipboard for a GitHub issue." : SetRow() == 0 ? HelpDelay() : SetRow() == 2
                ? "Plays a flash with a beep. Left / Right moves the sound 10 ms; Enter keeps it, Esc cancels. Do it once with look-ahead Off (F7 menu)."
                : (SetRow() == 3 ? "All servers shows the movies of every server together; or choose one."
                : (SetRow() == 5 ? "Asks for each button in turn (arrows, OK, Back, Play/Pause, Stop, chapters, skip, Menu) and stores what your remote sends. Wait 8 s to skip a button it doesn't have."
#if PLAYER
                : (SetRow() == 9 ? "Five colour themes, all dark for a theatre; the change shows straight away. Focus always has a white outline."
                : (false ? ""
                : (SetRow() == 12 ? "A soft tick as you move, a click to select and a lower one to go back, in the library and menus only (never during a film or Video Processor)."
                : (false ? ""
                : (SetRow() == 8 ? "On: the player opens when you sign in to Windows (with Settings > General > Start in, straight to the library or Video Processor). For no keyboard at all, Windows must also sign in by itself."
                : (SetRow() == 7 ? "Video Processor plays the capture card's PCM sound (a PS5 game set to Linear PCM) on this PC, held back with the picture. Raise it if the sound is early, lower it if late. Dolby / DTS bitstream on the card is muted."
                : ""))))))));
#else
                : ""));
#endif
        }

        void DrawSignIn(Graphics g)
        {
            Txt(g, AppName, 30, true, Color.White, 96, 40);
            Txt(g, "Sign in to Plex", 48, true, Color.White, 96, 150);
            if (qr != null)
            {
                int n = qr.GetLength(0);
                float mod = (float)Math.Floor(420.0 / (n + 8));
                float size = mod * (n + 8), ox = 1920 - 96 - size, oy = 200;
                using (SolidBrush w = new SolidBrush(Color.White)) g.FillRectangle(w, ox, oy, size, size);
                g.SmoothingMode = SmoothingMode.None;
                using (SolidBrush k = new SolidBrush(Color.Black))
                    for (int y = 0; y < n; y++)
                        for (int x = 0; x < n; x++)
                            if (qr[y, x]) g.FillRectangle(k, ox + (x + 4) * mod, oy + (y + 4) * mod, mod, mod);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Txt(g, "Scan with your phone", 22, false, Grey, ox, oy + size + 16);
            }
            Txt(g, "On your phone or computer, go to", 28, false, Grey, 96, 270);
            Txt(g, "plex.tv/link", 44, true, Color.White, 96, 316);
            Txt(g, "and enter this code:", 28, false, Grey, 96, 390);
            Txt(g, pinCode, 120, true, Yellow, 90, 430);
            Txt(g, "Waiting for you to sign in...   Esc: back to Video Processor", 22, false, Grey, 96, 640);
        }

        void DrawMessage(Graphics g)
        {
            RectangleF r = new RectangleF(360, 380, 1200, 320);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(245, 30, 32, 38))) g.FillRectangle(b, r);
            using (Pen p = new Pen(Yellow, 4)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            TextBox(g, message, 26, false, Color.White, new RectangleF(r.X + 40, r.Y + 36, r.Width - 80, r.Height - 110));
            Txt(g, "Enter: OK", 22, true, Yellow, r.X + 40, r.Bottom - 60);
        }
    }
    // 2.154.0: the projector's measured primaries (from a calibration's .ti3), written into
    // the LUT's .txt, and the gamut mapping the renderer does with them before a LUT built
    // without its own edge fade. Shared by the player and ClipGuard Meter.
    static class LutGamut
    {
        public sealed class Prims
        {
            public double[][] P = new double[3][];   // R, G, B: x, y, Y (Y relative to white)
            public double[] White;                    // measured white x, y
            public double[][] L;                      // 2.155.2: R, G, B x, y measured through the gamut mapping and the LUT (the check), or null
            public bool Space2020 = true, EdgeByMap;
            public double Gamma = 2.4;
            public string Note;                       // 2.273.0: the .txt's first line (name, space, gamma, the check's dE, the day), or null
        }
        public static readonly double[][] B2020 = { new double[] { 0.708, 0.292 }, new double[] { 0.170, 0.797 }, new double[] { 0.131, 0.046 } };
        public static readonly double[][] B709 = { new double[] { 0.64, 0.33 }, new double[] { 0.30, 0.60 }, new double[] { 0.15, 0.06 } };
        public static readonly double[][] DciP3 = { new double[] { 0.680, 0.320 }, new double[] { 0.265, 0.690 }, new double[] { 0.150, 0.060 } };
        static string F(double v, string f) { return v.ToString(f, CultureInfo.InvariantCulture); }

        // From a .ti3 (RGB 0-100, XYZ with white = 100): full red, green, blue less black.
        public static Prims FromTi3(string ti3)
        {
            Dictionary<string, double[]> at = new Dictionary<string, double[]>();
            bool data = false;
            foreach (string raw in ti3.Split('\n'))
            {
                string l = raw.Trim();
                if (l == "BEGIN_DATA") { data = true; continue; }
                if (l == "END_DATA") break;
                if (!data) continue;
                string[] f = l.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 7) continue;
                double[] v = new double[6];
                bool ok = true;
                for (int i = 0; i < 6; i++) ok &= double.TryParse(f[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]);
                if (!ok) continue;
                string key = Math.Round(v[0]) + "," + Math.Round(v[1]) + "," + Math.Round(v[2]);
                if (!at.ContainsKey(key)) at[key] = new double[] { v[3], v[4], v[5] };
            }
            double[] k, r, g, b, w;
            if (!at.TryGetValue("0,0,0", out k)) k = new double[3];
            if (!at.TryGetValue("100,0,0", out r) || !at.TryGetValue("0,100,0", out g) || !at.TryGetValue("0,0,100", out b)) return null;
            Prims p = new Prims();
            double[][] c = { r, g, b };
            for (int i = 0; i < 3; i++)
            {
                double X = c[i][0] - k[0], Y = c[i][1] - k[1], Z = c[i][2] - k[2], s = X + Y + Z;
                if (!(s > 0) || !(Y > 0)) return null;
                p.P[i] = new double[] { X / s, Y / s, Y / 100.0 };
            }
            if (at.TryGetValue("100,100,100", out w)) { double s = w[0] + w[1] + w[2]; if (s > 0) p.White = new double[] { w[0] / s, w[1] / s }; }
            return p;
        }

        // 2.244.20: laser_temp= (the Valerion's laser, C) x100
        public const int NoTemp = 4100;
        public static int LaserTemp(string txt)
        {
            try
            {
                if (!string.IsNullOrEmpty(txt) && File.Exists(txt))
                    foreach (string l in File.ReadAllLines(txt))
                    {
                        double v;
                        if (l.StartsWith("laser_temp=") && double.TryParse(l.Substring(11).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 30 && v <= 50) return (int)Math.Round(v * 100);
                    }
            }
            catch (Exception) { }
            return NoTemp;
        }
        // The .txt lines (space: 0 BT.709, 1 BT.2020; gamma the LUT reads its input with).
        public static string Lines(Prims p, bool space2020, double gamma, bool edgeByMap)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("space=" + (space2020 ? "2020" : "709") + "\n");
            sb.Append("gamma=" + F(gamma, "0.0#") + "\n");
            string[] n = { "prim_r", "prim_g", "prim_b" };
            for (int i = 0; i < 3; i++) sb.Append(n[i] + "=" + F(p.P[i][0], "0.0000") + "," + F(p.P[i][1], "0.0000") + "," + F(p.P[i][2], "0.0000") + "\n");
            if (p.White != null) sb.Append("white_xy=" + F(p.White[0], "0.0000") + "," + F(p.White[1], "0.0000") + "\n");
            if (p.L != null) for (int i = 0; i < 3; i++) if (p.L[i] != null) sb.Append(new[] { "lut_r", "lut_g", "lut_b" }[i] + "=" + F(p.L[i][0], "0.0000") + "," + F(p.L[i][1], "0.0000") + "\n");
            if (edgeByMap) sb.Append("edge=map\n");
            return sb.ToString();
        }

        // From the LUT's .txt, or null when it has no primaries.
        public static Prims Read(string cube)
        {
            try
            {
                if (string.IsNullOrEmpty(cube)) return null;
                string t = Path.ChangeExtension(cube, ".txt");
                if (!File.Exists(t)) return null;
                Prims p = new Prims();
                foreach (string raw in File.ReadAllLines(t))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0) { if (p.Note == null && line.Length > 0) p.Note = line; continue; }   // 2.273.0
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
                    double[] d = Nums(v);
                    if (k == "space") p.Space2020 = v != "709";
                    else if (k == "gamma" && d.Length == 1) p.Gamma = d[0];
                    else if (k == "prim_r" && d.Length == 3) p.P[0] = d;
                    else if (k == "prim_g" && d.Length == 3) p.P[1] = d;
                    else if (k == "prim_b" && d.Length == 3) p.P[2] = d;
                    else if (k == "white_xy" && d.Length == 2) p.White = d;
                    else if ((k == "lut_r" || k == "lut_g" || k == "lut_b") && d.Length == 2) { if (p.L == null) p.L = new double[3][]; p.L[k == "lut_r" ? 0 : k == "lut_g" ? 1 : 2] = d; }
                    else if (k == "edge") p.EdgeByMap = v == "map";
                }
                for (int i = 0; i < 3; i++) if (p.P[i] == null || !(p.P[i][1] > 0) || !(p.P[i][2] > 0)) return null;
                if (p.L != null && (p.L[0] == null || p.L[1] == null || p.L[2] == null)) p.L = null;
                return p;
            }
            catch (Exception) { return null; }
        }
        static double[] Nums(string v)
        {
            List<double> l = new List<double>();
            foreach (string s in v.Split(','))
            {
                double d;
                if (!double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return new double[0];
                l.Add(d);
            }
            return l.ToArray();
        }

        // Share of the target triangle (xy) the projector's triangle covers.
        public static double Coverage(Prims p, double[][] target)
        {
            List<double[]> poly = new List<double[]>(target);
            double[][] clip = { p.P[0], p.P[1], p.P[2] };
            double orient = Cross(clip[0], clip[1], clip[2]) > 0 ? 1 : -1;
            for (int e = 0; e < 3 && poly.Count > 0; e++)
            {
                double[] a = clip[e], b = clip[(e + 1) % 3];
                List<double[]> next = new List<double[]>();
                for (int i = 0; i < poly.Count; i++)
                {
                    double[] cur = poly[i], prev = poly[(i + poly.Count - 1) % poly.Count];
                    bool cin = orient * Cross(a, b, cur) >= 0, pin = orient * Cross(a, b, prev) >= 0;
                    if (cin != pin) next.Add(Hit(prev, cur, a, b));
                    if (cin) next.Add(cur);
                }
                poly = next;
            }
            return Area(poly) / Area(new List<double[]>(target));
        }
        static double Cross(double[] a, double[] b, double[] c) { return (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]); }
        static double[] Hit(double[] p, double[] q, double[] a, double[] b)
        {
            double d1 = Cross(a, b, p), d2 = Cross(a, b, q), t = d1 / (d1 - d2);
            return new double[] { p[0] + t * (q[0] - p[0]), p[1] + t * (q[1] - p[1]) };
        }
        static double Area(List<double[]> poly)
        {
            double s = 0;
            for (int i = 0; i < poly.Count; i++) { double[] a = poly[i], b = poly[(i + 1) % poly.Count]; s += a[0] * b[1] - b[0] * a[1]; }
            return Math.Abs(s) / 2;
        }

        // 3x3 helpers
        static double[,] Mul(double[,] a, double[,] b)
        {
            double[,] r = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) for (int k = 0; k < 3; k++) r[i, j] += a[i, k] * b[k, j];
            return r;
        }
        static double[] Mul(double[,] a, double[] v)
        {
            double[] r = new double[3];
            for (int i = 0; i < 3; i++) for (int k = 0; k < 3; k++) r[i] += a[i, k] * v[k];
            return r;
        }
        static double[,] Inv(double[,] m)
        {
            double a = m[0, 0], b = m[0, 1], c = m[0, 2], d = m[1, 0], e = m[1, 1], f = m[1, 2], g = m[2, 0], h = m[2, 1], i = m[2, 2];
            double A = e * i - f * h, B = -(d * i - f * g), C = d * h - e * g, det = a * A + b * B + c * C;
            double[,] r = { { A, -(b * i - c * h), b * f - c * e }, { B, a * i - c * g, -(a * f - c * d) }, { C, -(a * h - b * g), a * e - b * d } };
            for (int x = 0; x < 3; x++) for (int y = 0; y < 3; y++) r[x, y] /= det;
            return r;
        }
        static double[,] FromXy(double[][] xy, double[] Y)
        {
            double[,] m = new double[3, 3];
            for (int c = 0; c < 3; c++)
            {
                m[0, c] = xy[c][0] / xy[c][1] * Y[c];
                m[1, c] = Y[c];
                m[2, c] = (1 - xy[c][0] - xy[c][1]) / xy[c][1] * Y[c];
            }
            return m;
        }

        // BT.2020 linear -> the projector's linear (relative colorimetric: D65 adapted with
        // Bradford to the projector's white, the sum of its primaries), back, and the
        // projector's luminance weights.
        public static void Matrices(Prims p, out double[,] M, out double[,] Mi, out double[] gy)
        {
            double sy = p.P[0][2] + p.P[1][2] + p.P[2][2];
            double[,] P = FromXy(p.P, new double[] { p.P[0][2] / sy, p.P[1][2] / sy, p.P[2][2] / sy });
            double[] wP = Mul(P, new double[] { 1, 1, 1 });
            // the LUT's target space (BT.2020, or 2.155.0 BT.709) to XYZ (D65), white Y = 1
            double[][] S = p.Space2020 ? B2020 : B709;
            double[,] Q0 = FromXy(S, new double[] { 1, 1, 1 });
            double[] sc = Mul(Inv(Q0), new double[] { 0.3127 / 0.3290, 1, (1 - 0.3127 - 0.3290) / 0.3290 });
            double[,] Q = FromXy(S, sc);
            double[,] Bf = { { 0.8951, 0.2664, -0.1614 }, { -0.7502, 1.7135, 0.0367 }, { 0.0389, -0.0685, 1.0296 } };
            double[] cs = Mul(Bf, new double[] { 0.3127 / 0.3290, 1, (1 - 0.3127 - 0.3290) / 0.3290 }), cd = Mul(Bf, wP);
            double[,] D = { { cd[0] / cs[0], 0, 0 }, { 0, cd[1] / cs[1], 0 }, { 0, 0, cd[2] / cs[2] } };
            double[,] A = Mul(Inv(Bf), Mul(D, Bf));
            M = Mul(Inv(P), Mul(A, Q));
            Mi = Inv(M);
            gy = new double[] { P[1, 0], P[1, 1], P[1, 2] };
        }

        // 2.155.0: the renderer's gamut mapping (ps_final_pass.hlsl GamutMap) on the PC, for the
        // calibration's check: rgb is the signal (0..1, encoded with gamma), as the LUT reads it.
        static double Reach(double[] g, double[] d)
        {
            double s = 1e6;
            for (int i = 0; i < 3; i++)
            {
                if (d[i] > 1e-6) s = Math.Min(s, (1 - g[i]) / d[i]);
                else if (d[i] < -1e-6) s = Math.Min(s, g[i] / -d[i]);
            }
            return Math.Max(s, 0);
        }
        // 2.158.0: near the edge the saturation is kept (as ps_final_pass.hlsl GamutMap): a colour
        // too bright for the primaries is dimmed by up to 15% first; a colour only slightly
        // outside goes to the nearest edge, blending into the roll-off towards grey further out.
        static double Smooth(double a, double b, double x) { double t = Math.Max(0, Math.Min(1, (x - a) / (b - a))); return t * t * (3 - 2 * t); }
        public static double[] Map(double[] v, double[,] M, double[,] Mi, double[] gy, double gamma, double knee)
        {
            double[] c2 = new double[3];
            for (int i = 0; i < 3; i++) c2[i] = Math.Pow(Math.Max(0, Math.Min(1, v[i])), gamma);
            double[] c = Mul(M, c2);
            double mx = Math.Max(c[0], Math.Max(c[1], c[2])), mn = Math.Min(c[0], Math.Min(c[1], c[2]));
            if (mn >= 0 && mx <= 1) return v;
            double k = mx > 1 ? Math.Max(1 / mx, 0.85) : 1;
            for (int i = 0; i < 3; i++) c[i] *= k;
            mx *= k; mn *= k;
            double[] oA = new double[3];
            for (int i = 0; i < 3; i++) oA[i] = Math.Max(0, Math.Min(1, c[i]));
            double Y = Math.Max(0, Math.Min(1, gy[0] * c[0] + gy[1] * c[1] + gy[2] * c[2]));
            if (Y > 1e-6)
            {
                double[] g = { Y, Y, Y }, d = { c[0] - Y, c[1] - Y, c[2] - Y };
                double sP = Reach(g, d);
                if (sP < 1)
                {
                    double s2 = Math.Max(Reach(g, new double[] { c2[0] * k - Y, c2[1] * k - Y, c2[2] * k - Y }), 1);
                    double r = 1 / Math.Max(sP, 1e-6), rmax = s2 * r, t = knee, D = rmax - t, E = 1 - t, r2;
                    if (r <= t) r2 = r;
                    else if (D <= E + 1e-5) r2 = Math.Min(r, 1);
                    else { double a = D * E / (D - E), x = r - t; r2 = t + x / (1 + x / a); }
                    r2 = Math.Min(r2, 1);
                    for (int i = 0; i < 3; i++) oA[i] = Math.Max(0, Math.Min(1, g[i] + d[i] * (r2 / r)));
                }
            }
            double nrel = Math.Max(-mn, 0) / Math.Max(mx, 1e-6);
            double w = (1 - Smooth(0.05, 0.15, nrel)) * (1 - Smooth(1.0, 1.05, mx));
            double[] o = new double[3];
            for (int i = 0; i < 3; i++) o[i] = oA[i] * (1 - w) + Math.Max(0, Math.Min(1, c[i])) * w;
            double[] o2 = Mul(Mi, o);
            for (int i = 0; i < 3; i++) o2[i] = Math.Pow(Math.Max(0, Math.Min(1, o2[i])), 1 / gamma);
            return o2;
        }

        // The no-edge-fade LUT from a calibration's work folder (link.cube, display.ti3, and
        // white.cube when the LUT set the white), without measuring again.
        public static void BlendNoEdge(string src, string dst, double lo, double hi, double[] k, string head)
        {
            List<double> v = new List<double>();
            int N = 0;
            foreach (string raw in File.ReadAllLines(src))
            {
                string s = raw.Trim();
                if (s.Length == 0 || s[0] == '#') continue;
                if (s.StartsWith("LUT_3D_SIZE")) { N = int.Parse(s.Substring(11).Trim(), CultureInfo.InvariantCulture); continue; }
                if (char.IsLetter(s[0])) continue;
                string[] f = s.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length != 3) continue;
                for (int i = 0; i < 3; i++) v.Add(double.Parse(f[i], CultureInfo.InvariantCulture));
            }
            if (N < 2 || v.Count != N * N * N * 3) throw new Exception("bad .cube file: " + src);
            StringBuilder sb = new StringBuilder("# " + head + "\nLUT_3D_SIZE " + N + "\n");
            int idx = 0;
            for (int b = 0; b < N; b++)
                for (int g = 0; g < N; g++)
                    for (int r = 0; r < N; r++, idx += 3)
                    {
                        double[] inp = { r / (double)(N - 1), g / (double)(N - 1), b / (double)(N - 1) };
                        double t = Math.Max(inp[0], Math.Max(inp[1], inp[2]));
                        double u = Math.Max(0, Math.Min(1, (t - lo) / (hi - lo)));
                        double w = u * u * (3 - 2 * u);
                        for (int c = 0; c < 3; c++)
                        {
                            double o = inp[c] + w * (v[idx + c] - inp[c]);
                            if (k != null) o = Math.Max(0, Math.Min(1, o * k[c]));
                            sb.Append(F(o, "0.000000")).Append(c < 2 ? " " : "\n");
                        }
                    }
            File.WriteAllText(dst, sb.ToString());
        }
        static double[] Corner(string cube)
        {
            string last = null;
            foreach (string raw in File.ReadAllLines(cube)) { string s = raw.Trim(); if (s.Length > 0 && (char.IsDigit(s[0]) || s[0] == '-' || s[0] == '.')) last = s; }
            if (last == null) return null;
            double[] d = Nums(last.Replace(' ', ',').Replace('\t', ','));
            return d.Length == 3 ? d : null;
        }
        // the chart and the list (the player's Measured primaries and the calibration's check)
        public static void Draw(Graphics gr, Prims g, string name, float W, float H, string foot, bool lutNote)
        {
            gr.SmoothingMode = SmoothingMode.AntiAlias;
            gr.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float u = H / 1080f;
            Color txt = Color.FromArgb(235, 235, 240), soft = Color.FromArgb(150, 152, 165);
            using (Font big = new Font("Segoe UI", 30 * u, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font mid = new Font("Segoe UI", 22 * u, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font bold = new Font("Segoe UI", 22 * u, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font small = new Font("Segoe UI", 16 * u, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush bt = new SolidBrush(txt), bs = new SolidBrush(soft))
            {
                gr.DrawString("Measured primaries" + (name.Length > 0 ? "   " + name : ""), big, bt, 60 * u, 40 * u);
                if (g == null)
                {
                    gr.DrawString("This LUT's file has no measured primaries. Calibrations from 2.154.0 save them; for an older run use 'Make gamut-mapped LUT'.", mid, bs, 60 * u, 110 * u);
                    gr.DrawString(foot, small, bs, 60 * u, H - 60 * u);
                    return;
                }
                // chart: x 0..0.8, y 0..0.9, square scale
                float ch = H - 220 * u, s = ch / 0.9f, cx = 120 * u, cy = 110 * u;
                Func<double, double, PointF> P = (x, y) => new PointF(cx + (float)x * s, cy + ch - (float)y * s);
                using (Pen grid = new Pen(Color.FromArgb(55, 57, 64), 1))
                {
                    for (int i = 0; i <= 8; i++) { gr.DrawLine(grid, P(i / 10.0, 0), P(i / 10.0, 0.9)); gr.DrawString(F(i / 10.0, "0.0"), small, bs, P(i / 10.0, 0).X - 12 * u, P(0, 0).Y + 6 * u); }
                    for (int i = 0; i <= 9; i++) { gr.DrawLine(grid, P(0, i / 10.0), P(0.8, i / 10.0)); gr.DrawString(F(i / 10.0, "0.0"), small, bs, cx - 42 * u, P(0, i / 10.0).Y - 10 * u); }
                }
                Action<double[][], Color, float> tri = (t, c, w) =>
                {
                    PointF[] pts = { P(t[0][0], t[0][1]), P(t[1][0], t[1][1]), P(t[2][0], t[2][1]) };
                    using (Pen o = new Pen(Color.White, w + 3 * u)) { o.LineJoin = LineJoin.Round; gr.DrawPolygon(o, pts); }
                    using (Pen c2 = new Pen(c, w)) { c2.LineJoin = LineJoin.Round; gr.DrawPolygon(c2, pts); }
                };
                tri(LutGamut.B2020, GmB, 3 * u);
                tri(LutGamut.B709, GmY, 3 * u);
                if (g.L != null)
                {
                    // 2.155.2: raw (what the projector reaches) thin and dashed; through the LUT solid
                    PointF[] raw = { P(g.P[0][0], g.P[0][1]), P(g.P[1][0], g.P[1][1]), P(g.P[2][0], g.P[2][1]) };
                    using (Pen o = new Pen(Color.White, 4 * u)) { o.DashStyle = DashStyle.Dash; gr.DrawPolygon(o, raw); }
                    using (Pen c2 = new Pen(GmR, 2 * u)) { c2.DashStyle = DashStyle.Dash; gr.DrawPolygon(c2, raw); }
                    tri(g.L, GmR, 4 * u);
                }
                else tri(new[] { g.P[0], g.P[1], g.P[2] }, GmR, 4 * u);
                foreach (double[] q in g.L ?? g.P)
                {
                    PointF c = P(q[0], q[1]);
                    using (SolidBrush b = new SolidBrush(GmR)) gr.FillEllipse(b, c.X - 8 * u, c.Y - 8 * u, 16 * u, 16 * u);
                    using (Pen o = new Pen(Color.White, 2 * u)) gr.DrawEllipse(o, c.X - 8 * u, c.Y - 8 * u, 16 * u, 16 * u);
                }
                // list
                float lx = cx + 0.8f * s + 90 * u, ly = 140 * u;
                Action<Color, string, float> key = (c, t, y) =>
                {
                    using (Pen o = new Pen(Color.White, 8 * u)) gr.DrawLine(o, lx, y + 14 * u, lx + 40 * u, y + 14 * u);
                    using (Pen c2 = new Pen(c, 4 * u)) gr.DrawLine(c2, lx, y + 14 * u, lx + 40 * u, y + 14 * u);
                    gr.DrawString(t, mid, bt, lx + 56 * u, y);
                };
                key(GmR, g.L != null ? "Through the LUT (dashed: raw)" : "This projector (measured)", ly);
                key(GmB, "BT.2020", ly + 40 * u);
                key(GmY, "BT.709", ly + 80 * u);
                float ty = ly + 160 * u;
                string[] nm = { "Red", "Green", "Blue" };
                for (int i = 0; i < 3; i++)
                {
                    gr.DrawString(nm[i], bold, bt, lx, ty);
                    gr.DrawString("x " + F(g.P[i][0], "0.0000") + "   y " + F(g.P[i][1], "0.0000") + "   Y " + F(g.P[i][2] * 100, "0.0") + "%", mid, bt, lx + 100 * u, ty);
                    gr.DrawString((g.L != null ? "through the LUT: x " + F(g.L[i][0], "0.0000") + "  y " + F(g.L[i][1], "0.0000") + "     " : "") + "BT.2020: x " + F(LutGamut.B2020[i][0], "0.000") + "  y " + F(LutGamut.B2020[i][1], "0.000"), small, bs, lx + 100 * u, ty + 30 * u);
                    ty += 74 * u;
                }
                if (g.White != null) { gr.DrawString("White", bold, bt, lx, ty); gr.DrawString("x " + F(g.White[0], "0.0000") + "   y " + F(g.White[1], "0.0000") + "   (raw)", mid, bt, lx + 100 * u, ty); ty += 60 * u; }
                gr.DrawString("Coverage (xy area)", bold, bt, lx, ty); ty += 38 * u;
                gr.DrawString("BT.2020  " + F(LutGamut.Coverage(g, LutGamut.B2020) * 100, "0.0") + "%", mid, bt, lx, ty); ty += 34 * u;
                gr.DrawString("DCI-P3   " + F(LutGamut.Coverage(g, LutGamut.DciP3) * 100, "0.0") + "%", mid, bt, lx, ty); ty += 34 * u;
                gr.DrawString("BT.709   " + F(LutGamut.Coverage(g, LutGamut.B709) * 100, "0.0") + "%", mid, bt, lx, ty); ty += 56 * u;
                if (lutNote) gr.DrawString(g.EdgeByMap ? "This LUT is gamut-mapped: colours outside the red triangle are pulled onto its edge before the LUT (BT.2020 output, Full 3D)."
                    : "This LUT keeps the edge native. 'Make gamut-mapped LUT' makes one that maps to these primaries.", small, bs, new RectangleF(lx, ty, W - lx - 60 * u, 120 * u));
                gr.DrawString("Readings: full red, green and blue less black, before the LUT.   " + foot, small, bs, 60 * u, H - 50 * u);
            }
        }
        static readonly Color GmR = Color.FromArgb(220, 40, 40), GmB = Color.FromArgb(40, 110, 230), GmY = Color.FromArgb(240, 200, 30);

        public const string NoEdgeSuffix = " gamut-mapped";
        static bool HasKey(string txt, string key) { try { foreach (string l in File.ReadAllLines(txt)) if (l.StartsWith(key)) return true; } catch (Exception) { } return false; }

        // Rebuild: the newest work folder for this LUT (<meter folder>\cal\<file>_<stamp>).
        // Returns the new .cube's path; message says what happened.
        public static string Rebuild(string calRoot, string cube, out string message)
        {
            message = "";
            string file = Path.GetFileNameWithoutExtension(cube);
            if (file.EndsWith(NoEdgeSuffix)) file = file.Substring(0, file.Length - NoEdgeSuffix.Length);
            string work = null;
            try
            {
                foreach (string d in Directory.GetDirectories(calRoot, file + "_*"))
                {
                    string rest = Path.GetFileName(d).Substring(file.Length + 1);
                    if (rest.Length != 17 || !File.Exists(Path.Combine(d, "link.cube")) || !File.Exists(Path.Combine(d, "display.ti3"))) continue;
                    if (work == null || string.CompareOrdinal(Path.GetFileName(d), Path.GetFileName(work)) > 0) work = d;
                }
            }
            catch (Exception) { }
            if (work == null) { message = "No saved calibration run for " + file + " (in " + calRoot + ")."; return null; }
            Prims p = FromTi3(File.ReadAllText(Path.Combine(work, "display.ti3")));
            if (p == null) { message = "The saved run has no full red, green and blue reading."; return null; }
            // the white the LUT set: white.cube's corner against the plain LUT's corner
            double[] k = null;
            string wc = Path.Combine(work, "white.cube"), fc = Path.Combine(work, "final.cube");
            if (File.Exists(wc) && File.Exists(fc))
            {
                double[] a = Corner(wc), b = Corner(fc);
                if (a == null || b == null) { message = "The saved run's white.cube can't be read."; return null; }
                k = new double[3];
                for (int c = 0; c < 3; c++) k[c] = b[c] > 0 ? a[c] / b[c] : 1;
            }
            string dir = Path.GetDirectoryName(cube);
            string outCube = Path.Combine(dir, file + NoEdgeSuffix + ".cube");
            BlendNoEdge(Path.Combine(work, "link.cube"), outCube, 0.02, 0.25, k, "ClipGuard: ArgyllCMS LUT, no edge fade (the edge is gamut-mapped by the player), black and near-black left native");
            // the .txt: the original's description and levels, then the primaries
            string desc = file, levels = "", space = "2020", gamma = "2.4";
            string t0 = Path.Combine(dir, file + ".txt");
            if (File.Exists(t0))
            {
                string[] tl = File.ReadAllLines(t0);
                if (tl.Length > 0) desc = tl[0];
                foreach (string l in tl)
                {
                    if (l.StartsWith("white_nits=") || l.StartsWith("black_nits=") || l.StartsWith("laser_temp=")) levels += l.Trim() + "\n";
                    else if (l.StartsWith("space=")) space = l.Substring(6).Trim();
                    else if (l.StartsWith("gamma=")) gamma = l.Substring(6).Trim();
                }
            }
            // older .txt files have no space= / gamma= lines: the description says them ("<name>, BT.2020 2.4, dE ...")
            if (!HasKey(t0, "space=") && desc.Contains("BT.709 ")) space = "709";
            if (!HasKey(t0, "gamma=") && desc.Contains(" 2.2, ")) gamma = "2.2";
            double gm; if (!double.TryParse(gamma, NumberStyles.Float, CultureInfo.InvariantCulture, out gm)) gm = 2.4;
            File.WriteAllText(Path.ChangeExtension(outCube, ".txt"), desc + ", gamut-mapped (rebuilt " + DateTime.Now.ToString("d MMM", CultureInfo.InvariantCulture) + ")\n" + levels + Lines(p, space != "709", gm, true));
            message = "Built " + Path.GetFileName(outCube) + " from the run " + Path.GetFileName(work) + (k != null ? " (white set by the LUT)" : "") + ". No measuring.";
            return outCube;
        }
    }

    static class IrisWhite
    {
        public static string Why = "";
        static readonly int[] Irises = { 20, 30, 40, 55, 70 }, Steps = { 34, 14, 8, 4, 0 };
        static Dictionary<int, int[][]> tab;   // zoom * 100 + iris -> 99 whites
        static readonly double[] Lo = { 225, 90, 130 }, Hi = { 1020, 585, 725 };
        static readonly double[][] Tc = {   // as LaserService.TC (the projector's whitebalance.ini)
            new[] { -1.067690719e-9, -0.000017558276022788, -0.000557154876172596, -5.06089544494e-7, 0.00220167462134757, -0.10797762711364188 },
            new[] { -8.43043103e-10, -9.05599663347e-7, -0.000950739435634817, -3.71933461807e-7, 0.001444435216144124, 0.008703605468646347 },
            new[] { -8.96991039e-10, -8.59231752118e-7, -0.00094623239474576, -3.71933461807e-7, 0.001444435216144124, 0.008703605468646347 } };
        static double F(int c, double n, double t) { double[] k = Tc[c]; return (k[0] * n * n + k[1] * n + k[2]) * t + k[3] * n * n + k[4] * n + k[5]; }
        public static double At(int c, double cur, double t)   // LaserService.tempCorrect from 49 C
        {
            double span = Hi[c] - Lo[c], want = F(c, 1000.0 * (cur - Lo[c]) / span - 1.0, 49.0), a = 0, b = 1000;
            for (int i = 0; i < 50; i++) { double m = (a + b) / 2; if (F(c, m, t) < want) a = m; else b = m; }
            return Math.Min(Hi[c], Lo[c] + ((a + b) / 2 + 1.0) / 1000.0 * span);
        }
        public static bool Load(string root)
        {
            if (tab != null) return tab.Count > 0;
            Dictionary<int, int[][]> d = new Dictionary<int, int[][]>();
            try
            {
                string[] dirs = Directory.GetDirectories(root, "titan-white-tables-*");
                Array.Sort(dirs, StringComparer.Ordinal);
                if (dirs.Length == 0) { Why = "the projector's tables aren't in the player folder"; tab = d; return false; }
                System.Text.RegularExpressions.Regex nm = new System.Text.RegularExpressions.Regex(@"wbElecsEN_LENS_THREE_SEG_iris0LvL(\d+)_iris1LvL(\d+)_iris2LvL\d+\.json$");
                System.Text.RegularExpressions.Regex rw = new System.Text.RegularExpressions.Regex("\"s16R\"\\s*:\\s*(\\d+)\\s*,\\s*\"s16G\"\\s*:\\s*(\\d+)\\s*,\\s*\"s16B\"\\s*:\\s*(\\d+)");
                foreach (string f in Directory.GetFiles(Path.Combine(dirs[dirs.Length - 1], "unit_whitebalance"), "wbElecs*.json"))
                {
                    System.Text.RegularExpressions.Match m = nm.Match(f);
                    if (!m.Success) continue;
                    int k = Array.IndexOf(Steps, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
                    if (k < 0) continue;
                    List<int[]> l = new List<int[]>();
                    foreach (System.Text.RegularExpressions.Match r in rw.Matches(File.ReadAllText(f))) l.Add(new[] { int.Parse(r.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(r.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(r.Groups[3].Value, CultureInfo.InvariantCulture) });
                    if (l.Count == 99) d[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 100 + Irises[k]] = l.ToArray();
                }
                if (d.Count != 25) { Why = d.Count + " of 25 tables read"; d.Clear(); }
            }
            catch (Exception ex) { Why = ex.Message; d.Clear(); }
            tab = d;
            return d.Count > 0;
        }
        // The table (zoom, list, level) whose white at that temperature is the one read, within 2 on green and blue, 6 on red (2.250.3); false: none, or two that fit as
        // well and would give another white at another iris
        public static bool Find(int iris, int r, int g, int b, double t, out int zoom, out int list, out int row)
        {
            zoom = list = row = -1;
            if (!Load(AppDomain.CurrentDomain.BaseDirectory)) return false;
            double best = 1e9; List<int[]> fit = new List<int[]>(); List<double> off = new List<double>();
            foreach (KeyValuePair<int, int[][]> e in tab)
            {
                if (e.Key % 100 != iris) continue;
                for (int i = 0; i < 99; i++)
                {
                    int[] w = e.Value[i];
                    if (Math.Abs(w[1] - g) > 160) continue;
                    double x = Math.Abs(At(0, w[0], t) - r), y = Math.Abs(At(1, w[1], t) - g), z = Math.Abs(At(2, w[2], t) - b);
                    // 2.250.3: red within 6 (was 2): at 40-41 C the temperature correction gives red 4-5 under the projector's white
                    // (24 Dec: table 639/482/554, read 644/483/555 at 41.20 C; 33 C was off by 1). Green and blue stay within 2.
                    if (x > 6 || y > 2 || z > 2) continue;
                    fit.Add(new[] { e.Key / 100, i / 11, i % 11 }); off.Add(x + y + z);
                    if (x + y + z < best) { best = x + y + z; zoom = e.Key / 100; list = i / 11; row = i % 11; }
                }
            }
            if (zoom < 0) return false;
            for (int i = 0; i < fit.Count; i++)
            {
                if (off[i] > best + 1.5 || fit[i][2] != row) { if (off[i] > best + 1.5) continue; zoom = -1; Why = "more than one fits"; return false; }
                foreach (int v in Irises)
                {
                    int[] p = tab[zoom * 100 + v][list * 11 + row], o = tab[fit[i][0] * 100 + v][fit[i][1] * 11 + row];
                    for (int c = 0; c < 3; c++) if (Math.Abs(p[c] - o[c]) > 4) { zoom = -1; Why = "more than one fits"; return false; }
                }
            }
            return true;
        }
        public static int[] Get(int zoom, int list, int iris, int menu)
        {
            int[][] t;
            int row = iris >= 55 ? 10 : menu;
            if (tab == null || row < 1 || row > 10 || list < 0 || list > 8 || !tab.TryGetValue(zoom * 100 + iris, out t)) return null;
            return (int[])t[list * 11 + row].Clone();
        }
    }

    static class LaserApp
    {
        public static volatile bool On;   // installed by the player (clipguard.ini LaserApp=1)
        public static string Key = "";
        public const int Port = 5599;
        public const int Bundled = 31;   // 2.261.0: 31, the app says its own number again (29 and 30 answered "28": the player and the meter took them for too old) and its hold loop survives an error; 2.260.0: 30, twelve levels (5x and 7x added); 2.259.0: 29, p 7 with thirty factors (ten levels, Color shift correction); 2.257.0: down to 20x, p 7 with twelve factors (2.255.0: 27, p 7 in memory only, nothing saved on the projector; 2.254.3: 26, p 7 Deep dimming color correction; 2.250.2: 25, 2.250.1: 24, before: 23): 2.246.0: the version of ClipGuardLaser.apk in the player folder (AndroidManifest versionCode and the app's own answer): change all three together
        public static volatile int Path_;   // 0 not used yet, 1 the app, 2 not answering (ADB)
        public static double LastMs;
        public static volatile int Version;   // 2.233.0: the app's version (9 = the queue, 2.238.0; 10 = 2.4, 2.239.0; 11 = 2.5, DBLE+, 2.240.0; 12 = 2.6, 2.240.2; 13 = 2.7, 2.240.3; 14 = 2.8, 2.241.0)
        static System.Net.Sockets.TcpClient c;
        static StreamReader rd;
        static StreamWriter wr;
        static DateTime nextTry = DateTime.MinValue;
        static string lastWhy = "";
        static readonly object gate = new object();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static double offset; static bool synced; static DateTime nextSync = DateTime.MinValue;

        public static void Close() { lock (gate) { try { if (c != null) c.Close(); } catch (Exception) { } c = null; rd = null; wr = null; synced = false; } }
        public static void Retry() { nextTry = DateTime.MinValue; lastWhy = ""; Close(); }

        static string Connect()
        {
            if (c != null) return null;
            if (DateTime.Now < nextTry) return "not answering, next try in " + Math.Ceiling((nextTry - DateTime.Now).TotalSeconds) + " s";
            string ip = TitanLaser.Ip;
            try
            {
                if (ip.Length == 0) throw new Exception("no projector address");
                if (Key.Length == 0) throw new Exception("not paired (no key)");
                System.Net.Sockets.TcpClient t = new System.Net.Sockets.TcpClient();
                t.NoDelay = true;
                if (!t.ConnectAsync(ip, Port).Wait(600)) { try { t.Close(); } catch (Exception) { } throw new Exception("no answer at " + ip + ":" + Port + " (app not running?)"); }
                t.ReceiveTimeout = 3000; t.SendTimeout = 600;
                NetworkStream ns = t.GetStream();
                StreamReader r = new StreamReader(ns, new UTF8Encoding(false));
                StreamWriter w = new StreamWriter(ns, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
                w.WriteLine("KEY " + Key);
                string hello = r.ReadLine();
                if (hello == null || !hello.StartsWith("OK ClipGuardLaser")) { try { t.Close(); } catch (Exception) { } throw new Exception("refused (" + (hello ?? "closed: wrong key?") + ")"); }
                int v; string[] hp = hello.Split(' ');
                if (hp.Length < 3 || !int.TryParse(hp[2], out v) || v < 6) { try { t.Close(); } catch (Exception) { } throw new Exception("the app is an older version (" + hello + "): reinstall it from the menu (Laser app)"); }
                Version = v;   // 2.233.0: 7 = currents and DBLE table reads (DBLE 2.0)
                c = t; rd = r; wr = w;
                TitanLaser.Log("Laser app: connected to " + ip + ":" + Port + " (" + hello + ")");
                lastWhy = "";
                PullLog("on connect");
                return null;
            }
            catch (Exception ex)
            {
                string why = ex is AggregateException && ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                if (why != lastWhy) TitanLaser.Log("Laser app: can't connect: " + why + " (ADB is used; retry in 10 s)");
                lastWhy = why;
                nextTry = DateTime.Now.AddSeconds(10);
                Path_ = 2;
                Close();
                return why;
            }
        }
        static bool Sync()
        {
            double best = double.MaxValue, off = 0;
            try
            {
                for (int i = 0; i < 5; i++)
                {
                    double t0 = clock.Elapsed.TotalMilliseconds;
                    wr.WriteLine("TIME");
                    string a = rd.ReadLine();
                    double t1 = clock.Elapsed.TotalMilliseconds;
                    long am;
                    if (a == null || !a.StartsWith("OK ") || !long.TryParse(a.Substring(3), out am)) throw new Exception("answer " + (a ?? "(closed)"));
                    if (t1 - t0 < best) { best = t1 - t0; off = am - (t0 + t1) / 2.0; }
                }
                bool first = !synced;
                double was = offset;
                offset = off; synced = true; nextSync = DateTime.Now.AddSeconds(60);
                TitanLaser.Log(string.Format(CultureInfo.InvariantCulture, "Laser app: clock synced (quickest round trip {0:0.0} ms{1})", best, first ? "" : string.Format(CultureInfo.InvariantCulture, ", moved {0:0.0} ms", off - was)));
                return true;
            }
            catch (Exception ex) { synced = false; TitanLaser.Log("Laser app: clock sync failed: " + ex.Message); Close(); nextTry = DateTime.Now.AddSeconds(10); Path_ = 2; return false; }
        }

        // One call through the app: svc 'd' IDisplayManager, 'g' IGmTvManager. Made the moment it arrives, or at dueApp. The app's answer ("OK ms-late us ints...") when made (reply: the reply's ints),
        // null when the app isn't used (ADB then). ms: the round trip.
        public static string Call(char svc, int code, int[] args, out double ms, out int[] reply, double dueApp = -1.0)
        {
            ms = 0; reply = null;
            if (!On) return null;   // 2.244.17: the Valerion too (On there only with EBL+)
            lock (gate)
            {
                if (Connect() != null) return null;
                if ((!synced || DateTime.Now >= nextSync) && !Sync()) return null;
                long due = (long)Math.Round(dueApp >= 0 ? dueApp : clock.Elapsed.TotalMilliseconds + offset);   // 2.238.0: made the moment it arrives (2.232.0 held every call 70 ms)   // 2.234.3: or a moment given (app clock)
                StringBuilder cmd = new StringBuilder("X " + due.ToString(CultureInfo.InvariantCulture) + " " + svc + " " + code.ToString(CultureInfo.InvariantCulture));
                foreach (int a in args) cmd.Append(' ').Append(a.ToString(CultureInfo.InvariantCulture));
                Stopwatch sw = Stopwatch.StartNew();
                try
                {
                    wr.WriteLine(cmd.ToString());
                    string a = rd.ReadLine();
                    ms = sw.Elapsed.TotalMilliseconds;
                    if (a != null && a.StartsWith("OK "))
                    {
                        string[] q = a.Split(' ');
                        List<int> ints = new List<int>();
                        for (int i = 3; i < q.Length; i++) { int v; if (int.TryParse(q[i], out v)) ints.Add(v); }
                        reply = ints.ToArray();
                        Path_ = 1; LastMs = ms;
                        return a;
                    }
                    TitanLaser.Log("Laser app: " + cmd + " not made: " + (a ?? "(closed)") + " (ADB used)");
                    PullLog("after an error");
                    Close(); nextTry = DateTime.Now.AddSeconds(10); Path_ = 2;
                    return null;
                }
                catch (Exception ex)
                {
                    TitanLaser.Log("Laser app: send failed: " + ex.Message + " (ADB used)");
                    Close(); nextTry = DateTime.Now.AddSeconds(10); Path_ = 2;
                    return null;
                }
            }
        }

        // 2.234.3: the app's clock now (synced as for the calls); false when the app isn't used or is older than 2.1
        public static bool AppNow(out double ms)
        {
            ms = 0;
            if (!On) return false;
            lock (gate)
            {
                if (Connect() != null || Version < 7) return false;
                if ((!synced || DateTime.Now >= nextSync) && !Sync()) return false;
                ms = clock.Elapsed.TotalMilliseconds + offset;
                return true;
            }
        }

        // 2.244.7: a line that says the player is still there (the queue's connection is the usual one: LaserQueue.Beat)
        public static void Beat()
        {
            lock (gate)
            {
                if (Connect() != null) return;
                try { wr.WriteLine("PING"); if (rd.ReadLine() == null) throw new Exception("closed"); }
                catch (Exception ex) { TitanLaser.Log("Laser app: no answer while something is switched off: " + ex.Message); Close(); }
            }
        }

        // The install check: connect, ping, read the app's log (doesn't touch the projector). Null when it answers.
        public static string Ping()
        {
            lock (gate)
            {
                Close(); nextTry = DateTime.MinValue;
                string why = Connect();
                if (why != null) return why;
                try
                {
                    wr.WriteLine("PING");
                    string a = rd.ReadLine();
                    TitanLaser.Log("Laser app: ping " + (a ?? "(none)"));
                    return a == "OK" ? null : "ping answered " + (a ?? "nothing");
                }
                catch (Exception ex) { Close(); return ex.Message; }
            }
        }

        // 2.244.17: ends our program on the Valerion (the laser was given back before)
        public static void Quit()
        {
            lock (gate) { try { PullLog("at the end"); if (wr != null) { wr.WriteLine("QUIT"); rd.ReadLine(); } } catch (Exception) { } Close(); }
        }

        // The app's own log (kept in its memory) into laser.log
        static void PullLog(string when)
        {
            try
            {
                if (wr == null) return;
                wr.WriteLine("LOG");
                int n = 0;
                string l;
                while ((l = rd.ReadLine()) != null && l != "END" && n < 400) { TitanLaser.Log("Laser app log (" + when + "): " + l); n++; }
            }
            catch (Exception ex) { TitanLaser.Log("Laser app: log not read: " + ex.Message); }
        }
    }


    // 2.238.0: the TITAN's switches sent ahead (laser app 2.3, version 9): the renderer works out laser off on black, DBLE
    // and the iris for the shown frame and the 12 after it; each switch goes to the app as soon as it is known, with the
    // moment its frame is shown (the app's clock), and the app makes the call then (one call at a time). A switch the plan
    // no longer has, or everything on pause, seek and stop, is cancelled. One connection: Q <id> <due> ..., C <id>.

    // 2.250.8: every DBLE+ / EBL+
    // level sent to the laser app and the app's answer, the last 30 s, saved beside each F11 log as <date>.dp.csv and sent with it. Only written down.
    static class DpTrace
    {
        struct Rec { public double At; public char Ev; public int Frame, Shown, Share; public double Ahead, Late, SetMs; }
        static readonly Rec[] ring = new Rec[8192];
        static int head, count;
        static readonly object gate = new object();
        static double Now() { return Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency; }
        // ev: S sent, A answered and set, N not set, C cancelled. ahead: due less the app's time when sent (ms); late: the app started it this
        // long after due (ms); setMs: how long setting it took (ms). NaN: not known for that event
        public static void Add(char ev, int frame, int shown, int share, double ahead, double late, double setMs)
        {
            lock (gate)
            {
                ring[head] = new Rec { At = Now(), Ev = ev, Frame = frame, Shown = shown, Share = share, Ahead = ahead, Late = late, SetMs = setMs };
                head = (head + 1) % ring.Length;
                if (count < ring.Length) count++;
            }
        }
        static string F(double v) { return double.IsNaN(v) ? "" : v.ToString("0.0", CultureInfo.InvariantCulture); }
        public static byte[] Csv()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("# DBLE+ / EBL+ levels sent to the laser app, last 30 s (2.250.8). t_s: seconds before the log was saved (PC clock)\n");
            sb.Append("# ev: S sent, A the app set it, N not set, C cancelled. frame: the film frame the level is for; shown: the frame on screen when it was sent\n");
            sb.Append("# share: laser %; ahead_ms: due less the app's time when sent; late_ms: the app started it this long after due; set_ms: how long setting took\n");
            sb.Append("t_s,ev,frame,shown,share,ahead_ms,late_ms,set_ms\n");
            double now = Now();
            lock (gate)
                for (int i = 0; i < count; i++)
                {
                    Rec r = ring[(head - count + i + ring.Length) % ring.Length];
                    double ago = (now - r.At) / 1000.0;
                    if (ago > 30.0) continue;
                    sb.AppendFormat(CultureInfo.InvariantCulture, "{0:0.000},{1},{2},{3},{4:0.00},{5},{6},{7}\n", -ago, r.Ev, r.Frame, r.Shown < 0 ? "" : r.Shown.ToString(CultureInfo.InvariantCulture), r.Share / 655.35, F(r.Ahead), F(r.Late), F(r.SetMs));
                }
            return Encoding.UTF8.GetBytes(sb.ToString());
        }
    }

    static class LaserQueue
    {
        public sealed class Item { public long Id; public int Kind; public int Frame; public bool State; public double Due; public long Sent; public int Share; public bool Cancelled, Done, Ok; public string Answer = ""; }
        static System.Net.Sockets.TcpClient c;
        static StreamWriter w;
        static DateTime nextTry = DateTime.MinValue, offUntil = DateTime.MinValue;
        static long nextId = 1;
        static readonly object gate = new object();
        public static readonly List<Item> Pending = new List<Item>();   // sent, not answered (under gate)
        static readonly List<Item> results = new List<Item>();
        public static double NetMs = -1;   // the last switch: sent to received by the app
        public static double QpcNow() { return Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency; }
        public static bool Usable { get { lock (gate) return LaserApp.On && !TitanLaser.Valerion && DateTime.Now >= offUntil && (c != null || DateTime.Now >= nextTry); } }
        static void Drop() { try { if (c != null) c.Close(); } catch (Exception) { } c = null; w = null; }
        public static List<Item> TakeResults() { lock (gate) { List<Item> r = new List<Item>(results); results.Clear(); foreach (Item i in r) Pending.Remove(i); return r; } }   // 2.243.6: a made switch leaves Pending only here, when its result is read
        public static List<Item> Snapshot() { lock (gate) return new List<Item>(Pending); }
        static bool Open()
        {
            if (c != null) return true;
            if (DateTime.Now < nextTry) return false;
            try
            {
                System.Net.Sockets.TcpClient t = new System.Net.Sockets.TcpClient();
                t.NoDelay = true;
                if (!t.ConnectAsync(TitanLaser.Ip, LaserApp.Port).Wait(600)) { try { t.Close(); } catch (Exception) { } throw new Exception("no answer"); }
                t.SendTimeout = 600;
                NetworkStream ns = t.GetStream();
                StreamReader r = new StreamReader(ns, new UTF8Encoding(false));
                StreamWriter wr = new StreamWriter(ns, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
                wr.WriteLine("KEY " + LaserApp.Key);
                t.ReceiveTimeout = 3000;
                string hello = r.ReadLine();
                int v; string[] hp = (hello ?? "").Split(' ');
                if (hp.Length < 3 || !hp[0].Equals("OK") || !int.TryParse(hp[2], out v) || v < 9) { try { t.Close(); } catch (Exception) { } throw new Exception("answered " + (hello ?? "nothing") + " (laser app 2.3 needed: reinstall it)"); }
                t.ReceiveTimeout = 0;
                c = t; w = wr;
                System.Net.Sockets.TcpClient mine = t;
                Thread th = new Thread(() => Reader(r, mine));
                th.IsBackground = true; th.Name = "laser app queue"; th.Start();
                TitanLaser.Log("Laser app: switches sent ahead (" + hello + ")");
                return true;
            }
            catch (Exception ex)
            {
                string why = ex is AggregateException && ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                TitanLaser.Log("Laser app: switches can't be sent ahead: " + why + " (sent at once; retry in 10 s)");
                nextTry = DateTime.Now.AddSeconds(10);
                Drop();
                return false;
            }
        }
        // not answered: counted as not made (the loop's state stays as it was)   // 2.243.6: made ones already have their result
        static void FailPending() { foreach (Item it in Pending) { if (it.Done) continue; it.Done = true; it.Ok = false; it.Answer = "connection closed"; results.Add(it); } Pending.Clear(); }
        static Item Find(string id) { long n; if (!long.TryParse(id, out n)) return null; foreach (Item i in Pending) if (i.Id == n) return i; return null; }
        static void Reader(StreamReader r, System.Net.Sockets.TcpClient mine)
        {
            try
            {
                string l;
                while ((l = r.ReadLine()) != null)
                {
                    string[] q = l.Split(' ');
                    if (q.Length < 2) continue;
                    lock (gate)
                    {
                        Item it = Find(q[1]);
                        if (it == null) continue;
                        if (q[0] == "R") NetMs = (Stopwatch.GetTimestamp() - it.Sent) * 1000.0 / Stopwatch.Frequency;
                        else if (q[0] == "Q") { if (it.Done) continue; it.Done = true; it.Ok = q.Length > 2 && q[2] == "OK"; it.Answer = string.Join(" ", q, 2, q.Length - 2); results.Add(it); if (!it.Ok && it.Kind < 3) offUntil = DateTime.Now.AddSeconds(10); }   // 2.244.0: DBLE+'s own answers (3-5) are the loop's business   // 2.243.6: kept in Pending until TakeResults (was removed here: in between, the plan saw neither the switch nor its result and sent a second DBLE+ take over, 19:11:40)
                        else if (q[0] == "C" && q.Length > 2 && q[2] == "1") Pending.Remove(it);   // cancelled before it was made
                    }
                }
            }
            catch (Exception) { }
            lock (gate)
            {
                if (c == mine)
                {
                    c = null; w = null; nextTry = DateTime.MinValue;   // 2.244.0: opened again at once (a try that fails waits 10 s)
                    FailPending();
                    TitanLaser.Log("Laser app: the connection for switches sent ahead closed");
                }
            }
        }
        // The id, or -1 when it couldn't be sent (then the caller sends it at once, the usual way)
        public static Item Send(int kind, int frame, bool state, double dueApp, char svc, int code, int[] args, int share = 0)
        {
            lock (gate)
            {
                if (!LaserApp.On || (TitanLaser.Valerion && kind < 3) || (kind < 3 && DateTime.Now < offUntil) || !Open()) return null;   // 2.244.0: a failed switch doesn't stop DBLE+
                Item it = new Item { Id = nextId++, Kind = kind, Frame = frame, State = state, Share = share, Due = dueApp, Sent = Stopwatch.GetTimestamp() };
                StringBuilder cmd = new StringBuilder("Q " + it.Id.ToString(CultureInfo.InvariantCulture) + " " + ((long)Math.Round(dueApp)).ToString(CultureInfo.InvariantCulture) + " " + svc + " " + code.ToString(CultureInfo.InvariantCulture));
                foreach (int a in args) cmd.Append(' ').Append(a.ToString(CultureInfo.InvariantCulture));
                if (kind == 0) TitanLaser.LightUsed = true;   // 2.244.7
                try { Pending.Add(it); w.WriteLine(cmd.ToString()); return it; }
                catch (Exception ex) { Pending.Remove(it); TitanLaser.Log("Laser app: a switch couldn't be sent ahead: " + ex.Message); Drop(); FailPending(); nextTry = DateTime.Now.AddSeconds(10); return null; }   // 2.244.0: the ones under way count as not made here too
            }
        }
        public static void Cancel(Item it, string why)
        {
            lock (gate)
            {
                if (it.Cancelled || it.Done) return;
                it.Cancelled = true;
                if (it.Kind == 4) DpTrace.Add('C', it.Frame, -1, it.Share, double.NaN, double.NaN, double.NaN);   // 2.250.8
                try { if (w != null) w.WriteLine("C " + it.Id.ToString(CultureInfo.InvariantCulture)); } catch (Exception) { }
            }
            if (why != null) TitanLaser.Log("switch " + it.Id + " (" + KindName(it.Kind, it.State) + " for frame " + it.Frame + ") cancelled: " + why);
        }
        // the switches; levels: DBLE+'s levels too (its take and its state are never cancelled)
        public static void CancelAll(string why, bool levels = false) { foreach (Item it in Snapshot()) if (it.Kind < 3) { if (why != null) Cancel(it, why); } else if (it.Kind == 4 && levels) Cancel(it, null); }
        // 2.244.7: the app's answer ("OK", no number) is passed over by Reader
        public static bool Beat() { lock (gate) { if (w == null) return false; try { w.WriteLine("PING"); return true; } catch (Exception) { return false; } } }
        public static void CloseNow() { lock (gate) { try { if (c != null) c.Close(); } catch (Exception) { } } }   // 2.244.0: the reader then clears up
        public static string KindName(int kind, bool state) { return kind == 0 ? (state ? "laser OFF" : "laser ON") : kind == 1 ? (state ? "DBLE OFF" : "DBLE on") : kind == 2 ? (state ? "iris F7.0" : "iris open") : kind == 3 ? "DBLE+: taking the laser" : kind == 4 ? "DBLE+: a laser level" : kind == 6 ? "DBLE+: the white for the iris" : "DBLE+: the app's state"; }
    }

    // 2.259.0:
    // the laser colour corrections kept in clipguard.ini, put together for the programs on the projectors (TITAN app 29, Valerion 107: p 7
    // with thirty factors). Ten levels (X, x-times dimming), red / green / blue each. color: Color shift correction's 24 (1.5x to 12x) or
    // null; deep: Deep dimming color correction's 12 (8x, 12x, 16x, 20x) or 6 (8x, 12x) or null. 8x and 12x: color's when it exists (ClipGuard
    // Meter keeps the two keys the same there: the last run decides). A level nobody read is what the programs made of it before: 1.5x-6x on
    // the log blend between full laser (1) and 8x, 10x between 8x and 12x, 16x / 20x = 12x's. Used by the player and by ClipGuard Meter.
    // 2.260.0: twelve levels, thirty-six
    // factors (TITAN app 30, Valerion 108). color: Color shift correction's 30 (1.5x 2x 3x 4x 5x 6x 7x 8x 10x 12x; ParseColor also takes
    // 2.259.0's 24 without 5x and 7x, which are then on the log blend between their neighbours, as that version gave).
    static class ShiftFix
    {
        public static readonly double[] X = { 1.5, 2, 3, 4, 5, 6, 7, 8, 10, 12, 16, 20 };
        public static double[] Parse(string t, int n)
        {
            string[] q = (t ?? "").Split(',');
            if (q.Length != n) return null;
            double[] k = new double[n];
            for (int i = 0; i < n; i++)
                if (!double.TryParse(q[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out k[i]) || !(k[i] >= 0.5 && k[i] <= 2.0)) return null;   // 2.261.0: written so "not a number" is refused too
            return k;
        }
        static double Lb(double a, double b, double xa, double xb, double x) { return a + (b - a) * (Math.Log(x) - Math.Log(xa)) / (Math.Log(xb) - Math.Log(xa)); }
        public static double[] ParseColor(string t)
        {
            double[] k = Parse(t, 30);
            if (k != null) return k;
            double[] o = Parse(t, 24);   // 2.259.0: 1.5 2 3 4 6 8 10 12
            if (o == null) return null;
            k = new double[30];
            for (int c = 0; c < 3; c++)
            {
                for (int i = 0; i < 4; i++) k[i * 3 + c] = o[i * 3 + c];
                k[12 + c] = Lb(o[9 + c], o[12 + c], 4, 6, 5); k[15 + c] = o[12 + c]; k[18 + c] = Lb(o[12 + c], o[15 + c], 6, 8, 7);
                k[21 + c] = o[15 + c]; k[24 + c] = o[18 + c]; k[27 + c] = o[21 + c];
            }
            return k;
        }
        public static bool HasColor(string t) { int n = (t ?? "").Split(',').Length; return n == 30 || n == 24; }
        public static string Text(double[] k) { return string.Join(",", Array.ConvertAll(k, x => x.ToString("0.0000", CultureInfo.InvariantCulture))); }
        public static double[] Compose(double[] color, double[] deep)
        {
            if (color == null && deep == null) return null;
            double[] d = new double[36];
            for (int c = 0; c < 3; c++)
            {
                double k8 = color != null ? color[21 + c] : deep[c], k12 = color != null ? color[27 + c] : deep[3 + c];
                for (int i = 0; i < 7; i++) d[i * 3 + c] = color != null ? color[i * 3 + c] : Lb(1.0, k8, 1, 8, X[i]);
                d[21 + c] = k8;
                d[24 + c] = color != null ? color[24 + c] : Lb(k8, k12, 8, 12, 10);
                d[27 + c] = k12;
                d[30 + c] = deep != null && deep.Length == 12 ? deep[6 + c] : k12;
                d[33 + c] = deep != null && deep.Length == 12 ? deep[9 + c] : k12;
            }
            return d;
        }
    }
    static class TitanLaser
    {
        const string Svc = "xgimi.hardware.gmpf.IGmTvManager/default";
        static Process sh;
        static readonly System.Collections.Concurrent.BlockingCollection<string> lines = new System.Collections.Concurrent.BlockingCollection<string>();
        static string dev = "";
        // 2.168.6: the Valerion (VisionMaster Max): its video service's setItem {"audio_only":0/1} (0 = screen off,
        // 1 = on), the same SetBacklightOnOff its Audio Only menu uses; adb may call it (tested 5 Dec 2026: off and
        // on 3 of 3; call times off ~220 ms incl. the projector's own 200 ms wait, on ~550 ms)
        public static bool Valerion;
        const string Vs = "vendor.vt.hs_av_service.IHisSystemApiAidl/default";
        // 2.168.9: the Valerion's direct laser switch: setItem {"video_item_value":{"id":86,"value":0/1}} =
        // HisLaserCtrl::SetLaserScreenEnabler (5-8 ms in the projector, no 200 ms wait, no VRR / game mode
        // switching; tested 5 Dec). It skips the command while the laser is still switching ("ongoing"),
        // so Set() sends it once more 300 ms later (a repeat in the same state is skipped harmlessly).
        public static string OffCmd { get { return Valerion ? "service call " + Vs + " 2 s16 '{\"video_item_value\":{\"id\":86,\"value\":0}}'" : "service call " + Dm + " 168 i32 0 i32 1"; } }
        public static string OnCmd { get { return Valerion ? "service call " + Vs + " 2 s16 '{\"video_item_value\":{\"id\":86,\"value\":1}}'" : "service call " + Dm + " 168 i32 1 i32 1"; } }
        static int setSeq;
        public static string Name { get { return Valerion ? "Valerion" : "TITAN"; } }

        public static readonly string LogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "MediaPlayer", "laser.log");
        static readonly object logGate = new object(), execGate = new object();
        // 2.255.0: 1. the line is only handed over here and written by a thread of its own
        // (before: the caller, the laser loop mostly, checked the file's size, opened it, wrote and closed it for every line, and
        // waited for the disk). The lines keep their order and the time they were handed over. A normal close writes out what is
        // still waiting (up to 2 s); after a crash the last few may be missing. 2. at 1 MB the file becomes laser.old.log (the one
        // before is replaced) and a new one starts (before: the whole log was deleted).
        static readonly System.Collections.Concurrent.BlockingCollection<string> logQ = new System.Collections.Concurrent.BlockingCollection<string>();
        static Thread logThread;
        static int logWaiting;   // lines handed over and not in the file yet
        public static void Log(string line)
        {
            line = Regex.Replace(line, @"--es key \S+", "--es key (hidden)");   // 2.244.7: the laser app's key stays out of the log
            try
            {
                string full = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + line.Replace("\r", " ").Replace("\n", " | ") + "\r\n";
                if (logThread == null)
                    lock (logGate)
                        if (logThread == null)
                        {
                            Thread t = new Thread(LogWriter); t.IsBackground = true; t.Name = "laser log"; t.Start();
                            try { AppDomain.CurrentDomain.ProcessExit += delegate { LogFlush(2000); }; } catch (Exception) { }
                            logThread = t;
                        }
                Interlocked.Increment(ref logWaiting);
                logQ.Add(full);
            }
            catch (Exception) { }
        }
        static void LogWriter()
        {
            while (true)
            {
                int n = 0;
                try
                {
                    string l = logQ.Take();
                    n = 1;
                    StringBuilder b = new StringBuilder(l);
                    string m;
                    while (b.Length < 65536 && logQ.TryTake(out m)) { b.Append(m); n++; }
                    FileInfo fi = new FileInfo(LogPath);
                    if (fi.Exists && fi.Length > 1000000)
                    {
                        string old = Path.Combine(Path.GetDirectoryName(LogPath), "laser.old.log");
                        try { if (File.Exists(old)) File.Delete(old); File.Move(LogPath, old); } catch (Exception) { }
                    }
                    File.AppendAllText(LogPath, b.ToString());
                }
                catch (Exception) { }
                finally { if (n > 0) Interlocked.Add(ref logWaiting, -n); }
            }
        }
        // waits until every line handed over is in the file, ms at most
        public static void LogFlush(int ms)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms && Thread.VolatileRead(ref logWaiting) > 0) Thread.Sleep(5);
        }
        public static bool Ready { get { return Alive(); } }

        static string Run(string adb, string args, int ms)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(adb, args);
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    System.Threading.Tasks.Task<string> o = p.StandardOutput.ReadToEndAsync();
                    System.Threading.Tasks.Task<string> e = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(ms)) { try { p.Kill(); } catch (Exception) { } Log("adb " + args + "  -> no answer in " + ms + " ms"); return ""; }
                    string r = (o.Result + e.Result).Trim();
                    Log("adb " + args + "  -> " + r);
                    return r;
                }
            }
            catch (Exception ex) { Log("adb " + args + "  -> could not run: " + ex.Message); return ""; }
        }

        static bool Alive() { try { return sh != null && !sh.HasExited; } catch (Exception) { return false; } }
        // 2.232.0: the TITAN's address (for the laser app) and a separate adb run (installing the app)
        public static string Ip = "";
        static string adbPath = "";
        // 2.268.0: the TITAN's power key for the tablet app, on its own adb run (the laser's shell is left alone; works
        // whichever projector is chosen). Only when the device at the address is the XGIMI.
        public static string PowerKey(string adb, string ip)
        {
            if (!File.Exists(adb)) return "TITAN: adb.exe is missing";
            string d = ip + ":5555";
            string c = Run(adb, "connect " + d, 6000);
            if (c.IndexOf("connected", StringComparison.OrdinalIgnoreCase) < 0) return "TITAN: no answer at " + ip;
            string model = Run(adb, "-s " + d + " shell getprop ro.product.model", 5000);
            if (model.IndexOf("XGIMI", StringComparison.OrdinalIgnoreCase) < 0) return "TITAN: the device at " + ip + " is not the TITAN";
            Run(adb, "-s " + d + " shell input keyevent 26", 8000);
            GmOnSeen();   // 2.275.0: the film picture's values go into the Game picture again after the power key
            return "TITAN: power sent";
        }
        public static string AdbRun(string args, int ms) { return adbPath.Length == 0 || dev.Length == 0 ? "" : Run(adbPath, "-s " + dev + " " + args, ms); }

        // Connects (once) and opens the shell. Null when ready, else why not.
        public static string Open(string adb, string ip, bool valerion = false)
        {
            // public 2.0.0: adb is not shipped: fetched here the first time a projector is tried (the search at start, the meter)
            if (!File.Exists(adb)) { string dw = MediaPlayer.AdbDownload(delegate { }); if (dw != null) return dw; adb = MediaPlayer.AdbPath(); }
            if (!File.Exists(adb)) return "adb.exe is missing from the player's adb folder";
            string d = ip + ":5555";
            if (Ip != ip) { LaserApp.Retry(); LaserQueue.CloseNow(); Ip = ip; }   // 2.232.0: the laser app is at the projector's address   // 2.244.17: either one's
            adbPath = adb;
            if (Alive() && dev == d && Valerion == valerion) return null;
            Valerion = valerion;
            try { if (sh != null) { sh.Kill(); sh.Dispose(); } } catch (Exception) { }
            sh = null;
            string c = Run(adb, "connect " + d, 6000);
            if (c.IndexOf("connected", StringComparison.OrdinalIgnoreCase) < 0) return "no adb at " + d + " (ADB over network / USB debugging on? the address is " + (valerion ? "ValerionAdbIp" : "TitanAdbIp") + " in clipguard.ini)";
            string st = Run(adb, "-s " + d + " get-state", 4000);
            if (st.IndexOf("unauthorized", StringComparison.OrdinalIgnoreCase) >= 0) return "allow this PC on the projector (Allow debugging), then Enter again";
            ProcessStartInfo psi = new ProcessStartInfo(adb, "-s " + d + " shell");
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true; psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            sh = Process.Start(psi);
            sh.OutputDataReceived += (o, e) => { if (e.Data != null) lines.Add(e.Data); };
            sh.ErrorDataReceived += (o, e) => { if (e.Data != null) lines.Add(e.Data); };
            sh.BeginOutputReadLine(); sh.BeginErrorReadLine();
            dev = d;
            double ms;
            string ok = Exec("echo ready", 5000, out ms);
            if (ok == null || !ok.Contains("ready")) return "the adb shell did not answer";
            // 2.164.0: only the TITAN (its address can change): anything else is closed again
            string model = Exec("getprop ro.product.model; getprop ro.product.brand", 3000, out ms) ?? "";
            Log("model: " + model);
            bool okDev = valerion ? (model.IndexOf("VALERION", StringComparison.OrdinalIgnoreCase) >= 0 || model.IndexOf("VisionMaster", StringComparison.OrdinalIgnoreCase) >= 0)
                                  : model.IndexOf("XGIMI", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!okDev)
            {
                try { sh.Kill(); } catch (Exception) { }
                sh = null; dev = "";
                return "the device at " + d + " is not the " + Name + " (" + model + "); set " + (valerion ? "ValerionAdbIp" : "TitanAdbIp") + " in clipguard.ini";
            }
            // 2.250.5: the Valerion program copied to the TITAN on 24 Dec 06:41 by mistake: our own two files there are removed (nothing else)
            if (!valerion) { string rm = Exec("rm -f /data/local/tmp/clipguard-valerion.jar /data/local/tmp/clipguard-valerion.state 2>&1; echo done", 3000, out ms); if (rm != null && rm.Contains("done")) Log("TITAN: no Valerion program files left on it"); }
            IsTitan = !valerion && model.IndexOf("TITAN", StringComparison.OrdinalIgnoreCase) >= 0;   // public 1.18.0: dynamic contrast is only touched on a TITAN
            if (IsTitan) DynContrastOffNow("the TITAN connected");   // 2.250.5: so at every start of the player
            return null;
        }

        public static volatile bool IsTitan;
        public static void DynContrastOff(string when) { if (Ready && !Valerion && IsTitan) DynContrastOffNow(when); }
        static readonly object dcGate = new object();
        const string DcTv = "service call xgimi.hardware.gmpf.IGmTvManager/default ";
        static string DcText(int v) { return v == 1 ? "on" : v == 0 ? "off" : "not read"; }
        static void DynContrastOffNow(string when)
        {
            if (!Alive()) return;
            lock (dcGate)
            {
                double ms;
                int was = ParcelWord(Exec(DcTv + "114 i32 0", 3000, out ms));
                if (was != 0 && was != 1) { Log("dynamic contrast (" + when + "): couldn't be read on this projector, left alone"); return; }   // public 1.18.0
                string off = Exec(DcTv + "113 i32 0 i32 0", 3000, out ms);
                Thread.Sleep(200);
                int now = ParcelWord(Exec(DcTv + "114 i32 0", 3000, out ms));
                string extra = "";
                if (now == 1)
                {
                    string on = Exec(DcTv + "113 i32 0 i32 1", 3000, out ms);
                    Thread.Sleep(300);
                    string off2 = Exec(DcTv + "113 i32 0 i32 0", 3000, out ms);
                    Thread.Sleep(200);
                    now = ParcelWord(Exec(DcTv + "114 i32 0", 3000, out ms));
                    extra = "; still on, so on (answer " + ParcelWord(on) + ") and off (answer " + ParcelWord(off2) + ")";
                }
                Log("dynamic contrast (" + when + "): was " + DcText(was) + ", off sent (answer " + ParcelWord(off) + ")" + extra + ", now " + DcText(now) + (now == 1 ? "  <- STILL ON" : ""));
            }
        }
        // 2.250.13: every 5 s while the TITAN is connected (the player's loop, on a worker thread): read only; when it reads on, off again
        static int dcBusy;
        public static void DynContrastKeep()
        {
            if (!Ready || Valerion || !IsTitan || Interlocked.Exchange(ref dcBusy, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (!Alive()) return;
                    double ms;
                    if (ParcelWord(Exec(DcTv + "114 i32 0", 3000, out ms)) == 1) DynContrastOffNow("found on by the 5 s check");
                }
                catch (Exception) { }
                finally { Interlocked.Exchange(ref dcBusy, 0); }
            });
        }
        // 2.269.0:
        // the TITAN's Game mode is its only way to full 4:4:4 chroma, but it brings its own picture values and
        // 60 Hz. Tested 31 Dec on stock V1.3.38 (NOTES-TITAN-444-without-game-mode-2026-12-31.md): 1. the picture values written with
        // the ordinary setters while Game mode is on are stored in the Game picture (still there after Game mode off and on);
        // 2. the debug commands "setsoctiming 11" + "vrr 1" (what the projector itself does for Original frame rate: "Enter RealCinema
        // mode: set timing to REAL_CINEMA, enable VRR") bring 24p back in Game mode and are NOT stored.
        // Only on the firmware these call numbers were read from (both services' hash below); on any other nothing is sent.
        const string GmHash = "dda0c216eced6e8f14cbda50c8d2156a5de168f5";
        static readonly string[][] GmItems = {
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
        public static volatile string GmFilm = "";       // the film picture's values as last read with Game mode off ("Name=value;...")
        public static Action<string> GmFilmSave;         // the player keeps them in clipguard.ini
        // 2.270.0:
        // GmStock: the Game picture's own values, read just before the first copy changed anything. GmOn: the copy is the current state
        // (only then the timing commands are sent; after "put back" they are not). Both kept in clipguard.ini by the player.
        public static volatile string GmStock = ""; public static volatile bool GmOn; public static Action<string> GmStockSave; public static Action<bool> GmOnSave;
        static int gmFw, gmBusy, gmWas = -1;             // gmFw: 0 not asked, 1 the tested firmware, -1 another; gmWas: Game mode as last read (1 on, 0 off)
        static bool gmSent;                              // the two timing commands were sent for this Game mode + film rate
        static DateTime gmFilmNext = DateTime.MinValue;
        // 2.271.0: what the four rows of the Game mode section show
        static string GameNo { get { return Valerion ? "Needs Laser projector TITAN" : !Ready ? "TITAN not connected" : gmFw == -1 ? "Not for this TITAN firmware (tested: V1.3.38): nothing is sent" : null; } }
        const string GameFirst = "Turn Game mode on with the projector's remote first";
        public static string GameStateText { get { return GameNo ?? (gmWas == 1 ? "On" : gmWas == 0 ? "Off" : "Not read yet"); } }
        public static string GameCopyText { get { return GameNo ?? (gmWas != 1 ? GameFirst : GmFilm.Length == 0 ? "No picture settings read yet: Game mode off for a minute first" : GmOn ? "In use   (Enter: copy again)" : "Enter: copy"); } }
        public static string GameBackText { get { return GameNo ?? (GmStock.Length == 0 ? "Nothing to put back (no copy made)" : gmWas != 1 ? GameFirst : GmOn ? "Enter: put back" : "Stock   (Enter: write it again)"); } }
        public static string GameFpsText { get { return GameNo ?? (!GmOn ? "Not sending (your picture settings aren't in use)" : gmWas != 1 ? "Waiting for Game mode" : gmSent ? "Sent" : "Waiting for a film signal (24 or 48 Hz)"); } }
        // the answer's text column ('g.e.t. .f.r.e.q.' ...) without the dots
        static string ParcelText(string r)
        {
            if (r == null) return "";
            StringBuilder b = new StringBuilder();
            foreach (Match m in Regex.Matches(r, "'([^']*)'")) b.Append(m.Groups[1].Value);
            return b.ToString().Replace(".", "");
        }
        static bool GmFwOk()
        {
            if (gmFw == 0)
            {
                double ms;
                string a = ParcelText(Exec("service call " + Svc + " 16777214", 4000, out ms)), b = ParcelText(Exec("service call " + Dm + " 16777214", 4000, out ms));
                if (a.Length < 40 || b.Length < 40) return false;
                gmFw = a.Contains(GmHash) && b.Contains(GmHash) ? 1 : -1;
                Log("Game mode: the projector's services " + (gmFw == 1 ? "are the tested ones (V1.3.38)" : "are NOT the tested ones: nothing is sent  [" + a + " / " + b + "]"));
            }
            return gmFw == 1;
        }
        // 1 on, 0 off, -1 not read: IDisplayManager 148, its 5th word (0 with Game mode on, 1 off: read both ways 29 and 31 Dec)
        static int GmGame()
        {
            double ms; string r = Exec("service call " + Dm + " 148", 3000, out ms);
            if (r == null) return -1;
            MatchCollection w = Regex.Matches(Regex.Replace(r, "'[^']*'", ""), @"(?<![0-9a-fx])([0-9a-f]{8})(?![0-9a-f:])");
            if (w.Count < 5 || w[0].Value != "00000000") return -1;
            return w[4].Value == "00000000" ? 1 : w[4].Value == "00000001" ? 0 : -1;
        }
        // every value in one shell line; null when an answer is missing
        static int[] GmRead()
        {
            StringBuilder c = new StringBuilder();
            foreach (string[] it in GmItems) c.Append(c.Length > 0 ? "; " : "").Append("service call ").Append(it[1] == "g" ? Svc : Dm).Append(' ').Append(it[2]);
            double ms; string r = Exec(c.ToString(), 20000, out ms);
            if (r == null) return null;
            string[] p = r.Split(new[] { "Result:" }, StringSplitOptions.None);
            if (p.Length != GmItems.Length + 1) { Log("Game mode: read gave " + (p.Length - 1) + " answers, not " + GmItems.Length); return null; }
            int[] v = new int[GmItems.Length];
            for (int i = 0; i < v.Length; i++) v[i] = ParcelWord(p[i + 1]);
            return v;
        }
        static string GmPack(int[] v) { StringBuilder b = new StringBuilder(); for (int i = 0; i < v.Length; i++) b.Append(GmItems[i][0]).Append('=').Append(v[i].ToString(CultureInfo.InvariantCulture)).Append(';'); return b.ToString(); }
        static int GmWant(string film, string name) { Match m = Regex.Match(film, "(?:^|;)" + Regex.Escape(name) + @"=(-?\d+);"); return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1; }
        // the signal coming in is a film rate (23.976 / 24 / 47.952 / 48): the projector's own answer in mHz
        static bool GmFilmRate(out int f)
        {
            double ms; Match m = Regex.Match(ParcelText(Exec("service call " + Dm + " 39 s16 getInputSourceFreq s16 0 s16 0 s16 0", 4000, out ms)), @"freq:(\d+)");
            f = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            return (f >= 23900 && f <= 24100) || (f >= 47800 && f <= 48100);
        }
        static void GmTiming(string why, int f)
        {
            double ms;
            string a = ParcelText(Exec("service call " + Dm + " 39 s16 setsoctiming s16 11 s16 0 s16 0", 6000, out ms));
            Thread.Sleep(2000);
            string b = Exec("service call " + Dm + " 39 s16 vrr s16 1 s16 0 s16 0", 10000, out ms);
            Log("Game mode: Original frame rate sent (" + why + ", signal " + (f / 1000.0).ToString("0.000", CultureInfo.InvariantCulture) + " Hz): setsoctiming 11 -> " + (a.Length > 0 ? a : "(none)") + ", vrr 1 -> " + (b == null ? "no answer" : "answered"));
        }
        // every 5 s while the TITAN is connected (the player's loop, on a worker thread). Game mode off: the film picture's values are
        // read (at most once a minute) and kept. Game mode on with a film rate coming in: the two timing commands, once; again after
        // Game mode was off or the signal left the film rates.
        public static void GameKeep()
        {
            if (!Ready || Valerion || Interlocked.Exchange(ref gmBusy, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (!Alive() || !GmFwOk()) return;
                    int g = GmGame();
                    if (g < 0) return;
                    if (g != gmWas) { Log("Game mode: " + (g == 1 ? "on" : "off")); gmWas = g; if (g == 0) gmFilmNext = DateTime.Now.AddSeconds(10); else GmOnSeen(); }   // the projector settles first; 2.275.0: on = send again
                    if (g == 0)
                    {
                        gmSent = false;
                        if (DateTime.Now < gmFilmNext) return;
                        gmFilmNext = DateTime.Now.AddSeconds(60);
                        int[] v = GmRead();
                        if (v == null || GmGame() != 0) return;   // Game mode came on meanwhile: not the film picture's values
                        string s = GmPack(v);
                        if (s != GmFilm) { GmFilm = s; Log("Game mode: film picture values kept: " + s); Action<string> save = GmFilmSave; if (save != null) save(s); }
                    }
                    else
                    {
                        long nowT = DateTime.Now.Ticks;   // 2.275.0: the two sends after Game mode came on
                        if (nowT >= Interlocked.Read(ref gmAt1)) { Interlocked.Exchange(ref gmAt1, long.MaxValue); gmAgain = true; }
                        if (nowT >= Interlocked.Read(ref gmAt2)) { Interlocked.Exchange(ref gmAt2, long.MaxValue); gmAgain = true; }
                        if (GmOn && gmAgain && GmFilm.Length > 0) { gmAgain = false; GmAgain(); }   // 2.274.0
                        int f; bool film = GmFilmRate(out f);
                        if (film && !gmSent && GmOn) { GmTiming("Game mode on", f); gmSent = true; }   // 2.270.0: only while the copy is the current state
                        else if (!film && f > 0) gmSent = false;
                    }
                }
                catch (Exception ex) { Log("Game mode: " + ex.Message); }
                finally { Interlocked.Exchange(ref gmBusy, 0); }
            });
        }
        // 2.274.0: the film picture's values are written into the Game picture again at program
        // start and at every film start, while Game mode is on and the copy is in use. Only the picture values (IGmTvManager), each
        // written whether or not it reads the same; GmStock and GmOn are not touched. Runs inside GameKeep (gmBusy held).
        static volatile bool gmAgain = true;             // true at program start; GameFilmStart sets it
        public static void GameFilmStart() { gmAgain = true; }
        // 2.275.0: the projector puts the stock Game picture back about 3 s after a power-on (its log, 31 Dec: ClipGuard saw "Game mode:
        // on" at 17:27:30, the projector's reset came at 17:27:33). So each time GameKeep sees Game mode come on, and each time the
        // player itself sends the power key, the film picture's values are written again twice: about 10 s and about 30 s later
        // (GameKeep runs every 5 s). The 10 and 30 are our own numbers, not measured limits. Same rule as 2.274.0: only while
        // the copy is in use (GmOn) and Game mode is on.
        static long gmAt1 = long.MaxValue, gmAt2 = long.MaxValue;
        static void GmOnSeen()
        {
            Interlocked.Exchange(ref gmAt1, DateTime.Now.AddSeconds(10).Ticks);
            Interlocked.Exchange(ref gmAt2, DateTime.Now.AddSeconds(30).Ticks);
        }
        static void GmAgain()
        {
            string film = GmFilm; int n = 0, ok = 0; double ms;
            for (int i = 0; i < GmItems.Length; i++)
            {
                if (GmItems[i][1] != "g") continue;
                int want = GmWant(film, GmItems[i][0]);
                if (want < 0) continue;
                string r = Exec("service call " + Svc + " " + GmItems[i][3] + want.ToString(CultureInfo.InvariantCulture), 10000, out ms);
                n++; if (r != null) ok++;
                Thread.Sleep(300);
            }
            Log("Game mode: film picture values written again: " + ok + " of " + n + " answered");
        }
        // The Settings row: Game mode on (the projector's menu), then every value that differs from the film picture's is written and
        // all are read back. What it says goes on the row.
        public static string GameCopy()
        {
            if (Valerion) return "Needs Laser projector TITAN";
            if (!Ready) return "The TITAN isn't connected";
            Stopwatch wait = Stopwatch.StartNew();
            while (Interlocked.Exchange(ref gmBusy, 1) == 1) { if (wait.ElapsedMilliseconds > 30000) return "The TITAN is busy, try again"; Thread.Sleep(100); }
            try
            {
                if (!GmFwOk()) return gmFw == -1 ? "Not done: this TITAN's firmware isn't the tested one (V1.3.38)" : "No answer from the TITAN";
                int g = GmGame();
                if (g < 0) return "No answer from the TITAN";
                gmWas = g;
                if (g != 1) return "Turn Game mode on in the projector's menu first";
                string film = GmFilm;
                if (film.Length == 0) return "No film picture kept yet: Game mode off for a minute, then on again";
                int[] cur = GmRead();
                if (cur == null) return "No answer from the TITAN";
                if (GmStock.Length == 0) { string st = GmPack(cur); GmStock = st; Log("Game mode copy: the Game picture's own values kept first: " + st); Action<string> ss = GmStockSave; if (ss != null) ss(st); }   // 2.270.0
                int changed = 0, known = 0; double ms;
                for (int i = 0; i < GmItems.Length; i++)
                {
                    int want = GmWant(film, GmItems[i][0]);
                    if (want < 0 || cur[i] < 0) continue;
                    known++;
                    // 2.274.0: the picture values are written even when they read the same. After a power-on the projector puts the stock
                    // Game picture on screen (its own setGamePictureMode, 8 s after wake-up: its log, 31 Dec) while these reads still answer
                    // the copied values; a write of the same value is applied (its log, 31 Dec). Colour temperature and colour space
                    // (IDisplayManager) were not reset by that and are written only when they differ, as before.
                    if (want == cur[i] && GmItems[i][1] != "g") continue;
                    string r = Exec("service call " + (GmItems[i][1] == "g" ? Svc : Dm) + " " + GmItems[i][3] + want.ToString(CultureInfo.InvariantCulture), 10000, out ms);
                    Log("Game mode copy: " + GmItems[i][0] + " " + cur[i] + " -> " + want + "  -> " + (r ?? "(no answer)"));
                    changed++;
                    Thread.Sleep(GmItems[i][1] == "d" ? 2500 : 300);
                }
                if (changed > 0) Thread.Sleep(500);
                int[] now = GmRead();
                if (now == null) return "Sent, but the read-back got no answer";
                List<string> bad = new List<string>();
                for (int i = 0; i < GmItems.Length; i++)
                {
                    int want = GmWant(film, GmItems[i][0]);
                    if (want >= 0 && now[i] >= 0 && now[i] != want) bad.Add(GmItems[i][0] + " reads " + now[i] + ", wanted " + want);
                }
                { GmOn = true; Action<bool> so = GmOnSave; if (so != null) so(true); }   // 2.270.0
                int f; bool rate = GmFilmRate(out f);
                if (rate) { GmTiming("copy", f); gmSent = true; }
                string msg = bad.Count > 0 ? "Not all copied: " + string.Join("; ", bad.ToArray()) : "Copied: " + known + " settings match (" + changed + " changed)" + (rate ? ", Original frame rate sent" : "");
                Log("Game mode copy: " + msg + "  now: " + GmPack(now));
                return msg;
            }
            catch (Exception ex) { return "Game mode copy: " + ex.Message; }
            finally { Interlocked.Exchange(ref gmBusy, 0); }
        }
        // 2.270.0: Left on the row: the Game picture's own values (GmStock) go back, all are read back, and the timing commands are no
        // longer sent. The timing already sent stays until Game mode is next switched off and on: the projector then sets its own
        // again (its log, 31 Dec: "Apply RealCinema mode to 0" each time Game mode comes on). No command that undoes it at once is tested.
        public static string GameRestore()
        {
            if (Valerion) return "Needs Laser projector TITAN";
            if (!Ready) return "The TITAN isn't connected";
            Stopwatch wait = Stopwatch.StartNew();
            while (Interlocked.Exchange(ref gmBusy, 1) == 1) { if (wait.ElapsedMilliseconds > 30000) return "The TITAN is busy, try again"; Thread.Sleep(100); }
            try
            {
                if (!GmFwOk()) return gmFw == -1 ? "Not done: this TITAN's firmware isn't the tested one (V1.3.38)" : "No answer from the TITAN";
                int g = GmGame();
                if (g < 0) return "No answer from the TITAN";
                gmWas = g;
                if (g != 1) return "Turn Game mode on in the projector's menu first";
                string stock = GmStock;
                if (stock.Length == 0) return "Nothing to put back: no copy was made from this PC";
                int[] cur = GmRead();
                if (cur == null) return "No answer from the TITAN";
                int changed = 0; double ms;
                for (int i = 0; i < GmItems.Length; i++)
                {
                    int want = GmWant(stock, GmItems[i][0]);
                    if (want < 0 || cur[i] < 0 || want == cur[i]) continue;
                    string r = Exec("service call " + (GmItems[i][1] == "g" ? Svc : Dm) + " " + GmItems[i][3] + want.ToString(CultureInfo.InvariantCulture), 10000, out ms);
                    Log("Game mode put back: " + GmItems[i][0] + " " + cur[i] + " -> " + want + "  -> " + (r ?? "(no answer)"));
                    changed++;
                    Thread.Sleep(GmItems[i][1] == "d" ? 2500 : 300);
                }
                if (changed > 0) Thread.Sleep(500);
                int[] now = GmRead();
                if (now == null) return "Sent, but the read-back got no answer";
                List<string> bad = new List<string>();
                for (int i = 0; i < GmItems.Length; i++)
                {
                    int want = GmWant(stock, GmItems[i][0]);
                    if (want >= 0 && now[i] >= 0 && now[i] != want) bad.Add(GmItems[i][0] + " reads " + now[i] + ", wanted " + want);
                }
                { GmOn = false; Action<bool> so = GmOnSave; if (so != null) so(false); }
                string msg = bad.Count > 0 ? "Not all put back: " + string.Join("; ", bad.ToArray()) : "Stock Game picture back (" + changed + " changed). Game mode off and on once for its own frame rate";
                Log("Game mode put back: " + msg + "  now: " + GmPack(now));
                return msg;
            }
            catch (Exception ex) { return "Game mode put back: " + ex.Message; }
            finally { Interlocked.Exchange(ref gmBusy, 0); }
        }
        // "Result: Parcel(00000000 0000000x ...)": the answer's value when the call went through (no exception), else -1
        static int ParcelWord(string r)
        {
            if (r == null) return -1;
            Match m = Regex.Match(r, @"Parcel\(\s*([0-9a-fA-F]{8})\s+([0-9a-fA-F]{8})");
            return m.Success && m.Groups[1].Value == "00000000" ? Convert.ToInt32(m.Groups[2].Value, 16) : -1;
        }

        // One shell command; its output, or null after ms. ms out = the round trip.
        public static string Exec(string cmd, int timeout, out double ms)
        {
            lock (execGate) return ExecLocked(cmd, timeout, out ms);
        }
        static long execNo;   // 2.261.0: the commands sent, for each one's end mark (under execGate)
        static string ExecLocked(string cmd, int timeout, out double ms)
        {
            ms = 0;
            if (!Alive()) return null;
            string item; while (lines.TryTake(out item)) { }
            Stopwatch sw = Stopwatch.StartNew();
            // 2.261.0: each command has its own numbered end mark. With one mark for all, the answer of a
            // command that timed out, arriving late, was taken as the next command's. An older command's lines and mark are now thrown away.
            string mark = "__CG_END_" + (++execNo).ToString(CultureInfo.InvariantCulture) + "__";
            sh.StandardInput.WriteLine(cmd + "; echo " + mark);
            sh.StandardInput.Flush();
            StringBuilder b = new StringBuilder();
            while (sw.ElapsedMilliseconds < timeout)
            {
                if (!lines.TryTake(out item, 100)) continue;
                if (item.Contains(mark)) { ms = sw.Elapsed.TotalMilliseconds; return b.ToString().Trim(); }
                if (item.Contains("__CG_END_")) { b.Length = 0; continue; }   // an older command's end: what came before it was that command's
                b.Append(item).Append(' ');
            }
            Log(cmd + "  -> no answer in " + timeout + " ms");
            return null;
        }

        static string Call(string what, string args, out double ms)
        {
            string r = Exec("service call " + Svc + " " + args, 4000, out ms);
            Log(what + " (service call " + args + ")  -> " + (r ?? "(none)") + string.Format(CultureInfo.InvariantCulture, "  {0:0} ms", ms));
            return r;
        }

        public static double AvgOnMs = 650, AvgOffMs = 450;   // 2.166.0: the measured call times (start values from 5 Dec's tests)
        // 2.238.0: the banner's line: how the last switch went (1 the laser app, 2 ADB: the app didn't answer, 3 ADB: no app)
        // and its time (a switch sent ahead: LaserQueue.NetMs)
        public static volatile int LastPath;
        public static double LastMs;
        public static volatile bool LastQueued;
        static void NotePath(bool app, double ms) { LastPath = app ? 1 : (LaserApp.On ? 2 : 3); LastMs = ms; LastQueued = false; }
        public static volatile bool LightUsed;   // 2.244.7: the light was switched since the player started: "on" is sent when it closes
        public static bool Set(bool off, int frame, int peak)
        {
            LightUsed = true;
            double ms = 0;
            string r = null;
            bool app = false;
            if (!Valerion) { int[] rep; r = LaserApp.Call('d', 168, new[] { off ? 0 : 1, 1 }, out ms, out rep); app = r != null; }   // 2.232.0: the laser app, else ADB
            if (!app) r = Exec(off ? OffCmd : OnCmd, 3000, out ms);   // 2.168.6: TITAN or Valerion
            if (r != null && ms > 50 && ms < 2000) { if (off) AvgOffMs = AvgOffMs * 0.7 + ms * 0.3; else AvgOnMs = AvgOnMs * 0.7 + ms * 0.3; }   // 2.166.0: Auto timing
            Log(string.Format(CultureInfo.InvariantCulture, "{0} for frame {1} (peak {2})  -> {3}  {4:0} ms{5}", off ? "OFF" : "ON ", frame, peak, r ?? "(no answer)", ms, app ? " via app" : ""));
            if (!Valerion) NotePath(app, ms);
            if (Valerion && r != null)
            {
                // 2.168.9: once more 300 ms later, unless another switch came first
                int seq = Interlocked.Increment(ref setSeq);
                string cmd = off ? OffCmd : OnCmd;
                Thread t = new Thread(() =>
                {
                    Thread.Sleep(300);
                    if (seq != Volatile.Read(ref setSeq) || !Alive()) return;
                    double ms2; string r2 = Exec(cmd, 3000, out ms2);
                    Log(string.Format(CultureInfo.InvariantCulture, "{0} again (in case it was skipped while switching)  -> {1}  {2:0} ms", off ? "OFF" : "ON ", r2 ?? "(no answer)", ms2));
                });
                t.IsBackground = true; t.Start();
            }
            return r != null;
        }

        // 2.169.0: DBLE off at cuts: the TITAN's DBLE on / off, IDisplayManager 172 (i32 0 = off, i32 1 = on); the
        // level (173) is left alone. Tested by hand 6 Dec 2026 (timed batch test): 174 read back 0 / 1 after each
        // write, the level stayed 3 (High), the picture stayed up.
        public static bool Dble(bool off, int frame)
        {
            if (Valerion) return false;
            double ms;
            int[] rep;
            string r = LaserApp.Call('d', 172, new[] { off ? 0 : 1 }, out ms, out rep);   // 2.232.0: the laser app, else ADB
            bool app = r != null;
            if (!app) r = Exec("service call " + Dm + " 172 i32 " + (off ? "0" : "1"), 2000, out ms);
            Log(string.Format(CultureInfo.InvariantCulture, "DBLE {0} for frame {1}  -> {2}  {3:0} ms{4}", off ? "OFF" : "on ", frame, r ?? "(no answer)", ms, app ? " via app" : ""));
            NotePath(app, ms);
            return r != null;
        }

        // 2.201.0: the Valerion's EBL (its video service's high_dynamic: 0 Off, 1 Low, 4 Medium, 2 High; 3 has no
        // values on the VisionMaster Max). Tested 10 Dec 2026: every level switches over adb and reaches the laser in
        // about 0.1 s, the menu follows.
        public static bool Ebl(int level, int frame)
        {
            if (!Valerion) return false;
            double ms;
            string r = Exec("service call " + Vs + " 2 s16 '{\"high_dynamic\":" + level.ToString(CultureInfo.InvariantCulture) + "}'", 2000, out ms);
            Log(string.Format(CultureInfo.InvariantCulture, "EBL {0} for frame {1}  -> {2}  {3:0} ms", level == 0 ? "OFF" : "on (" + level + ")", frame, r ?? "(no answer)", ms));
            return r != null;
        }
        // 2.244.20: the Valerion's laser temperature from its log (it writes it about once a second), whole C; -1 = not read
        public static int LaserTempRead()
        {
            if (!Valerion) return -1;
            double ms;
            string r = Exec("logcat -d -t 3000 | grep 'getLaserTemperature.*index=2,' | tail -n 1", 3000, out ms);
            Match m = r == null ? Match.Empty : Regex.Match(r, @"index=2,value=(\d+)");
            int v; return m.Success && int.TryParse(m.Groups[1].Value, out v) && v > 5 && v < 90 ? v : -1;
        }
        // 2.244.19: DBLE on (1) / off (0), IDisplayManager 174 (tested by hand 6 Dec 2026: read back right after each write); -1 = not read
        public static int DbleRead()
        {
            if (Valerion) return -1;
            double ms;
            string r = Exec("service call " + Dm + " 174", 2000, out ms);
            Match m = r == null ? Match.Empty : Regex.Match(r, @"Parcel\(\s*00000000\s+0000000([01])\b");
            Log("DBLE read  -> " + (m.Success ? m.Groups[1].Value : "not known") + "  (" + (r ?? "no answer") + ")  " + ms.ToString("0", CultureInfo.InvariantCulture) + " ms");
            return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
        }
        public static int EblRead()
        {
            if (!Valerion) return -1;
            double ms;
            string r = Exec("service call " + Vs + " 1 s16 '{\"get_value\":\"high_dynamic\"}'", 2000, out ms);
            if (r == null) return -1;
            StringBuilder t = new StringBuilder();
            foreach (Match m in Regex.Matches(r, "'([^']*)'")) t.Append(m.Groups[1].Value);
            Match v = Regex.Match(t.ToString().Replace(".", ""), "high_dynamic\":(\\d+)");
            int n; return v.Success && int.TryParse(v.Groups[1].Value, out n) ? n : -1;
        }
        // 2.201.0: Custom EBL: ClipPixel (0xBD, 2 bytes low first), Aperture (0xB8, 4 bytes), Speed (0xC0, speed and 0)
        // straight to the laser board, through the video service's item data 30 (SetLaserCmd; tested 10 Dec 2026:
        // accepted, opcode ret 0). Item data 31 (the read) crashes the video service: never used.
        public static bool EblValues(int[] v, bool log)
        {
            if (!Valerion || v == null || v.Length < 6) return false;
            string[] cmds = {
                "189,2," + (v[0] & 0xFF) + "," + ((v[0] >> 8) & 0xFF),
                "184,4," + v[1] + "," + v[2] + "," + v[3] + "," + v[4],
                "192,2," + v[5] + ",0" };
            bool ok = true;
            foreach (string c in cmds)
            {
                double ms;
                string r = Exec("service call " + Vs + " 2 s16 '{\"video_item_data\":{\"id\":30,\"value\":[" + c + "]}}'", 2000, out ms);
                if (r == null) ok = false;
                if (log || r == null) Log(string.Format(CultureInfo.InvariantCulture, "Custom EBL [{0}]  -> {1}  {2:0} ms", c, r ?? "(no answer)", ms));
            }
            return ok;
        }

        // 2.177.0: iris in dark scenes: the TITAN's iris, IGmTvManager 199 SetIrisLevel (F-number x10: 20, 30, 35, 40,
        // 50, 55, 70) and 200 GetIrisLevel. Tested 6 Dec 2026: 199 with 70 gives the same light as the menu's F7.0
        // (0.03 lux black both ways, grey and white 37% of normal) and the menu then shows its F7.0 laser lock.
        public static bool IrisOk(int v) { return v == 20 || v == 30 || v == 35 || v == 40 || v == 50 || v == 55 || v == 70; }
        public static bool Iris(int v, int frame)
        {
            if (Valerion || !IrisOk(v)) return false;
            double ms;
            int[] rep;
            string r = LaserApp.Call('g', 199, new[] { v }, out ms, out rep);   // 2.232.0: the laser app, else ADB
            bool app = r != null;
            if (!app) r = Exec("service call " + Svc + " 199 i32 " + v.ToString(CultureInfo.InvariantCulture), 3000, out ms);
            Log(string.Format(CultureInfo.InvariantCulture, "iris {0} for frame {1}  -> {2}  {3:0} ms{4}", v == 70 ? "F7.0 (closed)" : "F" + (v / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + " (open)", frame, r ?? "(no answer)", ms, app ? " via app" : ""));
            NotePath(app, ms);
            return r != null;
        }
        public static int IrisRead()
        {
            if (Valerion) return -1;
            double ms;
            {   // 2.232.0: the laser app, else ADB (the reply: the exception code, then the level)
                int[] rep;
                string ra = LaserApp.Call('g', 200, new int[0], out ms, out rep);
                if (ra != null && rep != null && rep.Length >= 2 && rep[0] == 0) { Log(string.Format(CultureInfo.InvariantCulture, "iris read  -> {0}  ({1})  {2:0} ms via app", rep[1], ra, ms)); return rep[1]; }
            }
            string r = Exec("service call " + Svc + " 200", 3000, out ms);
            if (r == null) return -1;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(r, @"Parcel\(\s*([0-9a-f]{8})\s+([0-9a-f]{8})");
            int v = -1;
            if (m.Success) { try { v = Convert.ToInt32(m.Groups[2].Value, 16); } catch (Exception) { v = -1; } }
            Log(string.Format(CultureInfo.InvariantCulture, "iris read  -> {0}  ({1})  {2:0} ms", v, r, ms));
            return v;
        }

        public static string Off(out double ms) { return Call("laser off: setVideoMute(1, 0)", "46 i32 1 i32 0", out ms); }
        public static string On(out double ms) { return Call("laser on: setVideoUnmute(1)", "47 i32 1", out ms); }

        const string Dm = "xgimi.hardware.gmpf.IDisplayManager/default";
        // 2.165.5: two untried calls from the TITAN's stock call list: ProjectorFocusManager 74
        // setLightSourceOnOff(bool) and DisplayManager 33 setScreenMute(byte) (1 = mute is a guess)
        const string Pf = "xgimi.hardware.gmpf.IProjectorFocusManager/default";
        // 2.168.1: can "on" go out while "off" is still running? The off call runs in the background of the
        // projector's shell and on is sent 100, 250 and 400 ms later, each time stamped by the projector's
        // own clock (/proc/uptime, 10 ms). If on's answer comes about its usual time after it was sent, the
        // two ran side by side; if it only comes after off's answer, the projector queued it. Watch the light:
        // side by side = off, then back on quickly; queued = off for about a second.
        static string Overlap(Action<string> state)
        {
            string offC = "service call " + Dm + " 168 i32 0 i32 1 >/dev/null", onC = "service call " + Dm + " 168 i32 1 i32 1 >/dev/null";
            StringBuilder res = new StringBuilder();
            foreach (int gap in new[] { 100, 250, 400 })
            {
                state("6: overlap, on " + gap + " ms after off...");
                double ms;
                string cmd = "T0=$(cut -d' ' -f1 /proc/uptime); (" + offC + "; echo OFFDONE $(cut -d' ' -f1 /proc/uptime)) & sleep " + (gap / 1000.0).ToString("0.000", CultureInfo.InvariantCulture) +
                    "; echo ONSEND $(cut -d' ' -f1 /proc/uptime); " + onC + "; echo ONDONE $(cut -d' ' -f1 /proc/uptime); wait; echo START $T0";
                string r = Exec(cmd, 6000, out ms) ?? "(none)";
                Log("overlap, on " + gap + " ms after off: " + r + string.Format(CultureInfo.InvariantCulture, "  ({0:0} ms in all)", ms));
                Func<string, double> at = tag => { int i = r.IndexOf(tag + " "); double v; return i >= 0 && double.TryParse(r.Substring(i + tag.Length + 1).Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : -1; };
                double t0 = at("START"), offDone = at("OFFDONE"), onSend = at("ONSEND"), onDone = at("ONDONE");
                if (t0 > 0 && offDone > 0 && onSend > 0 && onDone > 0)
                {
                    string line = string.Format(CultureInfo.InvariantCulture, "gap {0} ms: off answered at {1:0} ms, on sent at {2:0}, on answered at {3:0} ({4})", gap, (offDone - t0) * 1000, (onSend - t0) * 1000, (onDone - t0) * 1000,
                        onDone >= offDone + 0.3 && onSend < offDone ? "on waited for off: queued" : "on did not wait for off: side by side");
                    Log("overlap: " + line);
                    res.Append(line).Append("; ");
                }
                Thread.Sleep(2500);
                Exec(onC, 4000, out ms);   // make sure it ends on
                Thread.Sleep(1500);
            }
            return res.Length > 0 ? res.ToString().TrimEnd(' ', ';') : "6: overlap: no times came back (see laser.log)";
        }

        public static readonly string[] MethodNames = { "1: video mute (46 / 47)", "2: screen off with action (168)", "3: screen off (27)", "4: light source off (74)", "5: screen mute (33)", "6: overlap (on sent before off answers)" };
        static readonly string[,] MethodCmds = {
            { "service call " + Svc + " 46 i32 1 i32 0", "service call " + Svc + " 47 i32 1" },
            { "service call " + Dm + " 168 i32 0 i32 1", "service call " + Dm + " 168 i32 1 i32 1" },
            { "service call " + Dm + " 27 i32 0", "service call " + Dm + " 27 i32 1" },
            { "service call " + Pf + " 74 i32 0", "service call " + Pf + " 74 i32 1" },
            { "service call " + Dm + " 33 i32 1", "service call " + Dm + " 33 i32 0" },
            { "", "" } };
        static void ScreenStatus(string what)
        {
            double ms; string r = Exec("service call " + Dm + " 28", 3000, out ms);
            Log(what + ": getScreenOnOff (DisplayManager 28)  -> " + (r ?? "(none)"));
        }

        // 2.168.7: finds the chosen projector on this PC's network (from public 1.10.0): every address with port 5555
        // open, then adb and the model (XGIMI / VALERION)
        // Is it a VisionMaster Max? EBL+'s numbers were measured on one, so it only runs on a projector with the same laser table (the currents in its
        // DLP_SSI.ini, only read). 1 yes, 2 no, 0 not read
        const string MaxPrint = "a1f1e9d5905624451f6531ed2a63afbfba9c3b4c";
        public static int MaxTable()
        {
            if (!Valerion) return 2;
            double ms;
            string r = Exec("cat /vendor/tvconfig/laser_config/DLP_SSI.ini", 5000, out ms);
            if (r == null || r.Length == 0) return 0;
            int a = r.IndexOf("[Overlap]"), b = r.IndexOf("[Drop_SSI]");
            string print = "no table";
            if (a >= 0 && b > a)
            {
                StringBuilder s = new StringBuilder();
                foreach (Match m in Regex.Matches(r.Substring(a, b - a), "0x([0-9a-fA-F]{2})")) s.Append(m.Groups[1].Value.ToLowerInvariant());
                using (System.Security.Cryptography.SHA1 h = System.Security.Cryptography.SHA1.Create()) print = BitConverter.ToString(h.ComputeHash(Encoding.ASCII.GetBytes(s.ToString()))).Replace("-", "").ToLowerInvariant();
            }
            Log("EBL+: the projector's laser table: " + (print == MaxPrint ? "the VisionMaster Max's" : "not the one EBL+ was measured with (" + print + "): EBL+ stays off"));
            return print == MaxPrint ? 1 : 2;
        }
        public static string LastFindWhy = "";
        public static string WrongPj = "";
        public static string Find(string adb, bool valerion)
        {
            LastFindWhy = "";
            WrongPj = "";
            List<string> open = new List<string>();
            object gate = new object();
            List<Thread> threads = new List<Thread>();
            foreach (System.Net.NetworkInformation.NetworkInterface ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                foreach (System.Net.NetworkInformation.UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                    byte[] b = ua.Address.GetAddressBytes();
                    if (b[0] == 169 && b[1] == 254) continue;
                    Log("search: " + b[0] + "." + b[1] + "." + b[2] + ".1-254 port 5555");
                    for (int h = 1; h < 255; h++)
                    {
                        string ip = b[0] + "." + b[1] + "." + b[2] + "." + h;
                        if (h == b[3]) continue;
                        Thread t = new Thread(() =>
                        {
                            try
                            {
                                using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient())
                                {
                                    IAsyncResult ar = c.BeginConnect(ip, 5555, null, null);
                                    if (ar.AsyncWaitHandle.WaitOne(300) && c.Connected) { lock (gate) open.Add(ip); }
                                }
                            }
                            catch (Exception) { }
                        });
                        t.IsBackground = true; t.Start(); threads.Add(t);
                    }
                }
            }
            foreach (Thread t in threads) t.Join(2000);
            Log("search: port 5555 open at " + (open.Count == 0 ? "none" : string.Join(", ", open.ToArray())));
            foreach (string ip in open)
            {
                string why = Open(adb, ip, valerion);
                if (why == null) { Log("search: found " + Name + " at " + ip); return ip; }
                Log("search: " + ip + ": " + why);
                if (why.IndexOf("allow", StringComparison.OrdinalIgnoreCase) >= 0) LastFindWhy = why;
                // 1.17.0: the other projector answered: the Laser projector setting is likely the wrong one
                if (WrongPj.Length == 0 && why.IndexOf(" is not ", StringComparison.Ordinal) >= 0)
                {
                    if (valerion && why.IndexOf("XGIMI", StringComparison.OrdinalIgnoreCase) >= 0) WrongPj = "TITAN at " + ip;
                    else if (!valerion && (why.IndexOf("VALERION", StringComparison.OrdinalIgnoreCase) >= 0 || why.IndexOf("VisionMaster", StringComparison.OrdinalIgnoreCase) >= 0)) WrongPj = "Valerion at " + ip;
                }
            }
            return null;
        }

        public static string Test(string adb, string ip, int method, Action<string> state, bool valerion = false)
        {
            method = Math.Max(0, Math.Min(MethodNames.Length - 1, method));
            Log("test on " + ip + ", method " + MethodNames[method]);
            string why = Open(adb, ip, valerion);
            if (why != null) { Log(why); return why; }
            double m0, m1, m2;
            if (Valerion)
            {
                // 2.168.6: the Valerion's one way: off, 2 s, on (2.168.9: laser screen, id 86)
                state("Valerion: off...");
                string va = Exec(OffCmd, 4000, out m1); Log("off: " + OffCmd + "  -> " + (va ?? "(none)") + string.Format(CultureInfo.InvariantCulture, "  {0:0} ms", m1));
                state("Valerion: off (" + m1.ToString("0", CultureInfo.InvariantCulture) + " ms). On in 2 s...");
                Thread.Sleep(2000);
                string vb = Exec(OnCmd, 4000, out m2); Log("on: " + OnCmd + "  -> " + (vb ?? "(none)") + string.Format(CultureInfo.InvariantCulture, "  {0:0} ms", m2));
                if (va == null || vb == null) return "Valerion: a step got no answer (see laser.log)";
                return string.Format(CultureInfo.InvariantCulture, "Valerion: off {0:0} ms, on {1:0} ms   (Enter: again)", m1, m2);
            }
            if (method == 5) return Overlap(state);   // 2.168.1
            if (method > 0) ScreenStatus("status before");
            else Call("status before: getVideoMuteStatus(1)", "48 i32 1", out m0);
            state(MethodNames[method] + ": off...");
            string a = Exec(MethodCmds[method, 0], 4000, out m1);
            Log("off: " + MethodCmds[method, 0] + "  -> " + (a ?? "(none)") + string.Format(CultureInfo.InvariantCulture, "  {0:0} ms", m1));
            if (method == 0) Call("status: getVideoMuteStatus(1)", "48 i32 1", out m0); else ScreenStatus("status off");
            state(MethodNames[method] + ": off (" + m1.ToString("0", CultureInfo.InvariantCulture) + " ms). On in 2 s...");
            Thread.Sleep(2000);
            string b = Exec(MethodCmds[method, 1], 4000, out m2);
            Log("on: " + MethodCmds[method, 1] + "  -> " + (b ?? "(none)") + string.Format(CultureInfo.InvariantCulture, "  {0:0} ms", m2));
            if (method == 0) Call("status after: getVideoMuteStatus(1)", "48 i32 1", out m0); else ScreenStatus("status after");
            if (a == null || b == null) return MethodNames[method] + ": a step got no answer (see laser.log)";
            string ans = (a.Length > 40 ? a.Substring(0, 40) : a);
            return string.Format(CultureInfo.InvariantCulture, "{0}: off {1:0} ms ({2}), on {3:0} ms   (Enter: again)", MethodNames[method], m1, ans.Length > 0 ? ans : "no output", m2);
        }
    }
}
#endif
