import android.os.IBinder;
import android.os.Parcel;
import java.io.BufferedReader;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.text.SimpleDateFormat;
import java.util.ArrayDeque;
import java.util.Date;
import java.util.HashMap;
import java.util.Locale;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

// ClipGuard Laser for the Valerion VisionMaster Max (ClipGuard Media Player 1.16.0, experimental): EBL+. The player works out the laser every frame needs and
// this program sets it on the projector. Nothing is installed: the player copies the jar over and starts it through the projector's own USB debugging
// connection (app_process, shell rights) each time it connects, and it ends with the player.
//
// What it uses, all seen in the projector's own log or its own settings file:
//   video service setItem (call 2), item data 30 = a message to the laser board; message 0x8C, 13 bytes: 0, red, green, blue current (low byte first), six zeros.
//   /vendor/tvconfig/laser_config/DLP_SSI.ini: the currents of the menu's laser levels. Never more than the menu level's own.
//   setItem high_dynamic: EBL (0 off, 1 low, 4 medium, 2 high); it is off while the laser is held and goes back to what it was.
//   its log (logcat): the laser's temperature about once a second (getLaserTemperature, index 2, whole C), every message to the laser board (SetLaserCmd: ours
//   and its own) and the currents it takes for a menu level (MapLaserElectricity). No read commands to the laser board.
// The colours: the light of each laser against its current (KI, KL), metered on one VisionMaster Max or on this projector (UNIT, from a calibration), and against
//   the temperature (see lightAt). The projector's white doesn't follow the temperature; here every level keeps the colour the white has at T0.
// Its own heat protection lowers the laser at 55 C: at HOT the laser is given back and not taken again until it is under COOL.
//
// Protocol (one line each way, TCP 5599, KEY first). Commands X <due ms> p <n>:
//   p 1 take, p 5 <share x 1,000,000>, p 2 state, p 0 give back; 5 s without a line while holding: given back by itself.
//   p 6 <temperature x100>: the temperature the white was set at (from the LUT; 30-50 C)
//   p 1, p 2, p 5 answer OK <ms late> <us> <r> <g> <b> <temperature x100> <corrected at x100> <times the projector had changed them> <r> <g> <b it had put in> 0 0
//   UNIT <current:light,...;green;blue>: this projector's own lasers (only while not holding); UNIT alone: the ones in here again
// Ends by itself after 10 minutes without a client. One file, its state while holding: /data/local/tmp/clipguard-valerion.state
public class ValerionLaser {
    static final int PORT = 5599, VERSION = 105;   // 105 (ClipGuard Media Player 1.20.0): the laser colour corrections measured by ClipGuard Meter (p 7: Color shift correction and Deep dimming color correction, twelve levels from 1.5x to 20x); Deepest dimming down to 20x: no lowest current of ours any more (LEAST 0); 104: the lead eases in (EASE)
    static final String SVC = "vendor.vt.hs_av_service.IHisSystemApiAidl/default";
    static final File STATE = new File("/data/local/tmp/clipguard-valerion.state");
    static final double HOT = 53, COOL = 50;

