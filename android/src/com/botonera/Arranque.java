package com.botonera;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/** Abre el panel al encender la tablet y al enchufarla. */
public class Arranque extends BroadcastReceiver {
    @Override
    public void onReceive(Context c, Intent i) {
        c.startActivity(new Intent(c, Principal.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
    }
}
