using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Botonera
{
    /// Página para personalizar el panel. Solo se atiende en esta PC y con un pase que cambia en cada arranque:
    /// ni la tablet ni la red pueden decidir qué programas abre un botón.
    class Editor
    {
        public const int MaxBotones = 16, MaxImagen = 4000000;
        public readonly string Pase;
        readonly Configuracion config;
        readonly Estado estado;
        readonly Pantalla pantalla;
        readonly object candado = new object();
        readonly Dictionary<int, byte[]> iconos = new Dictionary<int, byte[]>();
        List<Boton> programas;
        int puerto;

        public class Respuesta
        {
            public int Codigo = 200;
            public string Tipo = "application/json";
            public byte[] Cuerpo = new byte[0];
            public string Extra = ""; // más cabeceras
        }

        public Editor(Configuracion config, Estado estado, Pantalla pantalla)
        {
            this.config = config; this.estado = estado; this.pantalla = pantalla;
            byte[] azar = new byte[32];
            using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(azar);
            Pase = Secretos.Hex(azar);
        }

        public void Abrir()
        {
            try
            {
                lock (candado) if (puerto == 0) puerto = new Servidor(config, estado, null, this, null).Iniciar(0);
                string url = "http://127.0.0.1:" + puerto + "/entrar?p=" + Pase;
                string edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
                // Edge en modo aplicación da una ventana propia, sin pestañas ni barra de direcciones.
                ProcessStartInfo p = File.Exists(edge) ? new ProcessStartInfo(edge, "--app=" + url + " --window-size=1240,860") : new ProcessStartInfo(url);
                p.UseShellExecute = true;
                using (Process.Start(p)) { }
            }
            catch (Exception e) { Programa.Anotar("Editor: " + e.Message); }
        }

        public Respuesta Atender(string metodo, string ruta, byte[] cuerpo)
        {
            if (metodo == "GET")
            {
                if (ruta == "/editor") return Archivo("editor.html", "text/html; charset=utf-8");
                if (ruta == "/editor/editor.css") return Archivo("editor.css", "text/css; charset=utf-8");
                if (ruta == "/editor/editor.js") return Archivo("editor.js", "text/javascript; charset=utf-8");
                if (ruta == "/editor/icono.png") return Archivo("icono.png", "image/png");
                if (ruta == "/editor/estado") return Json(Todo());
                if (ruta == "/editor/programas") return Json(Lista());
                if (ruta.StartsWith("/editor/programas/")) return IconoDe(ruta.Substring(18));
                return Error(404, "");
            }
            if (ruta.StartsWith("/editor/imagen/")) return GuardarImagen(Uri.UnescapeDataString(ruta.Substring(15)), cuerpo);
            if (ruta == "/editor/examinar") return Json(EnSta<object>(Examinar));
            if (ruta == "/editor/carpeta")
            {
                Directory.CreateDirectory(Personajes.Carpeta);
                using (Process.Start("explorer.exe", "\"" + Personajes.Carpeta + "\"")) { }
                return Json(true);
            }
            Dictionary<string, object> d;
            try { d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(cuerpo)); }
            catch (ArgumentException) { return Error(400, "Pedido mal formado."); }
            if (d == null) return Error(400, "Pedido mal formado.");
            if (ruta == "/editor/personaje")
            {
                if (!Personajes.Elegir(Configuracion.Texto(d, "nombre"))) return Error(422, "Esa imagen ya no está.");
                estado.Avisar();
                return Json(Todo());
            }
            if (ruta == "/editor/guardar") return Guardar(d);
            if (ruta == "/editor/claude")
            {
                string error = Gancho.Poner(Configuracion.Texto(d, "activo") == "si");
                return error == null ? Json(Todo()) : Error(422, error);
            }
            if (ruta == "/editor/notificaciones")
            {
                string error = estado.Notificaciones.Configurar(Configuracion.Texto(d, "activo") == "si");
                return error == null ? Json(Todo()) : Error(422, error);
            }
            if (ruta == "/editor/pantalla")
            {
                string error = pantalla.Configurar(Configuracion.Texto(d, "modo"));
                return error == null ? Json(Todo()) : Error(422, error);
            }
            return Error(404, "");
        }

        object Todo()
        {
            List<object> l = new List<object>();
            foreach (Boton b in config.Botones) l.Add(new { id = b.Id, nombre = b.Nombre, abrir = b.Original, argumentos = b.Argumentos });
            return new
            {
                tema = config.Tema, medidas = config.Medidas, todas = Configuracion.TodasLasMedidas, botones = l, maximo = MaxBotones,
                personaje = Personajes.Elegido, personajes = Personajes.Lista(), grafica = Amd.Leer().Nombre,
                pantalla = pantalla.Modo, claude = Gancho.Puesto, hayClaude = Gancho.HayClaude, notificaciones = estado.Notificaciones.Activas
            };
        }

        Respuesta Guardar(Dictionary<string, object> d)
        {
            string tema = Configuracion.Texto(d, "tema");
            if (Array.IndexOf(Configuracion.Temas, tema) < 0) return Error(422, "Ese tema no existe.");
            List<string> medidas = new List<string>();
            foreach (object o in d["medidas"] as IEnumerable ?? new object[0])
            {
                string m = o as string;
                if (Array.IndexOf(Configuracion.TodasLasMedidas, m) < 0 || medidas.Contains(m)) return Error(422, "Esa medida no existe.");
                medidas.Add(m);
            }
            List<Boton> botones = new List<Boton>();
            foreach (object o in d["botones"] as IEnumerable ?? new object[0])
            {
                Dictionary<string, object> x = o as Dictionary<string, object>;
                if (x == null) return Error(400, "Pedido mal formado.");
                Boton b = new Boton { Nombre = Configuracion.Texto(x, "nombre"), Original = Configuracion.Texto(x, "abrir"), Argumentos = Configuracion.Texto(x, "argumentos") };
                if (b.Nombre == "" || b.Nombre.Length > 40) return Error(422, "El nombre tiene que tener entre 1 y 40 letras.");
                if (b.Original == "" || b.Original.Length > 1000) return Error(422, "Falta qué abrir.");
                botones.Add(b);
            }
            if (botones.Count > MaxBotones) return Error(422, "Entran hasta " + MaxBotones + " accesos.");
            try { config.Guardar(tema, medidas, botones); }
            catch (Exception e) { Programa.Anotar("Guardar: " + e.Message); return Error(500, "No se pudo escribir config.json."); }
            estado.Avisar();
            return Json(Todo());
        }

        /// La página ya la manda achicada y en WebP; acá se comprueba que lo sea.
        Respuesta GuardarImagen(string nombre, byte[] b)
        {
            StringBuilder limpio = new StringBuilder();
            foreach (char c in nombre.ToLowerInvariant())
                if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9') limpio.Append(c);
                else if (limpio.Length > 0 && limpio[limpio.Length - 1] != '-') limpio.Append('-');
            string n = limpio.ToString().Trim('-');
            if (n == "") n = "imagen";
            if (n.Length > 30) n = n.Substring(0, 30).Trim('-');
            if (b.Length < 16 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WEBP") return Error(422, "No es una imagen válida.");
            string libre = n;
            for (int i = 2; Array.IndexOf(Personajes.Lista(), libre) >= 0; i++) libre = n + "-" + i;
            Directory.CreateDirectory(Personajes.Carpeta);
            File.WriteAllBytes(Personajes.Ruta(libre), b);
            Personajes.Elegir(libre);
            estado.Avisar();
            return Json(Todo());
        }

        // ---------- programas instalados ----------

        object Lista()
        {
            lock (candado)
            {
                programas = EnSta<List<Boton>>(Buscar);
                iconos.Clear();
                List<object> l = new List<object>();
                foreach (Boton b in programas) l.Add(new { nombre = b.Nombre, abrir = b.Original });
                return l;
            }
        }

        /// Lo mismo que muestra el menú Inicio, incluidas las apps de la Microsoft Store.
        static List<Boton> Buscar()
        {
            List<Boton> l = new List<Boton>();
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            foreach (dynamic x in shell.NameSpace("shell:AppsFolder").Items())
            {
                string nombre = ((string)x.Name).Trim(), id = x.Path;
                if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                l.Add(new Boton { Nombre = nombre.Length > 40 ? nombre.Substring(0, 40) : nombre, Original = "shell:AppsFolder\\" + id });
            }
            l.Sort(delegate(Boton a, Boton b) { return string.Compare(a.Nombre, b.Nombre, StringComparison.CurrentCultureIgnoreCase); });
            return l;
        }

        Respuesta IconoDe(string numero)
        {
            int i;
            byte[] png;
            lock (candado)
            {
                if (!int.TryParse(numero, out i) || programas == null || i < 0 || i >= programas.Count) return Error(404, "");
                if (!iconos.TryGetValue(i, out png)) iconos[i] = png = Iconos.Png(programas[i].Original, 48);
            }
            return png == null ? Error(404, "") : new Respuesta { Tipo = "image/png", Cuerpo = png };
        }

        static object Examinar()
        {
            using (Form dueno = new Form { TopMost = true, ShowInTaskbar = false })
            using (OpenFileDialog f = new OpenFileDialog())
            {
                f.Title = "Programa para la botonera";
                f.Filter = "Programas y accesos directos|*.exe;*.lnk;*.url|Todos los archivos|*.*";
                f.DereferenceLinks = false;
                if (f.ShowDialog(dueno) != DialogResult.OK) return null;
                string n = Path.GetFileNameWithoutExtension(f.FileName);
                return new { nombre = n.Length > 40 ? n.Substring(0, 40) : n, abrir = f.FileName };
            }
        }

        static T EnSta<T>(Func<T> f)
        {
            T r = default(T);
            Exception falla = null;
            Thread h = new Thread(delegate() { try { r = f(); } catch (Exception e) { falla = e; } }) { IsBackground = true };
            h.SetApartmentState(ApartmentState.STA);
            h.Start();
            h.Join();
            if (falla != null) throw new InvalidOperationException(falla.Message, falla);
            return r;
        }

        static Respuesta Archivo(string nombre, string tipo)
        {
            return new Respuesta { Tipo = tipo, Cuerpo = File.ReadAllBytes(Path.Combine(Programa.Carpeta, "ui", nombre)) };
        }

        static Respuesta Json(object o) { return new Respuesta { Cuerpo = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(o)) }; }
        static Respuesta Error(int codigo, string motivo) { Respuesta r = Json(new { error = motivo }); r.Codigo = codigo; return r; }
    }
}
