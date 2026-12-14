package com.clipguard.laser;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

// Starts the laser service when the projector starts.
public class BootReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context c, Intent i) {
        try { c.startForegroundService(new Intent(c, LaserService.class)); } catch (Throwable t) { LaserService.log("boot start failed: " + t); }
    }
}
