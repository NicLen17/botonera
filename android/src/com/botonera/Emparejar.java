package com.botonera;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/** Recibe por USB la clave, la huella del certificado y las direcciones de la PC. */
public class Emparejar extends BroadcastReceiver {
    @Override
    public void onReceive(Context c, Intent i) {
        String clave = i.getStringExtra("clave"), huella = i.getStringExtra("huella"), ips = i.getStringExtra("ips");
        if (clave == null || !clave.matches("[0-9a-f]{64}") || huella == null || !huella.matches("[0-9a-f]{64}")) return;
        c.getSharedPreferences("pc", Context.MODE_PRIVATE).edit()
                .putString("clave", clave).putString("huella", huella)
                .putString("ips", ips == null ? "" : ips).putInt("puerto", i.getIntExtra("puerto", 8770)).commit();
        c.startActivity(new Intent(c, Principal.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK).putExtra("usb", true));
    }
}