    // ---- the laser -----------------------------------------------------------------------------------------------------------------
    // The projector has two tables of currents, one for each of its colour modes (its log: DlpMode 1 "Overlap", 0 "CLO"), and takes one by the picture mode. Which one, and
    // the menu level, is read from its log at every take (fresh). These are only the outer limits: the lowest level and the highest of either.
    static final int[] LOWEST = { 375, 365, 400 }, MOST = { 930, 993, 963 };
    // 105: no lowest current of ours (was 165 / 155 / 160, the deepest ever sent until then: 12x with the laser at 30 C; metered without a laser error down
    // to 195 / 169 / 181 at 40 C). 16x and 20x need less than that. Under the table's last metered mark its last stretch runs on; ClipGuard Meter's
    // correction at the level (p 7) then sets what the meter reads.
    static final int[] LEAST = { 0, 0, 0 };
    // KI / KL: the light of each laser (red, green, blue; 1 = menu level 10's) against its current at TR. With the temperature T: the light of the current
    // moved by KB x (T - TR), times 1 + KA x (T - TR) (a warmer laser starts later and gives less; red most).
    static final double TR = 42;
    static volatile double T0 = 41;   // the temperature the white was set at: its colour is the one kept. The player says it (p 6): the LUT's laser_temp
    static final double FOLLOW = 0.1, LAG = 3.0, LOADT = 700.0;
    static final double[][] KI0 = { { 905, 834, 763, 692, 621, 550, 479, 422, 375, 349, 320, 292, 264, 242, 224, 207, 195 },
        { 955, 877, 798, 720, 642, 564, 485, 423, 365, 337, 306, 276, 246, 223, 204, 185, 172 },
        { 955, 880, 805, 731, 656, 581, 506, 446, 400, 372, 341, 311, 281, 258, 239, 220, 207 } };
    static final double[][] KL0 = { { 1.0000, 0.9211, 0.8389, 0.7491, 0.6548, 0.5560, 0.4586, 0.3808, 0.2976, 0.2565, 0.2144, 0.1866, 0.1404, 0.1082, 0.0784, 0.0552, 0.0401 },
        { 1.0000, 0.9179, 0.8393, 0.7607, 0.6772, 0.5866, 0.4948, 0.4215, 0.3403, 0.3049, 0.2679, 0.2270, 0.1863, 0.1544, 0.1265, 0.1024, 0.0851 },
        { 1.0000, 0.9169, 0.8301, 0.7438, 0.6549, 0.5620, 0.4731, 0.3966, 0.3439, 0.3111, 0.2749, 0.2373, 0.1979, 0.1724, 0.1475, 0.1221, 0.1037 } };
    static final double[] KA = { -0.017500, -0.001500, -0.002500 }, KB = { 2.0000, 0.8000, 0.8000 };
    static volatile double[][] KI = KI0, KL = KL0;   // changed only while the laser is not held
    static double lightAt(int c, double i, double t) {   // straight between the marks; past the ends their stretch goes on
        double[] k = KI[c], l = KL[c]; int j = 1; double x = i - KB[c] * (t - TR);
        while (j < k.length - 1 && x < k[j]) j++;
        return (l[j] + (x - k[j]) * (l[j - 1] - l[j]) / (k[j - 1] - k[j])) * (1 + KA[c] * (t - TR));
    }
    static double curAt(int c, double light, double t) {
        double[] k = KI[c], l = KL[c]; int j = 1; double v = light / (1 + KA[c] * (t - TR));
        while (j < k.length - 1 && v < l[j]) j++;
        return k[j] + (v - l[j]) * (k[j - 1] - k[j]) / (l[j - 1] - l[j]) + KB[c] * (t - TR);
    }
    // The currents for a light share of the white w (the menu level's own currents) at the temperature t: each laser gives that share of the light it has in
    // the white at T0, so every level has that white's colour. Never over w: too warm for red to get there = all three a little lower, the colour stays.
    static int[] currentsFor(int[] w, double share, double t) {
        double k = 1; int[] o = new int[3];
        for (int c = 0; c < 3; c++) k = Math.min(k, lightAt(c, w[c], t) / lightAt(c, w[c], T0));
        for (int c = 0; c < 3; c++) o[c] = (int) Math.max(LEAST[c], Math.min(w[c], Math.floor(curAt(c, share * k * kAt(c, share) * lightAt(c, w[c], T0), t) + 0.5)));   // 105: * the measured correction
        return o;
    }
    // 105: the laser colour corrections (p 7): each laser's light at a level times its factor, measured by ClipGuard Meter AT that level on this projector
    // (Color shift correction: 1.5x 2x 3x 4x 5x 6x 7x 8x 10x 12x; Deep dimming color correction: 8x 12x 16x 20x). Twelve levels, red / green / blue each:
    // thirty-six. Held in memory only: the player keeps them in its settings and sends them before every take. Nothing is saved on the projector.
    static final double[] DX = { 1.5, 2, 3, 4, 5, 6, 7, 8, 10, 12, 16, 20 };
    static volatile double[] DK = new double[36];
    static { double[] one = new double[36]; java.util.Arrays.fill(one, 1.0); DK = one; }
    static final double[] DL = { 1.0, 1.0 / 1.5, 0.5, 1.0 / 3.0, 0.25, 0.2, 1.0 / 6.0, 1.0 / 7.0, 0.125, 0.1, 1.0 / 12.0, 1.0 / 16.0, 0.05 };   // full laser (no correction), then the levels
    // between two of those levels the factor is blended by log(share); under 20x: 20x's
    static double kAt(int c, double L) {
        double[] d = DK;
        int n = DL.length - 1;
        if (L >= 0.9995) return 1.0;
        if (L <= DL[n]) return d[(n - 1) * 3 + c];
        int j = 1;
        while (j < n && L < DL[j]) j++;   // L lies between DL[j - 1] (above) and DL[j]
        double hi = j == 1 ? 1.0 : d[(j - 2) * 3 + c], lo = d[(j - 1) * 3 + c];
        double t = (Math.log(DL[j - 1]) - Math.log(L)) / (Math.log(DL[j - 1]) - Math.log(DL[j]));
        return hi + (lo - hi) * t;
    }
    static double lb(double a, double b, double xa, double xb, double x) { return a + (b - a) * (Math.log(x) - Math.log(xa)) / (Math.log(xb) - Math.log(xa)); }
    static double[] deepFill(double[] g) {
        if (g.length == 36) return g;
        double[] d = new double[36];
        for (int c = 0; c < 3; c++) {
            if (g.length == 30) {   // 1.5 2 3 4 6 8 10 12 16 20
                for (int i = 0; i < 4; i++) d[i * 3 + c] = g[i * 3 + c];
                double k4 = g[9 + c], k6 = g[12 + c], k8 = g[15 + c];
                d[12 + c] = lb(k4, k6, 4, 6, 5); d[15 + c] = k6; d[18 + c] = lb(k6, k8, 6, 8, 7); d[21 + c] = k8;
                d[24 + c] = g[18 + c]; d[27 + c] = g[21 + c]; d[30 + c] = g[24 + c]; d[33 + c] = g[27 + c];
                continue;
            }
            double k8 = g[c], k12 = g[3 + c], k16 = g.length == 12 ? g[6 + c] : k12, k20 = g.length == 12 ? g[9 + c] : k12;
            for (int i = 0; i < 7; i++) d[i * 3 + c] = lb(1.0, k8, 1, 8, DX[i]);
            d[21 + c] = k8; d[24 + c] = lb(k8, k12, 8, 12, 10); d[27 + c] = k12; d[30 + c] = k16; d[33 + c] = k20;
        }
        return d;
    }
    // This projector's own lasers: per laser 8 to 20 points, currents and lights both going down. Taken only when they are like the measured ones (every light, as a
    // share of the first point's, within 0.6 to 1.6 times theirs): the currents stay inside LEAST and the white's own either way.
    static String unit(String s) {
        synchronized (curGate) {
            if (mix != null) return "ERR holding";
            if (s.length() == 0) { if (KI != KI0) log("EBL+: the laser numbers in the program"); KI = KI0; KL = KL0; return "OK"; }
            try {
                String[] q = s.split(";"); if (q.length != 3) return "ERR three lasers needed";
                double[][] ki = new double[3][], kl = new double[3][], oi = KI, ol = KL; KI = KI0; KL = KL0;
                String bad = null;
                for (int c = 0; c < 3 && bad == null; c++) {
                    String[] p = q[c].split(","); int n = p.length;
                    if (n < 8 || n > 20) { bad = n + " points"; break; }
                    ki[c] = new double[n]; kl[c] = new double[n];
                    for (int j = 0; j < n; j++) {
                        String[] v = p[j].split(":"); ki[c][j] = Double.parseDouble(v[0]); kl[c][j] = Double.parseDouble(v[1]);
                        if (!(ki[c][j] > LEAST[c] * 0.9) || !(ki[c][j] < MOST[c] * 1.05) || !(kl[c][j] > 0) || j > 0 && !(ki[c][j] < ki[c][j - 1] && kl[c][j] < kl[c][j - 1])) { bad = "laser " + c + " point " + j; break; }
                        double like = lightAt(c, ki[c][j], TR) / lightAt(c, ki[c][0], TR), is = kl[c][j] / kl[c][0];
                        if (!(is > 0.6 * like) || !(is < 1.6 * like)) { bad = "laser " + c + " at " + ki[c][j] + ": " + is + ", expected about " + like; break; }
                    }
                }
                if (bad != null) { KI = oi; KL = ol; log("EBL+: the projector's own laser numbers refused: " + bad); return "ERR " + bad; }
                KI = ki; KL = kl; log("EBL+: this projector's own laser numbers");
                return "OK";
            } catch (RuntimeException e) { return "ERR bad numbers"; }
        }
    }
    // ---- the projector -------------------------------------------------------------------------------------------------------------
    static final ArrayDeque<String> LOG = new ArrayDeque<>();
    static void log(String s) {
        String line = new SimpleDateFormat("HH:mm:ss.SSS", Locale.US).format(new Date()) + " " + s;
        synchronized (LOG) { LOG.addLast(line); while (LOG.size() > 300) LOG.removeFirst(); }
        System.out.println(line);
    }
    static void nap(long ms) { try { Thread.sleep(ms); } catch (InterruptedException e) { } }
    static final Object callGate = new Object();
    static IBinder svc; static String token;
    static String item(int code, String json) {   // the video service: 1 = get, 2 = set; the text it answers (get) or "0"; null = failed (logged)
        Parcel d = Parcel.obtain(), r = Parcel.obtain();
        try {
            synchronized (callGate) {
                if (svc == null || !svc.isBinderAlive()) {
                    svc = (IBinder) Class.forName("android.os.ServiceManager").getMethod("getService", String.class).invoke(null, SVC);
                    if (svc == null) { log("the video service wasn't found"); return null; }
                    token = svc.getInterfaceDescriptor();
                }
                d.writeInterfaceToken(token); d.writeString(json);
                if (!svc.transact(code, d, r, 0)) { log("video service " + code + ": not taken"); return null; }
            }
            r.setDataPosition(0);
            r.readException();
            return code == 1 ? r.readString() : String.valueOf(r.dataAvail() >= 4 ? r.readInt() : 0);
        } catch (Throwable t) { svc = null; log("video service " + code + " failed: " + t); return null; }
        finally { d.recycle(); r.recycle(); }
    }
    static final ArrayDeque<int[]> sent = new ArrayDeque<>();   // our last messages (to know the projector's own in its log)
    static String message(int[] c) {
        StringBuilder b = new StringBuilder("{\"video_item_data\":{\"id\":30,\"value\":[140,13,0");
        for (int i = 0; i < 3; i++) b.append(',').append(c[i] & 255).append(',').append(c[i] >> 8);
        return b.append(",0,0,0,0,0,0]}}").toString();
    }
    static boolean setCur(int[] c) {
        for (int i = 0; i < 3; i++) if (c[i] < LEAST[i] || c[i] > MOST[i]) { log("currents " + c[0] + ";" + c[1] + ";" + c[2] + " refused"); return false; }
        synchronized (sent) { sent.addLast(c.clone()); while (sent.size() > 60) sent.removeFirst(); }
        return "0".equals(item(2, message(c)));
    }
    static int readEbl() { String s = item(1, "{\"get_value\":\"high_dynamic\"}"); Matcher m = Pattern.compile("high_dynamic\\D+(\\d+)").matcher(s == null ? "" : s); return m.find() ? Integer.parseInt(m.group(1)) : -1; }
    static boolean setEbl(int v) { return "0".equals(item(2, "{\"high_dynamic\":" + v + "}")); }
    static String boot() { try { return new String(Files.readAllBytes(new File("/proc/sys/kernel/random/boot_id").toPath()), StandardCharsets.UTF_8).trim(); } catch (Throwable t) { return "?"; } }

