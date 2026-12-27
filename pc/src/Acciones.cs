using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Foundation;
using Windows.Media.Control;

namespace Botonera
{
    static class Teclado
    {
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        public static void Pulsar(byte vk)
        {
            keybd_event(vk, 0, 1, UIntPtr.Zero);
            keybd_event(vk, 0, 3, UIntPtr.Zero);
        }
    }

    static class Acciones
    {
        public static void Abrir(Boton b)
        {
            ProcessStartInfo p = new ProcessStartInfo(b.Abrir, b.Argumentos) { UseShellExecute = true };
            if (File.Exists(b.Abrir)) p.WorkingDirectory = Path.GetDirectoryName(b.Abrir);
            // Una tecla sin efecto le da a este proceso el derecho de poner la ventana nueva al frente.
            Teclado.Pulsar(0xFC);
            using (Process.Start(p)) { }
        }

        /// Las únicas órdenes sobre Windows que acepta la botonera.
        public static bool Sistema(string que)
        {
            switch (que)
            {
                case "ajustes":
                    Teclado.Pulsar(0xFC);
                    using (Process.Start(new ProcessStartInfo("ms-settings:") { UseShellExecute = true })) { }
                    return true;
                case "suspender": Luego(delegate { System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false); }); return true;
                // Sin /f: si un programa tiene algo sin guardar, Windows pregunta en vez de cerrarlo.
                case "reiniciar": Luego(delegate { Apagado("/r /t 0"); }); return true;
                case "apagar": Luego(delegate { Apagado("/s /t 0"); }); return true;
                default: return false;
            }
        }

