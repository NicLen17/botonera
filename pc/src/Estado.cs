using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Botonera
{
    /// Toma una muestra de la PC cada 2 s, y solo mientras hay una pantalla mirando.
    class Estado
    {
        const int Intervalo = 2000;
        readonly Configuracion config;
        readonly object candado = new object();
        readonly AutoResetEvent despertar = new AutoResetEvent(false);
        readonly JavaScriptSerializer js = new JavaScriptSerializer();
        readonly Procesador cpu = new Procesador();
        string ultimo;
        long numero;
        int mirando;
        public Pantalla Pantalla; // null en la vista previa
        public Permisos Permisos;
        public Notificaciones Notificaciones;

        public Estado(Configuracion config)
        {
            this.config = config;
            new Thread(Medir) { IsBackground = true, Name = "medir" }.Start();
        }

        public void Entrar() { lock (candado) { mirando++; ultimo = null; } despertar.Set(); }
        public void Salir() { lock (candado) mirando--; }
        public void Avisar() { despertar.Set(); }

        public string Esperar(ref long visto)
        {
            lock (candado)
            {
                while (ultimo == null || numero == visto) Monitor.Wait(candado);
                visto = numero;
                return ultimo;
            }
        }

        void Medir()
        {
            while (true)
            {
                bool activo;
                lock (candado) activo = mirando > 0;
                despertar.WaitOne(activo ? Intervalo : Timeout.Infinite);
                string t;
                try { t = js.Serialize(Muestra()); }
                catch (Exception e) { Programa.Anotar("Medición: " + e.Message); continue; }
                lock (candado) { ultimo = t; numero++; Monitor.PulseAll(candado); }
            }
        }

        Dictionary<string, object> Muestra()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            DateTimeOffset ahora = DateTimeOffset.Now;
            d["hora"] = ahora.ToUnixTimeMilliseconds();
            d["zona"] = (int)ahora.Offset.TotalMinutes;
            d["cpu"] = cpu.Uso();
            d["ghz"] = cpu.Ghz();
            double usada, total;
            Memoria.Leer(out usada, out total);
            d["ram"] = (int)Math.Round(100 * usada / total);
            d["ramGb"] = Math.Round(usada, 1);
            Amd.Lectura g = Amd.Leer();
            d["gpu"] = g.Uso;
            d["gpuT"] = g.Grafica;
            d["gpuNombre"] = g.Nombre;
            float vol; bool mudo;
            if (Sonido.Leer(out vol, out mudo)) { d["vol"] = Math.Round(vol, 2); d["mudo"] = mudo; }
            d["medio"] = Medios.Leer();
            d["personaje"] = Personajes.Elegido;
            d["tema"] = config.Tema;
            d["medidas"] = config.Medidas;
            d["pantalla"] = Pantalla == null ? "no" : Pantalla.Modo;
            d["avisos"] = Permisos == null || Notificaciones == null ? "" : Permisos.Cambios + "." + Notificaciones.Cambios;
            d["v"] = config.Version;
            d["ui"] = VersionInterfaz();
            return d;
        }

        static string VersionInterfaz()
        {
            long m = 0;
            foreach (string f in Directory.GetFiles(Path.Combine(Programa.Carpeta, "ui"))) m = Math.Max(m, File.GetLastWriteTimeUtc(f).Ticks);
            return m.ToString();
        }
    }

    class Procesador
    {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long ocio, out long nucleo, out long usuario);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string origen, IntPtr dato, out IntPtr consulta);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr consulta, string ruta, IntPtr dato, out IntPtr contador);
        [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr consulta);
        [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterValue(IntPtr contador, uint formato, IntPtr tipo, out Valor v);
        [StructLayout(LayoutKind.Explicit)] struct Valor { [FieldOffset(0)] public int Estado; [FieldOffset(8)] public double Numero; }

        long ocio0, total0;
        IntPtr consulta, contador;
        readonly double baseGhz;

        public Procesador()
        {
            object mhz = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", null);
            baseGhz = mhz is int ? (int)mhz / 1000.0 : 0;
            if (PdhOpenQuery(null, IntPtr.Zero, out consulta) == 0)
                PdhAddEnglishCounter(consulta, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out contador);
        }

        /// Frecuencia media real, incluido el turbo.
        public double? Ghz()
        {
            Valor v;
            if (contador == IntPtr.Zero || baseGhz == 0 || PdhCollectQueryData(consulta) != 0) return null;
            if (PdhGetFormattedCounterValue(contador, 0x8200, IntPtr.Zero, out v) != 0 || v.Numero <= 0) return null;
            return Math.Round(baseGhz * v.Numero / 100, 1);
        }

        public int Uso()
        {
            long o, n, u;
            GetSystemTimes(out o, out n, out u);
            long total = n + u, dt = total - total0, dOcio = o - ocio0;
            total0 = total; ocio0 = o;
            return dt <= 0 ? 0 : (int)Math.Round(100.0 * (dt - dOcio) / dt);
        }
    }

    static class Memoria
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        public static void Leer(out double usada, out double total)
        {
            MEMORYSTATUSEX m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(m);
            GlobalMemoryStatusEx(ref m);
            total = m.ullTotalPhys / 1073741824.0;
            usada = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
        }
    }

    /// Sensores de AMD a través de su controlador (sin permisos de administrador).
    static class Amd
    {
        public struct Lectura { public int? Grafica, Uso; public string Nombre; }

        const int Tamano = 1572, Borde = 8, ActividadGpu = 19;
        delegate IntPtr Reservar(int n);
        static readonly Reservar reservar = Marshal.AllocHGlobal;
        [DllImport("atiadlxx.dll")] static extern int ADL2_Main_Control_Create(Reservar m, int conectados, out IntPtr ctx);
        [DllImport("atiadlxx.dll")] static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr ctx, out int n);
        [DllImport("atiadlxx.dll")] static extern int ADL2_Adapter_AdapterInfo_Get(IntPtr ctx, IntPtr info, int tam);
        [DllImport("atiadlxx.dll")] static extern int ADL2_New_QueryPMLogData_Get(IntPtr ctx, int indice, IntPtr datos);

        static IntPtr ctx, datos;
        static List<int> indices;
        static readonly Dictionary<int, string> nombres = new Dictionary<int, string>();

        static void Preparar()
        {
            indices = new List<int>();
            try
            {
                if (ADL2_Main_Control_Create(reservar, 1, out ctx) != 0) return;
                int n;
                ADL2_Adapter_NumberOfAdapters_Get(ctx, out n);
                if (n <= 0) return;
                IntPtr info = Marshal.AllocHGlobal(Tamano * n);
                for (int i = 0; i < Tamano * n; i += 4) Marshal.WriteInt32(info, i, 0);
                if (ADL2_Adapter_AdapterInfo_Get(ctx, info, Tamano * n) == 0)
                {
                    List<int> buses = new List<int>();
                    for (int i = 0; i < n; i++)
                    {
                        int bus = Marshal.ReadInt32(info, i * Tamano + 264);
                        if (buses.Contains(bus)) continue;
                        buses.Add(bus);
                        int indice = Marshal.ReadInt32(info, i * Tamano + 4);
                        indices.Add(indice);
                        string nombre = Marshal.PtrToStringAnsi(IntPtr.Add(info, i * Tamano + 280)) ?? "";
                        nombres[indice] = nombre.Replace("(TM)", "").Replace("AMD ", "").Replace("Radeon ", "").Trim();
                    }
                }
                Marshal.FreeHGlobal(info);
                datos = Marshal.AllocHGlobal(8192);
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        static int? Sensor(int k)
        {
            return Marshal.ReadInt32(datos, 4 + k * 8) != 0 ? (int?)Marshal.ReadInt32(datos, 8 + k * 8) : null;
        }

        public static Lectura Leer()
        {
            Lectura l = new Lectura();
            if (indices == null) Preparar();
            foreach (int i in indices)
            {
                for (int k = 0; k < 8192; k += 4) Marshal.WriteInt32(datos, k, 0);
                if (ADL2_New_QueryPMLogData_Get(ctx, i, datos) != 0) continue;
                if (Sensor(Borde) == null) continue; // la gráfica integrada no tiene este sensor
                l.Grafica = Sensor(Borde);
                l.Uso = Sensor(ActividadGpu);
                l.Nombre = nombres[i];
                break;
            }
            return l;
        }
    }
}
