package com.botonera;

import android.annotation.SuppressLint;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.DialogInterface;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.ResolveInfo;
import android.graphics.Color;
import android.graphics.Typeface;
import android.media.Ringtone;
import android.media.RingtoneManager;
import android.net.http.SslCertificate;
import android.net.http.SslError;
import android.os.BatteryManager;
import android.os.Bundle;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.SystemClock;
import android.provider.Settings;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.WindowManager;
import android.webkit.CookieManager;
import android.webkit.JavascriptInterface;
import android.webkit.SslErrorHandler;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextClock;
import android.widget.TextView;

/** Muestra a pantalla completa la interfaz que vive en la PC y se reconecta sola. */
public class Principal extends Activity {
    private static final long ATENUAR = 2 * 60_000, DORMIR = 10 * 60_000;

    private final Handler pantalla = new Handler();
    private Handler red;
    private Enlace enlace;
    private WebView web;
    private LinearLayout espera;
    private TextView aviso;

    private String conectadaPor;       // dirección en uso, o null si se está buscando
    private volatile boolean buscando;
    private boolean visible, atenuada, corriente;
    private long sinPcDesde;
    private String bateria = "{\"nivel\":0,\"carga\":false,\"temp\":0}";

    @Override
    @SuppressLint({"SetJavaScriptEnabled", "AddJavascriptInterface"})
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON | WindowManager.LayoutParams.FLAG_SHOW_WHEN_LOCKED
                | WindowManager.LayoutParams.FLAG_DISMISS_KEYGUARD | WindowManager.LayoutParams.FLAG_TURN_SCREEN_ON);
        enlace = new Enlace(this);
        HandlerThread hilo = new HandlerThread("red");
        hilo.start();
        red = new Handler(hilo.getLooper());

        FrameLayout raiz = new FrameLayout(this);
        raiz.setBackgroundColor(Color.BLACK);
        armarEspera(raiz);
        web = new WebView(this);
        web.setBackgroundColor(Color.BLACK);
        web.setVisibility(View.INVISIBLE);
        web.setOverScrollMode(View.OVER_SCROLL_NEVER);
        web.setVerticalScrollBarEnabled(false);
        web.setHorizontalScrollBarEnabled(false);
        web.setLongClickable(false);
        web.setHapticFeedbackEnabled(false);
        WebSettings s = web.getSettings();
        s.setJavaScriptEnabled(true);
        s.setAllowFileAccess(false);
        s.setAllowContentAccess(false);
        s.setGeolocationEnabled(false);
        s.setSaveFormData(false);
        s.setTextZoom(100);
        s.setMediaPlaybackRequiresUserGesture(false);
        web.setWebViewClient(new Cliente());
        web.addJavascriptInterface(new Puente(), "Tablet");
        raiz.addView(web);
        setContentView(raiz);

        registerReceiver(alCambiarBateria, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        perdida();
    }

    private void armarEspera(FrameLayout raiz) {
        espera = new LinearLayout(this);
        espera.setOrientation(LinearLayout.VERTICAL);
        espera.setGravity(Gravity.CENTER);
        TextClock hora = new TextClock(this);
        hora.setFormat12Hour("H:mm");
        hora.setFormat24Hour("H:mm");
        hora.setTypeface(Typeface.create("sans-serif-thin", Typeface.NORMAL));
        hora.setTextSize(150);
        hora.setTextColor(0xFFB9C4D6);
        hora.setGravity(Gravity.CENTER);
        hora.setOnLongClickListener(new View.OnLongClickListener() {
            @Override public boolean onLongClick(View v) { menu(); return true; }
        });
        aviso = new TextView(this);
        aviso.setTextSize(20);
        aviso.setTextColor(0xFF8793A8);
        aviso.setGravity(Gravity.CENTER);
        espera.addView(hora);
        espera.addView(aviso);
        raiz.addView(espera);
    }

    // ---------- conexión ----------

    /** La página avisó que se cortó, o todavía no hay conexión: mostrar la espera y buscar la PC. */
    private void perdida() {
        conectadaPor = null;
        if (sinPcDesde == 0) sinPcDesde = SystemClock.elapsedRealtime();
        web.setVisibility(View.INVISIBLE);
        aviso.setText(enlace.emparejada() ? "Buscando la PC" : "Conectá la tablet a la PC por USB para emparejarla");
        espera.setVisibility(View.VISIBLE);
        buscar(0);
    }

    private final Runnable busqueda = new Runnable() {
        @Override public void run() {
            final String ip = enlace.buscar();
            pantalla.post(new Runnable() {
                @Override public void run() {
                    buscando = false;
                    if (conectadaPor != null || !visible) return;
                    if (ip != null) { abrir(ip); return; }
                    long lleva = SystemClock.elapsedRealtime() - sinPcDesde;
                    ajustarPantalla();
                    buscar(lleva < 60_000 ? 2_000 : corriente ? 8_000 : 20_000);
                }
            });
        }
    };

    private void buscar(long demora) {
        red.removeCallbacks(busqueda);
        buscando = true;
        red.postDelayed(busqueda, demora);
    }

    private void abrir(String ip) {
        conectadaPor = ip;
        String origen = "https://" + ip + ":" + enlace.puerto() + "/";
        CookieManager.getInstance().setCookie(origen, "clave=" + enlace.clave() + "; Path=/; Secure; HttpOnly; SameSite=Strict");
        web.loadUrl(origen);
    }

    /** La PC avisa por el cable cada vez que se enchufa: si se estaba usando el wifi, pasar al USB. */
    @Override
    protected void onNewIntent(Intent i) {
        super.onNewIntent(i);
        if (!i.getBooleanExtra("usb", false)) { if (conectadaPor == null) buscar(0); return; }
        if (conectadaPor == null) { perdida(); return; }
        if (Enlace.USB.equals(conectadaPor)) return;
        red.post(new Runnable() {
            @Override public void run() {
                if (!enlace.responde(Enlace.USB)) return;
                pantalla.post(new Runnable() { @Override public void run() { abrir(Enlace.USB); } });
            }
        });
    }

    private class Cliente extends WebViewClient {
        private boolean fallo;

        @Override public void onPageStarted(WebView v, String url, android.graphics.Bitmap i) { fallo = false; }

        @Override
        public void onReceivedSslError(WebView v, SslErrorHandler h, SslError e) {
            // El certificado es propio: vale solo si es exactamente el de la PC emparejada.
            byte[] c = SslCertificate.saveState(e.getCertificate()).getByteArray("x509-certificate");
            if (c != null && enlace.esLaPc(c)) h.proceed(); else h.cancel();
        }

        @Override public boolean shouldOverrideUrlLoading(WebView v, String url) { return true; }

        @Override
        public void onReceivedError(WebView v, WebResourceRequest p, WebResourceError e) {
            if (p.isForMainFrame()) { fallo = true; reintentar(null); }
        }

        @Override
        public void onReceivedHttpError(WebView v, WebResourceRequest p, WebResourceResponse r) {
            if (p.isForMainFrame()) { fallo = true; reintentar(r.getStatusCode() == 401 ? "La clave cambió: conectá la tablet a la PC por USB" : null); }
        }

        @Override
        public void onPageFinished(WebView v, String url) {
            if (fallo || conectadaPor == null) return;
            sinPcDesde = 0;
            web.setVisibility(View.VISIBLE);
            espera.setVisibility(View.GONE);
            ajustarPantalla();
        }

        private void reintentar(String motivo) {
            perdida();
            if (motivo != null) aviso.setText(motivo);
            buscar(5_000);
        }
    }

    // ---------- lo que la página puede pedirle a la tablet ----------

    private class Puente {
        @JavascriptInterface public String bateria() { return bateria; }

        @JavascriptInterface public void perdida() {
            pantalla.post(new Runnable() { @Override public void run() { Principal.this.perdida(); } });
        }

        /** Suena y vuelve a subir el brillo: hay algo para contestar. */
        @JavascriptInterface public void avisar() {
            pantalla.post(new Runnable() {
                @Override public void run() {
                    despierta();
                    Ringtone r = RingtoneManager.getRingtone(Principal.this, RingtoneManager.getDefaultUri(RingtoneManager.TYPE_NOTIFICATION));
                    if (r != null) r.play();
                }
            });
        }

        @JavascriptInterface public void menu() {
            pantalla.post(new Runnable() { @Override public void run() { Principal.this.menu(); } });
        }
    }

    private void menu() {
        new AlertDialog.Builder(this)
                .setItems(new String[]{"Volver al panel", "Ajustes de Android", "Otras apps"}, new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int cual) {
                        if (cual == 1) startActivity(new Intent(Settings.ACTION_SETTINGS));
                        if (cual == 2) otroInicio();
                    }
                }).show();
    }

    private void otroInicio() {
        Intent casa = new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME);
        for (ResolveInfo r : getPackageManager().queryIntentActivities(casa, 0)) {
            String paquete = r.activityInfo.packageName;
            if (paquete.equals(getPackageName()) || paquete.equals("com.android.settings")) continue;
            startActivity(casa.setClassName(paquete, r.activityInfo.name).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
            return;
        }
    }

    // ---------- batería y pantalla ----------

    private final BroadcastReceiver alCambiarBateria = new BroadcastReceiver() {
        @Override
        public void onReceive(Context c, Intent i) {
            int nivel = 100 * i.getIntExtra(BatteryManager.EXTRA_LEVEL, 0) / Math.max(1, i.getIntExtra(BatteryManager.EXTRA_SCALE, 100));
            int estado = i.getIntExtra(BatteryManager.EXTRA_STATUS, 0);
            boolean carga = estado == BatteryManager.BATTERY_STATUS_CHARGING || estado == BatteryManager.BATTERY_STATUS_FULL;
            int enchufe = i.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0);
            boolean enchufada = enchufe != 0;
            // El USB de la PC suele dar menos de lo que gasta: Android dice "cargando" aunque la batería baje.
            if (enchufe == BatteryManager.BATTERY_PLUGGED_USB)
                carga &= ((BatteryManager) getSystemService(BATTERY_SERVICE)).getIntProperty(BatteryManager.BATTERY_PROPERTY_CURRENT_NOW) >= 0;
            int temp = Math.round(i.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, 0) / 10f);
            if (enchufada != corriente) { corriente = enchufada; ajustarPantalla(); }
            String nueva = "{\"nivel\":" + nivel + ",\"carga\":" + carga + ",\"temp\":" + temp + "}";
            if (nueva.equals(bateria)) return;
            bateria = nueva;
            if (conectadaPor != null) web.evaluateJavascript("window.bateria&&bateria(" + nueva + ")", null);
        }
    };

    private final Runnable atenuar = new Runnable() {
        @Override public void run() { atenuada = true; ajustarPantalla(); }
    };

    /** Baja el brillo si nadie la toca; sin PC y sin cargador durante un rato, la deja dormir. */
    private void ajustarPantalla() {
        WindowManager.LayoutParams p = getWindow().getAttributes();
        float brillo = atenuada ? 0.2f : WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE;
        if (p.screenBrightness != brillo) { p.screenBrightness = brillo; getWindow().setAttributes(p); }
        boolean dormir = !corriente && sinPcDesde != 0 && SystemClock.elapsedRealtime() - sinPcDesde > DORMIR;
        if (dormir) getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        else getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
    }

    @Override
    public boolean dispatchTouchEvent(MotionEvent e) {
        if (e.getActionMasked() == MotionEvent.ACTION_DOWN) despierta();
        return super.dispatchTouchEvent(e);
    }

    private void despierta() {
        pantalla.removeCallbacks(atenuar);
        pantalla.postDelayed(atenuar, ATENUAR);
        if (atenuada) { atenuada = false; ajustarPantalla(); }
    }

    // ---------- ciclo de vida ----------

    @Override
    protected void onStart() {
        super.onStart();
        visible = true;
        web.onResume();
        despierta();
        if (conectadaPor == null) { if (sinPcDesde != 0) sinPcDesde = SystemClock.elapsedRealtime(); buscar(0); }
    }

    @Override
    protected void onStop() {
        super.onStop();
        visible = false;
        web.onPause();
        red.removeCallbacks(busqueda);
        pantalla.removeCallbacks(atenuar);
    }

    @Override
    protected void onDestroy() {
        unregisterReceiver(alCambiarBateria);
        red.getLooper().quit();
        web.destroy();
        super.onDestroy();
    }

    @Override public void onBackPressed() { }

    @Override
    public void onWindowFocusChanged(boolean foco) {
        super.onWindowFocusChanged(foco);
        if (foco) getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_FULLSCREEN | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY);
    }
}