        static void Apagado(string args)
        {
            string exe = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
            using (Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true })) { }
        }

        /// Da tiempo a que la tablet reciba la respuesta antes de que se corte la conexión.
        static void Luego(ThreadStart f)
        {
            new Thread(delegate() { Thread.Sleep(600); f(); }) { IsBackground = true }.Start();
        }
    }

    /// Ilustración del panel: cualquier .webp de ui\\personajes; la elegida se recuerda en la PC.
    static class Personajes
    {
        public static readonly string Carpeta = Path.Combine(Programa.Carpeta, "ui", "personajes");
        static readonly string memoria = Path.Combine(Programa.Carpeta, "datos", "personaje.txt");
        static string elegido;

        public static string Ruta(string nombre) { return Path.Combine(Carpeta, nombre + ".webp"); }

        public static string[] Lista()
        {
            if (!Directory.Exists(Carpeta)) return new string[0];
            string[] l = Directory.GetFiles(Carpeta, "*.webp");
            for (int i = 0; i < l.Length; i++) l[i] = Path.GetFileNameWithoutExtension(l[i]);
            return l;
        }

        public static string Elegido
        {
            get
            {
                if (elegido != null) return elegido;
                string[] l = Lista();
                string antes = File.Exists(memoria) ? File.ReadAllText(memoria).Trim() : null;
                elegido = antes == "" || Array.IndexOf(l, antes) >= 0 ? antes : l.Length > 0 ? l[0] : "";
                return elegido;
            }
        }

        /// Con nombre vacío no se muestra ninguna.
        public static bool Elegir(string nombre)
        {
            if (nombre != "" && Array.IndexOf(Lista(), nombre) < 0) return false;
            elegido = nombre;
            Directory.CreateDirectory(Path.GetDirectoryName(memoria));
            File.WriteAllText(memoria, nombre);
            return true;
        }
    }

    static class Medios
    {
        static GlobalSystemMediaTransportControlsSessionManager gestor;

        static T Esperar<T>(IAsyncOperation<T> op)
        {
            using (ManualResetEvent listo = new ManualResetEvent(false))
            {
                op.Completed = delegate { try { listo.Set(); } catch (ObjectDisposedException) { } };
                if (!listo.WaitOne(1500)) throw new TimeoutException();
                return op.GetResults();
            }
        }

        static GlobalSystemMediaTransportControlsSession Sesion()
        {
            if (gestor == null) gestor = Esperar(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            return gestor.GetCurrentSession();
        }

        public static Dictionary<string, object> Leer()
        {
            try
            {
                GlobalSystemMediaTransportControlsSession s = Sesion();
                if (s == null) return null;
                GlobalSystemMediaTransportControlsSessionMediaProperties p = Esperar(s.TryGetMediaPropertiesAsync());
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["titulo"] = p.Title;
                d["autor"] = p.Artist;
                d["suena"] = s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                return d;
            }
            catch (Exception) { gestor = null; return null; } // la sesión puede cerrarse entre una llamada y otra
        }

        /// Le habla a la sesión que se ve en el panel; si no hay ninguna, usa la tecla multimedia.
        public static bool Ordenar(string que)
        {
            byte tecla = que == "pausa" ? (byte)0xB3 : que == "siguiente" ? (byte)0xB0 : que == "anterior" ? (byte)0xB1 : (byte)0;
            if (tecla == 0) return false;
            try
            {
                GlobalSystemMediaTransportControlsSession s = Sesion();
                if (s != null && Esperar(que == "pausa" ? s.TryTogglePlayPauseAsync() : que == "siguiente" ? s.TrySkipNextAsync() : s.TrySkipPreviousAsync())) return true;
            }
            catch (Exception) { gestor = null; }
            Teclado.Pulsar(tecla);
            return true;
        }
    }

    static class Sonido
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerador { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown), ComImport]
        interface IMMDeviceEnumerator
        {
            int NoUsada1();
            [PreserveSig] int GetDefaultAudioEndpoint(int flujo, int rol, out IMMDevice d);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown), ComImport]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown), ComImport]
        interface IAudioEndpointVolume
        {
            int NoUsada1(); int NoUsada2(); int NoUsada3(); int NoUsada4();
            [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid ctx);
            int NoUsada5();
            [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
            int NoUsada6(); int NoUsada7(); int NoUsada8(); int NoUsada9();
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
        }

        static Guid nadie = Guid.Empty;

        /// Usa siempre la salida predeterminada del momento (parlantes, auriculares).
        static bool Con(Action<IAudioEndpointVolume> f)
        {
            object e = new Enumerador(), v = null;
            IMMDevice d = null;
            try
            {
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                if (((IMMDeviceEnumerator)e).GetDefaultAudioEndpoint(0, 1, out d) != 0 || d.Activate(ref iid, 23, IntPtr.Zero, out v) != 0) return false;
                f((IAudioEndpointVolume)v);
                return true;
            }
            finally
            {
                if (v != null) Marshal.ReleaseComObject(v);
                if (d != null) Marshal.ReleaseComObject(d);
                Marshal.ReleaseComObject(e);
            }
        }

        public static bool Leer(out float vol, out bool mudo)
        {
            float a = 0; bool b = false;
            bool ok = Con(delegate(IAudioEndpointVolume v) { v.GetMasterVolumeLevelScalar(out a); v.GetMute(out b); });
            vol = a; mudo = b;
            return ok;
        }

        public static void Fijar(float x)
        {
            if (float.IsNaN(x)) return;
            x = Math.Max(0, Math.Min(1, x));
            Con(delegate(IAudioEndpointVolume v) { v.SetMasterVolumeLevelScalar(x, ref nadie); if (x > 0) v.SetMute(false, ref nadie); });
        }

        public static void Silenciar(bool m) { Con(delegate(IAudioEndpointVolume v) { v.SetMute(m, ref nadie); }); }
    }

    /// Ícono que muestra Windows para un programa, acceso directo o carpeta.
    static class Iconos
    {
        [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown), ComImport]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(System.Drawing.Size tam, int flags, out IntPtr hbm); }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP { public int Tipo, Ancho, Alto, Paso; public short Planos, Bits; public IntPtr Datos; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string ruta, IntPtr bc, ref Guid iid, out IShellItemImageFactory f);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int n, out BITMAP b);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        public static byte[] Png(string ruta, int lado)
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                if (ruta.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) // los juegos de Steam traen su ícono aparte
                    foreach (string l in File.ReadAllLines(ruta))
                        if (l.StartsWith("IconFile=") && File.Exists(l.Substring(9))) { ruta = l.Substring(9); break; }
                Guid iid = typeof(IShellItemImageFactory).GUID;
                IShellItemImageFactory f;
                SHCreateItemFromParsingName(ruta, IntPtr.Zero, ref iid, out f);
                if (f.GetImage(new System.Drawing.Size(lado, lado), 4, out h) != 0) return null;
                BITMAP b;
                GetObject(h, Marshal.SizeOf(typeof(BITMAP)), out b);
                if (b.Bits != 32) return null;
                using (Bitmap vista = new Bitmap(b.Ancho, b.Alto, b.Paso, PixelFormat.Format32bppPArgb, b.Datos))
                using (Bitmap copia = new Bitmap(vista))
                using (MemoryStream m = new MemoryStream())
                {
                    copia.RotateFlip(RotateFlipType.RotateNoneFlipY); // el mapa de Windows viene de abajo hacia arriba
                    copia.Save(m, ImageFormat.Png);
                    return m.ToArray();
                }
            }
            catch (Exception e) { Programa.Anotar("Ícono de " + ruta + ": " + e.Message); return null; }
            finally { if (h != IntPtr.Zero) DeleteObject(h); }
        }
    }
}