    // its log: the temperature, its own messages to the laser board, the currents of a menu level
    static volatile double tempRaw = -1; static volatile long tempWhen;
    static final Pattern P_TEMP = Pattern.compile("getLaserTemperature:\\d+\\] *index=2,value=(\\d+)"), P_SET = Pattern.compile("set laser cmd\\] opcode: \\[0x8c\\].*data: \\[([^\\]]*)\\]"),
        P_MAP = Pattern.compile("get level: (\\d+) data from ini \\[([^\\]]*)\\]"), P_HEX = Pattern.compile("0x *([0-9a-fA-F]+)");
    static int[] bytes(String s, int n) { int[] o = new int[n]; Matcher m = P_HEX.matcher(s); for (int i = 0; i < n; i++) { if (!m.find()) return null; o[i] = Integer.parseInt(m.group(1), 16); } return o; }
    static void follow() {
        while (true) {
            try {
                Process p = new ProcessBuilder("logcat", "-v", "brief", "-T", "1", "plt_mw_laser:D", "HISMW@videolaserctrl:D", "HISMW@videoctrl:D", "*:S").redirectErrorStream(true).start();
                BufferedReader r = new BufferedReader(new InputStreamReader(p.getInputStream(), StandardCharsets.UTF_8)); String l;
                while ((l = r.readLine()) != null) {
                    Matcher m;
                    if ((m = P_TEMP.matcher(l)).find()) { double t = Integer.parseInt(m.group(1)); if (t > 5 && t < 90) { tempRaw = t; tempWhen = System.currentTimeMillis(); } }
                    else if ((m = P_MAP.matcher(l)).find()) { int[] b = bytes(m.group(2), 6); if (b != null) mapped(Integer.parseInt(m.group(1)), new int[] { b[0] + 256 * b[1], b[2] + 256 * b[3], b[4] + 256 * b[5] }); }
                    else if ((m = P_SET.matcher(l)).find()) { int[] b = bytes(m.group(1), 7); if (b != null) seen(new int[] { b[1] + 256 * b[2], b[3] + 256 * b[4], b[5] + 256 * b[6] }); }
                }
            } catch (Throwable t) { log("its log: " + t); }
            nap(1000);
        }
    }
    static double temp() { return System.currentTimeMillis() - tempWhen < 10000 ? tempRaw : -1; }

