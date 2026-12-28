using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Botonera
{
    /// Servidor HTTP mínimo sobre TLS. Sirve la interfaz, el flujo de datos y las acciones predefinidas.
    class Servidor
    {
        const int MaxConexiones = 24;
        static readonly Dictionary<string, string> Archivos = new Dictionary<string, string>
        {
            { "/", "index.html" }, { "/panel.css", "panel.css" }, { "/panel.js", "panel.js" }, { "/pantalla.css", "pantalla.css" }, { "/pantalla.js", "pantalla.js" }, { "/avisos.css", "avisos.css" }, { "/avisos.js", "avisos.js" },
            { "/fondo.jpg", "fondo.jpg" }, { "/fondo-vidrio.jpg", "fondo-vidrio.jpg" },
            { "/tema.css", "tema.css" }, { "/fondo-claro.jpg", "fondo-claro.jpg" }, { "/fondo-claro-vidrio.jpg", "fondo-claro-vidrio.jpg" }
        };

        readonly Configuracion config;
        readonly Estado estado;
        readonly Secretos secretos; // null en la vista previa y en el editor, que solo atienden a esta PC
        readonly Editor editor;
        readonly Pantalla pantalla; // solo la tiene el servidor de la tablet
        public Permisos Permisos;   // ídem
        public Notificaciones Notificaciones;
        readonly Dictionary<string, byte[]> iconos = new Dictionary<string, byte[]>();
        int conexiones, porUsb, porWifi;

        public Servidor(Configuracion config, Estado estado, Secretos secretos, Editor editor, Pantalla pantalla)
        {
            this.config = config; this.estado = estado; this.secretos = secretos; this.editor = editor; this.pantalla = pantalla;
        }

        /// Con puerto 0, Windows elige uno libre. Devuelve el que quedó.
        public int Iniciar(int puerto)
        {
            TcpListener oyente = new TcpListener(secretos == null ? IPAddress.Loopback : IPAddress.Any, puerto);
            NoHeredar(oyente.Server);
            oyente.ExclusiveAddressUse = true;
            oyente.Start();
            Hilo("aceptar", delegate
            {
                while (true)
                {
                    TcpClient c;
                    try { c = oyente.AcceptTcpClient(); NoHeredar(c.Client); }
                    catch (SocketException) { Thread.Sleep(200); continue; }
                    if (!EsLocal(((IPEndPoint)c.Client.RemoteEndPoint).Address) || Interlocked.Increment(ref conexiones) > MaxConexiones)
                    {
                        if (EsLocal(((IPEndPoint)c.Client.RemoteEndPoint).Address)) Interlocked.Decrement(ref conexiones);
                        c.Close();
                        continue;
                    }
                    Hilo("cliente", delegate { try { Atender(c); } finally { c.Close(); Interlocked.Decrement(ref conexiones); } });
                }
            });
            if (secretos != null) Hilo("descubrir", delegate { ResponderBusquedas(puerto); });
            return ((IPEndPoint)oyente.LocalEndpoint).Port;
        }

        static void Hilo(string nombre, ThreadStart f)
        {
            new Thread(f) { IsBackground = true, Name = nombre }.Start();
        }

        /// Solo esta PC (USB) y redes privadas; nunca direcciones de internet.
        static bool EsLocal(IPAddress ip)
        {
            byte[] b = ip.GetAddressBytes();
            return IPAddress.IsLoopback(ip) || b.Length == 4 && (b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] < 32);
        }

        /// Sin esto, adb o un programa abierto desde el panel se quedan con el puerto después de cerrar Botonera, y no puede volver a abrir.
        static void NoHeredar(Socket s) { SetHandleInformation(s.Handle, 1, 0); }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool SetHandleInformation(IntPtr h, uint cuales, uint valor);

        public bool HayTablet { get { return Thread.VolatileRead(ref porUsb) + Thread.VolatileRead(ref porWifi) > 0; } }

        public string DescribirConexion()
        {
            if (Thread.VolatileRead(ref porUsb) > 0) return "Tablet conectada por USB";
            if (Thread.VolatileRead(ref porWifi) > 0) return "Tablet conectada por wifi";
            return "Esperando a la tablet";
        }

        /// La tablet pregunta por la red dónde está la PC; solo se contesta a quien tiene la clave.
        void ResponderBusquedas(int puerto)
        {
            while (true)
            {
                try
                {
                    using (UdpClient udp = new UdpClient(new IPEndPoint(IPAddress.Any, puerto)))
                    {
                        NoHeredar(udp.Client);
                        // Evita que un ICMP "puerto cerrado" corte el socket en Windows.
                        udp.Client.IOControl(-1744830452, new byte[4], null);
                        while (true)
                        {
                            IPEndPoint de = new IPEndPoint(IPAddress.Any, 0);
                            byte[] m = udp.Receive(ref de);
                            if (m.Length != 52 || Encoding.ASCII.GetString(m, 0, 4) != "BTN?" || !EsLocal(de.Address)) continue;
                            byte[] azar = new byte[16], firma = new byte[32];
                            Buffer.BlockCopy(m, 4, azar, 0, 16);
                            Buffer.BlockCopy(m, 20, firma, 0, 32);
                            if (!Secretos.Iguales(firma, secretos.Firmar("busco", azar))) continue;
                            byte[] r = secretos.Firmar("aqui", azar);
                            udp.Send(r, r.Length, de);
                        }
                    }
                }
                catch (SocketException e) { Programa.Anotar("Búsqueda por wifi: " + e.Message); Thread.Sleep(10000); }
            }
        }

        void Atender(TcpClient c)
        {
            try
            {
                c.NoDelay = true;
                c.ReceiveTimeout = 8000;
                c.SendTimeout = 8000;
                Stream s = c.GetStream();
                if (secretos != null)
                {
                    SslStream tls = new SslStream(s, false);
                    tls.AuthenticateAsServer(secretos.Certificado, false, SslProtocols.Tls12, false);
                    s = tls;
                }
                using (s)
                {
                    c.ReceiveTimeout = 30000;
                    bool usb = IPAddress.IsLoopback(((IPEndPoint)c.Client.RemoteEndPoint).Address);
                    while (AtenderPedido(s, usb)) { }
                }
            }
            catch (IOException) { }
            catch (AuthenticationException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            catch (Exception e) { Programa.Anotar("Pedido: " + e); }
        }

        static string LeerCabecera(Stream s)
        {
            StringBuilder t = new StringBuilder();
            while (t.Length < 8192)
            {
                int b = s.ReadByte();
                if (b < 0) return null;
                t.Append((char)b);
                if (b == '\n' && t.Length >= 4 && t[t.Length - 2] == '\r' && t[t.Length - 3] == '\n' && t[t.Length - 4] == '\r') return t.ToString();
            }
            return null;
        }

        bool AtenderPedido(Stream s, bool usb)
        {
            string cabecera = LeerCabecera(s);
            if (cabecera == null) return false;
            string[] lineas = cabecera.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            string[] primera = lineas[0].Split(' ');
            if (primera.Length != 3) return false;
            Dictionary<string, string> h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lineas.Length; i++)
            {
                int p = lineas[i].IndexOf(':');
                if (p > 0) h[lineas[i].Substring(0, p)] = lineas[i].Substring(p + 1).Trim();
            }
            string metodo = primera[0], ruta = primera[1], consulta = "";
            int corte = ruta.IndexOf('?');
            if (corte >= 0) { consulta = ruta.Substring(corte + 1); ruta = ruta.Substring(0, corte); }

            if (editor != null && metodo == "GET" && ruta == "/entrar" && consulta.StartsWith("p=") && Iguales(consulta.Substring(2), editor.Pase))
            {
                Responder(s, 302, "text/plain", new byte[0], "\r\nLocation: /editor\r\nSet-Cookie: pase=" + editor.Pase + "; Path=/; HttpOnly; SameSite=Strict");
                return true;
            }
            if (!Autorizado(h)) { Responder(s, 401, "text/plain", new byte[0]); return false; }

            if (editor != null && (ruta == "/editor" || ruta.StartsWith("/editor/")))
            {
                byte[] datos = new byte[0];
                if (metodo == "POST")
                {
                    if (!MismoOrigen(h)) { Responder(s, 403, "text/plain", new byte[0]); return false; }
                    datos = LeerCuerpo(s, h, ruta.StartsWith("/editor/imagen/") ? Editor.MaxImagen : 65536);
                    if (datos == null) { Responder(s, 413, "text/plain", new byte[0]); return false; }
                }
                else if (metodo != "GET") { Responder(s, 405, "text/plain", new byte[0]); return false; }
                Editor.Respuesta r = editor.Atender(metodo, ruta, datos);
                Responder(s, r.Codigo, r.Tipo, r.Cuerpo);
                return true;
            }
            if (pantalla != null && ruta.StartsWith("/pantalla/"))
            {
                byte[] datos = new byte[0];
                if (metodo == "POST")
                {
                    if (!MismoOrigen(h)) { Responder(s, 403, "text/plain", new byte[0]); return false; }
                    datos = LeerCuerpo(s, h, 8192);
                    if (datos == null) { Responder(s, 413, "text/plain", new byte[0]); return false; }
                }
                string sesion;
                h.TryGetValue("X-Sesion", out sesion);
                Editor.Respuesta r = pantalla.Atender(metodo, ruta, consulta, datos, sesion);
                Responder(s, r.Codigo, r.Tipo, r.Cuerpo, r.Extra);
                return true;
            }
            if (metodo == "GET")
            {
                string archivo;
                if (ruta == "/eventos") { Transmitir(s, usb); return false; }
                if (ruta == "/avisos" && Permisos != null) { Responder(s, 200, "application/json", Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = 20000000 }.Serialize(new { permisos = Permisos.Lista(), notificaciones = Notificaciones.Lista() }))); return true; }
                if (ruta.StartsWith("/avisos/ver/") && Notificaciones != null)
                {
                    object a = Notificaciones.Ver(ruta.Substring(12));
                    Responder(s, a == null ? 404 : 200, "application/json", a == null ? new byte[0] : Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(a)));
                    return true;
                }
                if (ruta == "/botones") { Responder(s, 200, "application/json", ListaBotones()); return true; }
                if (ruta.StartsWith("/icono/")) { ResponderIcono(s, ruta.Substring(7)); return true; }
                if (ruta == "/personajes") { Responder(s, 200, "application/json", Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(Personajes.Lista()))); return true; }
                if (ruta.StartsWith("/personajes/"))
                {
                    string n = ruta.Substring(12);
                    if (Array.IndexOf(Personajes.Lista(), n) >= 0) { Responder(s, 200, "image/webp", File.ReadAllBytes(Personajes.Ruta(n))); return true; }
                }
                if (Archivos.TryGetValue(ruta, out archivo))
                {
                    string completo = Path.Combine(Programa.Carpeta, "ui", archivo);
                    if (File.Exists(completo)) 
                    {
                        byte[] b = File.ReadAllBytes(completo);
                        // El tema va puesto desde el principio para que la pantalla no parpadee al cargar.
                        if (ruta == "/") b = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(b).Replace("<html lang=\"es\">", "<html lang=\"es\" class=\"" + config.Tema + "\">"));
                        Responder(s, 200, Tipo(archivo), b);
                        return true;
                    }
                }
                Responder(s, 404, "text/plain", new byte[0]);
                return true;
            }
            if (metodo == "POST" && ruta == "/avisos/responder" && Permisos != null)
            {
                byte[] cuerpo = LeerCuerpo(s, h, 512);
                if (cuerpo == null) return false;
                if (!MismoOrigen(h)) { Responder(s, 403, "text/plain", new byte[0]); return false; }
                Dictionary<string, object> d = null;
                try { d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(cuerpo)); }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                bool ok = d != null && Permisos.Responder(Configuracion.Texto(d, "id"), Configuracion.Texto(d, "que"));
                Responder(s, ok ? 204 : 409, "text/plain", new byte[0]);
                return true;
            }
            if (metodo == "POST" && ruta == "/accion")
            {
                byte[] cuerpo = LeerCuerpo(s, h, 512);
                if (cuerpo == null) return false;
                if (!MismoOrigen(h)) { Responder(s, 403, "text/plain", new byte[0]); return false; }
                Responder(s, Ejecutar(Encoding.UTF8.GetString(cuerpo)) ? 204 : 422, "text/plain", new byte[0]);
                return true;
            }
            Responder(s, 405, "text/plain", new byte[0]);
            return false;
        }

        static byte[] LeerCuerpo(Stream s, Dictionary<string, string> h, int maximo)
        {
            string largo;
            int n;
            if (!h.TryGetValue("Content-Length", out largo) || !int.TryParse(largo, out n) || n < 2 || n > maximo) return null;
            byte[] cuerpo = new byte[n];
            for (int leido = 0; leido < n; )
            {
                int r = s.Read(cuerpo, leido, n - leido);
                if (r <= 0) return null;
                leido += r;
            }
            return cuerpo;
        }

        bool MismoOrigen(Dictionary<string, string> h)
        {
            string origen, host;
            h.TryGetValue("Origin", out origen);
            h.TryGetValue("Host", out host);
            return origen == (secretos == null ? "http://" : "https://") + host;
        }

        static bool Iguales(string a, string b) { return Secretos.Iguales(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b)); }

        bool Autorizado(Dictionary<string, string> h)
        {
            if (secretos == null && editor == null) return true;
            string nombre = editor != null ? "pase=" : "clave=", valor = editor != null ? editor.Pase : secretos.Clave;
            string cookies;
            if (!h.TryGetValue("Cookie", out cookies)) return false;
            foreach (string c in cookies.Split(';'))
            {
                string t = c.Trim();
                if (t.StartsWith(nombre)) return Iguales(t.Substring(nombre.Length), valor);
            }
            return false;
        }

        bool Ejecutar(string json)
        {
            try
            {
                Dictionary<string, object> d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                if (secretos == null) return true; // la vista previa y el editor no ejecutan nada
                object v;
                if (d.TryGetValue("volumen", out v)) { Sonido.Fijar(Convert.ToSingle(v)); estado.Avisar(); return true; }
                if (d.TryGetValue("silencio", out v)) { Sonido.Silenciar(Convert.ToBoolean(v)); estado.Avisar(); return true; }
                if (d.TryGetValue("medio", out v)) { bool ok = Medios.Ordenar(v as string); estado.Avisar(); return ok; }
                if (d.TryGetValue("personaje", out v)) { bool ok = Personajes.Elegir(v as string); estado.Avisar(); return ok; }
                if (d.TryGetValue("sistema", out v)) return Acciones.Sistema(v as string);
                if (d.TryGetValue("boton", out v))
                    foreach (Boton b in config.Botones)
                        if (b.Id == v as string) { Acciones.Abrir(b); return true; }
                return false;
            }
            catch (Exception e) { Programa.Anotar("Acción: " + e.Message); return false; }
        }

        byte[] ListaBotones()
        {
            List<object> l = new List<object>();
            foreach (Boton b in config.Botones) l.Add(new { id = b.Id, nombre = b.Nombre });
            return Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(l));
        }

        void ResponderIcono(Stream s, string id)
        {
            foreach (Boton b in config.Botones)
            {
                if (b.Id != id) continue;
                byte[] png;
                lock (iconos)
                {
                    if (!iconos.TryGetValue(id, out png)) iconos[id] = png = Iconos.Png(b.Abrir, 96);
                }
                if (png == null) break;
                Responder(s, 200, "image/png", png);
                return;
            }
            Responder(s, 404, "text/plain", new byte[0]);
        }

        void Transmitir(Stream s, bool usb)
        {
            byte[] inicio = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-store\r\nConnection: close\r\n\r\nretry: 60000\n\n");
            s.Write(inicio, 0, inicio.Length);
            if (usb) Interlocked.Increment(ref porUsb); else Interlocked.Increment(ref porWifi);
            estado.Entrar();
            try
            {
                long visto = -1;
                while (true)
                {
                    byte[] m = Encoding.UTF8.GetBytes("data: " + estado.Esperar(ref visto) + "\n\n");
                    s.Write(m, 0, m.Length);
                    s.Flush();
                }
            }
            finally
            {
                estado.Salir();
                if (usb) Interlocked.Decrement(ref porUsb); else Interlocked.Decrement(ref porWifi);
            }
        }

        static string Tipo(string archivo)
        {
            switch (Path.GetExtension(archivo))
            {
                case ".html": return "text/html; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".js": return "text/javascript; charset=utf-8";
                default: return "image/jpeg";
            }
        }

        void Responder(Stream s, int codigo, string tipo, byte[] cuerpo) { Responder(s, codigo, tipo, cuerpo, ""); }

        void Responder(Stream s, int codigo, string tipo, byte[] cuerpo, string extra)
        {
            string motivo = codigo == 200 ? "OK" : codigo == 204 ? "No Content" : codigo == 302 ? "Found" : "Error";
            byte[] cab = Encoding.ASCII.GetBytes("HTTP/1.1 " + codigo + " " + motivo + "\r\nContent-Type: " + tipo
                + (codigo == 204 ? "" : "\r\nContent-Length: " + cuerpo.Length)
                + "\r\nCache-Control: no-cache\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nX-Frame-Options: " + (editor != null ? "SAMEORIGIN" : "DENY") + extra
                + "\r\nContent-Security-Policy: default-src 'self'; img-src 'self' blob:; style-src 'self' 'unsafe-inline'\r\n\r\n");
            byte[] todo = new byte[cab.Length + cuerpo.Length];
            cab.CopyTo(todo, 0);
            cuerpo.CopyTo(todo, cab.Length);
            s.Write(todo, 0, todo.Length);
            s.Flush();
        }
    }
}
