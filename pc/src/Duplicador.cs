using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Botonera
{
    /// Copia un monitor directo de la placa de video (Desktop Duplication) y lo achica al tamaño de la tablet.
    /// Es varias veces más rápido que GDI y avisa cuando algo cambió. Si no se puede usar, Pantalla sigue con GDI.
    unsafe class Duplicador : IDisposable
    {
        public enum Resultado { Nueva, Igual, Falla }

        IntPtr placa, contexto, salida, copia;
        int ancho, alto, giro; // de la imagen tal como la entrega la placa, sin girar
        Rectangle monitor;
        bool hayImagen;

        public bool Sirve(Rectangle m) { return salida != IntPtr.Zero && m == monitor; }

        public bool Abrir(Rectangle m)
        {
            Dispose();
            IntPtr fabrica = IntPtr.Zero;
            try
            {
                Guid g = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
                if (CreateDXGIFactory1(ref g, out fabrica) < 0) return false;
                for (uint a = 0; a < 16; a++)
                {
                    IntPtr adaptador;
                    if (Ver<Enumerar>(fabrica, 12)(fabrica, a, out adaptador) < 0) return false;
                    try
                    {
                        for (uint o = 0; o < 16; o++)
                        {
                            IntPtr s;
                            if (Ver<Enumerar>(adaptador, 7)(adaptador, o, out s) < 0) break;
                            try
                            {
                                byte* d = stackalloc byte[96];
                                if (Ver<Describir>(s, 7)(s, d) < 0) continue;
                                int* r = (int*)(d + 64);
                                if (Rectangle.FromLTRB(r[0], r[1], r[2], r[3]) != m) continue;
                                giro = Math.Max(1, r[5]);
                                return Duplicar(adaptador, s, m);
                            }
                            finally { Marshal.Release(s); }
                        }
                    }
                    finally { Marshal.Release(adaptador); }
                }
                return false;
            }
            finally { if (fabrica != IntPtr.Zero) Marshal.Release(fabrica); }
        }

        bool Duplicar(IntPtr adaptador, IntPtr s, Rectangle m)
        {
            int nivel;
            if (D3D11CreateDevice(adaptador, 0, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out placa, out nivel, out contexto) < 0) return false;
            Guid g = new Guid("00cddea8-939b-4b83-a340-a685226666cc");
            IntPtr s1;
            if (Marshal.QueryInterface(s, ref g, out s1) < 0) { Dispose(); return false; }
            int hr = Ver<Duplicado>(s1, 22)(s1, placa, out salida);
            Marshal.Release(s1);
            if (hr < 0) { salida = IntPtr.Zero; Dispose(); return false; }
            bool acostado = giro == 2 || giro == 4;
            ancho = acostado ? m.Height : m.Width;
            alto = acostado ? m.Width : m.Height;
            // Una textura que el procesador puede leer.
            uint[] t = { (uint)ancho, (uint)alto, 1, 1, 87, 1, 0, 3, 0, 0x20000, 0 };
            fixed (uint* p = t) hr = Ver<CrearTextura>(placa, 5)(placa, p, IntPtr.Zero, out copia);
            if (hr < 0) { copia = IntPtr.Zero; Dispose(); return false; }
            monitor = m;
            hayImagen = false;
            return true;
        }

        /// Espera hasta tantos milisegundos a que cambie el monitor.
        public Resultado Esperar(int ms)
        {
            if (salida == IntPtr.Zero) return Resultado.Falla;
            long* info = stackalloc long[6];
            IntPtr r;
            int hr = Ver<Tomar>(salida, 8)(salida, (uint)ms, info, out r);
            if (hr == unchecked((int)0x887A0027)) return Resultado.Igual;
            if (hr < 0) { Dispose(); return Resultado.Falla; } // cambió la resolución, se bloqueó la PC, etc.
            try
            {
                if (info[0] != 0 || !hayImagen)
                {
                    Guid g = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                    IntPtr t;
                    if (Marshal.QueryInterface(r, ref g, out t) < 0) { return Resultado.Falla; }
                    Ver<Copiar>(contexto, 47)(contexto, copia, t);
                    Marshal.Release(t);
                    hayImagen = true;
                }
            }
            finally
            {
                Marshal.Release(r);
                Ver<Soltar>(salida, 14)(salida);
            }
            return Resultado.Nueva; // también si solo se movió el cursor
        }

        /// Escribe la parte r del monitor, achicada a w por h, en destino (32 bits, sin relleno).
        public bool Achicar(Rectangle r, IntPtr destino, int w, int h)
        {
            if (!hayImagen || w > r.Width || h > r.Height || r.X < 0 || r.Y < 0 || r.Right > monitor.Width || r.Bottom > monitor.Height) return false;
            Mapeo m;
            if (Ver<Mapear>(contexto, 14)(contexto, copia, 0, 1, 0, out m) < 0) { Dispose(); return false; }
            try
            {
                byte* origen = (byte*)m.Datos;
                int paso = (int)m.Paso;
                uint* d = (uint*)destino;
                // Con el monitor girado se achica como viene y se gira lo chico, que es mucho menos.
                if (giro == 1) Promediar(origen, paso, r, d, w, h);
                else
                {
                    Rectangle n = giro == 2 ? new Rectangle(r.Y, alto - r.Right, r.Height, r.Width)
                        : giro == 4 ? new Rectangle(ancho - r.Bottom, r.X, r.Height, r.Width)
                        : new Rectangle(ancho - r.Right, alto - r.Bottom, r.Width, r.Height);
                    int nw = giro == 3 ? w : h, nh = giro == 3 ? h : w;
                    uint[] medio = new uint[nw * nh];
                    fixed (uint* p = medio)
                    {
                        Promediar(origen, paso, n, p, nw, nh);
                        for (int y = 0; y < h; y++)
                            for (int x = 0; x < w; x++)
                                d[y * w + x] = giro == 2 ? p[(nh - 1 - x) * nw + y] : giro == 4 ? p[x * nw + nw - 1 - y] : p[(nh - 1 - y) * nw + nw - 1 - x];
                    }
                }
            }
            finally { Ver<Desmapear>(contexto, 15)(contexto, copia, 0); }
            return true;
        }

        /// Reparte n píxeles entre m, con pesos que siempre suman lo mismo para cada uno.
        static void Pesos(int n, int m, out int[] desde, out int[] pesos, out int cuantos, out int suma)
        {
            cuantos = (n + m - 1) / m + 1;
            suma = Math.Max(16, (int)Math.Round(16.0 * n / m));
            desde = new int[m];
            pesos = new int[m * cuantos];
            for (int i = 0; i < m; i++)
            {
                double a = (double)i * n / m, b = (double)(i + 1) * n / m;
                int p = Math.Min((int)a, Math.Max(0, n - cuantos));
                desde[i] = p;
                int total = 0, mayor = 0;
                for (int k = 0; k < cuantos; k++)
                {
                    if (p + k >= n) break;
                    int q = (int)Math.Round(Math.Max(0, Math.Min(b, p + k + 1) - Math.Max(a, p + k)) / (b - a) * suma);
                    pesos[i * cuantos + k] = q;
                    total += q;
                    if (q > pesos[i * cuantos + mayor]) mayor = k;
                }
                pesos[i * cuantos + mayor] += suma - total;
            }
        }

        /// Promedio por área: cada píxel de la tablet junta todos los de la PC que tapa, y la letra chica queda legible.
        static void Promediar(byte* origen, int paso, Rectangle r, uint* destino, int w, int h)
        {
            if (w == r.Width && h == r.Height)
            {
                for (int y = 0; y < h; y++) CopyMemory(destino + y * w, origen + (long)(r.Y + y) * paso + r.X * 4, (UIntPtr)(uint)(w * 4));
                return;
            }
            int[] dx, px, dy, py;
            int cx, cy, sx, sy;
            Pesos(r.Width, w, out dx, out px, out cx, out sx);
            Pesos(r.Height, h, out dy, out py, out cy, out sy);
            ulong inverso = ((1UL << 32) + (ulong)(sx * sy) - 1) / (ulong)(sx * sy), mitad = (ulong)(sx * sy / 2);
            int tandas = Math.Min(4, Environment.ProcessorCount);
            Parallel.For(0, tandas, new ParallelOptions { MaxDegreeOfParallelism = tandas }, t =>
            {
                // Los tres colores viajan juntos en un número de 64 bits, 21 bits para cada uno.
                ulong[] fila = new ulong[w];
                fixed (ulong* f = fila) fixed (int* pdx = dx, ppx = px)
                for (int y = h * t / tandas; y < h * (t + 1) / tandas; y++)
                {
                    for (int x = 0; x < w; x++) f[x] = 0;
                    for (int k = 0; k < cy; k++)
                    {
                        ulong q = (ulong)py[y * cy + k];
                        if (q == 0) continue;
                        uint* o = (uint*)(origen + (long)(r.Y + dy[y] + k) * paso) + r.X;
                        for (int x = 0; x < w; x++)
                        {
                            uint* c = o + pdx[x];
                            int* p = ppx + x * cx;
                            ulong s = 0;
                            for (int i = 0; i < cx; i++)
                            {
                                if (p[i] == 0) continue;
                                uint v = c[i];
                                s += ((v & 0xFFu) | ((ulong)(v & 0xFF00u) << 13) | ((ulong)(v & 0xFF0000u) << 26)) * (ulong)p[i];
                            }
                            f[x] += s * q;
                        }
                    }
                    uint* d = destino + y * w;
                    for (int x = 0; x < w; x++)
                    {
                        ulong s = f[x];
                        uint b = (uint)(((s & 0x1FFFFF) + mitad) * inverso >> 32), g = (uint)(((s >> 21 & 0x1FFFFF) + mitad) * inverso >> 32), a = (uint)(((s >> 42) + mitad) * inverso >> 32);
                        d[x] = Math.Min(b, 255) | Math.Min(g, 255) << 8 | Math.Min(a, 255) << 16;
                    }
                }
            });
        }

        public void Dispose()
        {
            foreach (IntPtr p in new[] { copia, salida, contexto, placa }) if (p != IntPtr.Zero) Marshal.Release(p);
            copia = salida = contexto = placa = IntPtr.Zero;
            hayImagen = false;
        }

        // ---------- llamadas a DirectX por su posición en cada interfaz ----------

        static T Ver<T>(IntPtr objeto, int lugar) where T : class
        {
            return Marshal.GetDelegateForFunctionPointer(*(IntPtr*)(*(IntPtr*)objeto + lugar * IntPtr.Size), typeof(T)) as T;
        }

        [StructLayout(LayoutKind.Sequential)] struct Mapeo { public IntPtr Datos; public uint Paso, Capa; }
        delegate int Enumerar(IntPtr yo, uint i, out IntPtr r);
        delegate int Describir(IntPtr yo, byte* d);
        delegate int Duplicado(IntPtr yo, IntPtr placa, out IntPtr r);
        delegate int CrearTextura(IntPtr yo, uint* d, IntPtr datos, out IntPtr r);
        delegate int Tomar(IntPtr yo, uint ms, long* info, out IntPtr r);
        delegate int Soltar(IntPtr yo);
        delegate void Copiar(IntPtr yo, IntPtr destino, IntPtr origen);
        delegate int Mapear(IntPtr yo, IntPtr r, uint sub, int tipo, uint opciones, out Mapeo m);
        delegate void Desmapear(IntPtr yo, IntPtr r, uint sub);
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid g, out IntPtr r);
        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adaptador, int tipo, IntPtr programa, uint opciones, IntPtr niveles, uint n, uint sdk, out IntPtr placa, out int nivel, out IntPtr contexto);
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] static extern void CopyMemory(void* d, void* o, UIntPtr n);
    }
}