    // ---- EBL+ ----------------------------------------------------------------------------------------------------------------------
    static final Object curGate = new Object(), takeGate = new Object();
    static volatile boolean stopTake;
    static volatile int[] mix;                 // the currents held, while not null
    static volatile int[] white = null;   // the menu level's own currents, as the projector took them last
    static volatile long mapWhen;
    static volatile int menu = 10;
    static volatile double tempNow = T0, tempAt = T0;   // followed smoothly; at the last correction
    static double curShare = 1.0, loadSlow = 1.0;   // the share set; its slow average
    // the laser's own temperature: the sensor follows late, so a share over / under its slow average is warmer / cooler than the sensor says.
    // 104 (meter run on a VisionMaster Max, 24 Dec 2026): the laser gets there over about EASE s, not at once (held at 27% after full: red's
    // light rose 1.9% in 13 s, 5.7% in 31 s, 16% in 2 min while the sensor went 42 -> 37 C; LAG at once was 4.6 points ahead at the change,
    // right from ~30 s on). So lead eases to LAG x (share - slow average) once a second and the share asked for doesn't move it at once.
    static final double EASE = 20.0;
    static double lead = 0.0;
    static double own(double share) { return tempAt + lead; }
    static volatile long lastMsg, lastSet;
    static int chkOther; static int[] chkSeen = { 0, 0, 0 }; static long chkLogged;

