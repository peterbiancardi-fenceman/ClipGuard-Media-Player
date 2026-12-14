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

// ClipGuard Laser 2.4: carries out the TITAN commands the ClipGuard Media Player sends over the home network, in place
// of ADB. Only the calls the player sends over ADB are taken, with the same arguments:
//   IDisplayManager 168 (on, 1)  Laser off on black: screen off (0) / on (1)
//   IDisplayManager 172 (v)      DBLE off (0) / on (1)
//   IGmTvManager    199 (v)      iris (F-number x10)
//   IGmTvManager    200          iris read
// Only a client that sends the paired key is answered. Its log is kept in memory only; the player reads it with LOG.
//
// Protocol (one line each way, TCP port 5599):
//   KEY <key>                      -> OK ClipGuardLaser 10   (must be first; anything else closes the connection)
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
        log("started, key " + (key.length() > 0 ? "set" : "MISSING"));
        if (!running) {
            running = true;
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
            send(out, "OK ClipGuardLaser 10");
            String line;
            while ((line = in.readLine()) != null) {
                if (line.equals("PING")) send(out, "OK");
                else if (line.equals("TIME")) send(out, "OK " + System.currentTimeMillis());
                else if (line.startsWith("X ")) send(out, call(line));
                else if (line.startsWith("Q ")) queue(out, line);
                else if (line.startsWith("C ")) {
                    String id = line.substring(2).trim();
                    boolean done = false;
                    synchronized (queued) { Boolean[] st = queued.get(id); if (st != null && !st[1]) { st[0] = true; done = true; } }
                    send(out, "C " + id + (done ? " 1" : " 0"));
                    if (done) log("queued " + id + " cancelled");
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
        synchronized (queued) { queued.put(id, st); }
        send(out, "R " + id);
        Thread t = new Thread(new Runnable() { public void run() {
            try {
                long wait = due - System.currentTimeMillis();
                while (wait > 2) {
                    synchronized (queued) { if (st[0]) { queued.remove(id); return; } }
                    try { Thread.sleep(Math.min(wait - 2, 20)); } catch (InterruptedException e) { }
                    wait = due - System.currentTimeMillis();
                }
                synchronized (queued) { if (st[0]) { queued.remove(id); return; } st[1] = true; }
                String r = call(xl);
                synchronized (queued) { queued.remove(id); }
                send(out, "Q " + id + " " + r);
            } catch (Throwable e) { log("queued " + id + ": " + e); }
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
            if (p[2].length() != 1 || "dg".indexOf(p[2].charAt(0)) < 0) return "ERR bad service";
            kind = p[2].charAt(0);
            code = Integer.parseInt(p[3]);
            for (int i = 0; i < a.length; i++) a[i] = Integer.parseInt(p[4 + i]);
        } catch (NumberFormatException e) { return "ERR bad number"; }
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
                int n = 0;
                while (r.dataAvail() >= 4 && n < 8) { sb.append(' ').append(r.readInt()); n++; }
            }
            if (late > 5) log(what + " made " + late + " ms late (" + us + " us)");
            return sb.toString();
        } catch (Throwable t) {
            if (isDm) dm = null; else tv = null;
            log(what + " failed: " + t);
            return "ERR " + t.getClass().getSimpleName() + ": " + t.getMessage();
        } finally { d.recycle(); r.recycle(); }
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
