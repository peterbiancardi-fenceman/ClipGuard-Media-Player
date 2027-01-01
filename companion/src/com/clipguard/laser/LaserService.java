package com.clipguard.laser;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.Service;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.IBinder;
import android.os.Parcel;
import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.ArrayDeque;
import java.util.Date;
import java.util.Locale;

// ClipGuard Laser 2.9.8 (private): carries out the TITAN commands the ClipGuard Media Player sends over the home network, in place
// of ADB. Only the calls the player sends over ADB are taken, with the same arguments:
//   IDisplayManager 168 (on, 1)  Laser off on black: screen off (0) / on (1)
//   IDisplayManager 172 (v)      DBLE off (0) / on (1)
//   IGmTvManager    199 (v)      iris (F-number x10)
//   IGmTvManager    200          iris read
//   2.9, DBLE+ always on: the app takes the laser once and keeps it until the player closes (before: per dark shot).
//   p 1 = take: the white (FPGA 0x01C0), DBLE's table (0x0049 / 0x0071 / 0x0099) and the laser's temperature are read (read
//     only), then DBLE off (172 0) and the colour-temperature monitor off (162 0); DBLE fades the laser to the white by itself
//     (about 2.3 s); then the same white is set (IDisplayManager 39 setcurrent) and held: read every 40 ms (2.9.2; FPGA
//     0x01C0-5, read only) and set again only when the projector has changed them (or they can't be read). Answered when it holds. Holding already: the level is set, nothing is read again (the registers hold our own currents then).
//   p 5 <share> = the laser to a light share (x 1,000,000; 125000 = 8x, 83333 = 12x, 50000 = 20x, the deepest since app 28).
//   p 2 = what is set now. p 1, p 2 and p 5 answer OK <ms late> 0 <r> <g> <b> <temperature x100> <corrected at x100>
//     2.9.2: and <times the projector had changed them> <r> <g> <b it had put in last> <reads that failed> <a read, average
//     microseconds; 0 until 250 were made>, all since the take.
//   p 0 = give back: the hold stops, the white is written back (for the temperature now), the colour monitor on, DBLE on.
//     The laser level isn't written here (2.5 - 2.8 did, call 116; 2.9.6: only at the take, see below).
//   The colours (2.9.7): the full white with the projector's own temperature correction (libwhitebalance.so, TempAdjustCurrent): the
//     temperature is read every 3 s, the white corrected again when it is 2 C away from the last correction, as the projector does.
//     Every level under it from that white and the metered light of each laser (KL, KI), so all levels have the white's colour and the
//     light asked for. DBLE's table is only read to see that the white is right (before 2.9.7 the levels were its steps).
//   5 s without any line from the player while holding: the app gives the laser back by itself. The white is also kept in
//     the app's own settings while it holds, so an app that was stopped meanwhile puts it back when it starts again.
// 2.9.3: 5 s without any line from the player while it has the light off (168), DBLE off (172) or the iris closed (199, F7.0): the
//   app puts them back by itself: light on, DBLE on, the iris as it was before. The player sends a line every second meanwhile.
// 2.9.4: a level never waits behind one of the app's own reads: no check of the currents and no temperature read while a level is due
//   within 100 ms (levels on every frame, as in a slide: a read every 2 s at most, when none is due within 10 ms). p 5 answers
//   OK <ms late> <microseconds from its due moment until it was set> ... (the second number was always 0).
// 2.9.6: every take starts fresh: the menu's laser level one step and straight back, through the menu slot of IDisplayManager 116
//   (0-10; the projector takes menu x 100 itself), which makes it write its own white for the temperature of that moment and DBLE's
//   table; read 4 s later. Never a level read from 117 (worked out by the projector: writing it back moved the stored one, 2.5 - 2.8).
//   Before, the white given back for one temperature was taken as right for the temperature at the next take, and went down from take
//   to take (15 Dec: red 621, 614, 598, 595). 2.9.5 remembered what it had read instead; gone.
// 2.9.7: the dimmed levels' own colour and light, metered (KL, KI), down to 12x; nothing in the projector's tables is changed.
// 2.9.11: p 7 <r g b at 8x> <r g b at 12x> (x 1,000,000, 0.5-2.0) = each laser's light
//   at 8x and 12x times these, measured by ClipGuard Meter at those levels (the KL / KI table is from 16 Dec and no longer matched this projector:
//   8% white 0.005-0.012 u'v' off on 28 Dec). Kept in the app's settings. Between full laser (1) and 8x, and 8x and 12x: blended by the log of the share.
// 2.9.8: the iris. While holding, the iris setting is read about once a second (IGmTvManager 200, read only; not while a level
//   is due), and after a change the menu's laser level (5 / 117, read only) three times. p 1, p 2, p 5 and p 6 go on with: <iris> <mode>
//   <menu level> (-1 = not read). p 6 <r> <g> <b> = another full white, as the projector's tables give it (for 49 C): taken over at once at
//   the share held now, corrected for the temperature as before. The player picks it from the projector's own table for that iris.
// 2.9.12: p 7 is held in memory only. Nothing of it is saved on the projector: the player keeps it
//   (clipguard.ini) and sends it at every take. What app 26 had saved ("deepk" in this app's settings) is removed at the start.
// 2.9.13: the deepest level is 20x (5% light, was 12x); p 7 takes six
//   factors (8x, 12x) or twelve (8x, 12x, 16x, 20x). Nothing else is changed.
// Only a client that sends the paired key is answered. Its log is kept in memory only; the player reads it with LOG.
//
// Protocol (one line each way, TCP port 5599):
//   KEY <key>                      -> OK ClipGuardLaser 31   (must be first; anything else closes the connection)
//   PING                           -> OK
//   TIME                           -> OK <the app's clock, ms>
//   X <due> <d|g> <code> [ints...] -> at the app's clock due (ms; a due already past: at once) the call is made:
//                                     OK <ms late> <microseconds> <reply ints...> | ERR <reason>
//   Q <id> <due> <d|g> <code> [ints...] -> 2.3: queued: R <id> at once (received), then at the app's clock due the
//                                     call is made (one at a time, as X): Q <id> OK <ms late> <microseconds> ... |
//                                     Q <id> ERR <reason>
//   C <id>                         -> 2.3: cancel a queued call: C <id> 1 (cancelled) | C <id> 0 (already made or unknown)
//   LOG                            -> the log lines, then END
public class LaserService extends Service {
    static final int PORT = 5599;
    static final String DM = "xgimi.hardware.gmpf.IDisplayManager/default";
    static final String TV = "xgimi.hardware.gmpf.IGmTvManager/default";
    static final ArrayDeque<String> LOG = new ArrayDeque<>();
    static volatile boolean running;
    String key = "";
    IBinder dm, tv;
    String dmDesc, tvDesc;
    final Object callGate = new Object();