    // the projector has taken a menu level's currents: another level than before = that is the white from now on
    static void mapped(int lv, int[] w) {
        if (lv < 0 || lv > 10) return;
        for (int i = 0; i < 3; i++) if (w[i] < LOWEST[i] || w[i] > MOST[i]) return;
        synchronized (curGate) {
            mapWhen = System.currentTimeMillis();
            if (white != null && w[0] == white[0] && w[1] == white[1] && w[2] == white[2]) return;
            log("the projector's laser level " + lv + ", white " + w[0] + ";" + w[1] + ";" + w[2]);
            menu = lv; white = w;
            if (mix != null) { int[] m = currentsFor(white, curShare, own(curShare)); if (setCur(m)) { mix = m; lastSet = System.currentTimeMillis(); } keep(); }
        }
    }
    // a message to the laser board in its log: not one of ours = the projector's own: ours again
    static void seen(int[] s) {
        synchronized (sent) { for (int[] o : sent) if (o[0] == s[0] && o[1] == s[1] && o[2] == s[2]) return; }
        synchronized (curGate) {
            int[] m = mix;
            if (m == null) return;
            boolean ok = setCur(m);
            lastSet = System.currentTimeMillis();
            chkSeen = s; chkOther++;
            if (lastSet - chkLogged >= 1000) { chkLogged = lastSet; log("EBL+: the projector had put " + s[0] + ";" + s[1] + ";" + s[2] + " in, " + m[0] + ";" + m[1] + ";" + m[2] + (ok ? " set again" : " NOT set again") + " (" + chkOther + " since the take)"); }
        }
    }
    static int eblWas = -1;
    static void keep() { try (FileOutputStream f = new FileOutputStream(STATE)) { f.write((boot() + ";" + eblWas + ";" + white[0] + ";" + white[1] + ";" + white[2]).getBytes(StandardCharsets.UTF_8)); } catch (Throwable t) { log("state not kept: " + t); } }
    // stock again: the level's own currents, EBL as it was; nothing kept = nothing done
    static boolean putBack(String why) {
        String[] q;
        try { if (!STATE.exists()) return true; q = new String(Files.readAllBytes(STATE.toPath()), StandardCharsets.UTF_8).split(";"); } catch (Throwable t) { log("state: " + t); return false; }
        if (q.length != 5 || !q[0].equals(boot())) { STATE.delete(); return true; }   // it has started again since: stock already
        int[] w = { Integer.parseInt(q[2]), Integer.parseInt(q[3]), Integer.parseInt(q[4]) }; int e = Integer.parseInt(q[1]);
        boolean ok = false, eb = e <= 0;
        for (int i = 0; i < 5 && !ok; i++) { if (i > 0) nap(100); ok = setCur(w); }
        for (int i = 0; i < 5 && !eb; i++) { if (i > 0) nap(100); eb = setEbl(e); }
        if (ok && eb) STATE.delete();
        log("EBL+ gave the laser back (" + why + "): " + w[0] + ";" + w[1] + ";" + w[2] + (ok ? "" : " NOT written") + ", EBL " + (e == 0 ? "stays off" : e < 0 ? "wasn't read" : e + (eb ? " on" : " NOT on")));
        return ok && eb;
    }
    static String now(long late, long us) {
        int[] m = mix, s = chkSeen;
        if (m == null) return "ERR not holding";
        return "OK " + late + " " + us + " " + m[0] + " " + m[1] + " " + m[2] + " " + Math.round(Math.max(0, tempRaw) * 100) + " " + Math.round(tempAt * 100) + " " + chkOther + " " + s[0] + " " + s[1] + " " + s[2] + " 0 0";
    }
    static String take(long late) {
        synchronized (takeGate) {
            if (mix != null) return level(late, 1.0);
            stopTake = false;
            putBack("left from before");
            for (int i = 0; i < 60 && temp() < 0 && !stopTake; i++) nap(50);   // its log says it about once a second
            double t = temp();
            if (t >= COOL) { log("EBL+ NOT started: the laser is at " + t + " C"); return "ERR too hot"; }
            int e = readEbl();
            if (e < 0) { log("EBL+ NOT started: EBL wasn't read"); return "ERR EBL wasn't read"; }
            // Fresh at every take: EBL going off makes the projector take the menu level's currents again and say which (about 0.4 s). Off already: on for a moment first.
            long from = System.currentTimeMillis();
            if (e == 0) { setEbl(2); nap(500); from = System.currentTimeMillis(); }
            boolean off = setEbl(0);
            for (int i = 0; i < 80 && mapWhen < from && !stopTake; i++) nap(50);
            nap(300);   // it sends them right after
            if (!off || mapWhen < from || white == null) { if (e > 0) setEbl(e); else setEbl(0); log("EBL+ NOT started: the projector didn't say its currents"); return "ERR the currents weren't read"; }
            if (t < 0) log("EBL+: the laser's temperature isn't in the log: no correction until it is");
            synchronized (curGate) { eblWas = e; tempNow = tempAt = t > 0 ? t : T0; loadSlow = 1.0; lead = 0.0; }
            keep();
            boolean ok;
            synchronized (curGate) { int[] m = currentsFor(white, 1.0, own(1.0)); ok = !stopTake && setCur(m); if (ok) { mix = m; curShare = 1.0; lastSet = lastMsg = System.currentTimeMillis(); chkOther = 0; chkSeen = new int[3]; } }
            if (!ok) { putBack(stopTake ? "stopped by the player" : "the currents weren't taken"); return "ERR " + (stopTake ? "stopped" : "not set"); }
            log("EBL+ holds the laser: " + t + " C, laser level " + menu + ", white " + white[0] + ";" + white[1] + ";" + white[2] + ", EBL was " + e);
            return now(late, 0);
        }
    }
    static String level(long late, double share) {
        long t0 = System.nanoTime();
        synchronized (curGate) {
            if (mix == null) return "ERR not holding";
            int[] m = currentsFor(white, share, own(share));
            if (m[0] != mix[0] || m[1] != mix[1] || m[2] != mix[2]) {
                if (!setCur(m)) { log("EBL+ laser " + String.format(Locale.US, "%.1f", share * 100) + "% not set"); return "ERR not set"; }
                mix = m; lastSet = System.currentTimeMillis();
            }
            curShare = share;
            return now(late, late * 1000 + (System.nanoTime() - t0) / 1000);
        }
    }
    static String giveBack(long late, String why) {
        stopTake = true;
        synchronized (takeGate) {
            synchronized (curGate) { if (mix != null) log("EBL+: the projector had changed the currents " + chkOther + " times"); mix = null; }
            return putBack(why) ? "OK " + late + " 0" : "ERR stock wasn't put back";
        }
    }
    // every 40 ms while holding: the player's silence, the heat; the currents again once a second (nothing reads them back here); the temperature
    static void hold() {
        long tick = 0; double moved = 0;
        while (true) {
            nap(40);
            if (mix == null) { if (!clients() && System.currentTimeMillis() - lastMsg > 600000) { log("no client for 10 minutes: ended"); System.exit(0); } continue; }
            long now = System.currentTimeMillis();
            if (now - lastMsg > 5000) { giveBack(0, "no word from the player for 5 s"); continue; }
            double t = temp();
            if (t >= HOT) { giveBack(0, "the laser is at " + t + " C"); continue; }
            if (now - tick >= 1000) {
                tick = now;
                if (t > 0) tempNow += (t - tempNow) * FOLLOW;   // whole degrees, smoothed: the colour glides instead of stepping
                final double was = lead;
                synchronized (curGate) { loadSlow += (curShare - loadSlow) / LOADT; lead += (LAG * (curShare - loadSlow) - lead) * (1 - Math.exp(-1.0 / EASE)); }
                moved += Math.abs(lead - was);   // 104: the eased lead, so the colour follows the laser's own pace in small steps
                if ((Math.abs(tempNow - tempAt) >= 0.2 || moved >= 0.2 || again) && !levelWithin(30)) synchronized (curGate) {
                    if (mix != null) { tempAt = tempNow; moved = 0; again = false; int[] m = currentsFor(white, curShare, own(curShare)); if ((m[0] != mix[0] || m[1] != mix[1] || m[2] != mix[2]) && setCur(m)) { mix = m; lastSet = now; } }
                }
            }
            if (now - lastSet >= 1000 && !levelWithin(100)) synchronized (curGate) { if (mix != null && setCur(mix)) lastSet = now; }
        }
    }

