package com.botonera;

import android.content.Context;
import android.content.SharedPreferences;
import android.net.DhcpInfo;
import android.net.wifi.WifiManager;

import java.io.IOException;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.security.GeneralSecurityException;
import java.security.MessageDigest;
import java.security.SecureRandom;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import java.util.LinkedHashSet;

import javax.crypto.Mac;
import javax.crypto.spec.SecretKeySpec;
import javax.net.ssl.SSLContext;
import javax.net.ssl.SSLSocket;
import javax.net.ssl.TrustManager;
import javax.net.ssl.X509TrustManager;

/** Encuentra la PC: primero por el cable, después en las direcciones conocidas y por último preguntando en la red. */
class Enlace {
    static final String USB = "127.0.0.1";
    private final Context contexto;
    private final SharedPreferences pc;

    Enlace(Context c) {
        contexto = c.getApplicationContext();
        pc = c.getSharedPreferences("pc", Context.MODE_PRIVATE);
    }

    boolean emparejada() { return pc.contains("clave"); }
    String clave() { return pc.getString("clave", ""); }
    int puerto() { return pc.getInt("puerto", 8770); }

    boolean esLaPc(byte[] certificado) {
        try {
            byte[] h = MessageDigest.getInstance("SHA-256").digest(certificado);
            StringBuilder t = new StringBuilder();
            for (byte b : h) t.append(String.format("%02x", b));
            return t.toString().equals(pc.getString("huella", ""));
        } catch (GeneralSecurityException e) {
            return false;
        }
    }

    /** Devuelve la dirección de la PC, o null si no aparece. Bloquea: usar fuera del hilo de pantalla. */
    String buscar() {
        if (!emparejada()) return null;
        if (responde(USB)) return USB;
        LinkedHashSet<String> lista = new LinkedHashSet<>();
        lista.add(pc.getString("ultima", ""));
        for (String ip : pc.getString("ips", "").split(",")) lista.add(ip);
        lista.remove("");
        for (String ip : lista) if (responde(ip)) return recordar(ip);
        String ip = preguntar();
        return ip != null && responde(ip) ? recordar(ip) : null;
    }

    private String recordar(String ip) {
        if (!ip.equals(pc.getString("ultima", ""))) pc.edit().putString("ultima", ip).apply();
        return ip;
    }

    /** Solo cuenta como respuesta un saludo TLS con el certificado exacto de la PC emparejada. */
    boolean responde(String ip) {
        try (Socket s = new Socket()) {
            s.connect(new InetSocketAddress(ip, puerto()), 1500);
            s.setSoTimeout(3000);
            SSLContext tls = SSLContext.getInstance("TLS");
            tls.init(null, new TrustManager[]{new X509TrustManager() {
                @Override public void checkClientTrusted(X509Certificate[] c, String a) throws CertificateException { throw new CertificateException(); }
                @Override public void checkServerTrusted(X509Certificate[] c, String a) throws CertificateException {
                    if (!esLaPc(c[0].getEncoded())) throw new CertificateException("No es la PC emparejada");
                }
                @Override public X509Certificate[] getAcceptedIssuers() { return new X509Certificate[0]; }
            }}, null);
            SSLSocket seguro = (SSLSocket) tls.getSocketFactory().createSocket(s, ip, puerto(), true);
            seguro.startHandshake();
            seguro.close();
            return true;
        } catch (IOException | GeneralSecurityException e) {
            return false;
        }
    }

    /** Si el router le cambió la dirección a la PC, la pregunta va firmada y solo la PC emparejada sabe contestar. */
    private String preguntar() {
        try (DatagramSocket s = new DatagramSocket()) {
            s.setBroadcast(true);
            s.setSoTimeout(700);
            byte[] azar = new byte[16], m = new byte[52];
            new SecureRandom().nextBytes(azar);
            System.arraycopy("BTN?".getBytes("US-ASCII"), 0, m, 0, 4);
            System.arraycopy(azar, 0, m, 4, 16);
            System.arraycopy(firmar("busco", azar), 0, m, 20, 32);
            byte[] esperado = firmar("aqui", azar);
            s.send(new DatagramPacket(m, m.length, difusion(), puerto()));
            byte[] r = new byte[64];
            for (int i = 0; i < 4; i++) {
                DatagramPacket p = new DatagramPacket(r, r.length);
                s.receive(p);
                byte[] dato = new byte[p.getLength()];
                System.arraycopy(r, 0, dato, 0, dato.length);
                if (MessageDigest.isEqual(dato, esperado)) return p.getAddress().getHostAddress();
            }
        } catch (IOException | GeneralSecurityException e) {
            return null;
        }
        return null;
    }

    private byte[] firmar(String prefijo, byte[] azar) throws GeneralSecurityException, IOException {
        Mac mac = Mac.getInstance("HmacSHA256");
        mac.init(new SecretKeySpec(clave().getBytes("US-ASCII"), "HmacSHA256"));
        mac.update(prefijo.getBytes("US-ASCII"));
        return mac.doFinal(azar);
    }

    private InetAddress difusion() throws IOException {
        DhcpInfo d = ((WifiManager) contexto.getSystemService(Context.WIFI_SERVICE)).getDhcpInfo();
        int b = d == null || d.netmask == 0 ? -1 : (d.ipAddress & d.netmask) | ~d.netmask;
        return InetAddress.getByAddress(new byte[]{(byte) b, (byte) (b >> 8), (byte) (b >> 16), (byte) (b >> 24)});
    }
}
