// ClipGuard Meter auto-cal (2.48.0, ClipGuard Test package only).
//
// L = auto-cal (after aiming). Pick the projector, gamma and colour space;
// set white by eye; the meter reads the native white and a few hundred
// patches through the projector's .ccss (titan.ccss / valerion.ccss next to
// ClipGuardMeter.exe); ArgyllCMS colprof + collink build a 3D LUT around that
// white (relative colorimetric), saved as titan.cube / valerion.cube next to
// clipguard.ini, where the renderer loads it when the ClipGuard menu's LUT row is set to it (2.50.0). The
// meter then applies the LUT to its own check patches the way the renderer
// does, measures them, and writes a PDF report.
//
// C# 5 (no string interpolation): the Test package is built with the
// .NET Framework csc.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ClipGuard
{
    // ---- colour maths -----------------------------------------------------------
    static class Cal
    {
        public static double[] Xyz(double x, double y, double Y) { return new double[] { x / y * Y, Y, (1 - x - y) / y * Y }; }

        public static double[] Mul(double[,] m, double[] v)
        {
            return new double[] {
                m[0, 0] * v[0] + m[0, 1] * v[1] + m[0, 2] * v[2],
                m[1, 0] * v[0] + m[1, 1] * v[1] + m[1, 2] * v[2],
                m[2, 0] * v[0] + m[2, 1] * v[1] + m[2, 2] * v[2] };
        }

        public static double[,] Inv(double[,] m)
        {
            double a = m[0, 0], b = m[0, 1], c = m[0, 2], d = m[1, 0], e = m[1, 1], f = m[1, 2], g = m[2, 0], h = m[2, 1], i = m[2, 2];
            double A = e * i - f * h, B = -(d * i - f * g), C = d * h - e * g;
            double det = a * A + b * B + c * C;
            double[,] r = new double[3, 3];
            r[0, 0] = A / det; r[0, 1] = -(b * i - c * h) / det; r[0, 2] = (b * f - c * e) / det;
            r[1, 0] = B / det; r[1, 1] = (a * i - c * g) / det; r[1, 2] = -(a * f - c * d) / det;
            r[2, 0] = C / det; r[2, 1] = -(a * h - b * g) / det; r[2, 2] = (a * e - b * d) / det;
            return r;
        }

        // RGB -> XYZ for primaries (xy) and a white (XYZ), white Y as given.
        public static double[,] RgbToXyz(double[][] prim, double[] white)
        {
            double[,] m = new double[3, 3];
            for (int k = 0; k < 3; k++)
            {
                double[] p = Xyz(prim[k][0], prim[k][1], 1);
                m[0, k] = p[0]; m[1, k] = p[1]; m[2, k] = p[2];
            }
            double[] s = Mul(Inv(m), white);
            for (int r = 0; r < 3; r++) for (int k = 0; k < 3; k++) m[r, k] *= s[k];
            return m;
        }

        public static readonly double[][] P709 = { new double[] { 0.64, 0.33 }, new double[] { 0.30, 0.60 }, new double[] { 0.15, 0.06 } };
        public static readonly double[][] P2020 = { new double[] { 0.708, 0.292 }, new double[] { 0.170, 0.797 }, new double[] { 0.131, 0.046 } };
        public static readonly double[] D65 = Xyz(0.3127, 0.3290, 1);

        static double F(double t) { return t > 216.0 / 24389.0 ? Math.Pow(t, 1.0 / 3) : (24389.0 / 27.0 * t + 16) / 116; }
        public static double[] Lab(double[] X, double[] W)
        {
            double fx = F(X[0] / W[0]), fy = F(X[1] / W[1]), fz = F(X[2] / W[2]);
            return new double[] { 116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz) };
        }

        // CIEDE2000.
        public static double DE2000(double[] l1, double[] l2)
        {
            double L1 = l1[0], a1 = l1[1], b1 = l1[2], L2 = l2[0], a2 = l2[1], b2 = l2[2];
            double C1 = Math.Sqrt(a1 * a1 + b1 * b1), C2 = Math.Sqrt(a2 * a2 + b2 * b2), Cm = (C1 + C2) / 2;
            double G = 0.5 * (1 - Math.Sqrt(Math.Pow(Cm, 7) / (Math.Pow(Cm, 7) + Math.Pow(25, 7))));
            double a1p = (1 + G) * a1, a2p = (1 + G) * a2;
            double C1p = Math.Sqrt(a1p * a1p + b1 * b1), C2p = Math.Sqrt(a2p * a2p + b2 * b2);
            double h1p = Math.Atan2(b1, a1p) * 180 / Math.PI; if (h1p < 0) h1p += 360;
            double h2p = Math.Atan2(b2, a2p) * 180 / Math.PI; if (h2p < 0) h2p += 360;
            double dLp = L2 - L1, dCp = C2p - C1p, dhp;
            if (C1p * C2p == 0) dhp = 0;
            else if (Math.Abs(h2p - h1p) <= 180) dhp = h2p - h1p;
            else if (h2p - h1p > 180) dhp = h2p - h1p - 360;
            else dhp = h2p - h1p + 360;
            double dHp = 2 * Math.Sqrt(C1p * C2p) * Math.Sin(dhp / 2 * Math.PI / 180);
            double Lmp = (L1 + L2) / 2, Cmp = (C1p + C2p) / 2, hmp;
            if (C1p * C2p == 0) hmp = h1p + h2p;
            else if (Math.Abs(h1p - h2p) <= 180) hmp = (h1p + h2p) / 2;
            else if (h1p + h2p < 360) hmp = (h1p + h2p + 360) / 2;
            else hmp = (h1p + h2p - 360) / 2;
            double T = 1 - 0.17 * Math.Cos((hmp - 30) * Math.PI / 180) + 0.24 * Math.Cos(2 * hmp * Math.PI / 180)
                     + 0.32 * Math.Cos((3 * hmp + 6) * Math.PI / 180) - 0.20 * Math.Cos((4 * hmp - 63) * Math.PI / 180);
            double dTh = 30 * Math.Exp(-Math.Pow((hmp - 275) / 25, 2));
            double Rc = 2 * Math.Sqrt(Math.Pow(Cmp, 7) / (Math.Pow(Cmp, 7) + Math.Pow(25, 7)));
            double Sl = 1 + 0.015 * Math.Pow(Lmp - 50, 2) / Math.Sqrt(20 + Math.Pow(Lmp - 50, 2));
            double Sc = 1 + 0.045 * Cmp, Sh = 1 + 0.015 * Cmp * T;
            double Rt = -Math.Sin(2 * dTh * Math.PI / 180) * Rc;
            return Math.Sqrt(Math.Pow(dLp / Sl, 2) + Math.Pow(dCp / Sc, 2) + Math.Pow(dHp / Sh, 2) + Rt * (dCp / Sc) * (dHp / Sh));
        }

        static readonly double[,] MBrad = { { 0.8951, 0.2664, -0.1614 }, { -0.7502, 1.7135, 0.0367 }, { 0.0389, -0.0685, 1.0296 } };
        // Bradford chromatic adaptation of X from white ws to white wd.
        public static double[] Bradford(double[] X, double[] ws, double[] wd)
        {
            double[] s = Mul(MBrad, ws), d = Mul(MBrad, wd), c = Mul(MBrad, X);
            for (int k = 0; k < 3; k++) c[k] *= d[k] / s[k];
            return Mul(Inv(MBrad), c);
        }

        public static double[] Xy(double[] X) { double s = X[0] + X[1] + X[2]; return s <= 0 ? new double[] { 0.3127, 0.329 } : new double[] { X[0] / s, X[1] / s }; }

        // McCamy's approximation, good near the daylight locus.
        public static double Cct(double[] X)
        {
            double[] xy = Xy(X);
            double n = (xy[0] - 0.3320) / (0.1858 - xy[1]);
            return 449 * n * n * n + 3525 * n * n + 6823.3 * n + 5520.33;
        }

    }

    // ---- .cube reader, applied like the renderer does (trilinear, red fastest) --------
    class Cube
    {
        public int N;
        float[] d;
        public static Cube Load(string path)
        {
            Cube c = new Cube();
            List<float> v = new List<float>();
            foreach (string raw in File.ReadAllLines(path))
            {
                string s = raw.Trim();
                if (s.Length == 0 || s[0] == '#') continue;
                if (s.StartsWith("LUT_3D_SIZE")) { c.N = int.Parse(s.Substring(11).Trim(), CultureInfo.InvariantCulture); continue; }
                if (char.IsLetter(s[0])) continue;
                string[] p = s.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length != 3) continue;
                for (int k = 0; k < 3; k++) v.Add(float.Parse(p[k], CultureInfo.InvariantCulture));
            }
            if (c.N < 2 || v.Count != c.N * c.N * c.N * 3) throw new Exception("bad .cube file");
            c.d = v.ToArray();
            return c;
        }
        double At(int r, int g, int b, int k) { return d[((b * N + g) * N + r) * 3 + k]; }

        // Writes a copy where the LUT fades to no change below lo..hi (input's brightest channel).
        // 2.88.7: edgeLo..edgeHi (saturation, (max-min)/max): colours at the edge of what the
        // projector can show fade to its own colour, so a pure BT.2020 blue it can't reach
        // stays its most saturated blue instead of being pulled off hue; less saturated
        // colours keep the full correction. edgeLo >= 1 turns it off.
        public static void BlendDark(string src, string dst, double lo, double hi, double edgeLo = 2, double edgeHi = 3)
        {
            Cube c = Load(src);
            int N = c.N;
            bool edge = edgeLo < 1;
            StringBuilder sb = new StringBuilder("# ClipGuard: ArgyllCMS LUT, " + (edge ? "edge colours kept native, " : "") + "black and near-black left native\nLUT_3D_SIZE " + N + "\n");
            for (int b = 0; b < N; b++)
                for (int g = 0; g < N; g++)
                    for (int r = 0; r < N; r++)
                    {
                        double[] inp = { r / (double)(N - 1), g / (double)(N - 1), b / (double)(N - 1) };
                        double t = Math.Max(inp[0], Math.Max(inp[1], inp[2]));
                        double u = Math.Max(0, Math.Min(1, (t - lo) / (hi - lo)));
                        double w = u * u * (3 - 2 * u);
                        if (edge && t > 0)
                        {
                            double sat = (t - Math.Min(inp[0], Math.Min(inp[1], inp[2]))) / t;
                            double e = Math.Max(0, Math.Min(1, (sat - edgeLo) / (edgeHi - edgeLo)));
                            w *= 1 - e * e * (3 - 2 * e);
                        }
                        double[] o = new double[3];
                        for (int k = 0; k < 3; k++) o[k] = inp[k] + w * (c.At(r, g, b, k) - inp[k]);
                        sb.AppendFormat(CultureInfo.InvariantCulture, "{0:0.000000} {1:0.000000} {2:0.000000}\n", o[0], o[1], o[2]);
                    }
            File.WriteAllText(dst, sb.ToString());
        }
        // 2.97.0: the white set by the LUT: every output scaled per channel (k <= 1), so the
        // projector's own white lands on the target white; the rest of the LUT is unchanged.
        public static void ScaleOut(string src, string dst, double[] k)
        {
            Cube c = Load(src);
            int N = c.N;
            StringBuilder sb = new StringBuilder(string.Format(CultureInfo.InvariantCulture,
                "# ClipGuard: ArgyllCMS LUT, white set by the LUT (R x{0:0.0000}, G x{1:0.0000}, B x{2:0.0000})\nLUT_3D_SIZE {3}\n", k[0], k[1], k[2], N));
            for (int b = 0; b < N; b++)
                for (int g = 0; g < N; g++)
                    for (int r = 0; r < N; r++)
                        sb.AppendFormat(CultureInfo.InvariantCulture, "{0:0.000000} {1:0.000000} {2:0.000000}\n",
                            Math.Max(0, Math.Min(1, c.At(r, g, b, 0) * k[0])), Math.Max(0, Math.Min(1, c.At(r, g, b, 1) * k[1])), Math.Max(0, Math.Min(1, c.At(r, g, b, 2) * k[2])));
            File.WriteAllText(dst, sb.ToString());
        }

        public double[] Apply(double r, double g, double b)
        {
            double[] p = { r * (N - 1), g * (N - 1), b * (N - 1) };
            int[] i = new int[3]; double[] f = new double[3];
            for (int k = 0; k < 3; k++) { i[k] = Math.Max(0, Math.Min(N - 2, (int)Math.Floor(p[k]))); f[k] = p[k] - i[k]; }
            double[] o = new double[3];
            for (int dr = 0; dr < 2; dr++)
                for (int dg = 0; dg < 2; dg++)
                    for (int db = 0; db < 2; db++)
                    {
                        double w = (dr == 1 ? f[0] : 1 - f[0]) * (dg == 1 ? f[1] : 1 - f[1]) * (db == 1 ? f[2] : 1 - f[2]);
                        for (int k = 0; k < 3; k++) o[k] += w * At(i[0] + dr, i[1] + dg, i[2] + db, k);
                    }
            return o;
        }
    }

    // ---- a small PDF writer (text, lines, rectangles; Helvetica) ----------------------
    class Pdf
    {
        public const double PW = 612, PH = 792;   // US Letter, points
        readonly List<StringBuilder> pages = new List<StringBuilder>();
        StringBuilder cur;
        public Pdf() { NewPage(); }
        public void NewPage() { cur = new StringBuilder(); pages.Add(cur); }
        static string N(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        static string Esc(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '(' || c == ')' || c == '\\') b.Append('\\').Append(c);
                else if (c < 32 || c > 126) b.Append('?');
                else b.Append(c);
            }
            return b.ToString();
        }
        // y is from the top of the page.
        public void Text(double x, double y, double size, string s, bool bold, Color c)
        {
            cur.AppendFormat("BT /{0} {1} Tf {2} {3} {4} rg {5} {6} Td ({7}) Tj ET\n", bold ? "F2" : "F1", N(size),
                N(c.R / 255.0), N(c.G / 255.0), N(c.B / 255.0), N(x), N(PH - y), Esc(s));
        }
        public void Text(double x, double y, double size, string s) { Text(x, y, size, s, false, Color.Black); }
        public void Rect(double x, double y, double w, double h, Color? fill, Color? stroke, double lw)
        {
            if (fill.HasValue) cur.AppendFormat("{0} {1} {2} rg ", N(fill.Value.R / 255.0), N(fill.Value.G / 255.0), N(fill.Value.B / 255.0));
            if (stroke.HasValue) cur.AppendFormat("{0} {1} {2} RG {3} w ", N(stroke.Value.R / 255.0), N(stroke.Value.G / 255.0), N(stroke.Value.B / 255.0), N(lw));
            cur.AppendFormat("{0} {1} {2} {3} re {4}\n", N(x), N(PH - y - h), N(w), N(h), fill.HasValue && stroke.HasValue ? "B" : (fill.HasValue ? "f" : "S"));
        }
        public void Line(double x1, double y1, double x2, double y2, Color c, double lw, bool dashed)
        {
            cur.AppendFormat("{0} {1} {2} RG {3} w {4} {5} {6} m {7} {8} l S [] 0 d\n", N(c.R / 255.0), N(c.G / 255.0), N(c.B / 255.0), N(lw),
                dashed ? "[4 3] 0 d" : "[] 0 d", N(x1), N(PH - y1), N(x2), N(PH - y2));
        }
        public void Save(string path)
        {
            List<string> objs = new List<string>();
            int nPages = pages.Count;
            // 1 catalog, 2 pages, 3 F1, 4 F2, then page+content pairs
            objs.Add("<< /Type /Catalog /Pages 2 0 R >>");
            StringBuilder kids = new StringBuilder();
            for (int i = 0; i < nPages; i++) kids.AppendFormat("{0} 0 R ", 5 + i * 2);
            objs.Add("<< /Type /Pages /Kids [" + kids + "] /Count " + nPages + " >>");
            objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
            objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
            for (int i = 0; i < nPages; i++)
            {
                objs.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + N(PW) + " " + N(PH) + "] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents " + (6 + i * 2) + " 0 R >>");
                string content = pages[i].ToString();
                objs.Add("<< /Length " + Encoding.ASCII.GetByteCount(content) + " >>\nstream\n" + content + "endstream");
            }
            using (MemoryStream ms = new MemoryStream())
            {
                Action<string> w = s => { byte[] b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); };
                w("%PDF-1.4\n");
                List<long> offs = new List<long>();
                for (int i = 0; i < objs.Count; i++)
                {
                    offs.Add(ms.Position);
                    w((i + 1) + " 0 obj\n" + objs[i] + "\nendobj\n");
                }
                long xref = ms.Position;
                w("xref\n0 " + (objs.Count + 1) + "\n0000000000 65535 f \n");
                foreach (long o in offs) w(o.ToString("0000000000") + " 00000 n \n");
                w("trailer\n<< /Size " + (objs.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
                File.WriteAllBytes(path, ms.ToArray());
            }
        }
    }

    class CalStop : Exception { public CalStop(string m) : base(m) { } }

    class CalPatch
    {
        public string Name;
        public int R, G, B;
        public double[] Before, After;   // measured XYZ (cd/m2)
        public double DeBefore, DeAfter;
    }

    // 2.66.0: the player's "Calibrate a projector" runs the meter with these (command line):
    // any projector by name, its .ccss or none, the LUT and report saved in OutDir.
    static class CalApp
    {
        public static bool On;
        public static string Name = "", Ccss = "", OutDir = "", ArgyllBin = "", Screen = "";
        public static bool Deep; public static int DeepMode, Meter = -1, Patterns = -1;   // 2.259.0: DeepMode 1 = Deep dimming color correction, 2 = Color shift correction
          // 2.258.0: the player's Deep dimming color correction row: that run alone, started at once, with the chosen LUT's meter mode and patterns
        public static bool Dimmed; public static string DimText = "";   // 2.244.19: the player switched the laser dimming off (Dimmed), or why it couldn't
        // 2.250.5: the player writes dimming-state.txt in OutDir ("1|..." off, "0|..." not, with why) whenever the state changes, so
        // the line follows what is true now, not only the answer at the start. Read every 2 s by MeterForm's timer; true = changed.
        static string stateSeen = "";
        public static bool ReadState()
        {
            if (!On || OutDir.Length == 0) return false;
            string t;
            try
            {
                string f = System.IO.Path.Combine(OutDir, "dimming-state.txt");
                if (!System.IO.File.Exists(f)) return false;
                t = System.IO.File.ReadAllText(f).Trim();
            }
            catch (Exception) { return false; }
            if (t == stateSeen || t.Length < 3 || t[1] != '|' || (t[0] != '0' && t[0] != '1')) return false;
            stateSeen = t; Dimmed = t[0] == '1'; DimText = t.Substring(2);
            return true;
        }
        public static string File { get { return Safe(Name); } }
        public static string Safe(string n)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in n.Trim()) b.Append(Array.IndexOf(System.IO.Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            return b.Length > 0 ? b.ToString() : "projector";
        }
        // --cal "<name>" --ccss "<path>|none" --out "<dir>" --argyll "<bin dir>" --screen "<\.\DISPLAYn>"
        public static void Parse(string[] args)
        {
            for (int i = 0; i + 1 < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant(), v = args[i + 1];
                if (a == "--cal") { On = true; Name = v; i++; }
                else if (a == "--ccss") { Ccss = string.Equals(v, "none", StringComparison.OrdinalIgnoreCase) ? "" : v; i++; }
                else if (a == "--out") { OutDir = v; i++; }
                else if (a == "--argyll") { ArgyllBin = v; i++; }
                else if (a == "--screen") { Screen = v; i++; }
                else if (a == "--dimmed") { Dimmed = v == "1"; i++; }
                else if (a == "--dimtext") { DimText = v; i++; }
                else if (a == "--deep") { DeepMode = v == "2" ? 2 : v == "1" ? 1 : 0; Deep = DeepMode > 0; i++; }
                else if (a == "--meter") { Meter = v == "1" ? 1 : v == "0" ? 0 : -1; i++; }
                else if (a == "--patterns") { Patterns = v == "1" ? 1 : v == "0" ? 0 : -1; i++; }
            }
        }
    }

    partial class MeterForm
    {
        // ---- setup screen -------------------------------------------------------------
        string CalName() { return CalApp.On ? CalApp.Name : CalProjNames[calProj]; }
        string CalShortName() { return CalApp.On ? CalApp.Name : CalProjShort[calProj]; }
        string CalFile() { return CalApp.On ? CalApp.File : CalProjFiles[calProj]; }
        // The .ccss to use: "" = none (the meter's standard reading).
        string CalCcss() { return CalApp.On ? CalApp.Ccss : Path.Combine(appDir, CalProjFiles[calProj] + ".ccss"); }

        static readonly string[] CalProjNames = { "Titan Noir Max", "Valerion Max" };
        static readonly string[] CalProjShort = { "Titan", "Valerion" };
        static readonly string[] CalProjFiles = { "titan", "valerion" };
        static readonly string[] CalGammaNames = { "2.2", "2.4", "BT.1886" };
        static readonly string[] CalSpaceNames = { "BT.709", "BT.2020" };
        volatile bool calSetup;
        int calRow, calProj, calGamma, calSpace = 1, calRefresh;   // calRefresh: 0 = normal, 1 = refresh mode (spotread -Y r)
        LutGamut.Prims calPrims;
        bool calGm;   // 2.155.0: the LUT is the gamut-mapped kind (the player's calibration)   // 2.154.0: the measured primaries (for the .txt and the report)
        int calWhite;   // 2.96.0: 0 = perceptual white point (set with the live balance meter), 1 = as set by eye; 2.97.0: 2 = perceptual, set by the LUT
        // 2.160.0: two white point targets (CIE 1931 2 degree): Dangbei and BlackJoker
        static int calTarget;
        static readonly string[] CalTargetNames = { "Dangbei", "BlackJoker" };
        static readonly double[,] CalTargets = { { 0.3034, 0.3061 }, { 0.3058, 0.3175 } };
        static double PerceptualX { get { return CalTargets[calTarget, 0]; } }
        static double PerceptualY { get { return CalTargets[calTarget, 1]; } }
        static string CalTargetText() { return string.Format(CultureInfo.InvariantCulture, "{0} (x {1:0.0000}, y {2:0.0000})", CalTargetNames[calTarget], PerceptualX, PerceptualY); }
        double[] calGamStart;   // 2.160.0: the raw gamma at the start (10%..90% at [1]..[9]); null = not read
        static readonly string[] CalModeNames = { "Normal", "Refresh (synced to the projector)" };
        // 2.158.1: what a run does: a full calibration, only the check of the LUT this projector
        // already has (nothing is changed), or the last run's readings fixed (the ones that break
        // their colour ramp read again) and the LUT built again from them
        static readonly string[] CalRunNames = { "Full calibration", "Check only (the LUT this projector has; nothing is changed)", "Fix bad readings from the last run, then rebuild the LUT",
            "Deep dimming color correction", "Color shift correction" };   // 2.254.3   // 2.258.0: no longer a choice of the Run row (the player's own row starts it); the name stays for the readings file
        int calMode;
        volatile bool calWaiting;          // the run waits for Enter (or Esc)
        readonly AutoResetEvent calGo = new AutoResetEvent(false);
        volatile bool calEsc;
        volatile bool calAgain;            // 2.154.1
        volatile bool calSkip;             // 2.88.6: S / Right on a check screen = carry on

        string CalSetupText()
        {
            StringBuilder b = new StringBuilder("AUTO-CAL\n\n");
            string[] rows = {
                "Projector:     " + CalName() + (CalApp.On ? "   (correction: " + (CalApp.Ccss.Length > 0 ? Path.GetFileName(CalApp.Ccss) : "none") + ")" : ""),
                "Gamma:         " + CalGammaNames[calGamma],
                "Colour space:  " + CalSpaceNames[calSpace],
                "White point:   " + (calWhite == 0 ? "Target, set with the live meter"
                    : calWhite == 2 ? "Target, set by the LUT (leave the projector's white as it is)"
                    : "As set (by eye)"),
                "Target:        " + CalTargetText() + (calWhite == 1 ? "   (not used: white as set by eye)" : ""),
                "Patterns:      " + CalPatternNames[calPatterns],
                "Meter mode:    " + CalModeNames[calRefresh],
                "Run:           " + CalRunNames[calMode] };
            for (int i = 0; i < rows.Length; i++) b.Append(i == calRow ? ">  " : "    ").Append(rows[i]).Append('\n');
            b.Append("\nUp / Down = choose a row   Left / Right = change   Enter = start   Esc = back\n");
            b.Append("N = noise check (which meter mode reads steadier, about 1 minute)\n\n");
            if (calMode == 1) b.Append("Check only: reads the check patches before and through " + CalFile() + ".cube with the projector as it is now, and makes a report. Leave the projector's settings as they were for that LUT.\n");
            if (calMode == 2) b.Append("Fix bad readings: takes the last run's readings, reads again the ones that break their colour ramp, builds the LUT again and checks it. Leave the projector's settings as they were for that run.\n");
            if (CalApp.On) b.Append(CalApp.Ccss.Length > 0 ? "Uses " + Path.GetFileName(CalApp.Ccss) : "No .ccss correction: accuracy depends on how well the meter matches this projector's light")
                .Append(". Saves " + CalApp.File + ".cube and the report in " + CalApp.OutDir + ".\n");
            else b.Append("Uses " + CalProjFiles[calProj] + ".ccss next to ClipGuardMeter.exe and saves " + CalProjFiles[calProj] + ".cube.\n");
            if (CalApp.Dimmed) b.Append("Laser dimming: " + CalApp.DimText + " (they come back when calibration closes).\n");
            else b.Append("Turn the projector's laser dimming (DBLE / EBL) OFF before starting." + (CalApp.DimText.Length > 0 ? " The player couldn't (" + CalApp.DimText + ")." : "") + "\n");
            b.Append("Meter: on the tripod pointing at the screen, no diffuser (auto-cal starts with its own aiming).");
            return b.ToString();
        }

        // 2.258.0:
        // the run alone, with the meter mode and patterns the chosen LUT's calibration ran with (the player reads them from the LUT's .txt).
        void DeepStart()
        {
            calSetup = false;
            calMode = CalApp.DeepMode == 2 ? 4 : 3;   // 2.259.0: 4 = Color shift correction
            if (CalApp.Meter >= 0) calRefresh = CalApp.Meter;
            if (CalApp.Patterns >= 0) calPatterns = CalApp.Patterns;
            idle = false;
            cancel = false;
            worker = new Thread(CalRun);
            worker.IsBackground = true;
            worker.Start();
        }

        // Keys for the auto-cal; true when handled.
        bool CalKey(Keys k)
        {
            // 2.258.0: started by the player's Deep dimming color correction row: no setup screen. After the run: Enter = again, Esc closes.
            if (CalApp.Deep && idle && !calWaiting)
            {
                if (k == Keys.Enter || k == Keys.Return) { DeepStart(); return true; }
                if (k == Keys.L || k == Keys.N) return true;
                return false;
            }
            if (calWaiting)
            {
                if (k == Keys.Enter || k == Keys.Return) { calEsc = false; calSkip = false; calGo.Set(); return true; }
                if (k == Keys.S || k == Keys.Right) { calEsc = false; calSkip = true; calGo.Set(); return true; }
                if (k == Keys.R || k == Keys.Left) { calEsc = false; calAgain = true; calGo.Set(); return true; }   // 2.154.1: the primaries check: read again
                if (k == Keys.Escape) { calEsc = true; cancel = true; calGo.Set(); return true; }
                return true;
            }
            if (calSetup)
            {
                if (k == Keys.Up) calRow = (calRow + 7) % 8;
                else if (k == Keys.Down) calRow = (calRow + 1) % 8;
                else if (k == Keys.Left || k == Keys.Right)
                {
                    int d = k == Keys.Right ? 1 : -1;
                    if (calRow == 0) { if (!CalApp.On) calProj = (calProj + 2 + d) % 2; }
                    else if (calRow == 1) calGamma = (calGamma + 3 + d) % 3;
                    else if (calRow == 2) calSpace = (calSpace + 2 + d) % 2;
                    else if (calRow == 3) calWhite = (calWhite + 3 + d) % 3;   // 2.96.0; 2.97.0: three choices
                    else if (calRow == 4) calTarget = 1 - calTarget;   // 2.160.0
                    else if (calRow == 5) calPatterns = 1 - calPatterns;   // 2.161.0
                    else if (calRow == 6) calRefresh = 1 - calRefresh;
                    else calMode = (calMode + 3 + d) % 3;   // 2.158.1   // 2.258.0: the Deep dimming color correction is the player's own row now, not a fourth choice here
                }
                else if (k == Keys.N)
                {
                    calSetup = false;
                    idle = false;
                    cancel = false;
                    worker = new Thread(NoiseCheck);
                    worker.IsBackground = true;
                    worker.Start();
                    return true;
                }
                else if (k == Keys.Escape) { calSetup = false; if (CalApp.On) { Close(); return true; } SetIdle(Intro()); return true; }
                else if (k == Keys.Enter || k == Keys.Return)
                {
                    calSetup = false;
                    idle = false;
                    cancel = false;
                    worker = new Thread(CalRun);
                    worker.IsBackground = true;
                    worker.Start();
                    return true;
                }
                else return true;
                SetIdle(CalSetupText());
                return true;
            }
            if (idle && k == Keys.L)
            {
                calSetup = true;
                calRow = 0;
                SetIdle(CalSetupText());
                return true;
            }
            return false;
        }

        void CalStartMeter(Spotread sp, string ccss, bool refresh)
        {
            // 2.66.0: no .ccss = the meter's standard reading.
            sp.Args = (MeterArgs(false) + (refresh ? " -Y r" : "") + (ccss.Length > 0 ? " -X \"" + ccss + "\"" : "")).Trim();   // off the screen, no diffuser
            string key = Native.ReadIni(seedIni, "Meter", "ReadKey", "space").Trim();
            sp.Key = key.Equals("space", StringComparison.OrdinalIgnoreCase) || key.Length == 0 ? " " : key.Substring(0, 1);
            clock.Restart();
            string err;
            if (!sp.Start(out err)) { sp.Dispose(); sp.OneShot = true; }
        }

        // Noise check: a 50% grey read 10 times in each meter mode; the spread shows which is steadier.
        void NoiseCheck()
        {
            List<string> r = new List<string>();
            csv = new StringBuilder("step,scene,bg,patch,box_level,box_area,box_pos,ramp,rep,t_switch,t_start,t_end,ok,X,Y,Z,error\n");
            try
            {
                string ccss = CalCcss();
                if (ccss.Length > 0 && !File.Exists(ccss)) throw new CalStop("Stopped: " + Path.GetFileName(ccss) + " was not found.");
                for (int mode = 0; mode < 2; mode++)
                {
                    Spotread sp = new Spotread(clock);
                    reader = sp;
                    sp.Exe = Spotread.Find(seedIni);
                    if (sp.Exe.Length == 0) throw new CalStop("Stopped: ArgyllCMS spotread.exe was not found.");
                    try
                    {
                        Status("Noise check: " + CalModeNames[mode] + " mode");
                        CalStartMeter(sp, ccss, mode == 1);
                        Show(Full("noise", 128, 128, 128, null));
                        Thread.Sleep(1000);
                        List<double[]> v = new List<double[]>();
                        for (int i = 0; i < 10; i++)
                        {
                            if (cancel) throw new OperationCanceledException();
                            MReading m = sp.Read(60000);
                            Row("N" + mode, Full("noise", 128, 128, 128, null), i, -1, m);
                            if (m.Ok) { double[] xy = Cal.Xy(new double[] { m.X, m.Y, m.Z }); v.Add(new double[] { xy[0], xy[1], m.Y }); }
                        }
                        if (v.Count < 3) { r.Add(CalModeNames[mode] + ": too few readings (this mode may not work with this meter)."); continue; }
                        double[] mean = new double[3], sd = new double[3];
                        foreach (double[] a in v) for (int k = 0; k < 3; k++) mean[k] += a[k] / v.Count;
                        foreach (double[] a in v) for (int k = 0; k < 3; k++) sd[k] += (a[k] - mean[k]) * (a[k] - mean[k]) / (v.Count - 1);
                        r.Add(string.Format(CultureInfo.InvariantCulture, "{0}: x {1:0.0000} +/- {2:0.0000}   y {3:0.0000} +/- {4:0.0000}   brightness +/- {5:0.00}%",
                            CalModeNames[mode], mean[0], Math.Sqrt(sd[0]), mean[1], Math.Sqrt(sd[1]), 100 * Math.Sqrt(sd[2]) / mean[2]));
                    }
                    finally { sp.Dispose(); }
                }
            }
            catch (CalStop ex) { r.Add(ex.Message); }
            catch (OperationCanceledException) { r.Add("Stopped."); }
            catch (Exception ex) { r.Add("Error: " + ex.Message); }
            finally { Show(new MScene { Id = "idle", Bg = 16, Patch = -1 }); }
            try
            {
                string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture);
                csv.Append("# report: ").Append(string.Join(" | ", r.ToArray())).Append("\n");
                string local = Path.Combine(appDir, "meter_" + stamp + ".csv");
                File.WriteAllText(local, csv.ToString());
                r.Add("Saved as " + local);
            }
            catch (Exception) { }
            calSetup = true;
            SetIdle("NOISE CHECK (50% grey, 10 readings each; smaller +/- = steadier)\n\n" + string.Join("\n", r.ToArray()) + "\n\n" + CalSetupText());
        }

        // Waits for Enter while a full-screen scene is shown; false on Esc.
        bool CalWait(MScene sc)
        {
            calEsc = false;
            calSkip = false;
            calGo.Reset();
            calWaiting = true;
            Show(sc);
            calGo.WaitOne();
            calWaiting = false;
            return !calEsc;
        }

        // ---- 2.88.6: level checks before the white: black (brightness, low-end tint) and
        // white (contrast, top-end clipping), each a pattern with its instructions; the
        // white one is then measured (250 and 254 against 255) and shown again until the
        // top end is no longer clipping, or S carries on.
        void CalLevelChecks()
        {
            Size sz = (Size)Invoke(new Func<Size>(() => ClientSize));
            // (the pictures are not disposed here: the window may still paint the last one)
            if (!CalWait(new MScene { Id = "check_black", Canvas = CalPattern(false, sz.Width, sz.Height, null), Patch = -1 })) throw new OperationCanceledException();
            string warn = null;
            while (true)
            {
                if (!CalWait(new MScene { Id = "check_white", Canvas = CalPattern(true, sz.Width, sz.Height, warn), Patch = -1 })) throw new OperationCanceledException();
                if (calSkip) return;
                Status("Measuring the top end...");
                MReading r255 = CalRead("top_255", 255, 255, 255, 1.0, 3);
                MReading r250 = CalRead("top_250", 250, 250, 250, 0.5, 3);
                MReading r254 = CalRead("top_254", 254, 254, 254, 0.5, 3);
                if (!r255.Ok || !r250.Ok || r255.Y <= 0)
                {
                    warn = "The meter gave no reading (" + (r255.Ok ? r250.Error : r255.Error) + "). Enter = measure again,  S = carry on anyway.";
                    continue;
                }
                double q250 = r250.Y / r255.Y, q254 = r254.Ok ? r254.Y / r255.Y : double.NaN;
                double e250 = Math.Pow(250 / 255.0, 2.2), e254 = Math.Pow(254 / 255.0, 2.2);
                csv.AppendFormat(CultureInfo.InvariantCulture, "# top end: 250 = {0:0.0000} of 255 (expected {1:0.0000}), 254 = {2:0.0000} (expected {3:0.0000})\n", q250, e250, q254, e254);
                // the top end is squeezed when 250 sits less than 3/4 of its expected step below
                // white (the 21 Nov run: about 2/3, with 247 to 255 bunched together)
                if (1 - q250 >= (1 - e250) * 0.75) return;
                warn = string.Format(CultureInfo.InvariantCulture,
                    "The top end is still squeezed: 250 reads {0:0.0}% of white (about {1:0.0}% expected){2}. Lower contrast a step (or the gain of a tinted colour), then Enter = measure again,  S = carry on anyway.",
                    q250 * 100, e250 * 100, double.IsNaN(q254) ? "" : string.Format(CultureInfo.InvariantCulture, ", 254 reads {0:0.0}% (about {1:0.0}%)", q254 * 100, e254 * 100));
            }
        }

        // ---- 2.96.0: the perceptual white point: the white window (where the meter reads) with a
        // small live meter beside it: R, G and B against the target white, x / y, and the
        // brightness, read continuously while the projector's gains are adjusted. Enter goes on.
        void CalWhitePoint(Spotread sp)
        {
            Size sz = (Size)Invoke(new Func<Size>(() => ClientSize));
            calEsc = false;
            calGo.Reset();
            calWaiting = true;
            Bitmap prev = null, prev2 = null;
            try
            {
                MReading m = null;
                while (true)
                {
                    Bitmap bm = CalWhiteCanvas(sz.Width, sz.Height, m);
                    Show(new MScene { Id = "white_point", Canvas = bm, Patch = -1 });
                    if (prev2 != null) prev2.Dispose();   // two back: never the one being painted
                    prev2 = prev; prev = bm;
                    if (calGo.WaitOne(0)) break;
                    m = sp.Read(30000);
                    if (m.Ok) Row("WP", Full("white_point", 255, 255, 255, null), 0, -1, m);
                    if (cancel) break;
                }
            }
            finally { calWaiting = false; }
            if (calEsc || cancel) throw new OperationCanceledException();
        }

        static Bitmap CalWhiteCanvas(int W, int H, MReading m)
        {
            Bitmap bm = new Bitmap(W, H);
            using (Graphics g = Graphics.FromImage(bm))
            using (Font ft = new Font("Segoe UI", Math.Max(12, H / 60f), FontStyle.Bold))
            using (Font fv = new Font("Segoe UI", Math.Max(11, H / 70f), FontStyle.Bold))
            using (Font fs = new Font("Segoe UI", Math.Max(10, H / 80f)))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                bool fullField = CalWindow <= 0;   // 2.161.0: full field: all white, the panel on the right over it
                float side = fullField ? H * 0.30f : (float)Math.Sqrt(CalWindow * W * H);
                float wx = (W - side) / 2f, wy = (H - side) / 2f;
                if (fullField) g.Clear(Color.White);
                else { g.Clear(Color.Black); g.FillRectangle(Brushes.White, wx, wy, side, side); }   // the same window the meter reads on every patch
                // the panel, beside the window
                float px = fullField ? W * 0.72f : wx + side + W * 0.03f, pw = Math.Min(W * 0.24f, W - px - W * 0.02f), ph = side, py = wy;
                using (SolidBrush pb = new SolidBrush(Color.FromArgb(26, 26, 30))) g.FillRectangle(pb, px, py, pw, ph);
                using (Pen pp = new Pen(Color.FromArgb(120, 120, 120), Math.Max(1, H / 1080f))) g.DrawRectangle(pp, px, py, pw, ph);
                float x = px + pw * 0.06f, y = py + ph * 0.05f, lh = H / 34f;
                g.DrawString("WHITE POINT", ft, Brushes.White, x, y);
                y += lh * 1.1f;
                using (SolidBrush gb = new SolidBrush(Color.FromArgb(170, 170, 170)))
                    g.DrawString(string.Format(CultureInfo.InvariantCulture, "target  {2}  x {0:0.0000}   y {1:0.0000}", PerceptualX, PerceptualY, CalTargetNames[calTarget]), fs, gb, x, y);
                y += lh * 1.2f;
                double[] bal = null; double[] xy = null;
                if (m != null && m.Ok && m.Y > 0)
                {
                    double[] tw = { PerceptualX / PerceptualY, 1, (1 - PerceptualX - PerceptualY) / PerceptualY };
                    double[] rgb = Cal.Mul(Cal.Inv(Cal.RgbToXyz(Cal.P709, tw)), new double[] { m.X / m.Y, 1, m.Z / m.Y });
                    double avg = (rgb[0] + rgb[1] + rgb[2]) / 3;
                    bal = new double[3];
                    for (int k = 0; k < 3; k++) bal[k] = (rgb[k] / avg - 1) * 100;
                    xy = Cal.Xy(new double[] { m.X, m.Y, m.Z });
                }
                // R, G, B: a bar either side of the middle line, +-10% across, the value written beside it
                string[] nm = { "R", "G", "B" };
                Color[] col = { Color.FromArgb(235, 45, 45), Color.FromArgb(40, 190, 80), Color.FromArgb(55, 115, 255) };
                float bx = x + pw * 0.10f, bw = pw * 0.56f, bh = lh * 0.7f, mid = bx + bw / 2f;
                for (int k = 0; k < 3; k++)
                {
                    g.DrawString(nm[k], fv, Brushes.White, x, y - bh * 0.15f);
                    using (SolidBrush tb = new SolidBrush(Color.FromArgb(50, 50, 56))) g.FillRectangle(tb, bx, y, bw, bh);
                    if (bal != null)
                    {
                        float v = (float)Math.Max(-10, Math.Min(10, bal[k])) / 10f * (bw / 2f);
                        RectangleF r = v >= 0 ? new RectangleF(mid, y, v, bh) : new RectangleF(mid + v, y, -v, bh);
                        if (r.Width > 0.5f)
                        {
                            using (SolidBrush cb = new SolidBrush(col[k])) g.FillRectangle(cb, r);
                            using (Pen wp = new Pen(Color.White, Math.Max(1, H / 1080f))) g.DrawRectangle(wp, r.X, r.Y, r.Width, r.Height);
                        }
                        g.DrawString(bal[k].ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%", fv, Brushes.White, bx + bw + pw * 0.03f, y - bh * 0.15f);
                    }
                    using (Pen lp = new Pen(Color.White, Math.Max(2, H / 540f))) g.DrawLine(lp, mid, y - bh * 0.2f, mid, y + bh * 1.2f);
                    y += lh * 1.15f;
                }
                y += lh * 0.3f;
                if (bal != null)
                {
                    g.DrawString(string.Format(CultureInfo.InvariantCulture, "x {0:0.0000}   y {1:0.0000}", xy[0], xy[1]), fv, Brushes.White, x, y);
                    y += lh;
                    g.DrawString(string.Format(CultureInfo.InvariantCulture, "Brightness  {0:0.0} nits", m.Y), fv, Brushes.White, x, y);
                    y += lh * 1.2f;
                    bool on = Math.Abs(bal[0]) <= 1 && Math.Abs(bal[1]) <= 1 && Math.Abs(bal[2]) <= 1;
                    using (SolidBrush sb = new SolidBrush(on ? Color.FromArgb(255, 212, 0) : Color.FromArgb(200, 200, 200)))
                        g.DrawString(on ? "ON TARGET (all within 1%)" : "Adjust until all three are within 1%", fv, sb, x, y);
                }
                else
                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(200, 200, 200)))
                        g.DrawString(m == null ? "Reading..." : "No reading: " + m.Error, fv, sb, x, y);
                // the instructions, under the window
                string ins = "Set the projector's white with its R, G, B gains (and offsets for the low end) until the bars sit on the middle line.\n"
                    + "A bar to the right is too much of that colour, to the left too little.     Enter = done     Esc = stop";
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center })
                using (SolidBrush ib = new SolidBrush(fullField ? Color.FromArgb(70, 70, 70) : Color.FromArgb(200, 200, 200)))
                    g.DrawString(ins, fs, ib, new RectangleF(W * 0.08f, wy + side + H * 0.05f, W * 0.84f, H * 0.15f), sf);
            }
            return bm;
        }

        // The pattern screens: patches on a black or white surround in a band across the
        // centre, black around it (a small bright area, as the measuring windows are), the
        // levels written under them, and the instructions below.
        static Bitmap CalPattern(bool white, int W, int H, string warn)
        {
            int[] lv = white ? new[] { 230, 235, 240, 244, 246, 248, 250, 251, 252, 253, 254 } : new[] { 1, 2, 3, 4, 5, 6, 8, 10, 12, 14, 16, 20 };
            int sur = white ? 255 : 0;
            Bitmap bm = new Bitmap(W, H);
            using (Graphics g = Graphics.FromImage(bm))
            using (Font ft = new Font("Segoe UI", Math.Max(14, H / 38f), FontStyle.Bold))
            using (Font fl = new Font("Segoe UI", Math.Max(11, H / 50f), FontStyle.Bold))
            using (Font fi = new Font("Segoe UI", Math.Max(11, H / 54f)))
            {
                g.Clear(Color.Black);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                float pw = 150f * W / 3840f, ph = 420f * H / 2160f, gap = 20f * W / 3840f;   // scales with the screen
                float bw = lv.Length * pw + (lv.Length + 1) * gap, x0 = (W - bw) / 2f, y0 = H * 0.30f;
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(sur, sur, sur))) g.FillRectangle(sb, x0, y0, bw, ph + 2 * gap);
                for (int i = 0; i < lv.Length; i++)
                {
                    float x = x0 + gap + i * (pw + gap);
                    using (SolidBrush pb = new SolidBrush(Color.FromArgb(lv[i], lv[i], lv[i]))) g.FillRectangle(pb, x, y0 + gap, pw, ph);
                    string t = lv[i].ToString(CultureInfo.InvariantCulture);
                    SizeF ts = g.MeasureString(t, fl);
                    g.DrawString(t, fl, Brushes.White, x + (pw - ts.Width) / 2f, y0 + ph + 2 * gap + H * 0.01f);
                }
                string title = white ? "WHITE CHECK (contrast)" : "BLACK CHECK (brightness)";
                SizeF tt = g.MeasureString(title, ft);
                g.DrawString(title, ft, Brushes.White, (W - tt.Width) / 2f, y0 - tt.Height - H * 0.03f);
                string ins = white
                    ? "Patches 230 to 254 on full white.  Raise contrast until 252 to 254 blend into the white, then lower it until 253 shows again (254 too if you can).\n"
                      + "All the patches should look neutral grey: if the brightest look tinted, lower that colour's high-end gain a step.\n"
                      + "Enter = measure the top end (the meter checks 250 and 254 against white)     S = skip     Esc = stop"
                    : "Patches 1 to 20 on black.  Set brightness so 2 or 3 is just visible and 1 is not.\n"
                      + "8 to 20 should look neutral grey: if they look reddish (or any colour), adjust that colour's low-end offset / bias until they don't.\n"
                      + "Enter = next (the white check)     Esc = stop";
                RectangleF ir = new RectangleF(W * 0.08f, y0 + ph + 2 * gap + H * 0.08f, W * 0.84f, H * 0.25f);
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center })
                using (SolidBrush ib = new SolidBrush(Color.FromArgb(210, 210, 210)))
                    g.DrawString(ins, fi, ib, ir, sf);
                if (warn != null)
                {
                    // the result, yellow on a dark box with a white outline
                    RectangleF wr = new RectangleF(W * 0.08f, H * 0.84f, W * 0.84f, H * 0.11f);
                    using (SolidBrush wb = new SolidBrush(Color.FromArgb(40, 40, 40))) g.FillRectangle(wb, wr);
                    using (Pen wp = new Pen(Color.White, Math.Max(2, H / 540f))) g.DrawRectangle(wp, wr.X, wr.Y, wr.Width, wr.Height);
                    using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    using (SolidBrush yb = new SolidBrush(Color.FromArgb(255, 212, 0)))
                        g.DrawString(warn, fi, yb, wr, sf);
                }
            }
            return bm;
        }

        // 1.6: every auto-cal patch is a 10% window on black: full-screen bright
        // patches made the Titan shift colour (it limits laser power) and added
        // room reflections (full white read 30% higher than a window).
        // 2.161.0: the patterns: a 10% window on black, or the full field (BlackJoker: the Titan's
        // picture processing reacts to 10% windows in some modes)
        static int calPatterns;
        static readonly string[] CalPatternNames = { "10% window on black", "Full field (100%)" };
        static double CalWindow { get { return calPatterns == 1 ? 0 : 0.10; } }
        static MScene Full(string id, int r, int g, int b, string note)
        {
            return new MScene { Id = id, Bg = 0, Patch = -1, FR = r, FG = g, FB = b, Note = note, Window = CalWindow };
        }

        // The meter's name from spotread's list of instruments, e.g. "X-Rite i1 DisplayPro, ColorMunki Display".
        static string MeterName(string spotreadExe)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(spotreadExe, "-?");
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                using (Process pr = Process.Start(psi))
                {
                    string so = "";
                    Thread t = new Thread(() => { try { so = pr.StandardOutput.ReadToEnd(); } catch (Exception) { } });
                    t.IsBackground = true; t.Start();
                    string se = pr.StandardError.ReadToEnd();
                    pr.WaitForExit(15000); t.Join(2000);
                    foreach (string line in (so + "\n" + se).Replace("\r", "").Split('\n'))
                    {
                        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(line, @"^\s*1\s*=\s*'.*\((.+)\)'");
                        if (m.Success) return m.Groups[1].Value.Trim();
                    }
                }
            }
            catch (Exception) { }
            return "Colorimeter";
        }

        // a check read again (a setting was changed on the projector): white and black first, and the run goes on with those
        void CalWhiteBlackAgain(ref MReading w, ref MReading bk, double[] W, ref double yBlack, string check)
        {
            Status("Reading your white and black again...");
            MReading w2 = CalRead("white_again", 255, 255, 255, 1.0, 3);
            if (!w2.Ok) throw new CalStop("Stopped: the meter gave no reading on white (" + w2.Error + ").");
            MReading bk2 = CalRead("black_again", 0, 0, 0, 1.5, 2);
            w = w2; bk = bk2;
            W[0] = w.X; W[1] = w.Y; W[2] = w.Z;
            yBlack = bk.Ok ? Math.Max(0, bk.Y / w.Y) : 0;
            csv.AppendFormat(CultureInfo.InvariantCulture, "# {0} check read again: white {1:0.00} nits, black {2:0.000}\n", check, w.Y, bk.Ok ? bk.Y : -1);
        }

        MReading CalRead(string id, int r, int g, int b, double waitSec, int reads)
        {
            MScene sc = Full(id, r, g, b, null);
            Show(sc);
            Thread.Sleep((int)(waitSec * 1000));
            double X = 0, Y = 0, Z = 0; int n = 0; MReading last = null;
            for (int i = 0; i < reads; i++)
            {
                if (cancel) throw new OperationCanceledException();
                MReading m = Reader.Read(60000);
                Row("L", sc, i, -1, m);
                last = m;
                if (m.Ok) { X += m.X; Y += m.Y; Z += m.Z; n++; }
            }
            if (n == 0) return last ?? new MReading { Error = "no reading" };
            return new MReading { Ok = true, X = X / n, Y = Y / n, Z = Z / n };
        }

        // ---- 2.254.3: Deep dimming color correction ------------------------------------------------------
        // The DBLE+ / EBL+ program on the projector sets each dimmed level from its metered table (KL / KI, 16 Dec). On 28 Dec
        // that table no longer matched the TITAN (8% white 0.005-0.012 u'v' off the full white). This run reads, on this projector:
        // the full-laser white; then at 8x and at 12x red, green and blue AT THAT LEVEL (the laser is not linear: never scaled
        // from full laser) and corrects each laser from those readings, re-reading a few rounds; from the second round each
        // laser's own measured response between the last two rounds sets the next step. The best round is ALWAYS kept (no
        // pass / fail). Sent to the program (p 7) and kept in the player's clipguard.ini (DeepFixTitan / DeepFixValerion: the
        // TITAN's and the Valerion's never mix). Full laser is not changed, so the 3D LUT stays valid. The meter talks to the
        // program itself (the player let go of the laser for calibration).
        // 2.255.0: 1. every answer of the program is read: one that is not OK stops the
        // run, nothing is saved and the correction from before goes back. 2. "Correction only on htpc": the correction is kept in
        // clipguard.ini alone (laser app 27 / Valerion program 105 hold it in memory and save nothing; the player sends it at
        // every take). 3. the meter's own 0.6-1.6 limit is gone (the program's 0.5-2.0 is the only one); the report says which
        // laser ended at 0.5 or 2.0. 4. the Valerion's lowest currents stay: the report says which laser sat there in a round
        // (the program's state answer, its last number). 5. the Valerion's "didn't answer" says EBL+ must be on first. 13. the
        // report gives the light read at 8x and 12x as a share of the full-laser light, for the round kept.
        sealed class DeepLaser : IDisposable
        {
            readonly System.Net.Sockets.TcpClient c;
            readonly StreamReader rd; readonly StreamWriter wr;
            readonly object g = new object();
            volatile bool run = true;
            readonly Thread beat;
            public readonly int Version; public readonly bool Valerion;
            public DeepLaser(string ip, string key, bool val)
            {
                c = new System.Net.Sockets.TcpClient { NoDelay = true };
                bool up;
                try { up = c.ConnectAsync(ip, 5599).Wait(3000); } catch (Exception) { up = false; }
                if (!up) { try { c.Close(); } catch (Exception) { } throw new CalStop(val ? "Stopped: the Valerion's EBL+ program didn't answer at " + ip + ":5599. The player starts it only with EBL+ on: switch EBL+ on in the player first, then run this again."
                    : "Stopped: the projector's DBLE+ / EBL+ program didn't answer at " + ip + ":5599 (is the player running and connected to the projector?)."); }   // 2.255.0: the Valerion's own message
                c.ReceiveTimeout = 30000; c.SendTimeout = 3000;
                System.Net.Sockets.NetworkStream ns = c.GetStream();
                rd = new StreamReader(ns, new UTF8Encoding(false));
                wr = new StreamWriter(ns, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
                wr.WriteLine("KEY " + key);
                string h = rd.ReadLine();
                if (h == null || !h.StartsWith("OK ClipGuardLaser ")) { try { c.Close(); } catch (Exception) { } throw new CalStop("Stopped: the projector's DBLE+ / EBL+ program refused the connection (" + (h ?? "closed") + ")."); }
                string[] hp = h.Split(' ');
                int v; Version = hp.Length > 2 && int.TryParse(hp[2], out v) ? v : 0;
                Valerion = h.EndsWith(" Valerion");
                beat = new Thread(() => { while (run) { Thread.Sleep(1000); if (!run) break; lock (g) { try { wr.WriteLine("PING"); rd.ReadLine(); } catch (Exception) { } } } }) { IsBackground = true };
                beat.Start();   // the program gives the laser back after 5 s without a line
            }
            public string Cmd(string s) { lock (g) { wr.WriteLine("X 0 " + s); return rd.ReadLine(); } }
            // 2.255.0: the answer must be OK, else the run stops there (what: the step, for the message)
            public string Must(string s, string what)
            {
                string a;
                try { a = Cmd(s); } catch (Exception ex) { throw new CalStop("Stopped at " + what + ": the projector's program didn't answer (" + ex.Message + "). Nothing was saved."); }
                if (a == null || !a.StartsWith("OK")) throw new CalStop("Stopped at " + what + ": the projector's program answered \"" + (a ?? "nothing (connection closed)") + "\". Nothing was saved.");
                return a;
            }
            public void Dispose() { run = false; try { beat.Join(2000); } catch (Exception) { } try { c.Close(); } catch (Exception) { } }
        }

        static double[] DeepUv(MReading m) { double d = m.X + 15 * m.Y + 3 * m.Z; return d > 0 ? new[] { 4 * m.X / d, 9 * m.Y / d } : new[] { 0.0, 0.0 }; }
        static double[,] DeepInv(double[,] a)
        {
            double d = a[0, 0] * (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) - a[0, 1] * (a[1, 0] * a[2, 2] - a[1, 2] * a[2, 0]) + a[0, 2] * (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]);
            if (Math.Abs(d) < 1e-12) return null;
            return new double[,] {
                { (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) / d, (a[0, 2] * a[2, 1] - a[0, 1] * a[2, 2]) / d, (a[0, 1] * a[1, 2] - a[0, 2] * a[1, 1]) / d },
                { (a[1, 2] * a[2, 0] - a[1, 0] * a[2, 2]) / d, (a[0, 0] * a[2, 2] - a[0, 2] * a[2, 0]) / d, (a[0, 2] * a[1, 0] - a[0, 0] * a[1, 2]) / d },
                { (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]) / d, (a[0, 1] * a[2, 0] - a[0, 0] * a[2, 1]) / d, (a[0, 0] * a[1, 1] - a[0, 1] * a[1, 0]) / d } };
        }
        static double[] DeepMul(double[,] m, double[] v) { return new[] { m[0, 0] * v[0] + m[0, 1] * v[1] + m[0, 2] * v[2], m[1, 0] * v[0] + m[1, 1] * v[1] + m[1, 2] * v[2], m[2, 0] * v[0] + m[2, 1] * v[1] + m[2, 2] * v[2] }; }
        static string DeepP7(double[] k)
        {
            StringBuilder b = new StringBuilder("p 7");
            foreach (double v in k) b.Append(' ').Append(((int)Math.Round(Math.Max(0.5, Math.Min(2.0, v)) * 1e6)).ToString(CultureInfo.InvariantCulture));
            return b.ToString();
        }

        void CalDeep(List<string> report)
        {
            string ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "MediaPlayer", "clipguard.ini");
            bool val = Native.ReadIni(ini, "MediaPlayer", "LaserDevice", "0").Trim() == "1";
            string who = val ? "Valerion" : "TITAN", iniKey = val ? "DeepFixValerion" : "DeepFixTitan";
            string ip = Native.ReadIni(ini, "MediaPlayer", val ? "ValerionFoundIp" : "TitanFoundIp", "").Trim();
            string key = Native.ReadIni(ini, "MediaPlayer", val ? "LaserAppKeyV" : "LaserAppKey", "").Trim();
            if (ip.Length == 0 || key.Length == 0) throw new CalStop("Stopped: the player hasn't found or paired the " + who + " (Settings, Laser projector) yet.");
            // 2.259.0:
            // two runs with the same method. Color shift correction (calMode 4): 1.5x 2x 3x 4x 5x 6x 7x 8x 10x 12x (2.260.0: 5x and 7x added),
            // kept in ColorFixTitan / ColorFixValerion (30 factors; 2.259.0's 24 are still read). Deep dimming color correction (calMode 3), as before: 8x 12x 16x 20x, kept in DeepFixTitan /
            // DeepFixValerion (12). Each run also writes its 8x and 12x into the other one's key when that exists. The programs (TITAN app 29,
            // Valerion 107) take all ten levels in one p 7 (ShiftFix.Compose; levels never read are filled as the programs did before).
            bool shift = calMode == 4;
            string what = CalRunNames[calMode], colorKey = val ? "ColorFixValerion" : "ColorFixTitan";
            int[] lv = shift ? new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 } : new[] { 7, 9, 10, 11 };   // 2.260.0: 5x and 7x added (ShiftFix.X has twelve levels)   // the levels of this run, in ShiftFix.X
            int nLev = lv.Length;
            double[] cf0 = ShiftFix.ParseColor(Native.ReadIni(ini, "MediaPlayer", colorKey, ""));
            double[] dp0 = ShiftFix.Parse(Native.ReadIni(ini, "MediaPlayer", iniKey, ""), 12) ?? ShiftFix.Parse(Native.ReadIni(ini, "MediaPlayer", iniKey, ""), 6);
            double[] prev = ShiftFix.Compose(cf0, dp0);
            if (prev == null) { prev = new double[36]; for (int i = 0; i < 36; i++) prev[i] = 1; }
            csv.AppendFormat(CultureInfo.InvariantCulture, "# {0}: {1} at {2}; before {3}\n", what.ToLowerInvariant(), who, ip, string.Join(",", Array.ConvertAll(prev, x => x.ToString("0.0000", CultureInfo.InvariantCulture))));
            Status("Connecting to the " + who + "'s DBLE+ / EBL+ program...");
            using (DeepLaser L = new DeepLaser(ip, key, val))
            {
                int need = L.Valerion ? 108 : 30;   // 2.259.0: ten levels in one p 7   // 2.258.0: the Valerion's 106 (16x / 20x, twelve factors)   // 2.255.0: the ones that save nothing on the projector; 2.257.0: the TITAN's 28 (down to 20x, twelve factors)
                if (L.Valerion != val) throw new CalStop("Stopped: the player is set to the " + who + " but the program that answered is the " + (L.Valerion ? "Valerion" : "TITAN") + "'s.");
                if (L.Version < need) throw new CalStop("Stopped: the " + who + "'s program is version " + L.Version + "; this needs " + need + ". The player updates it when it connects: close calibration, let the player connect, then run this again.");
                bool took = false, saved = false;
                try
                {
                    Status("Taking the laser (about 7 s)...");
                    string a = L.Cmd("p 1");
                    if (a == null || !a.StartsWith("OK")) throw new CalStop("Stopped: the " + who + " didn't let the meter take the laser (" + (a ?? "no answer") + ").");
                    took = true;
                    double[] K = (double[])prev.Clone();   // all ten levels; the ones this run doesn't read stay as they were
                    L.Must(DeepP7(K), "the start");
                    L.Must("p 5 1000000", "full laser");
                    Status("Reading the full-laser white...");
                    MReading wf = CalRead("deep_white_full", 255, 255, 255, 2.0, 3);
                    if (!wf.Ok) throw new CalStop("Stopped: no reading on the full-laser white (" + wf.Error + ").");
                    double[] uf = DeepUv(wf);
                    double[] shares = new double[nLev]; string[] names = new string[nLev];
                    for (int i = 0; i < nLev; i++) { shares[i] = 1.0 / ShiftFix.X[lv[i]]; names[i] = ShiftFix.X[lv[i]].ToString("0.#", CultureInfo.InvariantCulture) + "x"; }
                    double[] duvStart = new double[nLev], duvBest = new double[nLev], yBest = new double[nLev];
                    int[] atFloor = new int[nLev];   // 2.255.0: Valerion: the lasers (bit 0 red, 1 green, 2 blue) that sat at their lowest current in a round
                    for (int si = 0; si < nLev; si++)
                    {
                        double s = shares[si];
                        for (int c = 0; c < 3; c++) K[lv[si] * 3 + c] = 1;
                        L.Must(DeepP7(K), names[si] + " (no correction)");
                        L.Must("p 5 " + ((int)Math.Round(s * 1e6)).ToString(CultureInfo.InvariantCulture), "the laser to " + names[si]);
                        Status("Reading red, green and blue at " + names[si] + "...");
                        MReading pr = CalRead("deep_r_" + names[si], 255, 0, 0, 2.0, 2), pg = CalRead("deep_g_" + names[si], 0, 255, 0, 2.0, 2), pb = CalRead("deep_b_" + names[si], 0, 0, 255, 2.0, 2);
                        if (!pr.Ok || !pg.Ok || !pb.Ok) throw new CalStop("Stopped: no reading on " + (!pr.Ok ? "red" : !pg.Ok ? "green" : "blue") + " at " + names[si] + " (" + (!pr.Ok ? pr.Error : !pg.Ok ? pg.Error : pb.Error) + "). It may be too dark there for the meter. Nothing was saved.");   // 2.257.0: which colour, and the meter's own words
                        double[,] mi = DeepInv(new double[,] { { pr.X, pg.X, pb.X }, { pr.Y, pg.Y, pb.Y }, { pr.Z, pg.Z, pb.Z } });
                        if (mi == null) throw new CalStop("Stopped: the red, green and blue readings at " + names[si] + " didn't work out.");
                        csv.AppendFormat(CultureInfo.InvariantCulture, "# deep {0}: R {1:0.0000} {2:0.0000} {3:0.0000}  G {4:0.0000} {5:0.0000} {6:0.0000}  B {7:0.0000} {8:0.0000} {9:0.0000}\n",
                            names[si], pr.X, pr.Y, pr.Z, pg.X, pg.Y, pg.Z, pb.X, pb.Y, pb.Z);
                        double[] kk = { 1, 1, 1 }, kPrev = null, rmPrev = null, bestK = { 1, 1, 1 };
                        double y0 = 0, best = 9;
                        for (int round = 0; round <= 3; round++)
                        {
                            for (int c = 0; c < 3; c++) K[lv[si] * 3 + c] = kk[c];
                            L.Must(DeepP7(K), names[si] + " round " + round + " (its correction)");
                            Status(what + " at " + names[si] + ": round " + round + " of 3...");
                            MReading w = CalRead("deep_w_" + names[si] + "_" + round, 255, 255, 255, 2.0, 3);
                            if (!w.Ok) throw new CalStop("Stopped: no reading on white at " + names[si] + ".");
                            double[] u = DeepUv(w);
                            double duv = Math.Sqrt((u[0] - uf[0]) * (u[0] - uf[0]) + (u[1] - uf[1]) * (u[1] - uf[1]));
                            if (round == 0) { y0 = w.Y; duvStart[si] = duv; }
                            if (duv < best) { best = duv; bestK = (double[])kk.Clone(); yBest[si] = w.Y; }
                            {   // 2.255.0: still holding after the reading (an answer that is not OK stops the run); the Valerion's lowest currents
                                string[] sq = L.Must("p 2", names[si] + " round " + round + " (the laser's state)").Split(' ');
                                int fb;
                                if (L.Valerion && sq.Length > 14 && int.TryParse(sq[14], out fb) && fb > 0)
                                {
                                    atFloor[si] |= fb;
                                    csv.AppendFormat(CultureInfo.InvariantCulture, "# deep {0} round {1}: at the lowest current:{2}{3}{4}\n", names[si], round, (fb & 1) != 0 ? " red" : "", (fb & 2) != 0 ? " green" : "", (fb & 4) != 0 ? " blue" : "");
                                }
                            }
                            csv.AppendFormat(CultureInfo.InvariantCulture, "# deep {0} round {1}: k {2:0.0000} {3:0.0000} {4:0.0000}  {5:0.000} nits  off the full white {6:0.0000} u'v'\n", names[si], round, kk[0], kk[1], kk[2], w.Y, duv);
                            if (round == 3) break;
                            double sc = y0 / wf.Y;
                            double[] rm = DeepMul(mi, new[] { w.X, w.Y, w.Z }), rt = DeepMul(mi, new[] { wf.X * sc, wf.Y * sc, wf.Z * sc });
                            double[] kn = (double[])kk.Clone();
                            for (int c = 0; c < 3; c++)
                            {
                                if (!(rm[c] > 1e-6 && rt[c] > 0)) continue;
                                double slope = kPrev != null && Math.Abs(kk[c] - kPrev[c]) > 0.003 ? (rm[c] - rmPrev[c]) / (kk[c] - kPrev[c]) : double.NaN;
                                double next = slope > 1e-6 ? kk[c] + (rt[c] - rm[c]) / slope : kk[c] * rt[c] / rm[c];
                                kn[c] = Math.Max(0.5, Math.Min(2.0, next));   // 2.255.0: the program's own range (what p 7 takes); the meter's 0.6-1.6 is gone
                            }
                            kPrev = (double[])kk.Clone(); rmPrev = (double[])rm.Clone(); kk = kn;
                        }
                        for (int c = 0; c < 3; c++) K[lv[si] * 3 + c] = bestK[c];
                        duvBest[si] = best;
                        csv.AppendFormat(CultureInfo.InvariantCulture, "# deep {0} kept: k {1:0.0000} {2:0.0000} {3:0.0000}  off the full white {4:0.0000} u'v' (was {5:0.0000})\n", names[si], bestK[0], bestK[1], bestK[2], best, duvStart[si]);
                    }
                    // what is kept: this run's levels in its own key; its 8x and 12x also in the other run's key when that exists (the last run decides those two)
                    double[] cfN = cf0, dpN = dp0;
                    if (shift)
                    {
                        cfN = new double[30]; Array.Copy(K, 0, cfN, 0, 30);
                        if (dpN != null) { dpN = (double[])dpN.Clone(); Array.Copy(K, 21, dpN, 0, 3); Array.Copy(K, 27, dpN, 3, 3); }
                    }
                    else
                    {
                        dpN = new double[12]; Array.Copy(K, 21, dpN, 0, 3); Array.Copy(K, 27, dpN, 3, 3); Array.Copy(K, 30, dpN, 6, 6);
                        if (cfN != null) { cfN = (double[])cfN.Clone(); Array.Copy(K, 21, cfN, 21, 3); Array.Copy(K, 27, cfN, 27, 3); }
                    }
                    L.Must(DeepP7(ShiftFix.Compose(cfN, dpN)), "the correction kept");
                    if (cfN != null) Native.WritePrivateProfileString("MediaPlayer", colorKey, ShiftFix.Text(cfN), ini);
                    if (dpN != null) Native.WritePrivateProfileString("MediaPlayer", iniKey, ShiftFix.Text(dpN), ini);
                    saved = true;
                    report.Add(what + " (" + who + "): saved in the player's settings (clipguard.ini), the best round of each kept.");
                    for (int si = 0; si < nLev; si++)
                        report.Add(string.Format(CultureInfo.InvariantCulture, "  {0}: white off the full-laser white {1:0.0000} -> {2:0.0000} u'v'   (red x{3:0.000}, green x{4:0.000}, blue x{5:0.000})",
                            names[si], duvStart[si], duvBest[si], K[lv[si] * 3], K[lv[si] * 3 + 1], K[lv[si] * 3 + 2]));
                    string[] lasers = { "red", "green", "blue" };
                    for (int si = 0; si < nLev; si++)   // 2.255.0: the light read at the level against the full-laser white, for the round kept
                        report.Add(string.Format(CultureInfo.InvariantCulture, "  {0}: {1:0.0}% of the full-laser light (asked for {2:0.0}%)", names[si], 100.0 * yBest[si] / wf.Y, 100.0 * shares[si]));
                    for (int si = 0; si < nLev; si++)
                        for (int c = 0; c < 3; c++)
                        {
                            double kv = K[lv[si] * 3 + c];
                            if (kv <= 0.5 + 1e-9 || kv >= 2.0 - 1e-9) report.Add(string.Format(CultureInfo.InvariantCulture, "  {0}: {1} ended at x{2:0.0}, the edge of what the correction can be (0.5 to 2.0).", names[si], lasers[c], kv));
                            if ((atFloor[si] & (1 << c)) != 0) report.Add("  " + names[si] + ": " + lasers[c] + " sat at its lowest current in a round (the Valerion's currents go no lower).");
                        }
                    report.Add("The 3D LUT was not changed.");
                }
                finally
                {
                    if (!saved) { try { L.Cmd(DeepP7(prev)); } catch (Exception) { } }
                    if (took)
                    {
                        try { L.Cmd("p 0"); } catch (Exception) { }
                        if (!val) { try { L.Cmd("d 172 0"); } catch (Exception) { } }   // the TITAN app turns DBLE on when it gives back: off again for calibration
                    }
                }
            }
        }

        // Target XYZ (relative: white = 1 in Y, D65) for an 8-bit RGB, for the chosen gamma and space.
        double[] CalTarget(int r, int g, int b, double yBlack)
        {
            double[,] M = Cal.RgbToXyz(calSpace == 0 ? Cal.P709 : Cal.P2020, Cal.D65);
            double[] v = { r / 255.0, g / 255.0, b / 255.0 };
            double[] lin = new double[3];
            if (calGamma == 2)
            {
                double lb = Math.Max(yBlack, 0), w = 1.0;
                double a = Math.Pow(Math.Pow(w, 1 / 2.4) - Math.Pow(lb, 1 / 2.4), 2.4);
                double bb = Math.Pow(lb, 1 / 2.4) / (Math.Pow(w, 1 / 2.4) - Math.Pow(lb, 1 / 2.4));
                for (int k = 0; k < 3; k++) lin[k] = a * Math.Pow(Math.Max(v[k] + bb, 0), 2.4);
                return Cal.Mul(M, lin);
            }
            double gam = calGamma == 0 ? 2.2 : 2.4;
            for (int k = 0; k < 3; k++) lin[k] = (1 - yBlack) * Math.Pow(v[k], gam);
            double[] X = Cal.Mul(M, lin);
            for (int k = 0; k < 3; k++) X[k] += yBlack * Cal.D65[k];
            return X;
        }

        // The measured colour, adapted from your white to D65 (Bradford, as the
        // LUT's relative mapping does), against the target (1.4.1; 1.4 scaled XYZ,
        // which overstated saturated colours when white is away from D65).
        double CalDe(double[] meas, double[] white, int r, int g, int b, double yBlack)
        {
            double[] Wn = { white[0] / white[1], 1, white[2] / white[1] };
            double[] Xn = { meas[0] / white[1], meas[1] / white[1], meas[2] / white[1] };
            return Cal.DE2000(Cal.Lab(CalTarget(r, g, b, yBlack), Cal.D65), Cal.Lab(Cal.Bradford(Xn, Wn, Cal.D65), Cal.D65));
        }

        static List<CalPatch> CalCheckPatches()
        {
            List<CalPatch> l = new List<CalPatch>();
            for (int i = 0; i <= 10; i++) { int v = (int)Math.Round(i * 25.5); l.Add(new CalPatch { Name = "Grey " + (i * 10) + "%", R = v, G = v, B = v }); }
            l.Add(new CalPatch { Name = "Red", R = 255 }); l.Add(new CalPatch { Name = "Green", G = 255 }); l.Add(new CalPatch { Name = "Blue", B = 255 });
            l.Add(new CalPatch { Name = "Cyan", G = 255, B = 255 }); l.Add(new CalPatch { Name = "Magenta", R = 255, B = 255 }); l.Add(new CalPatch { Name = "Yellow", R = 255, G = 255 });
            l.Add(new CalPatch { Name = "Red 75%", R = 191 }); l.Add(new CalPatch { Name = "Green 75%", G = 191 }); l.Add(new CalPatch { Name = "Blue 75%", B = 191 });
            l.Add(new CalPatch { Name = "Light skin", R = 194, G = 150, B = 130 }); l.Add(new CalPatch { Name = "Dark skin", R = 115, G = 82, B = 68 });
            l.Add(new CalPatch { Name = "Medium skin", R = 166, G = 118, B = 96 });
            l.Add(new CalPatch { Name = "Sky blue", R = 98, G = 122, B = 157 }); l.Add(new CalPatch { Name = "Foliage", R = 87, G = 108, B = 67 });
            l.Add(new CalPatch { Name = "Orange", R = 214, G = 126, B = 44 }); l.Add(new CalPatch { Name = "Purple", R = 94, G = 60, B = 108 });
            return l;
        }

        static string RunTool(string exe, string args, string dir, int timeoutMs)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WorkingDirectory = dir;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                string so = "";
                Thread t = new Thread(() => { try { so = p.StandardOutput.ReadToEnd(); } catch (Exception) { } });
                t.IsBackground = true; t.Start();
                // 2.261.0: the tool's errors are read on a thread too. They were read here to their end first,
                // which waits for the tool to close: a tool that hung never reached the time limit below.
                string se = "";
                Thread t2 = new Thread(() => { try { se = p.StandardError.ReadToEnd(); } catch (Exception) { } });
                t2.IsBackground = true; t2.Start();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch (Exception) { } throw new Exception(Path.GetFileName(exe) + " took too long"); }
                t.Join(5000); t2.Join(5000);
                if (p.ExitCode != 0) throw new Exception(Path.GetFileName(exe) + " failed: " + (se + " " + so).Trim().Replace("\n", " "));
                return so + se;
            }
        }

        // ---- the run ----------------------------------------------------------------
        // 2.158.1: the newest work folder of this projector's runs that has its readings
        string CalLastWork(string file)
        {
            try
            {
                string dir = Path.Combine(appDir, "cal");
                if (!Directory.Exists(dir)) return null;
                string best = null;
                foreach (string d in Directory.GetDirectories(dir, file + "_*"))
                {
                    string n = Path.GetFileName(d), st = n.Substring(file.Length + 1);
                    if (st.Length != 17 || st[10] != '_' || !File.Exists(Path.Combine(d, "display.ti3"))) continue;   // yyyy-MM-dd_HHmmss
                    if (best == null || string.CompareOrdinal(n, Path.GetFileName(best)) > 0) best = d;
                }
                return best;
            }
            catch (Exception) { return null; }
        }

        // 2.158.1: a run's .ti3 back to its patches (8-bit) and readings (cd/m2, as measured)
        static void CalLoadTi3(string text, List<int[]> pts, List<double[]> xyz, out double[] white)
        {
            white = new double[3];
            bool data = false;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("LUMINANCE_XYZ_CDM2", StringComparison.Ordinal))
                {
                    string[] v = line.Substring(18).Trim().Trim('"').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int k = 0; k < 3 && k < v.Length; k++) double.TryParse(v[k], NumberStyles.Float, CultureInfo.InvariantCulture, out white[k]);
                    continue;
                }
                if (line == "BEGIN_DATA") { data = true; continue; }
                if (line == "END_DATA") { data = false; continue; }
                if (!data) continue;
                string[] f = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 7) continue;
                double[] n = new double[6];
                bool ok = true;
                for (int k = 0; k < 6; k++) ok &= double.TryParse(f[k + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out n[k]);
                if (!ok) continue;
                pts.Add(new[] { (int)Math.Round(n[0] * 2.55), (int)Math.Round(n[1] * 2.55), (int)Math.Round(n[2] * 2.55) });
                xyz.Add(new[] { n[3] * white[1] / 100, n[4] * white[1] / 100, n[5] * white[1] / 100 });
            }
        }

        // 2.158.1: readings that break their colour ramp. Along each line of the 7-level cube
        // where one channel rises (the others fixed), the reading (Y, or Z for blue) follows that
        // channel's usual shape (the middle of all its lines), scaled to the line. Each point is
        // compared with the line fitted without it; up to two per line that sit off by more than
        // 10% of the line's rise are kept. Greys: each against its neighbours (power law).
        static List<int> CalGuard(List<int[]> pts, List<double[]> xyz, double[] W)
        {
            HashSet<int> bad = new HashSet<int>();
            Dictionary<int, int> at = new Dictionary<int, int>();
            for (int i = 0; i < pts.Count; i++) if (xyz[i] != null) at[(pts[i][0] << 16) | (pts[i][1] << 8) | pts[i][2]] = i;
            int[] lv = new int[7];
            for (int k = 0; k < 7; k++) lv[k] = (int)Math.Round(k * 42.5);
            List<int[]>[] lines = { new List<int[]>(), new List<int[]>(), new List<int[]>() };
            for (int c = 0; c < 3; c++)
                foreach (int a in lv) foreach (int b in lv)
                {
                    int[] ids = new int[7];
                    bool ok = true;
                    for (int k = 0; k < 7 && ok; k++)
                    {
                        int r = c == 0 ? lv[k] : a, g = c == 1 ? lv[k] : (c == 0 ? a : b), bl = c == 2 ? lv[k] : b;
                        int id;
                        ok = at.TryGetValue((r << 16) | (g << 8) | bl, out id);
                        ids[k] = id;
                    }
                    if (ok) lines[c].Add(ids);
                }
            for (int c = 0; c < 3; c++)
            {
                int comp = c == 2 ? 2 : 1;
                // the channel's usual shape
                double[] shape = new double[7];
                for (int k = 0; k < 7; k++)
                {
                    List<double> v = new List<double>();
                    foreach (int[] ids in lines[c])
                    {
                        double y0 = xyz[ids[0]][comp], span = xyz[ids[6]][comp] - y0;
                        if (span > 1e-9) v.Add((xyz[ids[k]][comp] - y0) / span);
                    }
                    if (v.Count == 0) { shape = null; break; }
                    v.Sort();
                    shape[k] = v[v.Count / 2];
                }
                if (shape == null) continue;
                double floor = 0.002 * Math.Max(W[comp], 1e-9);
                foreach (int[] ids in lines[c])
                {
                    double[] y = new double[7];
                    for (int k = 0; k < 7; k++) y[k] = xyz[ids[k]][comp];
                    bool[] outp = new bool[7];
                    for (int it = 0; it < 2; it++)
                    {
                        int worst = -1; double wr = 0, wd = 0;
                        for (int k = 0; k < 7; k++)
                        {
                            if (outp[k]) continue;
                            double sx = 0, sy = 0, sxx = 0, sxy = 0; int m = 0;
                            for (int j = 0; j < 7; j++) if (j != k && !outp[j]) { sx += shape[j]; sy += y[j]; sxx += shape[j] * shape[j]; sxy += shape[j] * y[j]; m++; }
                            double den = m * sxx - sx * sx;
                            if (m < 3 || Math.Abs(den) < 1e-12) continue;
                            double a = (m * sxy - sx * sy) / den, b0 = (sy - a * sx) / m;
                            if (a <= 1e-9) continue;
                            double d = Math.Abs(y[k] - (a * shape[k] + b0)), r = d / a;
                            if (r > wr) { worst = k; wr = r; wd = d; }
                        }
                        if (worst < 0 || wr <= 0.10 || wd <= floor) break;
                        outp[worst] = true;
                        bad.Add(ids[worst]);
                    }
                }
            }
            // greys, darkest left out (noise), white is read on its own
            List<int> gr = new List<int>();
            for (int i = 0; i < pts.Count; i++) if (xyz[i] != null && pts[i][0] == pts[i][1] && pts[i][1] == pts[i][2]) gr.Add(i);
            gr.Sort((p, q) => pts[p][0].CompareTo(pts[q][0]));
            int kb; double yk = at.TryGetValue(0, out kb) ? xyz[kb][1] : 0;
            for (int j = 1; j + 1 < gr.Count; j++)
            {
                int v0 = pts[gr[j - 1]][0], v1 = pts[gr[j]][0], v2 = pts[gr[j + 1]][0];
                if (v1 < 32) continue;
                double y0 = xyz[gr[j - 1]][1] - yk, y1 = xyz[gr[j]][1] - yk, y2 = xyz[gr[j + 1]][1] - yk;
                if (y0 <= 0 || y2 <= 0) continue;
                double t = (Math.Log(v1) - Math.Log(v0)) / (Math.Log(v2) - Math.Log(v0));
                double pred = Math.Exp(Math.Log(y0) + (Math.Log(y2) - Math.Log(y0)) * t);
                if (Math.Abs(y1 - pred) > 0.10 * pred && Math.Abs(y1 - pred) > 0.002 * W[1]) bad.Add(gr[j]);
            }
            List<int> l = new List<int>(bad);
            l.Sort();
            return l;
        }

        // 2.160.0: the gamma of one grey step: its level above black over white's, against the signal
        static double CalGammaAt(double y, double yW, double yK, int v)
        {
            double r = (y - yK) / (yW - yK);
            if (!(r > 0) || !(yW > yK) || v <= 0 || v >= 255) return double.NaN;
            return Math.Log(r) / Math.Log(v / 255.0);
        }

        // 2.160.1: the target's gamma at a signal level: 2.2 / 2.4 flat, BT.1886 from the black level
        double CalTargetGamma(double v, double yBlack)
        {
            if (calGamma != 2) return calGamma == 0 ? 2.2 : 2.4;
            double lb = Math.Max(yBlack, 0);
            double a = Math.Pow(1 - Math.Pow(lb, 1 / 2.4), 2.4);
            double bb = Math.Pow(lb, 1 / 2.4) / (1 - Math.Pow(lb, 1 / 2.4));
            double l = a * Math.Pow(v + bb, 2.4), l0 = a * Math.Pow(bb, 2.4), l1 = a * Math.Pow(1 + bb, 2.4);
            return Math.Log((l - l0) / (l1 - l0)) / Math.Log(v);
        }

        // 2.160.1: the gamma check's screen: the gamma per step as lines (yellow now, blue the last
        // run, white dashed the target), the values beside the points, the text under the graph
        static Bitmap CalGammaCanvas(int W, int H, double[] now, double[] was, double[] tgt, string title, string l1, string l2, string l3)
        {
            Bitmap bm = new Bitmap(W, H);
            using (Graphics g = Graphics.FromImage(bm))
            using (Font ft = new Font("Segoe UI", Math.Max(14, H / 40f), FontStyle.Bold))
            using (Font fa = new Font("Segoe UI", Math.Max(10, H / 72f)))
            using (Font fv = new Font("Segoe UI", Math.Max(10, H / 66f), FontStyle.Bold))
            using (Font fs = new Font("Segoe UI", Math.Max(11, H / 58f)))
            using (SolidBrush soft = new SolidBrush(Color.FromArgb(200, 200, 200)))
            {
                g.Clear(Color.Black);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                float gx = W * 0.12f, gw = W * 0.76f, gy = H * 0.14f, gh = H * 0.56f;
                const double gMin = 1.0, gMax = 3.0;
                Func<int, float> X = q => gx + gw * (q - 1) / 8f;
                Func<double, float> Y = v => gy + gh * (float)((gMax - Math.Max(gMin, Math.Min(gMax, v))) / (gMax - gMin));
                SizeF ts = g.MeasureString(title, ft);
                g.DrawString(title, ft, Brushes.White, (W - ts.Width) / 2f, H * 0.04f);
                using (Pen grid = new Pen(Color.FromArgb(70, 72, 80), Math.Max(1, H / 1080f)))
                {
                    for (int k = 0; k <= 8; k++)
                    {
                        double v = gMin + k * 0.25;
                        g.DrawLine(grid, gx, Y(v), gx + gw, Y(v));
                        if (k % 2 == 0) { string t = v.ToString("0.0", CultureInfo.InvariantCulture); SizeF z = g.MeasureString(t, fa); g.DrawString(t, fa, soft, gx - z.Width - W * 0.008f, Y(v) - z.Height / 2f); }
                    }
                    for (int q = 1; q <= 9; q++)
                    {
                        g.DrawLine(grid, X(q), gy, X(q), gy + gh);
                        string t = (q * 10) + "%"; SizeF z = g.MeasureString(t, fa);
                        g.DrawString(t, fa, soft, X(q) - z.Width / 2f, gy + gh + H * 0.01f);
                    }
                }
                float lw = Math.Max(3, H / 300f);
                // the target: white, dashed
                using (Pen tp = new Pen(Color.White, Math.Max(2, H / 540f)) { DashStyle = DashStyle.Dash })
                    for (int q = 1; q < 9; q++) g.DrawLine(tp, X(q), Y(tgt[q]), X(q + 1), Y(tgt[q + 1]));
                Action<double[], Color, bool> line = (d, c, label) =>
                {
                    if (d == null) return;
                    using (Pen outl = new Pen(Color.White, lw + Math.Max(2, H / 540f) * 2) { LineJoin = LineJoin.Round })
                    using (Pen pc = new Pen(c, lw) { LineJoin = LineJoin.Round })
                    {
                        for (int q = 1; q < 9; q++) if (!double.IsNaN(d[q]) && !double.IsNaN(d[q + 1])) g.DrawLine(outl, X(q), Y(d[q]), X(q + 1), Y(d[q + 1]));
                        for (int q = 1; q < 9; q++) if (!double.IsNaN(d[q]) && !double.IsNaN(d[q + 1])) g.DrawLine(pc, X(q), Y(d[q]), X(q + 1), Y(d[q + 1]));
                    }
                    float r = lw * 1.8f;
                    using (SolidBrush cb = new SolidBrush(c))
                    using (Pen wp = new Pen(Color.White, Math.Max(2, H / 540f)))
                        for (int q = 1; q <= 9; q++)
                        {
                            if (double.IsNaN(d[q])) continue;
                            g.FillEllipse(cb, X(q) - r, Y(d[q]) - r, 2 * r, 2 * r);
                            g.DrawEllipse(wp, X(q) - r, Y(d[q]) - r, 2 * r, 2 * r);
                            if (!label) continue;
                            string t = d[q].ToString("0.00", CultureInfo.InvariantCulture);
                            SizeF z = g.MeasureString(t, fv);
                            float ty = Y(d[q]) - z.Height - r * 1.2f;
                            if (d[q] > gMax || d[q] < gMin) t += d[q] > gMax ? " (above)" : " (below)";
                            using (SolidBrush bg = new SolidBrush(Color.FromArgb(200, 0, 0, 0))) g.FillRectangle(bg, X(q) - z.Width / 2f, ty, z.Width, z.Height);
                            g.DrawString(t, fv, cb, X(q) - z.Width / 2f, ty);
                        }
                };
                line(was, Color.FromArgb(55, 115, 255), false);
                line(now, Color.FromArgb(255, 212, 0), true);
                float ly = gy + gh + H * 0.06f, lh = H / 26f;
                using (SolidBrush yb = new SolidBrush(Color.FromArgb(255, 212, 0)))
                    g.DrawString(l1, fs, yb, gx, ly);
                using (SolidBrush bb = new SolidBrush(Color.FromArgb(120, 165, 255)))
                    g.DrawString(l2, fs, bb, gx, ly + lh);
                g.DrawString(l3, fs, soft, gx, ly + lh * 2);
            }
            return bm;
        }

        static string CalGammaText(double[] g)
        {
            StringBuilder b = new StringBuilder();
            for (int q = 1; q <= 9; q++)
                b.Append(q > 1 ? "   " : "").Append(q * 10).Append("% ").Append(double.IsNaN(g[q]) ? "-" : g[q].ToString("0.00", CultureInfo.InvariantCulture));
            return b.ToString();
        }

        // 2.160.0: a run's raw gamma at 10%..90% from its .ti3 greys (between steps: in line)
        static double[] CalGammaFromTi3(string path)
        {
            try
            {
                List<int[]> pts = new List<int[]>(); List<double[]> xyz = new List<double[]>(); double[] wt;
                CalLoadTi3(File.ReadAllText(path), pts, xyz, out wt);
                SortedDictionary<int, double> grey = new SortedDictionary<int, double>();
                for (int i = 0; i < pts.Count; i++)
                    if (xyz[i] != null && pts[i][0] == pts[i][1] && pts[i][1] == pts[i][2]) grey[pts[i][0]] = xyz[i][1];
                if (!grey.ContainsKey(0) || !grey.ContainsKey(255)) return null;
                List<int> lv = new List<int>(); List<double> gm = new List<double>();
                foreach (KeyValuePair<int, double> kv in grey)
                {
                    double g = CalGammaAt(kv.Value, grey[255], grey[0], kv.Key);
                    if (!double.IsNaN(g)) { lv.Add(kv.Key); gm.Add(g); }
                }
                if (lv.Count < 4) return null;
                double[] r = new double[10];
                for (int q = 1; q <= 9; q++)
                {
                    double v = q * 25.5;
                    int j = 1;
                    while (j < lv.Count - 1 && lv[j] < v) j++;
                    double t = Math.Max(0, Math.Min(1, (v - lv[j - 1]) / (double)(lv[j] - lv[j - 1])));
                    r[q] = gm[j - 1] + (gm[j] - gm[j - 1]) * t;
                }
                return r;
            }
            catch (Exception) { return null; }
        }

        void CalRun()
        {
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture);
            string file = CalFile();
            csv = new StringBuilder();
            List<string> report = new List<string>();
            Spotread sp = new Spotread(clock);
            reader = sp;
            string pdfPath = "", ti3Text = "";
            bool done = false;
            try
            {
                string ccss = CalCcss();
                if (ccss.Length > 0 && !File.Exists(ccss)) throw new CalStop(CalApp.On
                    ? "Stopped: " + Path.GetFileName(ccss) + " was not found in " + Path.GetDirectoryName(ccss) + "."
                    : "Stopped: " + file + ".ccss is not next to ClipGuardMeter.exe. Put the projector's .ccss there, named " + file + ".ccss.");
                Status("Starting the meter...");
                sp.Exe = Spotread.Find(seedIni);
                if (sp.Exe.Length == 0) throw new CalStop("Stopped: ArgyllCMS spotread.exe was not found.");
                string bin = Path.GetDirectoryName(sp.Exe);
                string colprof = Path.Combine(bin, "colprof.exe"), collink = Path.Combine(bin, "collink.exe");
                string refDir = Path.Combine(Path.GetDirectoryName(bin), "ref");
                string srcIcm = Path.Combine(refDir, calSpace == 0 ? "Rec709.icm" : "Rec2020.icm");
                if (!File.Exists(srcIcm)) srcIcm = Path.Combine(bin, Path.GetFileName(srcIcm));   // 2.66.0: the player keeps Argyll's files together
                if (!File.Exists(colprof) || !File.Exists(collink) || !File.Exists(srcIcm)) throw new CalStop("Stopped: Argyll's colprof, collink or " + Path.GetFileName(srcIcm) + " was not found next to spotread.");
                CalStartMeter(sp, ccss, calRefresh == 1);

                csv.AppendFormat(CultureInfo.InvariantCulture, "# ClipGuard Meter auto-cal {0}: {1}, gamma {2}, {3}; ccss {4}; run: {5}; white target {6}; patterns {7}\n", stamp, CalName(), CalGammaNames[calGamma], CalSpaceNames[calSpace], ccss.Length > 0 ? Path.GetFileName(ccss) : "none", CalRunNames[calMode], calWhite == 1 ? "none (by eye)" : CalTargetText(), CalPatternNames[calPatterns]);
                csv.Append("step,scene,bg,patch,box_level,box_area,box_pos,ramp,rep,t_switch,t_start,t_end,ok,X,Y,Z,error\n");

                // 0. aim (1.7): off the screen, no diffuser; live reading on the white window
                calEsc = false;
                calGo.Reset();
                calWaiting = true;
                double bestAim = 0;
                while (!calGo.WaitOne(0))
                {
                    MReading am = sp.Read(30000);
                    string aimLive = am.Ok ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} nits   highest so far {1:0.0}", am.Y, bestAim = Math.Max(bestAim, am.Y)) : "no reading: " + am.Error;
                    Show(Full("aim", 255, 255, 255, "AIM: meter on the tripod pointing at the screen (no diffuser), on the white window.   " + aimLive + "   Enter = done   Esc = stop"));
                }
                calWaiting = false;
                if (calEsc) throw new OperationCanceledException();
                if (calMode >= 3) { CalDeep(report); done = true; goto calDone; }   // 2.254.3: its own run, nothing else

                // 1. dimming off, then white by eye
                if (!CalWait(Full("dimming", 40, 40, 40, CalApp.Dimmed ? "Laser dimming: " + CalApp.DimText + ". Press Enter.   Esc = stop"
                    : (CalApp.DimText.Length > 0 ? "The player couldn't switch it off (" + CalApp.DimText + "). " : "") + "Turn the projector's laser dimming (DBLE / EBL) OFF, then press Enter.   Esc = stop"))) throw new OperationCanceledException();
                if (calMode == 0)   // 2.158.1: a check or a fix leaves the projector as it was for that LUT
                {
                    CalLevelChecks();   // 2.88.6: black and white level checks, with instructions
                    if (calWhite == 0) CalWhitePoint(sp);   // 2.96.0: the perceptual white, with the live balance meter
                    else if (calWhite == 2) { }             // 2.97.0: the LUT sets the white; the projector's stays as it is
                    else if (!CalWait(Full("white_eye", 255, 255, 255, "Adjust the projector's white balance until this white window looks right to you, then press Enter.   Esc = stop"))) throw new OperationCanceledException();
                }
                Status("Reading your white...");
                MReading w = CalRead("white", 255, 255, 255, 1.0, 3);
                if (!w.Ok) throw new CalStop("Stopped: the meter gave no reading on white (" + w.Error + ").");
                MReading bk = CalRead("black", 0, 0, 0, 1.5, 2);
                double[] W = { w.X, w.Y, w.Z };
                double yBlack = bk.Ok ? Math.Max(0, bk.Y / w.Y) : 0;

                // 2.154.1: the primaries check: full red, green and blue read first, shown as x, y and
                // the coverage of BT.2020 / DCI-P3 / BT.709, so a wrong mode or setting shows before
                // the long run. Enter goes on, Esc stops.
                for (int pass = 0; calMode == 0; pass++)
                {
                    if (pass > 0) CalWhiteBlackAgain(ref w, ref bk, W, ref yBlack, "primaries");   // 2.244.7: as the gamma check
                    Status("Reading red, green and blue...");
                    MReading[] pm = { CalRead("prim_r", 255, 0, 0, 1.0, 2), CalRead("prim_g", 0, 255, 0, 1.0, 2), CalRead("prim_b", 0, 0, 255, 1.0, 2) };
                    LutGamut.Prims pc = new LutGamut.Prims();
                    string bad = null;
                    for (int c = 0; c < 3 && bad == null; c++)
                    {
                        if (!pm[c].Ok) { bad = "the meter gave no reading on " + (c == 0 ? "red" : c == 1 ? "green" : "blue") + " (" + pm[c].Error + ")"; break; }
                        double X = pm[c].X - (bk.Ok ? bk.X : 0), Y = pm[c].Y - (bk.Ok ? bk.Y : 0), Z = pm[c].Z - (bk.Ok ? bk.Z : 0), sum = X + Y + Z;
                        if (!(sum > 0) || !(Y > 0)) { bad = "the " + (c == 0 ? "red" : c == 1 ? "green" : "blue") + " reading is too low"; break; }
                        pc.P[c] = new double[] { X / sum, Y / sum, Y / w.Y };
                    }
                    if (bad != null) throw new CalStop("Stopped at the primaries check: " + bad + ".");
                    double ws = w.X + w.Y + w.Z; pc.White = new double[] { w.X / ws, w.Y / ws };
                    double c2020 = LutGamut.Coverage(pc, LutGamut.B2020) * 100, cP3 = LutGamut.Coverage(pc, LutGamut.DciP3) * 100, c709 = LutGamut.Coverage(pc, LutGamut.B709) * 100;
                    csv.AppendFormat(CultureInfo.InvariantCulture, "# primaries check: R {0:0.0000},{1:0.0000} G {2:0.0000},{3:0.0000} B {4:0.0000},{5:0.0000}; coverage xy BT.2020 {6:0.0}% DCI-P3 {7:0.0}% BT.709 {8:0.0}%\n",
                        pc.P[0][0], pc.P[0][1], pc.P[1][0], pc.P[1][1], pc.P[2][0], pc.P[2][1], c2020, cP3, c709);
                    MScene sc = Full("prim_check", 0, 0, 0, string.Format(CultureInfo.InvariantCulture,
                        "Primaries check: BT.2020 {0:0.0}%, DCI-P3 {1:0.0}%, BT.709 {2:0.0}% (xy).   Enter = start the full run   R / Left = read white, black and colours again   Esc = stop", c2020, cP3, c709));
                    sc.Gamut = pc;
                    sc.Window = 0;
                    calAgain = false;
                    if (!CalWait(sc)) throw new OperationCanceledException();
                    if (!calAgain) break;
                }

                // 2.160.0: the gamma check: greys 10% to 90% read raw, the gamma at each step shown
                // next to the last run of this projector, so a changed setting shows before the
                // long run. No pass / fail: Enter goes on, R / Left reads again, Esc stops.
                calGamStart = null;
                Bitmap gPrev = null, gPrev2 = null;
                Size gSz = (Size)Invoke(new Func<Size>(() => ClientSize));
                for (int pass = 0; calMode != 1; pass++)
                {
                    // 2.160.1: a read again reads white and black again too (a setting changed on the
                    // projector changes its white), and the run goes on with those
                    if (pass > 0) CalWhiteBlackAgain(ref w, ref bk, W, ref yBlack, "gamma");
                    Status("Reading greys...");
                    double[] gs = new double[10];
                    for (int q = 1; q <= 9; q++)
                    {
                        int v = (int)Math.Round(q * 25.5);
                        MReading m = CalRead("gam_Grey " + (q * 10) + "%", v, v, v, 0.5, 2);
                        gs[q] = m.Ok ? CalGammaAt(m.Y, w.Y, bk.Ok ? bk.Y : 0, v) : double.NaN;
                    }
                    calGamStart = gs;
                    string nowT = CalGammaText(gs), wasT = null, wasN = null;
                    double[] lg = null;
                    string lastDir = CalLastWork(file);
                    if (lastDir != null)
                    {
                        lg = CalGammaFromTi3(Path.Combine(lastDir, "display.ti3"));
                        if (lg != null) { wasT = CalGammaText(lg); wasN = Path.GetFileName(lastDir).Substring(file.Length + 1); }
                    }
                    csv.Append("# gamma check at start: ").Append(nowT).Append('\n');
                    if (wasT != null) csv.Append("# gamma check, last run ").Append(wasN).Append(": ").Append(wasT).Append('\n');
                    double[] tg = new double[10];
                    for (int q = 1; q <= 9; q++) tg[q] = CalTargetGamma(q * 25.5 / 255.0, yBlack);
                    Bitmap gbm = CalGammaCanvas(gSz.Width, gSz.Height, gs, lg, tg,
                        string.Format(CultureInfo.InvariantCulture, "RAW GAMMA  -  {0}   (white {1:0.0} nits, {2})", CalName(), w.Y, CalPatternNames[calPatterns]),
                        "Yellow = now: " + nowT,
                        wasT != null ? "Blue = last run " + wasN + ": " + wasT : "No earlier run of " + CalName() + " to compare.",
                        "White dashed = target " + CalGammaNames[calGamma] + "          Enter = go on     R / Left = read white, black and greys again     Esc = stop");
                    calAgain = false;
                    bool goOn = CalWait(new MScene { Id = "gamma_check", Canvas = gbm, Patch = -1 });
                    if (gPrev2 != null) gPrev2.Dispose();   // two back: never the one being painted
                    gPrev2 = gPrev; gPrev = gbm;
                    if (!goOn) throw new OperationCanceledException();
                    if (!calAgain) break;
                }

                // 2. profiling patches: a 7-level cube and 33 greys
                List<int[]> pts = new List<int[]>();
                List<double[]> xyz = new List<double[]>();
                if (calMode == 2)
                {
                    // 2.158.1: the last run's readings, scaled to today's white
                    string last = CalLastWork(file);
                    if (last == null) throw new CalStop("Stopped: no earlier run of " + CalName() + " was found to fix (in " + Path.Combine(appDir, "cal") + "). Run a full calibration.");
                    double[] wOld;
                    CalLoadTi3(File.ReadAllText(Path.Combine(last, "display.ti3")), pts, xyz, out wOld);
                    if (pts.Count < 300 || !(wOld[1] > 0)) throw new CalStop("Stopped: the last run's readings (" + last + ") are incomplete. Run a full calibration.");
                    double sw = W[1] / wOld[1];
                    for (int i = 0; i < xyz.Count; i++) if (xyz[i] != null) for (int k = 0; k < 3; k++) xyz[i][k] *= sw;
                    csv.AppendFormat(CultureInfo.InvariantCulture, "# fix: the readings of {0} (white then {1:0.00} nits, now {2:0.00}: scaled by {3:0.0000})\n", Path.GetFileName(last), wOld[1], W[1], sw);
                }
                else if (calMode == 0)
                {
                HashSet<int> seen = new HashSet<int>();
                Action<int, int, int> add = (r, g, b) => { int k = (r << 16) | (g << 8) | b; if (seen.Add(k)) pts.Add(new int[] { r, g, b }); };
                for (int i = 0; i <= 32; i++) { int v = (int)Math.Round(i * 255.0 / 32); add(v, v, v); }
                for (int r = 0; r <= 6; r++) for (int g = 0; g <= 6; g++) for (int b = 0; b <= 6; b++)
                    add((int)Math.Round(r * 42.5), (int)Math.Round(g * 42.5), (int)Math.Round(b * 42.5));
                int failRun = 0;   // 2.88.4: failed patches in a row
                DateTime t0 = DateTime.Now;
                for (int i = 0; i < pts.Count; i++)
                {
                    double per = i > 0 ? (DateTime.Now - t0).TotalSeconds / i : 1.5;
                    Status(string.Format(CultureInfo.InvariantCulture, "Measuring {0}/{1}, about {2:0} min left", i + 1, pts.Count, per * (pts.Count - i) / 60));
                    bool grey = pts[i][0] == pts[i][1] && pts[i][1] == pts[i][2];
                    MReading m = CalRead("p" + i, pts[i][0], pts[i][1], pts[i][2], 0.5, grey ? 3 : 1);   // greys: 3 readings averaged
                    if (!m.Ok) m = CalRead("p" + i + "_again", pts[i][0], pts[i][1], pts[i][2], 0.5, 1);
                    xyz.Add(m.Ok ? new double[] { m.X, m.Y, m.Z } : null);
                    // 2.88.4: the meter stopped answering: stop, never build from part of the readings
                    if (!m.Ok && ++failRun >= 3) throw new CalStop("Stopped at patch " + (i + 1) + " of " + pts.Count + ": the meter stopped answering (" + (m.Error ?? "no reading") + "). Nothing was changed. Unplug the meter, plug it into a back USB port and press C to check it.");
                    if (m.Ok) failRun = 0;
                }
                int nMiss = 0; foreach (double[] x in xyz) if (x == null) nMiss++;
                if (nMiss > pts.Count / 50) throw new CalStop("Stopped: " + nMiss + " of " + pts.Count + " patches had no reading, too many for a good LUT. Nothing was changed. Press C to check the meter, then run it again.");
                }
                int guardN = 0, guardChanged = 0;
                if (calMode != 1)
                {
                    // 2.158.1: readings that break their colour ramp are read twice more and the
                    // middle of the three is kept (the 3 Dec Valerion run: 83% red read like 67%
                    // red once, and the LUT pushed red up from 70% to 95%)
                    List<int> bad = CalGuard(pts, xyz, W);
                    guardN = bad.Count;
                    if (bad.Count > 0) csv.AppendFormat(CultureInfo.InvariantCulture, "# guard: {0} readings break their ramp; reading them again\n", bad.Count);
                    for (int j = 0; j < bad.Count; j++)
                    {
                        int i = bad[j];
                        Status(string.Format(CultureInfo.InvariantCulture, "Reading again {0}/{1} (readings that didn't fit)", j + 1, bad.Count));
                        MReading m2 = CalRead("p" + i + "_guard1", pts[i][0], pts[i][1], pts[i][2], 1.5, 1);
                        MReading m3 = CalRead("p" + i + "_guard2", pts[i][0], pts[i][1], pts[i][2], 1.0, 1);
                        List<double[]> got = new List<double[]>();
                        if (xyz[i] != null) got.Add(xyz[i]);
                        if (m2.Ok) got.Add(new double[] { m2.X, m2.Y, m2.Z });
                        if (m3.Ok) got.Add(new double[] { m3.X, m3.Y, m3.Z });
                        if (got.Count == 0) continue;
                        double[] med = new double[3];
                        for (int k = 0; k < 3; k++)
                        {
                            List<double> v = new List<double>();
                            foreach (double[] g in got) v.Add(g[k]);
                            v.Sort();
                            med[k] = v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
                        }
                        double[] was = xyz[i];
                        bool changed = was == null || Math.Abs(med[1] - was[1]) > 0.03 * Math.Max(Math.Max(med[1], was[1]), 0.002 * W[1]) || Math.Abs(med[2] - was[2]) > 0.03 * Math.Max(Math.Max(med[2], was[2]), 0.002 * W[2]);
                        if (changed) guardChanged++;
                        xyz[i] = med;
                        csv.AppendFormat(CultureInfo.InvariantCulture, "# guard: RGB {0},{1},{2}: Y {3} then {4} {5}: kept {6:0.###} ({7})\n", pts[i][0], pts[i][1], pts[i][2],
                            was != null ? was[1].ToString("0.###", CultureInfo.InvariantCulture) : "none", m2.Ok ? m2.Y.ToString("0.###", CultureInfo.InvariantCulture) : "none", m3.Ok ? m3.Y.ToString("0.###", CultureInfo.InvariantCulture) : "none", med[1], changed ? "changed" : "as before");
                    }
                }

                // 3. build: .ti3 -> colprof -> collink -> .cube
                string cubeWork = null;
                double whiteCost = 0;
                double gamUsed = calGamma == 0 ? 2.2 : 2.4;   // BT.1886: read as 2.4
                double[,] gmM = null, gmI = null; double[] gmY = null;
                Cube cube = null;
                if (calMode != 1)
                {
                Status("Building the LUT (a minute or two)...");
                string work = Path.Combine(appDir, "cal", file + "_" + stamp);
                Directory.CreateDirectory(work);
                StringBuilder ti3 = new StringBuilder();
                ti3.Append("CTI3\n\nDESCRIPTOR \"ClipGuard Meter auto-cal\"\nORIGINATOR \"ClipGuard Meter\"\nDEVICE_CLASS \"DISPLAY\"\nCOLOR_REP \"RGB_XYZ\"\n");
                ti3.AppendFormat(CultureInfo.InvariantCulture, "LUMINANCE_XYZ_CDM2 \"{0:0.######} {1:0.######} {2:0.######}\"\n", W[0], W[1], W[2]);
                ti3.Append("\nNUMBER_OF_FIELDS 7\nBEGIN_DATA_FORMAT\nSAMPLE_ID RGB_R RGB_G RGB_B XYZ_X XYZ_Y XYZ_Z\nEND_DATA_FORMAT\n\n");
                int nOk = 0; foreach (double[] x in xyz) if (x != null) nOk++;
                ti3.Append("NUMBER_OF_SETS " + nOk + "\nBEGIN_DATA\n");
                int id = 1;
                for (int i = 0; i < pts.Count; i++)
                {
                    if (xyz[i] == null) continue;
                    ti3.AppendFormat(CultureInfo.InvariantCulture, "{0} {1:0.####} {2:0.####} {3:0.####} {4:0.######} {5:0.######} {6:0.######}\n",
                        id++, pts[i][0] / 2.55, pts[i][1] / 2.55, pts[i][2] / 2.55, xyz[i][0] / W[1] * 100, xyz[i][1] / W[1] * 100, xyz[i][2] / W[1] * 100);
                }
                ti3.Append("END_DATA\n");
                ti3Text = ti3.ToString();
                File.WriteAllText(Path.Combine(work, "display.ti3"), ti3Text);
                RunTool(colprof, "-qm -aX -r 1.0 -D \"ClipGuard " + CalShortName().Replace("\"", "") + "\" -O display.icc display", work, 15 * 60000);   // -O: Windows Argyll names it .icm otherwise
                string iarg = calGamma == 2 ? "-I B" : (calGamma == 0 ? "-I g:2.2" : "-I g:2.4");
                RunTool(collink, "-qm -G -ir " + iarg + " -3c -r65 \"" + srcIcm + "\" display.icc link.icc", work, 20 * 60000);
                cubeWork = Path.Combine(work, "link.cube");
                if (!File.Exists(cubeWork)) throw new Exception("collink made no .cube");
                // Black and the darkest steps stay as the projector makes them: the
                // correction fades in from about 2% to 25% (by the brightest channel).
                string cubeFinal = Path.Combine(work, "final.cube");
                Cube.BlendDark(cubeWork, cubeFinal, 0.02, 0.25, 0.80, 1.0);   // 2.88.7: and the gamut edge kept native
                cubeWork = cubeFinal;
                double[] kcUsed = null;   // 2.154.0: the white's per-channel scale, for the gamut-mapped LUT too
                if (calWhite == 2)
                {
                    // 2.97.0: the white set by the LUT. From the measured red, green and blue (full and
                    // their steps), each channel's gain in light that puts the projector's white on the
                    // target, the largest at 1 (a LUT can only take light away), then as code values.
                    Func<int, int, int, double[]> at = (r, g, b) => { for (int i = 0; i < pts.Count; i++) if (pts[i][0] == r && pts[i][1] == g && pts[i][2] == b) return xyz[i]; return null; };
                    double[] K = at(0, 0, 0) ?? new double[3];
                    double[][] P = { at(255, 0, 0), at(0, 255, 0), at(0, 0, 255) };
                    if (P[0] == null || P[1] == null || P[2] == null) throw new CalStop("Stopped: the red, green or blue reading is missing, so the LUT can't set the white. Run it again.");
                    double[,] D = new double[3, 3];
                    for (int c = 0; c < 3; c++) for (int k = 0; k < 3; k++) D[k, c] = P[c][k] - K[k];
                    double[] tw = { PerceptualX / PerceptualY, 1, (1 - PerceptualX - PerceptualY) / PerceptualY };
                    double[] gain = Cal.Mul(Cal.Inv(D), tw);
                    double gmax = Math.Max(gain[0], Math.Max(gain[1], gain[2]));
                    if (!(gmax > 0) || gain[0] <= 0 || gain[1] <= 0 || gain[2] <= 0) throw new CalStop("Stopped: the target white is outside what this projector's red, green and blue can make.");
                    double[] kc = new double[3];
                    for (int c = 0; c < 3; c++)
                    {
                        // the channel's own response (its steps against full), as a gamma
                        double sum = 0; int n = 0;
                        foreach (int v in new[] { 85, 128, 170, 212 })   // the cube steps (round(i x 42.5))
                        {
                            int[] rgb = { c == 0 ? v : 0, c == 1 ? v : 0, c == 2 ? v : 0 };
                            double[] m = at(rgb[0], rgb[1], rgb[2]);
                            if (m == null) continue;
                            double lin = (m[1] - K[1]) / (P[c][1] - K[1]);
                            if (lin > 0.001 && lin < 1) { sum += Math.Log(lin) / Math.Log(v / 255.0); n++; }
                        }
                        double gam = n > 0 ? Math.Max(1.6, Math.Min(3.0, sum / n)) : 2.2;
                        kc[c] = Math.Pow(gain[c] / gmax, 1 / gam);
                    }
                    string cubeW = Path.Combine(work, "white.cube");
                    Cube.ScaleOut(cubeWork, cubeW, kc);
                    cubeWork = cubeW;
                    kcUsed = kc;
                    csv.AppendFormat(CultureInfo.InvariantCulture, "# white set by the LUT: gains R {0:0.0000} G {1:0.0000} B {2:0.0000} (code x {3:0.0000} {4:0.0000} {5:0.0000})\n",
                        gain[0] / gmax, gain[1] / gmax, gain[2] / gmax, kc[0], kc[1], kc[2]);
                }
                // 2.155.0: the player's calibration makes one LUT, without the edge fade: the player
                // maps colours the projector can't show onto its measured primaries just before it
                // (BT.709 or BT.2020, whichever the target is). The check goes through the same
                // mapping. Without the player (ClipGuard's own LUTs) the edge fade stays.
                calPrims = LutGamut.FromTi3(ti3Text);
                calGm = CalApp.On && calPrims != null;
                if (calGm)
                {
                    calPrims.Space2020 = calSpace == 1; calPrims.Gamma = gamUsed;
                    LutGamut.Matrices(calPrims, out gmM, out gmI, out gmY);
                    string cubeGm = Path.Combine(work, "gm.cube");
                    LutGamut.BlendNoEdge(Path.Combine(work, "link.cube"), cubeGm, 0.02, 0.25, kcUsed, "ClipGuard: ArgyllCMS LUT, no edge fade (the edge is gamut-mapped by the player), black and near-black left native");
                    cubeWork = cubeGm;
                }
                cube = Cube.Load(cubeWork);
                if (calWhite == 2)
                {
                    // the white through the LUT, measured: the white the check, the report and the levels use
                    double[] ow = cube.Apply(1, 1, 1);
                    MReading wl = CalRead("white_lut", (int)Math.Round(ow[0] * 255), (int)Math.Round(ow[1] * 255), (int)Math.Round(ow[2] * 255), 1.0, 3);
                    if (wl.Ok && wl.Y > 0)
                    {
                        whiteCost = 1 - wl.Y / W[1];
                        W[0] = wl.X; W[1] = wl.Y; W[2] = wl.Z;
                        yBlack = bk.Ok ? Math.Max(0, bk.Y / wl.Y) : yBlack;
                    }
                }
                }
                else
                {
                    // 2.158.1: check only: the LUT this projector already has, as the player uses it
                    string lutDir = CalApp.On ? CalApp.OutDir : Path.GetDirectoryName(seedIni);
                    cubeWork = Path.Combine(lutDir, file + ".cube");
                    if (!File.Exists(cubeWork)) throw new CalStop("Stopped: " + file + ".cube was not found in " + lutDir + ", so there is nothing to check. Run a full calibration.");
                    cube = Cube.Load(cubeWork);
                    calPrims = LutGamut.Read(cubeWork);
                    calGm = CalApp.On && calPrims != null && calPrims.EdgeByMap;
                    if (calPrims != null)
                    {
                        calSpace = calPrims.Space2020 ? 1 : 0;   // the LUT's own target
                        if (Math.Abs(calPrims.Gamma - 2.2) < 0.05) calGamma = 0; else if (calGamma == 0) calGamma = 1;
                        gamUsed = calPrims.Gamma;
                    }
                    if (calGm) LutGamut.Matrices(calPrims, out gmM, out gmI, out gmY);
                    // the white through the LUT: the white the check and the report use
                    double[] ow = cube.Apply(1, 1, 1);
                    MReading wl = CalRead("white_lut", (int)Math.Round(ow[0] * 255), (int)Math.Round(ow[1] * 255), (int)Math.Round(ow[2] * 255), 1.0, 3);
                    if (wl.Ok && wl.Y > 0)
                    {
                        W[0] = wl.X; W[1] = wl.Y; W[2] = wl.Z;
                        yBlack = bk.Ok ? Math.Max(0, bk.Y / wl.Y) : yBlack;
                    }
                    csv.AppendFormat(CultureInfo.InvariantCulture, "# check only: {0} ({1}, gamut-mapped {2})\n", cubeWork, CalSpaceNames[calSpace], calGm ? "yes" : "no");
                }

                // 4. check: before (raw) and after (through the LUT, as the renderer applies it)
                List<CalPatch> chk = CalCheckPatches();
                int chkFail = 0;   // 2.88.4
                for (int i = 0; i < chk.Count; i++)
                {
                    CalPatch p = chk[i];
                    Status(string.Format(CultureInfo.InvariantCulture, "Checking {0}/{1}", i + 1, chk.Count));
                    MReading b0 = CalRead("chk_raw_" + p.Name, p.R, p.G, p.B, 0.5, 3);
                    double[] inp = { p.R / 255.0, p.G / 255.0, p.B / 255.0 };
                    if (calGm) inp = LutGamut.Map(inp, gmM, gmI, gmY, gamUsed, 0.80);   // 2.155.0: as the renderer does
                    double[] o = cube.Apply(inp[0], inp[1], inp[2]);
                    int ar = (int)Math.Round(Math.Max(0, Math.Min(1, o[0])) * 255), ag = (int)Math.Round(Math.Max(0, Math.Min(1, o[1])) * 255), ab = (int)Math.Round(Math.Max(0, Math.Min(1, o[2])) * 255);
                    MReading a0 = CalRead("chk_lut_" + p.Name, ar, ag, ab, 0.5, 3);
                    if (!b0.Ok && !a0.Ok && ++chkFail >= 3) throw new CalStop("Stopped during the check: the meter stopped answering (" + (a0.Error ?? "no reading") + "). The LUT was built but not installed; nothing was changed. Press C to check the meter, then run it again.");
                    if (b0.Ok || a0.Ok) chkFail = 0;
                    if (b0.Ok) { p.Before = new double[] { b0.X, b0.Y, b0.Z }; p.DeBefore = CalDe(p.Before, W, p.R, p.G, p.B, yBlack); }
                    if (a0.Ok) { p.After = new double[] { a0.X, a0.Y, a0.Z }; p.DeAfter = CalDe(p.After, W, p.R, p.G, p.B, yBlack); }
                }
                double sumB = 0, sumA = 0, maxB = 0, maxA = 0; int nb = 0, na = 0;
                foreach (CalPatch p in chk)
                {
                    if (p.Before != null) { sumB += p.DeBefore; maxB = Math.Max(maxB, p.DeBefore); nb++; }
                    if (p.After != null) { sumA += p.DeAfter; maxA = Math.Max(maxA, p.DeAfter); na++; }
                }
                double avgB = sumB / Math.Max(1, nb), avgA = sumA / Math.Max(1, na);
                // 2.155.2: full red, green and blue as measured through the LUT (and the gamut
                // mapping): where the primaries land, less black
                if (calPrims != null)
                {
                    double[][] lp = new double[3][];
                    string[] pn = { "Red", "Green", "Blue" };
                    for (int c = 0; c < 3; c++)
                    {
                        CalPatch q = chk.Find(x => x.Name == pn[c]);
                        if (q == null || q.After == null) { lp = null; break; }
                        double X = q.After[0] - (bk.Ok ? bk.X : 0), Yv = q.After[1] - (bk.Ok ? bk.Y : 0), Z = q.After[2] - (bk.Ok ? bk.Z : 0), sum = X + Yv + Z;
                        if (!(sum > 0)) { lp = null; break; }
                        lp[c] = new double[] { X / sum, Yv / sum };
                    }
                    calPrims.L = lp;
                }
                if (na < chk.Count * 3 / 4) throw new CalStop("Stopped: only " + na + " of " + chk.Count + " check patches were read, so the LUT can't be checked. It was not installed; nothing was changed. Press C to check the meter, then run it again.");   // 2.88.4

                // 5. install for the renderer: <file>.cube + <file>.txt next to clipguard.ini
                // The renderer runs from ClipGuard's working copy of Unplugged
                // (%LOCALAPPDATA%\ClipGuard\Unplugged\filters, next to its clipguard.ini):
                // the LUT goes there. A copy stays next to ClipGuardMeter.exe.
                string iniDir = Path.GetDirectoryName(seedIni);
                string live = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipGuard", "Unplugged", "filters");
                if (CalApp.On) { Directory.CreateDirectory(CalApp.OutDir); iniDir = live = CalApp.OutDir; }   // 2.66.0: the player's Calibration folder
                string desc = string.Format(CultureInfo.InvariantCulture, "{0}, {1} {2}, dE {3:0.0}, {4}", CalShortName(), CalSpaceNames[calSpace], CalGammaNames[calGamma], avgA, DateTime.Now.ToString("d MMM", CultureInfo.InvariantCulture));
                if (calMode != 1)   // 2.158.1: a check changes nothing
                {
                if (!Directory.Exists(live)) throw new CalStop("Stopped: ClipGuard's renderer folder was not found (" + live + "). Start ClipGuard once, then run auto-cal again.");
                File.Copy(cubeWork, Path.Combine(live, file + ".cube"), true);
                File.Copy(cubeWork, Path.Combine(iniDir, file + ".cube"), true);
                // 2.91.0: the measured white and black too, so the player can set its display levels from the LUT
                string levels = string.Format(CultureInfo.InvariantCulture, "white_nits={0:0.0}\nblack_nits={1:0.0000}\n", W[1], yBlack * W[1])
                    + "ccss=" + (ccss.Length > 0 ? Path.GetFileName(ccss) : "none") + "\nmeter=" + calRefresh.ToString(CultureInfo.InvariantCulture) + "\npatterns=" + calPatterns.ToString(CultureInfo.InvariantCulture) + "\n";   // 2.258.0: what this run ran with, for the player's Deep dimming color correction row (0 = normal / 10% window, 1 = refresh / full field)
                string prim = calPrims != null ? LutGamut.Lines(calPrims, calSpace == 1, gamUsed, calGm) : "";   // 2.154.0; 2.155.0: edge=map for the player's LUT
                File.WriteAllText(Path.Combine(live, file + ".txt"), desc + "\n" + levels + prim);
                File.WriteAllText(Path.Combine(iniDir, file + ".txt"), desc + "\n" + levels + prim);
                }

                // 6. report
                pdfPath = Path.Combine(iniDir, "clipguard_" + file + (calMode == 1 ? "_check" : "") + "_" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".pdf");
                CalReport(pdfPath, chk, W, yBlack, avgB, maxB, avgA, maxA, stamp, ccss.Length > 0 ? Path.GetFileName(ccss) : "none (no spectral correction)", MeterName(sp.Exe));
                if (calMode == 1) report.Add("Checked " + file + ".cube as it is (nothing was changed).");
                else if (CalApp.On) report.Add("LUT saved: " + file + ".cube (" + desc + "). Choose it in the player: Picture > Calibration LUT > LUT.");
                else report.Add("LUT saved: " + file + ".cube (" + desc + "). ClipGuard loads it within a few seconds when the menu's LUT row is set to " + (file == "titan" ? "Titan" : "Valerion") + ".");
                if (calMode != 1) report.Add(guardN == 0 ? "All readings fit their colour ramps." : string.Format(CultureInfo.InvariantCulture, "{0} readings didn't fit their colour ramp and were read again; {1} came out different and were corrected.", guardN, guardChanged));   // 2.158.1
                if (calGm) report.Add("Gamut-mapped LUT: the player maps colours the projector can't show just before the LUT (" + CalSpaceNames[calSpace] + " output, Full 3D): a colour slightly too bright for its primaries is dimmed a little, one just outside its colours goes to the nearest edge, and only colours well outside are pulled towards grey. The check went through the same mapping.");   // 2.155.0; 2.158.1
                if (calGamStart != null)   // 2.160.0
                {
                    double[] ge = new double[10];
                    for (int q = 1; q <= 9; q++)
                    {
                        CalPatch gp = chk.Find(x => x.Name == "Grey " + (q * 10) + "%");
                        ge[q] = gp != null && gp.Before != null ? CalGammaAt(gp.Before[1], w.Y, bk.Ok ? bk.Y : 0, gp.R) : double.NaN;
                    }
                    csv.Append("# gamma check at the end (raw check greys): ").Append(CalGammaText(ge)).Append('\n');
                    report.Add("Raw gamma at the start: " + CalGammaText(calGamStart) + ".");
                    report.Add("Raw gamma at the end:   " + CalGammaText(ge) + ".");
                }
                report.Add(string.Format(CultureInfo.InvariantCulture, "Average error: {0:0.0} before, {1:0.0} after. Worst: {2:0.0} before, {3:0.0} after.", avgB, avgA, maxB, maxA));
                if (calWhite == 2) report.Add(string.Format(CultureInfo.InvariantCulture, "White set by the LUT to {4} x {0:0.0000} y {1:0.0000}: {2:0.0} nits ({3:0}% of the projector's own white).", PerceptualX, PerceptualY, W[1], (1 - whiteCost) * 100, CalTargetNames[calTarget]));
                report.Add("Report: " + pdfPath);
                report.Add(CalApp.Dimmed ? "The player turns the laser dimming back on when calibration closes." : "Turn the laser dimming back on for watching.");
                done = true;
            calDone: ;
            }
            catch (CalStop ex) { report.Add(ex.Message); }
            catch (OperationCanceledException) { report.Add("Auto-cal stopped. Nothing was changed."); }
            catch (Exception ex) { report.Add("Auto-cal failed: " + ex.Message + ". Nothing was changed."); }
            finally
            {
                calWaiting = false;
                sp.Dispose();
                Show(new MScene { Id = "idle", Bg = 16, Patch = -1 });
            }

            if (CalApp.On) report.Add("Esc closes calibration and returns to the player.");

            // send: readings, the .ti3 and the report (not the .cube: it is large)
            string summary = string.Join("\n", report.ToArray());
            if (csv != null && csv.Length > 0)
            {
                try
                {
                    string local = Path.Combine(appDir, "meter_" + stamp + ".csv");
                    File.WriteAllText(local, csv.ToString() + "# report: " + summary.Replace("\n", " | ") + "\n");
                    summary += "\n\nSaved as " + local;
                }
                catch (Exception ex) { summary += "\n\nThe readings could not be saved (" + ex.Message + ")."; }
            }
            // 2.97.1: from the player, a stopped or failed run goes straight back to the setup
            if (CalApp.Deep) { SetIdle((done ? CalRunNames[calMode] + " finished.\n\n" : "") + summary + "\n\nEnter = run it again   Esc = close and return to the player"); return; }   // 2.258.0
            if (CalApp.On && !done) { calSetup = true; calRow = 0; SetIdle(summary + "\n\n" + CalSetupText()); return; }
            SetIdle("Auto-cal finished.\n\n" + summary + "\n\nL = auto-cal again   Esc = quit");
        }

        // ---- PDF report -------------------------------------------------------------
        // Colour-blind friendly: blue / yellow / red with white outlines on dark panels.
        static readonly Color CBlue = Color.FromArgb(40, 110, 230), CYellow = Color.FromArgb(240, 200, 30), CRed = Color.FromArgb(220, 40, 40);
        static readonly Color CPanel = Color.FromArgb(40, 40, 46), CGrid = Color.FromArgb(90, 90, 100);
        // 2.154.0: where the measured primaries lie: the xy chart against BT.2020 and BT.709, the
        // readings, and the coverage. Blue = BT.2020, yellow = BT.709, red = the projector,
        // each with a white outline on a dark card.
        void GamutPage(Pdf p, LutGamut.Prims g, Color ink, Color soft, Color card, Color cardText, Color cardSoft)
        {
            p.NewPage();
            double L = 44, R = Pdf.PW - 44, Wd = R - L;
            p.Text(L, 58, 24, "Measured primaries", true, ink);
            p.Text(L, 80, 11, CalName() + "   |   full red, green and blue, less black (raw, before the LUT)", false, soft);
            // chart: x 0..0.8, y 0..0.9
            double cx = L, cy = 100, cw = Wd, chh = 420;
            p.Rect(cx, cy, cw, chh, card, null, 0);
            double px = cx + 46, py = cy + 18, pw = cw - 70, ph = chh - 56;
            double sx = pw / 0.8, sy = ph / 0.9, s = Math.Min(sx, sy);
            pw = 0.8 * s; ph = 0.9 * s;
            Func<double, double> X = v => px + v * s;
            Func<double, double> Y = v => py + ph - v * s;
            Color grid = Color.FromArgb(70, 72, 80);
            for (int i = 0; i <= 8; i++) { p.Line(X(i / 10.0), Y(0), X(i / 10.0), Y(0.9), grid, 0.5, false); p.Text(X(i / 10.0) - 6, Y(0) + 14, 8, (i / 10.0).ToString("0.0", CultureInfo.InvariantCulture), false, cardSoft); }
            for (int i = 0; i <= 9; i++) { p.Line(X(0), Y(i / 10.0), X(0.8), Y(i / 10.0), grid, 0.5, false); p.Text(X(0) - 22, Y(i / 10.0) + 3, 8, (i / 10.0).ToString("0.0", CultureInfo.InvariantCulture), false, cardSoft); }
            p.Text(X(0.4) - 3, Y(0) + 28, 9, "x", false, cardSoft);
            p.Text(X(0) - 40, Y(0.45), 9, "y", false, cardSoft);
            // the spectral locus (CIE 1931 2 degree, every 10 nm 380-700), for orientation
            double[] loc = { 0.1741,0.0050, 0.1738,0.0049, 0.1733,0.0048, 0.1726,0.0048, 0.1714,0.0051, 0.1689,0.0069, 0.1644,0.0109, 0.1566,0.0177, 0.1440,0.0297, 0.1241,0.0578, 0.0913,0.1327,
                0.0454,0.2950, 0.0082,0.5384, 0.0139,0.7502, 0.0743,0.8338, 0.1547,0.8059, 0.2296,0.7543, 0.3016,0.6923, 0.3731,0.6245, 0.4441,0.5547, 0.5125,0.4866, 0.5752,0.4242,
                0.6270,0.3725, 0.6658,0.3340, 0.6915,0.3083, 0.7079,0.2920, 0.7190,0.2809, 0.7260,0.2740, 0.7300,0.2700, 0.7320,0.2680, 0.7334,0.2666, 0.7344,0.2656, 0.7347,0.2653 };
            Color lc = Color.FromArgb(150, 152, 165);
            for (int i = 0; i + 3 < loc.Length; i += 2) p.Line(X(loc[i]), Y(loc[i + 1]), X(loc[i + 2]), Y(loc[i + 3]), lc, 0.8, false);
            p.Line(X(loc[loc.Length - 2]), Y(loc[loc.Length - 1]), X(loc[0]), Y(loc[1]), lc, 0.8, true);
            Action<double[][], Color, double, bool> tri = (t, c, w, dash) =>
            {
                for (int i = 0; i < 3; i++) p.Line(X(t[i][0]), Y(t[i][1]), X(t[(i + 1) % 3][0]), Y(t[(i + 1) % 3][1]), Color.White, w + 2, false);
                for (int i = 0; i < 3; i++) p.Line(X(t[i][0]), Y(t[i][1]), X(t[(i + 1) % 3][0]), Y(t[(i + 1) % 3][1]), c, w, dash);
            };
            tri(LutGamut.B2020, CBlue, 1.6, false);
            tri(LutGamut.B709, CYellow, 1.6, false);
            if (g.L != null)
            {
                // 2.155.2: raw thin and dashed, through the LUT solid
                for (int i = 0; i < 3; i++) p.Line(X(g.P[i][0]), Y(g.P[i][1]), X(g.P[(i + 1) % 3][0]), Y(g.P[(i + 1) % 3][1]), CRed, 1.2, true);
                tri(g.L, CRed, 2.2, false);
            }
            else tri(new[] { g.P[0], g.P[1], g.P[2] }, CRed, 2.2, false);
            foreach (double[] q in g.L ?? g.P) p.Rect(X(q[0]) - 3.5, Y(q[1]) - 3.5, 7, 7, CRed, Color.White, 1.2);
            if (g.White != null) p.Rect(X(g.White[0]) - 3, Y(g.White[1]) - 3, 6, 6, Color.White, Color.Black, 0.8);
            // legend
            double lx = X(0.46), ly = Y(0.86);
            Action<int, Color, string> leg = (i, c, t) =>
            {
                p.Line(lx, ly + i * 16, lx + 24, ly + i * 16, Color.White, 4, false);
                p.Line(lx, ly + i * 16, lx + 24, ly + i * 16, c, 2, false);
                p.Text(lx + 32, ly + i * 16 + 3, 9, t, false, cardText);
            };
            leg(0, CRed, g.L != null ? "Through the LUT (dashed: raw)" : "This projector (measured)");
            leg(1, CBlue, "BT.2020");
            leg(2, CYellow, "BT.709");
            p.Text(lx + 32, ly + 3 * 16 + 3, 8, "grey line: the visible colours (spectral locus)", false, cardSoft);
            // readings
            double y = 540;
            p.Rect(L, y, Wd, 150, card, null, 0);
            p.Text(L + 18, y + 22, 12, "Readings", true, cardText);
            string[] nm = { "Red", "Green", "Blue" };
            for (int i = 0; i < 3; i++)
            {
                double[] t = LutGamut.B2020[i];
                p.Text(L + 18, y + 46 + i * 18, 10, nm[i], true, cardText);
                p.Text(L + 70, y + 46 + i * 18, 8.5, string.Format(CultureInfo.InvariantCulture, "raw x {0:0.0000}  y {1:0.0000}  Y {2:0.0}%", g.P[i][0], g.P[i][1], g.P[i][2] * 100)
                    + (g.L != null ? string.Format(CultureInfo.InvariantCulture, "     through the LUT x {0:0.0000}  y {1:0.0000}", g.L[i][0], g.L[i][1]) : "")
                    + string.Format(CultureInfo.InvariantCulture, "     BT.2020 x {0:0.000}  y {1:0.000}", t[0], t[1]), false, cardText);
            }
            if (g.White != null) p.Text(L + 18, y + 46 + 3 * 18, 10, string.Format(CultureInfo.InvariantCulture, "White   x {0:0.0000}   y {1:0.0000}   (raw, before the LUT)", g.White[0], g.White[1]), false, cardText);
            p.Text(L + 18, y + 128, 10, string.Format(CultureInfo.InvariantCulture, "Coverage (xy area):   BT.2020 {0:0.0}%      DCI-P3 {1:0.0}%      BT.709 {2:0.0}%",
                LutGamut.Coverage(g, LutGamut.B2020) * 100, LutGamut.Coverage(g, LutGamut.DciP3) * 100, LutGamut.Coverage(g, LutGamut.B709) * 100), true, cardText);
            p.Text(L, 716, 8.5, "Coverage is the share of each standard's triangle inside the projector's, on the CIE 1931 xy chart.", false, soft);
            p.Text(L, 730, 8.5, (calGm ? "The LUT uses these readings: the player maps colours outside the red triangle to its edge first (dimmed a little or to the nearest edge; well outside, towards grey)." : "A gamut-mapped LUT can be made from these readings in the player (Make gamut-mapped LUT)."), false, soft);
        }

        static Color DeColor(double de) { return de < 1 ? CBlue : (de < 3 ? CYellow : CRed); }

        void CalReport(string path, List<CalPatch> chk, double[] W, double yBlack, double avgB, double maxB, double avgA, double maxA,
                       string stamp, string ccss, string meterInfo)
        {
            // One page. Dark cards on a white page so the blue / yellow / red marks
            // keep their white outlines (colour-blind friendly).
            Pdf p = new Pdf();
            Color ink = Color.FromArgb(30, 30, 34), soft = Color.FromArgb(110, 110, 120), card = Color.FromArgb(34, 36, 42);
            Color cardText = Color.FromArgb(235, 235, 240), cardSoft = Color.FromArgb(150, 152, 165);
            double L = 44, R = Pdf.PW - 44, Wd = R - L;

            // header
            p.Text(L, 58, 24, "ClipGuard Calibration", true, ink);
            string date = DateTime.Now.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
            p.Text(R - 6.2 * date.Length, 58, 11, date, false, soft);
            p.Text(L, 80, 11, CalName() + "   |   " + CalSpaceNames[calSpace] + "   |   Gamma " + CalGammaNames[calGamma] + (calWhite == 0 ? string.Format(CultureInfo.InvariantCulture, "   |   White: {2}, x {0:0.0000} y {1:0.0000}", PerceptualX, PerceptualY, CalTargetNames[calTarget])
                : calWhite == 2 ? string.Format(CultureInfo.InvariantCulture, "   |   White: {2}, x {0:0.0000} y {1:0.0000}, set by the LUT", PerceptualX, PerceptualY, CalTargetNames[calTarget])
                : "   |   White: yours, set by eye"), false, ink);
            p.Text(L, 95, 9, meterInfo + "   |   " + ccss + "   |   " + CalModeNames[calRefresh].Split(' ')[0] + " mode   |   " + CalPatternNames[calPatterns], false, soft);
            p.Line(L, 106, R, 106, Color.FromArgb(215, 215, 222), 1, false);

            // result card
            double y = 120;
            p.Rect(L, y, Wd, 96, card, null, 0);
            p.Rect(L + 18, y + 20, 56, 56, DeColor(avgA), Color.White, 2);
            p.Text(L + 90, y + 34, 10, "AVERAGE COLOUR ERROR", true, cardSoft);
            p.Text(L + 90, y + 66, 30, avgA.ToString("0.0", CultureInfo.InvariantCulture), true, cardText);
            p.Text(L + 150, y + 66, 12, "was " + avgB.ToString("0.0", CultureInfo.InvariantCulture), false, cardSoft);
            p.Rect(L + 270, y + 30, 36, 36, DeColor(maxA), Color.White, 2);
            p.Text(L + 320, y + 42, 10, "WORST PATCH", true, cardSoft);
            p.Text(L + 320, y + 66, 20, maxA.ToString("0.0", CultureInfo.InvariantCulture), true, cardText);
            p.Text(L + 362, y + 66, 11, "was " + maxB.ToString("0.0", CultureInfo.InvariantCulture), false, cardSoft);
            p.Text(L + 18, y + 89, 8, "dE 2000:  blue under 1 = not visible     yellow 1-3 = hard to see     red over 3 = visible", false, cardSoft);

            // greyscale card
            y = 230;
            List<CalPatch> greys = chk.FindAll(c => c.Name.StartsWith("Grey"));
            double ch = 190;
            p.Rect(L, y, Wd, ch, card, null, 0);
            p.Text(L + 18, y + 22, 12, "Greyscale", true, cardText);
            p.Text(L + 92, y + 22, 9, "error per step   (outline = before, coloured = after)", false, cardSoft);
            // Scale to 10 with the 'not visible' and 'hard to see' zones shaded, so the
            // numbers read in context: a factory greyscale of 2-4 is normal, not a fault.
            double gx = L + 40, gw = Wd - 120, gTop = y + 40, gH = 110, maxDe = 10;
            p.Rect(gx, gTop + gH - gH * 1 / maxDe, gw, gH * 1 / maxDe, Color.FromArgb(38, 52, 78), null, 0);
            p.Rect(gx, gTop + gH - gH * 3 / maxDe, gw, gH * 2 / maxDe, Color.FromArgb(56, 54, 40), null, 0);
            p.Text(gx + gw + 8, gTop + gH - gH * 0.5 / maxDe + 3, 7, "not visible", false, cardSoft);
            p.Text(gx + gw + 8, gTop + gH - gH * 2 / maxDe + 3, 7, "hard to see", false, cardSoft);
            p.Text(gx + gw + 8, gTop + gH - gH * 6.5 / maxDe + 3, 7, "visible", false, cardSoft);
            foreach (int i in new int[] { 0, 1, 3, 5, 10 })
            {
                double gy = gTop + gH - gH * i / maxDe;
                p.Line(gx, gy, gx + gw, gy, Color.FromArgb(70, 72, 80), 0.5, false);
                p.Text(gx - 14, gy + 3, 7, i.ToString(CultureInfo.InvariantCulture), false, cardSoft);
            }
            double slot = gw / greys.Count;
            for (int i = 0; i < greys.Count; i++)
            {
                CalPatch g = greys[i];
                double x0 = gx + i * slot + slot * 0.18;
                if (g.Before != null) { double h = gH * Math.Min(g.DeBefore, maxDe) / maxDe; p.Rect(x0, gTop + gH - h, slot * 0.26, Math.Max(h, 0.8), null, Color.FromArgb(140, 142, 152), 0.8); }
                if (g.After != null) { double h = gH * Math.Min(g.DeAfter, maxDe) / maxDe; p.Rect(x0 + slot * 0.32, gTop + gH - h, slot * 0.3, Math.Max(h, 1.5), DeColor(g.DeAfter), Color.White, 0.8); }
                p.Text(gx + i * slot + slot * 0.2, gTop + gH + 12, 7, (i * 10) + "%", false, cardSoft);
            }
            // gamma and balance, one line each
            double gsum = 0; int gn = 0; double bal = 0;
            double[,] Mi = Cal.Inv(Cal.RgbToXyz(calSpace == 0 ? Cal.P709 : Cal.P2020, new double[] { W[0] / W[1], 1, W[2] / W[1] }));
            for (int i = 1; i <= 9; i++)
            {
                if (greys[i].After == null) continue;
                double v = i / 10.0, yr = greys[i].After[1] / W[1];
                if (yr > 0) { gsum += Math.Log(yr) / Math.Log(v); gn++; }
                double[] rgb = Cal.Mul(Mi, new double[] { greys[i].After[0] / W[1], greys[i].After[1] / W[1], greys[i].After[2] / W[1] });
                double avg = (rgb[0] + rgb[1] + rgb[2]) / 3;
                for (int k = 0; k < 3; k++) bal = Math.Max(bal, Math.Abs(rgb[k] / avg - 1) * 100);
            }
            // 2.160.0: the raw gamma read at the start: average and lowest step
            string rawG = "";
            if (calGamStart != null)
            {
                double rs = 0, rmin = double.MaxValue; int rn = 0, rq = 0;
                for (int q = 1; q <= 9; q++) if (!double.IsNaN(calGamStart[q])) { rs += calGamStart[q]; rn++; if (calGamStart[q] < rmin) { rmin = calGamStart[q]; rq = q; } }
                if (rn > 0) rawG = string.Format(CultureInfo.InvariantCulture, "      Raw at start: {0:0.00} average, {1:0.00} lowest ({2}%)", rs / rn, rmin, rq * 10);
            }
            p.Text(L + 18, y + ch - 12, 9, string.Format(CultureInfo.InvariantCulture, "Gamma after: {0:0.00} average (target {1}){3}      Grey balance after: within {2:0.0}% of neutral",
                gn > 0 ? gsum / gn : 0, CalGammaNames[calGamma], bal, rawG), false, cardText);

            // colours card
            y = 434;
            List<CalPatch> cols = chk.FindAll(c => !c.Name.StartsWith("Grey"));
            p.Rect(L, y, Wd, 196, card, null, 0);
            p.Text(L + 18, y + 22, 12, "Colours", true, cardText);
            p.Text(L + 78, y + 22, 9, "error after   (was before)", false, cardSoft);
            int perRow = 8;
            double cw = (Wd - 36) / perRow;
            for (int i = 0; i < cols.Count; i++)
            {
                CalPatch c = cols[i];
                double x0 = L + 18 + (i % perRow) * cw, y0 = y + 38 + (i / perRow) * 78;
                p.Rect(x0 + 4, y0, cw - 14, 26, Color.FromArgb(c.R, c.G, c.B), Color.White, 1);
                string nm = c.Name.Length > 12 ? c.Name.Substring(0, 12) : c.Name;
                p.Text(x0 + 4, y0 + 38, 7.5, nm, false, cardSoft);
                if (c.After != null)
                {
                    p.Rect(x0 + 4, y0 + 45, 11, 11, DeColor(c.DeAfter), Color.White, 0.8);
                    p.Text(x0 + 19, y0 + 54, 10, c.DeAfter.ToString("0.0", CultureInfo.InvariantCulture), true, cardText);
                }
                if (c.Before != null) p.Text(x0 + 42, y0 + 54, 8, "(" + c.DeBefore.ToString("0.0", CultureInfo.InvariantCulture) + ")", false, cardSoft);
            }

            // footer: your white and the LUT
            y = 648;
            double[] xy = Cal.Xy(W);
            p.Text(L, y, 11, "Your white", true, ink);
            p.Text(L, y + 16, 9, string.Format(CultureInfo.InvariantCulture, "Peak white {0:0.0} nits (10% window)   |   black {1:0.000} cd/m2   |   contrast {2:0}:1   |   x {3:0.0000}  y {4:0.0000}   (about {5:0} K)",
                W[1], yBlack * W[1], yBlack > 0 ? 1 / yBlack : 0, xy[0], xy[1], Math.Round(Cal.Cct(W) / 50) * 50), false, ink);
            p.Text(L, y + 40, 11, "LUT", true, ink);
            p.Text(L, y + 56, 9, CalFile() + ".cube   |   65 x 65 x 65   |   ArgyllCMS   |   " + (calGm ? "gamut-mapped to the measured primaries by the player, near-black left native" : "edge colours and near-black left native") + (calMode == 1 ? "   |   check only" : "") + "   |   loaded by ClipGuard for " + CalName(), false, ink);
            p.Line(L, 742, R, 742, Color.FromArgb(215, 215, 222), 1, false);
            p.Text(L, 756, 8, "Errors are against the target with your white as white, so white itself reads 0. Before = without the LUT, after = through it.   Run " + stamp, false, soft);
            if (calPrims != null) GamutPage(p, calPrims, ink, soft, card, cardText, cardSoft);   // 2.154.0
            p.Save(path);
        }
    }
}