    // ---- the player ----------------------------------------------------------------------------------------------------------------
    static int open; static final Object openGate = new Object();
    static boolean clients() { synchronized (openGate) { return open > 0; } }
    static String key = "";
    static void send(OutputStream out, String s) throws java.io.IOException { synchronized (out) { out.write((s + "\n").getBytes(StandardCharsets.UTF_8)); out.flush(); } }
    static void client(Socket s) {
        String who = String.valueOf(s.getRemoteSocketAddress());
        synchronized (openGate) { open++; }
        try {
            s.setTcpNoDelay(true);
            BufferedReader in = new BufferedReader(new InputStreamReader(s.getInputStream(), StandardCharsets.UTF_8));
            OutputStream out = s.getOutputStream();
            String first = in.readLine();
            if (first == null || !first.equals("KEY " + key)) { log("refused " + who + " (wrong key)"); return; }
            log("client " + who + " connected");
            send(out, "OK ClipGuardLaser " + VERSION + " Valerion");
            String line;
            while ((line = in.readLine()) != null) {
                lastMsg = System.currentTimeMillis();
                if (line.equals("PING")) send(out, "OK");
                else if (line.equals("TIME")) send(out, "OK " + System.currentTimeMillis());
                else if (line.equals("UNIT") || line.startsWith("UNIT ")) send(out, unit(line.substring(4).trim()));
                else if (line.startsWith("X ")) send(out, call(line));
                else if (line.startsWith("Q ")) queue(out, line);
                else if (line.startsWith("C ")) {
                    String id = line.substring(2).trim(); boolean done = false;
                    synchronized (queued) { Boolean[] st = queued.get(id); if (st != null && !st[1]) { st[0] = true; done = true; } }
                    send(out, "C " + id + (done ? " 1" : " 0"));
                }
                else if (line.equals("LOG")) { StringBuilder b = new StringBuilder(); synchronized (LOG) { for (String l : LOG) b.append(l.replace('\n', ' ')).append('\n'); } send(out, b.append("END").toString()); }
                else if (line.equals("QUIT")) { String r = giveBack(0, "the player ends this program"); send(out, r); System.exit(0); }
                else send(out, "ERR unknown command");
            }
            log("client " + who + " closed");
        } catch (Throwable t) { log("client " + who + " error: " + t); }
        finally { synchronized (openGate) { open--; } try { s.close(); } catch (Throwable t) { } }
    }
    static final HashMap<String, Boolean[]> queued = new HashMap<>();   // id -> { cancelled, started }
    static final HashMap<String, Long> levelDue = new HashMap<>();      // the levels not made yet (under queued)
    static boolean levelWithin(long ms) { long to = System.currentTimeMillis() + ms; synchronized (queued) { for (long d : levelDue.values()) if (d < to) return true; } return false; }
    static void queue(final OutputStream out, String line) throws java.io.IOException {
        String[] p = line.split(" ");
        if (p.length < 5) { send(out, "Q ? ERR bad command"); return; }
        final String id = p[1]; final long due;
        try { due = Long.parseLong(p[2]); } catch (NumberFormatException e) { send(out, "Q " + id + " ERR bad due"); return; }
        final String xl = "X " + line.substring(line.indexOf(p[2], 2 + id.length()));
        final Boolean[] st = { false, false }; final boolean isLevel = p[3].equals("p") && p[4].equals("5");
        synchronized (queued) { queued.put(id, st); if (isLevel) levelDue.put(id, due); }
        send(out, "R " + id);
        Thread t = new Thread(new Runnable() { public void run() {
            try {
                long wait = due - System.currentTimeMillis();
                while (wait > 2) { synchronized (queued) { if (st[0]) { queued.remove(id); return; } } nap(Math.min(wait - 2, 20)); wait = due - System.currentTimeMillis(); }
                synchronized (queued) { if (st[0]) { queued.remove(id); return; } st[1] = true; }
                String r = call(xl);
                synchronized (queued) { queued.remove(id); }
                send(out, "Q " + id + " " + r);
            } catch (Throwable e) { log("queued " + id + ": " + e); }
            finally { if (isLevel) synchronized (queued) { levelDue.remove(id); } }
        } }, "cg-q");
        t.setPriority(Thread.MAX_PRIORITY);
        t.start();
    }
    static volatile boolean again;   // the white's temperature changed: the currents are worked out anew
    static String call(String line) {
        String[] p = line.trim().split(" +");
        long due; int code, a = -1;
        try { due = Long.parseLong(p[1]); if (!p[2].equals("p")) return "ERR call not allowed"; code = Integer.parseInt(p[3]); if (p.length > 4) a = Integer.parseInt(p[4]); } catch (RuntimeException e) { return "ERR bad command"; }
        if (code == 7) {   // 105: the laser colour corrections, at once
            if (p.length != 10 && p.length != 16 && p.length != 34 && p.length != 40) return "ERR call not allowed";
            double[] g = new double[p.length - 4];
            try { for (int i = 0; i < g.length; i++) { int v = Integer.parseInt(p[4 + i]); if (v < 500000 || v > 2000000) return "ERR call not allowed"; g[i] = v / 1e6; } } catch (RuntimeException e) { return "ERR bad command"; }
            double[] d = deepFill(g);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 36; i++) sb.append(i == 0 ? "" : ",").append(String.format(Locale.US, "%.4f", d[i]));
            synchronized (curGate) { DK = d; again = true; }
            log("EBL+: the laser colour corrections: " + sb);
            return "OK 0 0";
        }
        if (!((code == 0 || code == 1 || code == 2) && p.length == 4 || code == 5 && p.length == 5 && a >= 1 && a <= 1000000 || code == 6 && p.length == 5 && a >= 3000 && a <= 5000)) return "ERR call not allowed";
        if (code == 6) {
            synchronized (curGate) { if (Math.abs(T0 - a / 100.0) > 0.004) { T0 = a / 100.0; again = true; log("EBL+: the white's temperature is " + T0 + " C"); } }
            return "OK 0 0";
        }
        long w = due - System.currentTimeMillis();
        while (w > 0) { nap(Math.min(w, 10)); w = due - System.currentTimeMillis(); }
        return code == 1 ? take(-w) : code == 5 ? level(-w, a / 1e6) : code == 2 ? now(-w, 0) : giveBack(-w, "the player");
    }
    static Thread start(String name, Runnable r) { Thread t = new Thread(r, name); t.setDaemon(true); t.start(); return t; }

    public static void main(String[] a) throws Exception {
        for (int i = 0; i + 1 < a.length; i++) if (a[i].equals("key")) key = a[i + 1];
        if (key.length() < 16) { System.out.println("no key"); return; }
        ServerSocket ss = new ServerSocket();
        ss.setReuseAddress(true);
        for (int i = 0; ; i++) try { ss.bind(new InetSocketAddress(PORT)); break; } catch (java.io.IOException e) { if (i >= 30) { System.out.println("port " + PORT + " is taken: " + e); return; } nap(200); }   // the one before is still ending
        lastMsg = System.currentTimeMillis();
        log("ClipGuard Laser for the Valerion, version " + VERSION + ", listening on port " + PORT);
        putBack("an earlier one was stopped while it held the laser");
        start("cg-log", new Runnable() { public void run() { follow(); } });
        start("cg-hold", new Runnable() { public void run() { while (true) try { hold(); } catch (Throwable t) { log("hold: " + t); } } }).setPriority(Thread.MAX_PRIORITY);
        while (true) {
            final Socket s = ss.accept();
            start("cg-client", new Runnable() { public void run() { client(s); } }).setPriority(Thread.MAX_PRIORITY);
        }
    }
}
