using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Botonera
{
    /// Muestra la pantalla de la PC en la tablet y, si está permitido, le deja usar el mouse y el teclado.
    /// Viene apagado y solo se activa desde el editor, en esta PC.
    class Pantalla
    {
        public static readonly string[] Modos = { "no", "ver", "controlar" };
        const int Inactividad = 300, SinSenal = 20, SoltarTras = 4;

        readonly string ruta;
        readonly object candado = new object(), alEntrar = new object(), alMando = new object(), alCuadro = new object();
        readonly AutoResetEvent mover = new AutoResetEvent(false);
        readonly Timer guardia;
        string modo = "no";

        string sesion, motivo = "";
        bool controla;
        DateTime inicio, toque, senal;
        Vista vista;

        /// Avisa a la bandeja: texto para mostrar y si queda una sesión abierta.
        public Action<string, bool> Aviso;
        /// Avisa que cambió el modo, para que la tablet muestre u oculte el botón.
        public Action Cambio;

        struct Vista { public int Monitor, X, Y, W, H, AnchoFinal, AltoFinal, Sello; }

        public Pantalla(string ruta)
        {
            this.ruta = ruta;
            Cargar();
            guardia = new Timer(delegate { Vigilar(); }, null, Timeout.Infinite, Timeout.Infinite);
        }

        public string Modo { get { lock (candado) return modo; } }
        public bool Abierta { get { lock (candado) return sesion != null; } }

        // ---------- permiso ----------

        void Cargar()
        {
            try
            {
                string m = File.Exists(ruta) ? File.ReadAllText(ruta).Trim() : "no";
                if (Array.IndexOf(Modos, m) >= 0) modo = m;
            }
            catch (IOException e) { Programa.Anotar("Pantalla: no se pudo leer el permiso, queda apagado. " + e.Message); }
        }

        /// Solo lo llama el editor. Devuelve null si salió bien, o por qué no.
        public string Configurar(string nuevo)
        {
            if (Array.IndexOf(Modos, nuevo) < 0) return "Ese modo no existe.";
            lock (candado)
            {
                if (modo == nuevo) return null;
                try { File.WriteAllText(ruta, nuevo); }
                catch (IOException e) { Programa.Anotar("Pantalla: " + e.Message); return "No se pudo guardar."; }
                modo = nuevo;
            }
            Cerrar("Cambió el permiso en la PC.");
            if (Cambio != null) Cambio();
            return null;
        }

        Editor.Respuesta Entrar()
        {
            lock (alEntrar)
            {
                Cerrar("Se abrió otra vez desde la tablet.");
                byte[] azar = new byte[32];
                using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(azar);
                string s = Secretos.Hex(azar);
                bool c;
                lock (candado)
                {
                    if (modo == "no") return Error(403, "Está apagado. Se activa en la PC, desde Botonera.");
                    sesion = s;
                    c = controla = modo == "controlar";
                    inicio = toque = senal = DateTime.UtcNow;
                    vista = new Vista();
                    guardia.Change(1000, 1000);
                }
                cuadros = 0; bytes = 0; maximo = 0; enEste = 0;
                Programa.Anotar("Pantalla: la tablet empezó a " + (c ? "controlar" : "ver") + " la PC");
                if (Aviso != null) Aviso(c ? "La tablet está controlando esta PC." : "La tablet está viendo esta pantalla.", true);
                List<object> l = new List<object>();
                foreach (Rectangle m in Monitores())
                {
                    Escala.Dato e = c ? Escala.Leer(m) : null; // solo ver no cambia nada en la PC
                    l.Add(new { w = m.Width, h = m.Height, escala = e == null ? 0 : e.Actual, preferida = e == null ? 0 : e.Preferida, escalas = e == null ? new List<int>() : e.Posibles });
                }
                timeBeginPeriod(1);
                return Json(new { sesion = s, controla = c, monitores = l });
            }
        }

        public void Cerrar(string porque)
        {
            double segundos;
            lock (candado)
            {
                if (sesion == null) return;
                sesion = null;
                controla = false;
                motivo = porque;
                segundos = Math.Max(1, (DateTime.UtcNow - inicio).TotalSeconds);
                guardia.Change(Timeout.Infinite, Timeout.Infinite);
            }
            lock (alMando) Soltar();
            mover.Set();
            lock (alCuadro) duplicador.Dispose();
            timeEndPeriod(1);
            Escala.Restaurar();
            Programa.Anotar(string.Format("Pantalla: se cerró a los {0:0} s. {1} {2} imágenes, hasta {3} por segundo, {4} KB cada una{5}", segundos, porque, cuadros, maximo, cuadros == 0 ? 0 : bytes / cuadros / 1024, resumen));
            resumen = "";
            if (Aviso != null) Aviso("La tablet dejó de ver esta PC.", false);
        }

        void Vigilar()
        {
            string fin = null;
            bool soltar;
            lock (candado)
            {
                if (sesion == null) return;
                DateTime ya = DateTime.UtcNow;
                if ((ya - toque).TotalSeconds > Inactividad) fin = "Pasaron 5 minutos sin tocarla.";
                else if ((ya - senal).TotalSeconds > SinSenal) fin = "Se perdió la conexión.";
                soltar = (ya - senal).TotalSeconds > SoltarTras;
            }
            if (fin != null) Cerrar(fin);
            else if (soltar) lock (alMando) Soltar(); // un corte en medio de un arrastre no deja el botón apretado
        }

        /// Comprueba la sesión y anota que la tablet sigue ahí.
        bool Vale(string s, bool tocada, bool mando)
        {
            lock (candado)
            {
                if (sesion == null || s == null || !Secretos.Iguales(Encoding.UTF8.GetBytes(s), Encoding.UTF8.GetBytes(sesion)) || mando && !controla) return false;
                senal = DateTime.UtcNow;
                if (tocada) toque = senal;
                return true;
            }
        }

        // ---------- pedidos de la tablet ----------

        public Editor.Respuesta Atender(string metodo, string camino, string consulta, byte[] cuerpo, string s)
        {
            SetThreadDpiAwarenessContext(new IntPtr(-4)); // coordenadas en píxeles reales, también con la escala de Windows en 125 %
            if (metodo == "GET" && camino == "/pantalla/cuadro")
            {
                int serie;
                int.TryParse(consulta.StartsWith("serie=") ? consulta.Substring(6) : "", out serie);
                return Vale(s, false, false) ? Cuadro(s, serie) : Fin();
            }
            if (metodo != "POST") return Error(404, "");
            Dictionary<string, object> d = null;
            try { d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(cuerpo)); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (d == null) return Error(400, "Pedido mal formado.");
            if (camino == "/pantalla/entrar") return Entrar();
            if (camino == "/pantalla/salir")
            {
                if (Vale(s, false, false))
                {
                    // Lo que midió la tablet, para saber dónde está el límite.
                    double a = Numero(d, "red"), b = Numero(d, "abrir"), e = Numero(d, "ritmo");
                    resumen = string.Format(". En la tablet: hasta {0:0} por segundo, {1:0} ms para recibir y {2:0} ms para abrir cada una", e, a, b);
                    Cerrar("Se cerró desde la tablet.");
                }
                return new Editor.Respuesta { Codigo = 204 };
            }
            if (camino == "/pantalla/escala")
            {
                if (!Vale(s, true, true)) return Fin();
                List<Rectangle> l = Monitores();
                int m = (int)Numero(d, "monitor");
                int quedo = m >= 0 && m < l.Count ? Escala.Poner(l[m], (int)Numero(d, "escala")) : 0;
                lock (candado) if (sesion == null) quedo = -1;
                if (quedo == -1) { Escala.Restaurar(); return Fin(); } // se cerró justo mientras cambiaba
                mover.Set();
                return quedo == 0 ? Error(409, "Windows no dejó cambiar el tamaño en ese monitor.") : Json(new { escala = quedo });
            }
            if (camino == "/pantalla/mando")
            {
                if (!Vale(s, true, false)) return Fin();
                try
                {
                    object e;
                    if (d.TryGetValue("e", out e) && e is IEnumerable && !(e is string))
                        lock (alMando) foreach (object x in (IEnumerable)e) if (!Mandar(s, ((ArrayList)x).ToArray())) return Error(403, "Solo se puede ver.");
                }
                catch (Exception x)
                {
                    if (!(x is InvalidCastException || x is FormatException || x is OverflowException || x is IndexOutOfRangeException)) throw;
                    return Error(400, "Pedido mal formado.");
                }
                finally { mover.Set(); }
                return new Editor.Respuesta { Codigo = 204 };
            }
            return Error(404, "");
        }

        static double Numero(Dictionary<string, object> d, string clave)
        {
            object o;
            return d.TryGetValue(clave, out o) && (o is int || o is decimal || o is double) ? Math.Max(-1, Math.Min(100000, Convert.ToDouble(o))) : 0;
        }

        Editor.Respuesta Fin() { lock (candado) return Error(410, motivo); }

        // ---------- imagen ----------

        IntPtr memoria, mapaAhora, mapaAntes, bitsAhora, bitsAntes;
        int ancho, alto, numero, selloVisto, serieVista = -1, enEste, maximo;
        string resumen = "";
        readonly Duplicador duplicador = new Duplicador();
        long reabrir, enviado, segundo;
        Rectangle borroso;
        long ultimoCambio, cuadros, bytes;
        readonly Stopwatch reloj = Stopwatch.StartNew();
        static readonly ImageCodecInfo Jpeg = Array.Find(ImageCodecInfo.GetImageEncoders(), delegate(ImageCodecInfo i) { return i.MimeType == "image/jpeg"; });

        /// Espera hasta un segundo a que algo cambie y manda solo el pedazo que cambió.
        /// La tablet tiene siempre dos pedidos en camino: mientras dibuja una imagen ya viaja la otra, y el ritmo lo pone ella.
        /// Dentro de una serie recibe todo lo que se manda; si algo se le pierde, empieza otra serie y la primera va entera.
        Editor.Respuesta Cuadro(string s, int serie)
        {
            lock (alCuadro)
            {
                long hasta = reloj.ElapsedMilliseconds + 1000;
                while (true)
                {
                    Vista v;
                    double resta;
                    lock (candado)
                    {
                        if (sesion != s) return Error(410, motivo);
                        v = vista;
                        resta = Inactividad - (DateTime.UtcNow - toque).TotalSeconds;
                    }
                    string extra = "\r\nX-Resta: " + (int)Math.Max(0, resta);
                    int espera = reloj.ElapsedMilliseconds - ultimoCambio < 1500 ? 35 : 120;
                    if (v.W > 0)
                    {
                        List<Rectangle> monitores = Monitores();
                        if (v.Monitor >= monitores.Count) v.Monitor = 0;
                        Rectangle m = monitores[v.Monitor];
                        Rectangle r = Rectangle.Intersect(new Rectangle(v.X, v.Y, v.W, v.H), new Rectangle(0, 0, m.Width, m.Height));
                        if (r.Width < 1 || r.Height < 1) r = new Rectangle(0, 0, m.Width, m.Height);
                        Preparar(v.AnchoFinal, v.AltoFinal);
                        bool todo = serie != serieVista || selloVisto != v.Sello, libre = EscritorioLibre(), nueva = true;
                        if (libre)
                        {
                            long falta = 15 - (reloj.ElapsedMilliseconds - enviado); // tope de 60 por segundo
                            if (falta > 0) Thread.Sleep((int)falta);
                            if (!duplicador.Sirve(m) && reloj.ElapsedMilliseconds >= reabrir)
                            {
                                if (!duplicador.Abrir(m)) reabrir = reloj.ElapsedMilliseconds + 1000;
                                todo = true;
                            }
                            if (duplicador.Sirve(m))
                            {
                                Duplicador.Resultado e = duplicador.Esperar(todo ? 0 : 30);
                                nueva = todo || e != Duplicador.Resultado.Igual;
                                espera = 0;
                            }
                        }
                        if (!libre || nueva && !Capturar(m, r))
                        {
                            duplicador.Dispose();
                            numero++; // lo próximo que se vea va entero
                            serieVista = -1;
                            return Error(423, "La PC está bloqueada o pide permiso de administrador. Eso se contesta en la PC.", extra);
                        }
                        long ya = reloj.ElapsedMilliseconds;
                        Rectangle entero = new Rectangle(0, 0, ancho, alto);
                        Rectangle cambio = todo ? entero : nueva ? Diferencia() : Rectangle.Empty;
                        byte[] b = null;
                        if (!cambio.IsEmpty)
                        {
                            // Un cursor que titila es chico: va nítido de entrada. Lo grande va liviano y se repasa al quedar quieto.
                            int calidad = 90;
                            if (cambio.Width * cambio.Height * 10 >= ancho * alto)
                            {
                                calidad = ya - ultimoCambio < 150 ? 62 : 72;
                                borroso = borroso.IsEmpty || todo ? cambio : Rectangle.Union(borroso, cambio);
                            }
                            ultimoCambio = ya;
                            b = Comprimir(cambio, calidad, bitsAhora);
                            IntPtr t = mapaAhora; mapaAhora = mapaAntes; mapaAntes = t;
                            t = bitsAhora; bitsAhora = bitsAntes; bitsAntes = t;
                        }
                        else if (!borroso.IsEmpty && ya - ultimoCambio > 350)
                        {
                            cambio = borroso;
                            borroso = Rectangle.Empty;
                            b = Comprimir(cambio, 90, bitsAntes);
                        }
                        if (b != null)
                        {
                            numero++;
                            selloVisto = v.Sello;
                            serieVista = serie;
                            enviado = ya;
                            cuadros++;
                            bytes += b.Length;
                            if (ya - segundo >= 1000) { segundo = ya; enEste = 0; }
                            maximo = Math.Max(maximo, ++enEste);
                            return new Editor.Respuesta
                            {
                                Tipo = "image/jpeg", Cuerpo = b,
                                Extra = extra + "\r\nX-Cuadro: " + new JavaScriptSerializer().Serialize(new
                                {
                                    n = numero, todo = todo, m = v.Monitor, mw = m.Width, mh = m.Height, x = r.X, y = r.Y, w = r.Width, h = r.Height, ow = ancho, oh = alto, px = cambio.X, py = cambio.Y
                                })
                            };
                        }
                    }
                    if (reloj.ElapsedMilliseconds >= hasta) return new Editor.Respuesta { Codigo = 204, Extra = extra };
                    if (espera > 0) mover.WaitOne(espera);
                }
            }
        }

        void Preparar(int w, int h)
        {
            if (w == ancho && h == alto) return;
            if (memoria == IntPtr.Zero) memoria = CreateCompatibleDC(IntPtr.Zero);
            if (mapaAhora != IntPtr.Zero)
            {
                SelectObject(memoria, GetStockObject(0));
                DeleteDC(memoria);
                memoria = CreateCompatibleDC(IntPtr.Zero);
                DeleteObject(mapaAhora);
                DeleteObject(mapaAntes);
            }
            ancho = w; alto = h;
            mapaAhora = Mapa(out bitsAhora);
            mapaAntes = Mapa(out bitsAntes);
            numero++;
            serieVista = -1;
            borroso = Rectangle.Empty;
        }

        IntPtr Mapa(out IntPtr bits)
        {
            BitmapInfo i = new BitmapInfo { Tamano = 40, Ancho = ancho, Alto = -alto, Planos = 1, Bits = 32 };
            IntPtr r = CreateDIBSection(memoria, ref i, 0, out bits, IntPtr.Zero, 0);
            if (r == IntPtr.Zero) throw new OutOfMemoryException("No se pudo reservar la imagen.");
            return r;
        }

        bool Capturar(Rectangle monitor, Rectangle parte)
        {
            Rectangle r = new Rectangle(monitor.X + parte.X, monitor.Y + parte.Y, parte.Width, parte.Height);
            SelectObject(memoria, mapaAhora);
            if (!(duplicador.Sirve(monitor) && duplicador.Achicar(parte, bitsAhora, ancho, alto)) && !CopiarLento(r)) return false;
            Cursor(r);
            GdiFlush();
            return true;
        }

        bool CopiarLento(Rectangle r)
        {
            IntPtr pantalla = GetDC(IntPtr.Zero);
            try
            {
                SetStretchBltMode(memoria, 4);
                SetBrushOrgEx(memoria, 0, 0, IntPtr.Zero);
                return StretchBlt(memoria, 0, 0, ancho, alto, pantalla, r.X, r.Y, r.Width, r.Height, 0x00CC0020);
            }
            finally { ReleaseDC(IntPtr.Zero, pantalla); }
        }

        void Cursor(Rectangle r)
        {
            CursorInfo c = new CursorInfo { Tamano = Marshal.SizeOf(typeof(CursorInfo)) };
            if (GetCursorInfo(ref c) && c.Estado == 1 && r.Contains(c.X, c.Y))
            {
                IconInfo i;
                if (GetIconInfo(c.Cursor, out i))
                {
                    if (i.Mascara != IntPtr.Zero) DeleteObject(i.Mascara);
                    if (i.Color != IntPtr.Zero) DeleteObject(i.Color);
                    DrawIconEx(memoria, (c.X - r.X) * ancho / r.Width - i.X, (c.Y - r.Y) * alto / r.Height - i.Y, c.Cursor, 0, 0, 0, IntPtr.Zero, 3);
                }
            }
        }

        /// Rectángulo que encierra lo que cambió, en bloques de 16 como los de JPEG para que no se noten las uniones.
        Rectangle Diferencia()
        {
            int fila = ancho * 4, arriba = 0, abajo = alto - 1;
            while (arriba < alto && Igual(arriba, 0, fila)) arriba++;
            if (arriba == alto) return Rectangle.Empty;
            while (Igual(abajo, 0, fila)) abajo--;
            int bloques = (ancho + 15) / 16, izq = bloques, der = -1;
            for (int y = arriba; y <= abajo; y++)
            {
                for (int b = 0; b < izq; b++) if (!Igual(y, b * 64, Math.Min(64, fila - b * 64))) { izq = b; break; }
                for (int b = bloques - 1; b > der; b--) if (!Igual(y, b * 64, Math.Min(64, fila - b * 64))) { der = b; break; }
            }
            arriba = arriba / 16 * 16;
            abajo = Math.Min(alto, (abajo / 16 + 1) * 16);
            return Rectangle.FromLTRB(izq * 16, arriba, Math.Min(ancho, (der + 1) * 16), abajo);
        }

        bool Igual(int y, int desde, int largo)
        {
            int en = y * ancho * 4 + desde;
            return memcmp(bitsAhora + en, bitsAntes + en, new UIntPtr((uint)largo)) == 0;
        }

        byte[] Comprimir(Rectangle r, int calidad, IntPtr bits)
        {
            using (Bitmap b = new Bitmap(r.Width, r.Height, ancho * 4, PixelFormat.Format32bppRgb, bits + (r.Y * ancho + r.X) * 4))
            using (EncoderParameters p = new EncoderParameters(1))
            using (MemoryStream m = new MemoryStream())
            {
                p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)calidad);
                b.Save(m, Jpeg, p);
                return m.ToArray();
            }
        }

        /// Falso con la sesión bloqueada o con un aviso de administrador delante: Windows no deja verlos ni tocarlos.
        static bool EscritorioLibre()
        {
            IntPtr e = OpenInputDesktop(0, false, 1);
            if (e == IntPtr.Zero) return false;
            StringBuilder n = new StringBuilder(64);
            int falta;
            bool ok = GetUserObjectInformation(e, 2, n, n.Capacity * 2, out falta) && n.ToString() == "Default";
            CloseDesktop(e);
            return ok;
        }

        static List<Rectangle> Monitores()
        {
            List<Rectangle> l = new List<Rectangle>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr m, IntPtr dc, ref Borde b, IntPtr dato)
            {
                l.Add(Rectangle.FromLTRB(b.Izq, b.Arriba, b.Der, b.Abajo));
                return true;
            }, IntPtr.Zero);
            // Primero el principal, que siempre empieza en 0,0; después, de izquierda a derecha.
            l.Sort(delegate(Rectangle a, Rectangle b)
            {
                bool pa = a.X == 0 && a.Y == 0, pb = b.X == 0 && b.Y == 0;
                return pa != pb ? (pa ? -1 : 1) : a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y);
            });
            if (l.Count == 0) l.Add(new Rectangle(0, 0, 1, 1));
            return l;
        }

        // ---------- mouse y teclado ----------

        static readonly Dictionary<string, ushort> Teclas = new Dictionary<string, ushort>
        {
            { "enter", 0x0D }, { "tab", 0x09 }, { "esc", 0x1B }, { "borrar", 0x08 }, { "supr", 0x2E }, { "espacio", 0x20 }, { "win", 0x5B },
            { "izq", 0x25 }, { "arriba", 0x26 }, { "der", 0x27 }, { "abajo", 0x28 }, { "inicio", 0x24 }, { "fin", 0x23 }, { "repag", 0x21 }, { "avpag", 0x22 }
        };
        static readonly Dictionary<string, ushort> Modificadores = new Dictionary<string, ushort> { { "ctrl", 0x11 }, { "alt", 0x12 }, { "shift", 0x10 }, { "win", 0x5B } };
        bool apretado;

        /// Órdenes: v vista, m mover, c clic, b botón izquierdo, w rueda, t texto, k tecla. Falso si no tiene permiso.
        bool Mandar(string s, object[] o)
        {
            string que = (string)o[0];
            if (que == "v")
            {
                Vista v = new Vista { Monitor = Entero(o[1], 0, 15), X = Entero(o[2], 0, 32000), Y = Entero(o[3], 0, 32000), W = Entero(o[4], 1, 32000), H = Entero(o[5], 1, 32000), AnchoFinal = Entero(o[6], 16, 2560), AltoFinal = Entero(o[7], 16, 1600) };
                lock (candado) { if (sesion != s) return true; v.Sello = vista.Sello + 1; vista = v; }
                return true;
            }
            if (!Vale(s, true, true)) return false;
            if (que == "m") Mover(o);
            else if (que == "c")
            {
                Mover(o);
                bool der = Entero(o[3], 0, 1) == 1;
                Enviar(Raton(der ? 8 : 2, 0), Raton(der ? 16 : 4, 0));
            }
            else if (que == "b")
            {
                bool baja = Entero(o[1], 0, 1) == 1;
                if (baja != apretado) { apretado = baja; Enviar(Raton(baja ? 2 : 4, 0)); }
            }
            else if (que == "w")
            {
                Mover(o);
                int y = Entero(o[3], -4000, 4000), x = Entero(o[4], -4000, 4000);
                if (y != 0) Enviar(Raton(0x800, y));
                if (x != 0) Enviar(Raton(0x1000, x));
            }
            else if (que == "t")
            {
                string t = (string)o[1];
                if (t.Length > 64) throw new FormatException();
                List<Entrada> l = new List<Entrada>();
                foreach (char c in t) { l.Add(Tecla(0, c, 4)); l.Add(Tecla(0, c, 6)); }
                Enviar(l.ToArray());
            }
            else if (que == "k")
            {
                string n = (string)o[1];
                ushort k;
                if (!Teclas.TryGetValue(n, out k))
                {
                    if (n.Length != 1) throw new FormatException();
                    short codigo = VkKeyScan(n[0]);
                    if (codigo == -1) return true; // este teclado no tiene esa letra
                    k = (ushort)(codigo & 0xFF);
                }
                List<Entrada> l = new List<Entrada>();
                object[] con = ((ArrayList)o[2]).ToArray();
                foreach (object m in con) l.Add(Tecla(Modificadores.ContainsKey((string)m) ? Modificadores[(string)m] : (ushort)0, 0, 0));
                uint extendida = k >= 0x21 && k <= 0x2E || k == 0x5B ? 1u : 0u;
                l.Add(Tecla(k, 0, extendida));
                l.Add(Tecla(k, 0, extendida | 2));
                for (int i = con.Length - 1; i >= 0; i--) l.Add(Tecla(l[i].Codigo, 0, 2));
                l.RemoveAll(delegate(Entrada x) { return x.Codigo == 0; });
                Enviar(l.ToArray());
            }
            else throw new FormatException();
            return true;
        }

        void Mover(object[] o)
        {
            List<Rectangle> l = Monitores();
            int m;
            lock (candado) m = vista.Monitor;
            Rectangle r = l[m < l.Count ? m : 0];
            SetCursorPos(r.X + Entero(o[1], 0, r.Width - 1), r.Y + Entero(o[2], 0, r.Height - 1));
        }

        void Soltar()
        {
            if (!apretado) return;
            apretado = false;
            Enviar(Raton(4, 0));
        }

        static int Entero(object o, int min, int max)
        {
            double n = Convert.ToDouble(o);
            if (double.IsNaN(n)) throw new FormatException();
            return (int)Math.Max(min, Math.Min(max, n));
        }

        // Una sola estructura para mouse y teclado, con los tamaños que Windows espera en 64 bits.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        struct Entrada
        {
            [FieldOffset(0)] public uint Tipo;
            [FieldOffset(8)] public ushort Codigo;
            [FieldOffset(10)] public ushort Letra;
            [FieldOffset(12)] public uint Opciones;
            [FieldOffset(16)] public int Dato;
            [FieldOffset(20)] public uint Accion;
        }

        static Entrada Raton(int accion, int dato) { return new Entrada { Tipo = 0, Dato = dato, Accion = (uint)accion }; }
        static Entrada Tecla(ushort codigo, int letra, uint opciones) { return new Entrada { Tipo = 1, Codigo = codigo, Letra = (ushort)letra, Opciones = opciones }; }
        static void Enviar(params Entrada[] e) { if (e.Length > 0) SendInput((uint)e.Length, e, 40); }

        static Editor.Respuesta Json(object o) { return new Editor.Respuesta { Cuerpo = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(o)) }; }
        static Editor.Respuesta Error(int codigo, string texto, string extra = "") { Editor.Respuesta r = Json(new { error = texto }); r.Codigo = codigo; r.Extra = extra; return r; }

        [StructLayout(LayoutKind.Sequential)] struct Borde { public int Izq, Arriba, Der, Abajo; }
        [StructLayout(LayoutKind.Sequential)] struct BitmapInfo { public int Tamano, Ancho, Alto; public short Planos, Bits; public int Compresion, Largo, Px, Py, Usados, Importantes, Color; }
        [StructLayout(LayoutKind.Sequential)] struct CursorInfo { public int Tamano, Estado; public IntPtr Cursor; public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct IconInfo { public int EsIcono, X, Y; public IntPtr Mascara, Color; }
        delegate bool PorMonitor(IntPtr m, IntPtr dc, ref Borde b, IntPtr dato);

        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr zona, PorMonitor f, IntPtr dato);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr v);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr v, IntPtr dc);
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo c);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr c, out IconInfo i);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr c, int w, int h, int paso, IntPtr pincel, int modo);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern uint SendInput(uint n, Entrada[] e, int tamano);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScan(char c);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr OpenInputDesktop(int opciones, bool hereda, uint acceso);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr e);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr o, int cual, StringBuilder t, int largo, out int falta);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo i, uint uso, out IntPtr bits, IntPtr seccion, uint desde);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int i);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int m);
        [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr antes);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr o, int ox, int oy, int ow, int oh, int modo);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
        [DllImport("msvcrt.dll", CallingConvention = CallingConvention.Cdecl)] static extern int memcmp(IntPtr a, IntPtr b, UIntPtr n);
    }
}
