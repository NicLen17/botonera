using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace Botonera
{
    /// Agranda textos e íconos de un monitor (la misma escala de Configuración, Pantalla) mientras se lo mira desde la tablet, y la devuelve al cerrar.
    /// La original se anota antes de tocarla: si Botonera se corta, se devuelve la próxima vez que abre.
    static class Escala
    {
        static readonly int[] Todas = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };
        static readonly object candado = new object();
        static Dictionary<string, int> preferidas = new Dictionary<string, int>(), originales = new Dictionary<string, int>(), puestas = new Dictionary<string, int>();
        static string Ruta { get { return Path.Combine(Programa.Carpeta, "datos", "escala.json"); } }

        public class Dato
        {
            public string Clave;
            public int Actual = 100, Preferida;
            public List<int> Posibles = new List<int>();
            internal byte[] Origen; // adaptador y salida, como los pide Windows
            internal int Minimo;
            internal Point Esquina;
        }

        static List<Dato> Monitores()
        {
            List<Dato> l = new List<Dato>();
            uint n, k;
            if (GetDisplayConfigBufferSizes(2, out n, out k) != 0) return l;
            byte[] rutas = new byte[n * 72], modos = new byte[k * 64];
            if (QueryDisplayConfig(2, ref n, rutas, ref k, modos, IntPtr.Zero) != 0) return l;
            for (int i = 0; i < n; i++)
            {
                int o = i * 72;
                uint modo = BitConverter.ToUInt32(rutas, o + 12);
                if (modo >= k) continue;
                Dato d = new Dato { Origen = new byte[12], Esquina = new Point(BitConverter.ToInt32(modos, (int)modo * 64 + 28), BitConverter.ToInt32(modos, (int)modo * 64 + 32)) };
                Array.Copy(rutas, o, d.Origen, 0, 12);
                byte[] e = Pedido(-3, 32, d.Origen);
                if (DisplayConfigGetDeviceInfo(e) != 0) continue;
                int min = BitConverter.ToInt32(e, 20), actual = BitConverter.ToInt32(e, 24), max = BitConverter.ToInt32(e, 28);
                if (min > 0 || actual < min || max < actual || max - min >= Todas.Length) continue;
                d.Minimo = min;
                d.Actual = Todas[actual - min];
                for (int j = 0; j <= max - min; j++) d.Posibles.Add(Todas[j]);
                // El nombre del aparato no cambia entre reinicios; el número de pantalla, sí.
                byte[] destino = new byte[12];
                Array.Copy(rutas, o + 20, destino, 0, 12);
                byte[] t = Pedido(2, 420, destino);
                if (DisplayConfigGetDeviceInfo(t) != 0) continue;
                d.Clave = Encoding.Unicode.GetString(t, 164, 256).Split('\0')[0];
                if (d.Clave != "") l.Add(d);
            }
            return l;
        }

        static byte[] Pedido(int tipo, int largo, byte[] quien)
        {
            byte[] b = new byte[largo];
            BitConverter.GetBytes(tipo).CopyTo(b, 0);
            BitConverter.GetBytes(largo).CopyTo(b, 4);
            quien.CopyTo(b, 8);
            return b;
        }

        static bool Aplicar(Dato d, int cuanto)
        {
            int i = d.Posibles.IndexOf(cuanto);
            if (i < 0) return false;
            byte[] b = Pedido(-4, 24, d.Origen);
            BitConverter.GetBytes(i + d.Minimo).CopyTo(b, 20);
            return DisplayConfigSetDeviceInfo(b) == 0;
        }

        /// Null si Windows no deja cambiarla en ese monitor.
        public static Dato Leer(Rectangle monitor)
        {
            lock (candado)
            {
                Dato d = Monitores().Find(delegate(Dato x) { return x.Esquina == monitor.Location; });
                if (d != null) preferidas.TryGetValue(d.Clave, out d.Preferida);
                return d;
            }
        }

        /// Cambia la escala de ese monitor y la recuerda para la próxima. Devuelve la que quedó, o 0 si no se pudo.
        public static int Poner(Rectangle monitor, int cuanto)
        {
            lock (candado)
            {
                Dato d = Monitores().Find(delegate(Dato x) { return x.Esquina == monitor.Location; });
                if (d == null || !d.Posibles.Contains(cuanto)) return 0;
                preferidas[d.Clave] = cuanto;
                if (d.Actual != cuanto)
                {
                    if (!originales.ContainsKey(d.Clave)) originales[d.Clave] = d.Actual;
                    puestas[d.Clave] = cuanto;
                    if (!Guardar()) return 0; // sin la original anotada no se toca nada
                    if (!Aplicar(d, cuanto)) return 0;
                }
                else Guardar();
                return cuanto;
            }
        }

        /// Devuelve cada monitor a como estaba. Si la persona la cambió mientras tanto, se respeta la suya.
        public static void Restaurar()
        {
            lock (candado)
            {
                if (originales.Count == 0) return;
                foreach (Dato d in Monitores())
                {
                    int original, puesta;
                    if (!originales.TryGetValue(d.Clave, out original)) continue;
                    if (puestas.TryGetValue(d.Clave, out puesta) && d.Actual == puesta && d.Actual != original && !Aplicar(d, original))
                    {
                        Programa.Anotar("Escala: no se pudo devolver al " + original + " %");
                        continue;
                    }
                    originales.Remove(d.Clave);
                    puestas.Remove(d.Clave);
                }
                Guardar();
            }
        }

        public static void Iniciar()
        {
            try
            {
                if (File.Exists(Ruta))
                {
                    Dictionary<string, Dictionary<string, int>> d = new JavaScriptSerializer().Deserialize<Dictionary<string, Dictionary<string, int>>>(File.ReadAllText(Ruta));
                    preferidas = d["preferidas"]; originales = d["originales"]; puestas = d["puestas"];
                }
            }
            catch (Exception e) { Programa.Anotar("Escala: " + e.Message); }
            Restaurar();
            AppDomain.CurrentDomain.ProcessExit += delegate { Restaurar(); };
        }

        static bool Guardar()
        {
            try { File.WriteAllText(Ruta, new JavaScriptSerializer().Serialize(new { preferidas = preferidas, originales = originales, puestas = puestas })); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint cuales, out uint rutas, out uint modos);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint cuales, ref uint n, [Out] byte[] rutas, ref uint k, [Out] byte[] modos, IntPtr nada);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo([In, Out] byte[] d);
        [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(byte[] d);
    }
}