    static void log(String s) {
        String line = new SimpleDateFormat("HH:mm:ss.SSS", Locale.US).format(new Date()) + " " + s;
        synchronized (LOG) { LOG.addLast(line); while (LOG.size() > 300) LOG.removeFirst(); }
        android.util.Log.i("ClipGuardLaser", s);
    }

    @Override public IBinder onBind(Intent i) { return null; }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        try {
            NotificationManager nm = getSystemService(NotificationManager.class);
            nm.createNotificationChannel(new NotificationChannel("cg", "ClipGuard Laser", NotificationManager.IMPORTANCE_MIN));
            Notification n = new Notification.Builder(this, "cg").setContentTitle("ClipGuard Laser").setSmallIcon(android.R.drawable.ic_menu_info_details).build();
            startForeground(1, n);
        } catch (Throwable t) { log("foreground failed: " + t); }
        SharedPreferences p = getSharedPreferences("cg", MODE_PRIVATE);
        String k = intent != null ? intent.getStringExtra("key") : null;
        if (k != null && k.length() > 0 && !k.equals(p.getString("key", ""))) { p.edit().putString("key", k).apply(); log("paired (new key)"); }
        key = p.getString("key", "");
        if (p.contains("deepk")) { p.edit().remove("deepk").apply(); log("deep dimming color correction: what app 26 saved here is removed (the player keeps it now)"); }   // 2.9.12
        log("started, key " + (key.length() > 0 ? "set" : "MISSING"));
        if (!running) {
            running = true;
            Thread r = new Thread(new Runnable() { public void run() { synchronized (takeGate) { if (mix == null) putBack("the app was stopped while it held the laser"); } } }, "cg-back");
            r.setDaemon(true);
            r.start();
            Thread t = new Thread(new Runnable() { public void run() { serve(); } }, "cg-laser");
            t.setDaemon(true);
            t.start();
        }
        return START_STICKY;
    }

    void serve() {
        try (ServerSocket ss = new ServerSocket()) {
            ss.setReuseAddress(true);
            ss.bind(new InetSocketAddress(PORT));
            log("listening on port " + PORT);
            while (true) {
                Socket s = ss.accept();
                final Socket cs = s;
                Thread t = new Thread(new Runnable() { public void run() { client(cs); } }, "cg-client");
                t.setDaemon(true);
                t.setPriority(Thread.MAX_PRIORITY);
                t.start();
            }
        } catch (Throwable t) { log("server stopped: " + t); running = false; }
    }

    void client(Socket s) {
        String who = String.valueOf(s.getRemoteSocketAddress());
        try {
            s.setTcpNoDelay(true);
            BufferedReader in = new BufferedReader(new InputStreamReader(s.getInputStream(), StandardCharsets.UTF_8));
            OutputStream out = s.getOutputStream();
            String first = in.readLine();
            if (first == null || key.length() == 0 || !first.equals("KEY " + key)) {
                log("refused " + who + (key.length() == 0 ? " (no key paired yet)" : " (wrong key)"));
                s.close();
                return;
            }
            log("client " + who + " connected");
            send(out, "OK ClipGuardLaser 31");   // 2.9.16: = versionCode = the player's LaserApp.Bundled (it said 28 in versions 29 and 30, so the player and the meter took it for too old)
            String line;
            while ((line = in.readLine()) != null) {
                lastMsg = System.currentTimeMillis();
                if (line.equals("PING")) send(out, "OK");
                else if (line.equals("TIME")) send(out, "OK " + System.currentTimeMillis());
                else if (line.startsWith("X ")) send(out, call(line));
                else if (line.startsWith("Q ")) queue(out, line);
                else if (line.startsWith("C ")) {
                    String id = line.substring(2).trim();
                    boolean done = false;
                    synchronized (queued) { Boolean[] st = queued.get(id); if (st != null && !st[1]) { st[0] = true; done = true; } }
                    send(out, "C " + id + (done ? " 1" : " 0"));
                }
                else if (line.equals("LOG")) {
                    StringBuilder b = new StringBuilder();
                    synchronized (LOG) { for (String l : LOG) b.append(l.replace('\n', ' ')).append('\n'); }
                    b.append("END");
                    send(out, b.toString());
                }
                else send(out, "ERR unknown command");
            }
            log("client " + who + " closed");
        } catch (Throwable t) { log("client " + who + " error: " + t); }
        try { s.close(); } catch (Throwable t) { }
    }

    static void send(OutputStream out, String s) throws java.io.IOException {
        synchronized (out) {   // 2.3: queued calls answer from their own threads
            out.write((s + "\n").getBytes(StandardCharsets.UTF_8));
            out.flush();
        }
    }

    // 2.3: queued calls: id -> { cancelled, started }
    final java.util.HashMap<String, Boolean[]> queued = new java.util.HashMap<>();
    final java.util.HashMap<String, Long> levelDue = new java.util.HashMap<>();   // 2.9.4: the DBLE+ levels not made yet: id -> due (under queued)
    boolean levelWithin(long ms) {   // one is due within ms from now, or being made
        long to = System.currentTimeMillis() + ms;
        synchronized (queued) { for (long d : levelDue.values()) if (d < to) return true; }
        return false;
    }

    // Q <id> <due> <kind> <code> [ints...]: answered R <id> at once; made at its due moment unless cancelled before
    void queue(final OutputStream out, String line) throws java.io.IOException {
        String[] p = line.split(" ");
        if (p.length < 5) { send(out, "Q ? ERR bad command"); return; }
        final String id = p[1];
        final long due;
        try { due = Long.parseLong(p[2]); } catch (NumberFormatException e) { send(out, "Q " + id + " ERR bad due"); return; }
        StringBuilder x = new StringBuilder("X " + p[2]);
        for (int i = 3; i < p.length; i++) x.append(' ').append(p[i]);
        final String xl = x.toString();
        final Boolean[] st = new Boolean[] { false, false };
        final boolean isLevel = p[3].equals("p") && p[4].equals("5");
        synchronized (queued) { queued.put(id, st); if (isLevel) levelDue.put(id, due); }
        send(out, "R " + id);
        Thread t = new Thread(new Runnable() { public void run() {
            try {
                final long lead = 2;
                long wait = due - System.currentTimeMillis();
                while (wait > lead) {
                    synchronized (queued) { if (st[0]) { queued.remove(id); return; } }
                    try { Thread.sleep(Math.min(wait - lead, 20)); } catch (InterruptedException e) { }
                    wait = due - System.currentTimeMillis();
                }
                synchronized (queued) { if (st[0]) { queued.remove(id); return; } st[1] = true; }
                String r = call(xl);
                synchronized (queued) { queued.remove(id); }
                send(out, "Q " + id + " " + r);
            } catch (Throwable e) { log("queued " + id + ": " + e); }
            finally { if (isLevel) synchronized (queued) { levelDue.remove(id); } }
        } }, "cg-q");
        t.start();
    }

    // X <due> <d|g> <code> [ints...]: only the calls above
    String call(String line) {
        String[] p = line.trim().split(" +");
        if (p.length < 4) return "ERR bad command";
        long due; int code; char kind;
        int[] a = new int[p.length - 4];
        try {
            due = Long.parseLong(p[1]);
            if (p[2].length() != 1 || "dgp".indexOf(p[2].charAt(0)) < 0) return "ERR bad service";
            kind = p[2].charAt(0);
            code = Integer.parseInt(p[3]);
            for (int i = 0; i < a.length; i++) a[i] = Integer.parseInt(p[4 + i]);
        } catch (NumberFormatException e) { return "ERR bad number"; }
        if (kind == 'p') {   // DBLE+ (2.9: p 1 take, p 5 share, p 2 state, p 0 give back)
            boolean shareOk = a.length == 1 && a[0] >= 1 && a[0] <= 1000000;
            if (!(((code == 0 || code == 1 || code == 2) && a.length == 0) || (code == 5 && shareOk)
                || (code == 6 && a.length == 3 && a[0] >= LO[0] && a[0] <= MX[0] && a[1] >= LO[1] && a[1] <= MX[1] && a[2] >= LO[2] && a[2] <= MX[2])
                || (code == 7 && (a.length == 6 || a.length == 12 || a.length == 30 || a.length == 36) && deepOk(a)))) return "ERR call not allowed";   // 2.9.13: 12 = with 16x and 20x
            if (code == 7) return deep(a);   // 2.9.11: at once, not timed
            long w = due - System.currentTimeMillis();
            while (w > 0) {
                try { Thread.sleep(Math.min(w, 10)); } catch (InterruptedException e) { return "ERR interrupted"; }
                w = due - System.currentTimeMillis();
            }
            return code == 1 ? take(-w) : code == 5 ? level(-w, a[0] / 1e6) : code == 2 ? state(-w) : code == 6 ? white(-w, a) : giveBack(-w, "the player");
        }
        boolean isDm = kind != 'g';
        boolean ok;
        String[] strs = null;
        if (kind == 'd') ok = (code == 168 && a.length == 2) || (code == 172 && a.length == 1);
        else ok = (code == 199 && a.length == 1) || (code == 200 && a.length == 0);
        if (!ok) return "ERR call not allowed";
        long wait = due - System.currentTimeMillis();
        while (wait > 0) {
            try { Thread.sleep(Math.min(wait, 20)); } catch (InterruptedException e) { return "ERR interrupted"; }
            wait = due - System.currentTimeMillis();
        }
        long late = -wait;
        long t0 = System.nanoTime();
        Parcel d = Parcel.obtain(), r = Parcel.obtain();
        String what = (kind == 'g' ? "tv " : "display ") + code + (strs != null ? " " + strs[0] + " " + strs[strs.length > 2 ? 1 : 0] : (a.length > 0 ? " " + java.util.Arrays.toString(a) : ""));
        try {
            synchronized (callGate) {
                IBinder b = find(isDm);
                if (b == null) return "ERR no " + (isDm ? "display" : "tv") + " service";
                d.writeInterfaceToken(isDm ? dmDesc : tvDesc);
                if (strs != null) { for (String s : strs) d.writeString(s); }
                else for (int v : a) d.writeInt(v);
                if (!b.transact(code, d, r, 0)) { log(what + ": transact false"); return "ERR transact false"; }
                if (kind == 'd' || code == 199) switched(code, a[0]);
            }
            long us = (System.nanoTime() - t0) / 1000;
            r.setDataPosition(0);
            StringBuilder sb = new StringBuilder("OK " + late + " " + us);
            if (strs != null) {
                int ex = r.dataAvail() >= 4 ? r.readInt() : -1;
                String txt = ex == 0 && r.dataAvail() > 0 ? r.readString() : null;
                sb.append(' ').append(ex);
                if (txt != null) sb.append(' ').append(txt.replace('\n', ' '));
            } else {
                int n = 0, ex = -1;
                while (r.dataAvail() >= 4 && n < 8) {
                    int v = r.readInt();
                    if (n == 0) ex = v; else if (n == 1 && code == 200 && ex == 0 && v > 0 && v != CLOSED) irisOpen = v;   // the player reads it when a film starts
                    sb.append(' ').append(v); n++;
                }
            }
            if (late > 5 && due > 0) log(what + " made " + late + " ms late (" + us + " us)");
            return sb.toString();
        } catch (Throwable t) {
            if (isDm) dm = null; else tv = null;
            log(what + " failed: " + t);
            return "ERR " + t.getClass().getSimpleName() + ": " + t.getMessage();
        } finally { d.recycle(); r.recycle(); }
    }

    // ---- 2.9.3: what the player has switched off (in the order the calls were made: under callGate) --------------------
    static final int CLOSED = 70;         // the iris at F7.0
    volatile boolean lightOff, dbleOff, irisClosed;
    volatile int irisOpen = -1;           // the iris as it was before, -1 = not known (then it is left alone)
    boolean backOn;
    void switched(int code, int v) {
        if (code == 168) lightOff = v == 0;
        else if (code == 172) dbleOff = v == 0;
        else if (code == 199) { irisClosed = v == CLOSED; if (!irisClosed) irisOpen = v; }
        if ((lightOff || dbleOff || irisClosed) && !backOn) {
            backOn = true;
            Thread t = new Thread(new Runnable() { public void run() {
                while (true) {
                    nap(500);
                    try { if ((lightOff || dbleOff || irisClosed) && System.currentTimeMillis() - lastMsg > 5000) back(); }
                    catch (Throwable e) { log("putting back: " + e); }
                }
            } }, "cg-silent");
            t.setDaemon(true);
            t.start();
        }
    }
    // no word for 5 s: a call that isn't made is tried again the next time round. DBLE: not while DBLE+ takes or holds the laser
    // (that gives it back by itself after the same 5 s, and switches DBLE on)
    void back() {
        if (lightOff) log("no word from the player for 5 s: light on: " + call("X 0 d 168 1 1"));
        if (dbleOff && mix == null && !taking) log("no word from the player for 5 s: DBLE on: " + call("X 0 d 172 1"));
        if (irisClosed && irisOpen > 0) log("no word from the player for 5 s: iris " + irisOpen + ": " + call("X 0 g 199 " + irisOpen));
        else if (irisClosed) { irisClosed = false; log("no word from the player for 5 s: the iris before isn't known: left closed"); }
    }

    // ---- DBLE+ -----------------------------------------------------------------------------------------------------
    // The colours (2.9). Per colour R, G, B: the projector's own numbers (TempAdjustCurrent in libwhitebalance.so; whitebalance.ini
    // [TempCoeff]): a current is a position n, 0-1000, between LO and HI; F(n, T) is its light at the laser temperature T.
    static final int[] MX = { 1020, 585, 725 };        // the drivers' maximums (= HI)
    static final double[] LO = { 225, 90, 130 };
    static final double[][] TC = {
        { -1.067690719e-9, -0.000017558276022788, -0.000557154876172596, -5.06089544494e-7, 0.00220167462134757, -0.10797762711364188 },
        { -8.43043103e-10, -9.05599663347e-7, -0.000950739435634817, -3.71933461807e-7, 0.001444435216144124, 0.008703605468646347 },
        { -8.96991039e-10, -8.59231752118e-7, -0.00094623239474576, -3.71933461807e-7, 0.001444435216144124, 0.008703605468646347 } };
    static double lightF(int c, double n, double t) {
        double[] k = TC[c];
        return (k[0] * n * n + k[1] * n + k[2]) * t + (k[3] * n * n + k[4] * n + k[5]);
    }
    // the current that gives at t the light cur gives at t0. The projector looks for the position whose light matches, then
    // takes the one above it (n + 1): the same here, on both sides, so t = t0 gives cur back.
    static double tempCorrect(int c, double cur, double t0, double t) {
        double span = MX[c] - LO[c], want = lightF(c, 1000.0 * (cur - LO[c]) / span - 1.0, t0), a = 0.0, b = 1000.0;
        for (int i = 0; i < 50; i++) { double m = (a + b) / 2.0; if (lightF(c, m, t) < want) a = m; else b = m; }
        return LO[c] + ((a + b) / 2.0 + 1.0) / 1000.0 * span;
    }
    // 2.9.7: the light of each laser (R, G, B) against its current: KL the light (the full white of 7 Dec, about 607;476;549, = 1), KI the
    // current that gives it. Metered three times on this projector at laser level 8 (7 Dec and twice on 16 Dec 2026, laser 33 to 38 C),
    // averaged. Takes the place of DBLE's own steps and the line under them: those gave 5-12% too much light and too much red under 50%.
    static final double[] KL = { 1, 0.95, 0.9, 0.85, 0.8, 0.75, 0.7, 0.65, 0.6, 0.55, 0.5, 0.45, 0.4, 0.35, 0.3, 0.25, 0.2, 0.16, 0.125, 0.1, 0.0833, 0.065, 0.05 };
    static final double[][] KI = {
        { 606.1, 579.2, 553.6, 528.1, 502.7, 478.1, 453.9, 430.5, 407.7, 385.6, 364.0, 342.9, 322.3, 301.9, 281.8, 261.9, 242.3, 226.7, 213.0, 203.2, 196.7, 189.3, 184.1 },
        { 476.4, 450.1, 426.2, 402.4, 378.6, 355.2, 332.7, 310.7, 289.2, 267.6, 246.4, 225.8, 206.1, 186.0, 166.4, 147.6, 128.9, 113.3, 100.0, 90.0, 83.5, 76.8, 70.6 },
        { 548.4, 524.7, 499.6, 474.6, 449.7, 424.7, 400.8, 376.4, 352.7, 328.9, 305.5, 282.5, 259.2, 236.2, 212.9, 191.0, 168.4, 150.3, 134.6, 123.4, 115.9, 109.1, 102.0 } };
    static double lightOf(int c, double i) {   // straight between the marks; over the first and under the last one its stretch goes on
        double[] k = KI[c]; int j = 1;
        while (j < k.length - 1 && i < k[j]) j++;
        return KL[j] + (i - k[j]) * (KL[j - 1] - KL[j]) / (k[j - 1] - k[j]);
    }
    static double curOf(int c, double l) {
        double[] k = KI[c]; int j = 1;
        while (j < k.length - 1 && l < KL[j]) j++;
        return k[j] + (l - KL[j]) * (k[j - 1] - k[j]) / (KL[j - 1] - KL[j]);
    }
    // the full white w0, read at t0, for the laser temperature t
    static double[] whiteAt(int[] w0, double t0, double t) {
        double[] o = new double[3];
        for (int c = 0; c < 3; c++) o[c] = Math.min((double)MX[c], tempCorrect(c, w0[c], t0, t));
        return o;
    }
    // The currents for a light share L of the white w: each laser at the current that gives L of its own light in that white, so the
    // colour stays the white's. Never over the white.
    // 2.9.13: 1/20 (20x) is the deepest the player asks for now
    // (16x and 20x added; was 1/12, DEEPEST 0.08). 0.05 is KL's last metered mark (currents about 184 / 71 / 102). B: the colour correction may
    // ask for less light than that of a laser: the table's last stretch is then continued under its last mark (never sent or metered there;
    // the TITAN's own DBLE runs green and blue lower on black: 192 / 60 / 89).
    static final double DEEPEST = 0.05;
    // 2.9.11: Deep dimming color correction: light factors per laser; 1 = none.
    // 2.9.14 (app 29): ten levels, 1.5x 2x 3x 4x 6x 8x 10x 12x 16x 20x, three factors each (red, green, blue): thirty.
    // p 7 takes six (8x, 12x), twelve (8x, 12x, 16x, 20x) or thirty. Six or twelve given: the other levels are filled so that the result is
    // exactly what it was before (deepFill: 1.5x-6x on the log blend between full laser and 8x, 10x between 8x and 12x; six: 16x = 20x = 12x).
    // 2.9.15 (app 30): twelve levels, thirty-six factors. Thirty (the ten levels of the version before) are still taken: 5x and 7x are then on the
    // log blend between their neighbours, which is what that version gave.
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
    static int[] currentsFor(double[] w, double L) {
        int[] o = new int[3];
        for (int c = 0; c < 3; c++) {
            double v = L >= 0.9995 ? w[c] : curOf(c, Math.max(DEEPEST, L) * lightOf(c, w[c]) * kAt(c, L));   // 2.9.11: * the measured correction
            o[c] = (int)Math.max(0.0, Math.floor(Math.min(w[c], v) + 0.5));
        }
        return o;
    }
    static String tabText(int[][] tb) {
        StringBuilder b = new StringBuilder();
        for (int i = 0; i < 21; i++) b.append(i == 20 ? " | white " : (i == 0 ? "" : ", ")).append(tb[i][0]).append(';').append(tb[i][1]).append(';').append(tb[i][2]);
        return b.toString();
    }
    final Object curGate = new Object();    // the currents held
    final Object takeGate = new Object();   // one take or give back at a time
    volatile boolean stopTake;              // a give back that waits for a take still running
    volatile boolean taking;                // 2.9.3: a take is running
    volatile int[] mix;          // held while not null
    int[][] tab0;                // DBLE's table as read at the take ([20] the white)
    double[] whiteNow;           // the white corrected to tempAt
    double temp0;                // the laser's temperature when it was read
    volatile double tempNow, tempAt;   // the temperature now / at the last correction
    double curShare = 1.0;       // the light share set now
    volatile long lastMsg;
    // 2.9.2: the check of the currents, since the take (written by the hold thread and the take, under curGate)
    int chkReads, chkBad, chkOther;        // reads made / failed / that found other currents than ours
    long chkUs, chkMaxUs, chkLogged;       // their time, the longest, when one was logged last
    int[] chkSeen = { 0, 0, 0 };           // the other currents found last
    boolean threadsOn;

    // the string call 39 with four strings; the answer string, or null (logged)
    String strCall(String a, String b, String c, String e) {
        Parcel d = Parcel.obtain(), r = Parcel.obtain();
        try {
            synchronized (callGate) {
                IBinder bd = find(true);
                if (bd == null) return null;
                d.writeInterfaceToken(dmDesc);
                d.writeString(a); d.writeString(b); d.writeString(c); d.writeString(e);
                if (!bd.transact(39, d, r, 0)) { log(a + " " + b + ": transact false"); return null; }
            }
            r.setDataPosition(0);
            int ex = r.dataAvail() >= 4 ? r.readInt() : -999;
            if (ex != 0) { log(a + " " + b + ": reply " + ex); return null; }
            String s = r.readString();
            return s == null ? "" : s;
        } catch (Throwable t) { dm = null; log(a + " " + b + " failed: " + t); return null; }
        finally { d.recycle(); r.recycle(); }
    }
    // a display service call with ints; the reply ints (the first is the exception code), or null
    int[] dmCall(int code, int[] a) {
        Parcel d = Parcel.obtain(), r = Parcel.obtain();
        try {
            synchronized (callGate) {
                IBinder bd = find(true);
                if (bd == null) return null;
                d.writeInterfaceToken(dmDesc);
                for (int v : a) d.writeInt(v);
                if (!bd.transact(code, d, r, 0)) { log("display " + code + ": transact false"); return null; }
            }
            r.setDataPosition(0);
            java.util.ArrayList<Integer> w = new java.util.ArrayList<>();
            while (r.dataAvail() >= 4 && w.size() < 64) w.add(r.readInt());
            int[] o = new int[w.size()];
            for (int i = 0; i < o.length; i++) o[i] = w.get(i);
            return o;
        } catch (Throwable t) { dm = null; log("display " + code + " failed: " + t); return null; }
        finally { d.recycle(); r.recycle(); }
    }
    int fpgaByte(int reg) {
        String s = strCall("disp_dev", "fpga_read", String.format(Locale.US, "0x%04X;1", reg), "0");
        if (s == null || s.indexOf("val:") < 0) return -1;
        java.util.regex.Matcher m = java.util.regex.Pattern.compile("0x([0-9a-fA-F]+)").matcher(s.substring(s.indexOf("val:") + 4));
        return m.find() ? Integer.parseInt(m.group(1), 16) : -1;
    }
    boolean setCur(int[] c) {
        String s = strCall("setcurrent", c[0] + ";" + c[1] + ";" + c[2] + ";0;0;0;0;0", "0", "0");
        return s != null && s.trim().equals("ok");
    }
    // the laser's temperature (C), as the projector's own correction reads it, or -1
    double readTemp() {
        String r = strCall("GetLightSensorTemp", "0", "0", "0");
        if (r == null) return -1;
        double t = firstNumber(r);
        if (t > 5 && t < 90) return t;
        log("laser temperature: \"" + r + "\"");
        return -1;
    }
    // 2.9.1: the first number in the answer, which starts with a bracket: "[39.38,255.00,...,]"; -1 = none
    static double firstNumber(String r) {
        java.util.regex.Matcher m = java.util.regex.Pattern.compile("\\d+(\\.\\d+)?").matcher(r);
        return m.find() ? Double.parseDouble(m.group()) : -1;
    }
    // the bytes of a static FPGA register run (n bytes from reg; read only), or null
    int[] fpgaRun(int reg, int n) {
        String s = strCall("disp_dev", "fpga_read", String.format(Locale.US, "0x%04X;%d", reg, n), "0");
        if (s == null || s.indexOf("val:") < 0) return null;
        java.util.regex.Matcher m = java.util.regex.Pattern.compile("0x([0-9a-fA-F]+)").matcher(s.substring(s.indexOf("val:") + 4));
        java.util.ArrayList<Integer> v = new java.util.ArrayList<>();
        while (m.find() && v.size() < n) v.add(Integer.parseInt(m.group(1), 16));
        if (v.size() < n) return null;
        int[] o = new int[n];
        for (int i = 0; i < n; i++) o[i] = v.get(i);
        return o;
    }
    // what holding needs, read before anything is written; null = fine, else what went wrong
    String read() {
        boolean fresh = fresh();
        double t = readTemp();   // at the level's step: what the projector's new white is for
        if (t < 0) { nap(50); t = readTemp(); }
        for (int i = 0; fresh && i < 80 && !stopTake; i++) nap(50);   // 4 s: the table was there after 3-4 s (TITAN, 15 Dec; sooner not tried)
        if (stopTake) return "stopped";
        if (t < 0) return "the laser's temperature wasn't read";
        int[][] tb = new int[21][3];
        for (int c = 0; c < 3; c++) {
            int hi = fpgaByte(0x01C0 + 2 * c), lo = fpgaByte(0x01C1 + 2 * c);
            if (hi < 0 || lo < 0) return "the white wasn't read";
            tb[20][c] = hi * 256 + lo;
        }
        int[] w = tb[20];
        String wt = w[0] + ";" + w[1] + ";" + w[2];
        if (w[0] < 300 || w[1] < 200 || w[2] < 250 || w[0] > MX[0] || w[1] > MX[1] || w[2] > MX[2]) return "the white " + wt + " looks wrong";
        int[] regs = { 0x0049, 0x0071, 0x0099 };
        for (int c = 0; c < 3; c++) {
            int[] r = fpgaRun(regs[c], 40);
            if (r == null) return "DBLE's table wasn't read";
            for (int i = 0; i < 20; i++) tb[i][c] = r[2 * i] * 256 + r[2 * i + 1];
        }
        boolean plain = tb[1][0] > tb[0][0];
        int st0 = tb[1][0] - tb[0][0];
        for (int i = 0; i < 20 && plain; i++) {
            if (tb[i][0] != tb[i][1] || tb[i][0] != tb[i][2]) plain = false;
            else if (i > 0 && Math.abs((tb[i][0] - tb[i - 1][0]) - st0) > 1) plain = false;
        }
        for (int c = 0; c < 3 && !plain; c++) {
            if (tb[8][c] <= LO[c] || tb[9][c] <= tb[8][c] || tb[19][c] <= tb[9][c] || tb[19][c] > MX[c]) return "DBLE's table doesn't look right: " + tabText(tb);
            if (Math.abs(tb[19][c] - w[c]) > 0.12 * w[c]) return "DBLE's table isn't for this white: " + tabText(tb);
        }
        if (plain) log("DBLE's table is one straight line, the same for R, G and B (" + tb[0][0] + " to " + tb[19][0] + "): nothing to check the white against, the white " + wt + " is used alone");
        irisLook(true);
        tab0 = tb; temp0 = tempNow = tempAt = t;
        whiteNow = whiteAt(w, t, t);
        return null;
    }
    // 2.9.8: the iris setting (F-number x10), or -1; read only
    int irisRead() {
        Parcel d = Parcel.obtain(), r = Parcel.obtain();
        try {
            synchronized (callGate) {
                IBinder b = find(false);
                if (b == null) return -1;
                d.writeInterfaceToken(tvDesc);
                if (!b.transact(200, d, r, 0)) return -1;
            }
            r.setDataPosition(0);
            return r.dataAvail() >= 8 && r.readInt() == 0 ? r.readInt() : -1;
        } catch (Throwable t) { tv = null; return -1; }
        finally { d.recycle(); r.recycle(); }
    }
    volatile int irisNow = -1, irisMode = -1, irisMenu = -1;
    int irisAgain;   // the menu level is read this many times more (it may follow the iris a little later)
    void irisLook(boolean take) {
        int v = irisRead();
        if (v < 0) { if (take) irisNow = -1; return; }
        boolean changed = v != irisNow;
        if (changed || take) irisAgain = 3;
        if (irisAgain <= 0) return;
        irisAgain--;
        int[] m = readMenu();
        if (m != null) { irisMode = m[0]; irisMenu = m[1]; } else if (take) irisMode = irisMenu = -1;
        if (changed && !take) log("DBLE+: the iris setting is " + v + " now (was " + irisNow + "), laser level " + irisMenu);
        irisNow = v;
    }
    // 2.9.8: another full white (for 49 C, as the projector's tables have it), at the share held now
    String white(long late, int[] w) {
        double t = 0; int[] m;
        synchronized (curGate) {
            if (mix == null) return "ERR not holding";
            t = tempNow;
            double[] n = whiteAt(w, 49.0, t);
            m = currentsFor(n, curShare);
            if (!setCur(m)) { log("DBLE+: the white for the iris not set"); return "ERR setcurrent"; }
            int[][] tb = tab0.clone(); tb[20] = w.clone();
            tab0 = tb; temp0 = 49.0; whiteNow = n; tempAt = t; mix = m;
        }
        keep(w, 49.0);
        log("DBLE+: another white for the iris: " + w[0] + ";" + w[1] + ";" + w[2] + " at 49 C, now " + m[0] + ";" + m[1] + ";" + m[2] + String.format(Locale.US, " at %.2f C", t));
        return now(late);
    }
    // 2.9.6: the menu's laser level: { the brightness mode, the menu level 1-10 }, or null
    int[] readMenu() {
        int[] mo = dmCall(5, new int[0]);
        if (mo == null || mo.length < 2 || mo[0] != 0) return null;
        int mode = (mo[1] & 255) == 6 ? 0 : mo[1] & 255;
        int[] lv = dmCall(117, new int[] { mode, 0, 0 });
        if (lv == null || lv.length < 8 || lv[0] != 0 || lv[1] == 0 || lv[2] == 0 || lv[4] == 0 || lv[6] < 1 || lv[6] > 10) return null;
        return new int[] { mode, lv[6] };
    }
    boolean setMenu(int mode, int menu) {
        int[] r = dmCall(116, new int[] { mode, 1, 80, 1, 52, menu, -1, 1, 36, -1, -1, -1, -1, -1, -1, -1, -1, 0, 0, 0, 0, -1 });
        return r != null && r.length >= 1 && r[0] == 0;
    }
    // 2.9.6: the menu's level one step and straight back; false = not read, nothing written (the take goes on with what is there)
    boolean fresh() {
        int[] m = readMenu();
        if (m == null) { nap(50); m = readMenu(); }
        if (m == null) { log("DBLE+: the menu's laser level wasn't read: no fresh start"); return false; }
        int step = m[1] > 1 ? m[1] - 1 : 2;
        boolean a = setMenu(m[0], step), b = setMenu(m[0], m[1]);
        int[] z = readMenu();
        for (int i = 0; i < 5 && (!b || z == null || z[1] != m[1]); i++) { nap(100); b = setMenu(m[0], m[1]); z = readMenu(); }
        boolean back = z != null && z[1] == m[1];
        log("DBLE+: fresh start: laser level " + m[1] + " -> " + step + (a ? "" : " (not taken)") + " -> " + (back ? String.valueOf(m[1]) : "NOT back, set it to " + m[1] + " in the projector's menu"));
        return a || b;
    }
    static void nap(long ms) { try { Thread.sleep(ms); } catch (InterruptedException e) { } }
    String now(long late) { return now(late, 0); }
    String now(long late, long us) {
        int[] m = mix;
        if (m == null) return "ERR not holding";
        int[] s = chkSeen;
        return "OK " + late + " " + us + " " + m[0] + " " + m[1] + " " + m[2] + " " + Math.round(tempNow * 100) + " " + Math.round(tempAt * 100)
            + " " + chkOther + " " + s[0] + " " + s[1] + " " + s[2] + " " + chkBad + " " + (chkReads >= 250 ? chkUs / chkReads : 0)
            + " " + irisNow + " " + irisMode + " " + irisMenu;
    }
    String state(long late) { return now(late); }
    // take the laser, once: see the top of the file
    String take(long late) {
        synchronized (takeGate) {
            if (mix != null) return level(late, 1.0);
            stopTake = false;
            taking = true;
            try {
            putBack("left from before");   // an earlier hold that didn't end properly: its white first
            String err = read();
            if (err != null) { log("DBLE+ NOT started: " + err); return "ERR " + err; }
            keep(tab0[20], temp0);
            int[] w = tab0[20];
            dmCall(172, new int[] { 0 });                       // DBLE off: it fades the laser to the white
            dmCall(162, new int[] { 0, 0, -1 });                // the colour monitor off
            for (int i = 0; i < 50 && !stopTake; i++) nap(50);  // 2.5 s (the fade is about 2.3 s; a current set meanwhile disturbs it)
            boolean ok;
            synchronized (curGate) { ok = !stopTake && setCur(w); if (ok) { mix = w; curShare = 1.0; lastMsg = System.currentTimeMillis(); chkReads = chkBad = chkOther = 0; chkUs = chkMaxUs = chkLogged = 0; chkSeen = new int[3]; } }   // the 5 s count from here: the take itself takes about 7
            if (!ok) { putBack(stopTake ? "stopped by the player" : "the currents weren't taken"); return "ERR " + (stopTake ? "stopped" : "setcurrent"); }
            startThreads();
            log("DBLE+ holds the laser: " + String.format(Locale.US, "%.2f C", temp0) + ", DBLE's table " + tabText(tab0));
            return now(late);
            } finally { taking = false; }
        }
    }
    // 2.9.11: Deep dimming color correction   // 2.9.12: in memory only, the player sends it at every take
    static boolean deepOk(int[] a) { for (int v : a) if (v < 500000 || v > 2000000) return false; return true; }
    String deep(int[] a) {
        double[] g = new double[a.length];
        for (int i = 0; i < a.length; i++) g[i] = a[i] / 1e6;
        double[] d = deepFill(g);   // 2.9.14: six, twelve or thirty given
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < 36; i++) sb.append(i == 0 ? "" : ",").append(String.format(Locale.US, "%.4f", d[i]));
        String s = sb.toString();
        synchronized (curGate) {
            DK = d;
            log("deep dimming color correction set: " + s);
            if (mix != null) { int[] m = currentsFor(whiteNow, curShare); if (setCur(m)) mix = m; }
        }
        return "OK 0 0";
    }
    // while holding, the laser to a light share
    String level(long late, double share) {
        long t0 = System.nanoTime();
        synchronized (curGate) {
            if (mix == null) return "ERR not holding";
            int[] m = currentsFor(whiteNow, share);
            if (m[0] != mix[0] || m[1] != mix[1] || m[2] != mix[2]) {
                if (!setCur(m)) { log("DBLE+ laser " + String.format(Locale.US, "%.1f", share * 100) + "% not set"); return "ERR setcurrent"; }
                mix = m;
            }
            curShare = share;
            return now(late, late * 1000 + (System.nanoTime() - t0) / 1000);   // 2.9.4
        }
    }
    String giveBack(long late, String why) {
        stopTake = true;
        synchronized (takeGate) {
            synchronized (curGate) {
                if (mix != null) log("DBLE+: the currents were read " + chkReads + " times (average " + (chkReads > 0 ? chkUs / chkReads : 0) + " us, longest " + chkMaxUs + " us, " + chkBad + " failed), changed by the projector " + chkOther + " times");
                mix = null;
            }
            return putBack(why) ? "OK " + late + " 0" : "ERR the white wasn't written back";
        }
    }
    // The white kept while holding, in the app's settings (with the start of the projector it belongs to: after a restart the
    // projector has put its own in)
    void keep(int[] w, double t) {
        SharedPreferences.Editor e = getSharedPreferences("cg", MODE_PRIVATE).edit();
        if (w == null) e.remove("white"); else e.putString("white", boots() + ";" + w[0] + ";" + w[1] + ";" + w[2] + ";" + t);
        e.commit();
    }
    int boots() { return android.provider.Settings.Global.getInt(getContentResolver(), android.provider.Settings.Global.BOOT_COUNT, 0); }
    // the kept white back (for the temperature now), the colour monitor on, DBLE on; nothing kept: nothing done
    boolean putBack(String why) {
        String k = getSharedPreferences("cg", MODE_PRIVATE).getString("white", "");
        if (k.length() == 0) return true;
        String[] q = k.split(";");
        if (q.length != 5 || !q[0].equals(String.valueOf(boots()))) { keep(null, 0); return true; }
        double t0 = Double.parseDouble(q[4]), t = readTemp();
        int[] w = new int[3];
        for (int c = 0; c < 3; c++) {
            double v = Double.parseDouble(q[1 + c]);
            w[c] = (int)Math.min(MX[c], Math.floor((t > 0 ? tempCorrect(c, v, t0, t) : v) + 0.5));
        }
        boolean ok = false;
        for (int i = 0; i < 5 && !ok; i++) { if (i > 0) nap(100); ok = setCur(w); }
        dmCall(162, new int[] { 1, 0, -1 });                // the colour monitor on
        if (dmCall(172, new int[] { 1 }) != null) dbleOff = false;   // DBLE on
        if (ok) keep(null, 0);
        log("DBLE+ gave the laser back (" + why + "): white " + w[0] + ";" + w[1] + ";" + w[2] + (ok ? "" : " NOT written") + String.format(Locale.US, " at %.2f C", t) + ", monitor on, DBLE on");
        return ok;
    }
    void startThreads() {
        if (threadsOn) return;
        threadsOn = true;
        Thread h = new Thread(new Runnable() { public void run() {
            long lastChk = 0;
            while (true) {
                nap(40);
                // 2.9.16: an error in here is logged and the loop goes on. It ended this thread for
                // good before, and with it the hand-back after 5 s without a word from the player.
                try {
                    int[] m = mix;
                    if (m == null) continue;
                    if (System.currentTimeMillis() - lastMsg > 5000) { giveBack(0, "no word from the player for 5 s"); continue; }
                    long now = System.currentTimeMillis();
                    if (levelWithin(now - lastChk > 2000 ? 10 : 100)) continue;   // 2.9.4
                    lastChk = now;
                    check(m);
                } catch (Throwable t) { log("hold loop: " + t); nap(200); }
            }
        } }, "cg-hold");
        h.setDaemon(true);
        h.setPriority(Thread.MAX_PRIORITY);
        h.start();
        Thread t = new Thread(new Runnable() { public void run() {
            int n = 0;
            while (true) {
                nap(3000);
                if (mix == null) { n = 0; continue; }
                long from = System.currentTimeMillis();   // 2.9.4
                while (mix != null && levelWithin(System.currentTimeMillis() - from > 2000 ? 10 : 100)) nap(10);
                try { watch(n++); } catch (Throwable e) { log("temperature: " + e); }
            }
        } }, "cg-temp");
        t.setDaemon(true);
        t.start();
        Thread f = new Thread(new Runnable() { public void run() {   // 2.9.8
            while (true) {
                nap(1000);
                if (mix == null) continue;
                long from = System.currentTimeMillis();
                while (mix != null && levelWithin(System.currentTimeMillis() - from > 2000 ? 10 : 100)) nap(10);
                try { if (mix != null) irisLook(false); } catch (Throwable e) { log("iris: " + e); }
            }
        } }, "cg-iris");
        f.setDaemon(true);
        f.start();
    }
    // 2.9.2 (every 40 ms while holding; before: the currents were set again each time): the currents are read from the projector
    // and set again only when they aren't ours. A read that fails sets them, as before. Read outside curGate, so a level never
    // waits for more than the read itself; a level or correction set meanwhile (mix is another array then) ends the check.
    void check(int[] m) {
        long t0 = System.nanoTime();
        int[] r = fpgaRun(0x01C0, 6);
        long us = (System.nanoTime() - t0) / 1000;
        synchronized (curGate) {
            if (mix != m) return;
            chkReads++; chkUs += us; if (us > chkMaxUs) chkMaxUs = us;
            if (r == null) {
                if (chkBad++ == 0) log("DBLE+: the currents weren't read: set again instead");
                setCur(m);
                return;
            }
            int[] s = { r[0] * 256 + r[1], r[2] * 256 + r[3], r[4] * 256 + r[5] };
            if (s[0] == m[0] && s[1] == m[1] && s[2] == m[2]) return;
            boolean ok = setCur(m);
            chkSeen = s; chkOther++;
            long now = System.currentTimeMillis();
            if (now - chkLogged >= 1000) {
                chkLogged = now;
                log("DBLE+: the projector had the currents at " + s[0] + ";" + s[1] + ";" + s[2] + " instead of " + m[0] + ";" + m[1] + ";" + m[2] + (ok ? ": set again" : ": NOT set again") + " (" + chkOther + " since the take)");
            }
        }
    }
    // every 3 s while holding: the temperature, the correction when it is 2 C away from the last one; each minute the monitor
    // off again; DBLE off again if the projector switched it on by itself (FPGA 0x01D9: 1 = on, 0 = off; read only)
    void watch(int n) {
        double t = readTemp();
        if (t > 0) {
            tempNow = t;
            if (Math.abs(t - tempAt) >= 2.0) {
                synchronized (curGate) {
                    if (mix == null) return;
                    double was = tempAt;
                    whiteNow = whiteAt(tab0[20], temp0, t);
                    tempAt = t;
                    int[] m = currentsFor(whiteNow, curShare);
                    if (setCur(m)) mix = m;
                    log("DBLE+ colours corrected: " + String.format(Locale.US, "%.2f C (was %.2f C)", t, was) + ", white " + java.util.Arrays.toString(currentsFor(whiteNow, 1.0)) + ", now " + m[0] + ";" + m[1] + ";" + m[2]);
                }
            }
        }
        if (fpgaByte(0x01D9) == 1 && mix != null) { log("DBLE+: the projector had DBLE on again: off"); dmCall(172, new int[] { 0 }); dmCall(162, new int[] { 0, 0, -1 }); }
        else if (n % 20 == 19 && mix != null) dmCall(162, new int[] { 0, 0, -1 });
    }

    IBinder find(boolean isDm) throws Exception {
        IBinder b = isDm ? dm : tv;
        if (b != null && b.isBinderAlive()) return b;
        b = (IBinder) Class.forName("android.os.ServiceManager").getMethod("getService", String.class).invoke(null, isDm ? DM : TV);
        if (b == null) { log((isDm ? "display" : "tv") + " service not found"); return null; }
        String desc = b.getInterfaceDescriptor();
        if (isDm) { dm = b; dmDesc = desc; } else { tv = b; tvDesc = desc; }
        log((isDm ? "display" : "tv") + " service found: " + desc);
        return b;
    }
}
