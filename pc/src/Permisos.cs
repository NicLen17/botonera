using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Botonera
{
    /// Lleva a la tablet los pedidos de permiso de Claude Code y devuelve lo que contestó la persona.
    /// Nada se aprueba solo: sin respuesta, sin tablet o ante cualquier falla, Claude Code pregunta en la PC como siempre.
    class Permisos
    {
        public const int Espera = 300, MaxPedido = 2000000, MaxVisible = 120000;
        const string Canal = "Botonera.Permisos";
        static readonly string Nombre = Canal + "." + WindowsIdentity.GetCurrent().User.Value;

        class Pedido
        {
            public string Id, Titulo, Proyecto, Detalle, Texto, Resultado = "";
            public bool Completo, Recibido;
            public DateTime Llego, Vence;
            public readonly ManualResetEvent Listo = new ManualResetEvent(false);
        }

        readonly object candado = new object();
        readonly List<Pedido> pendientes = new List<Pedido>();
        readonly List<Pedido> anteriores = new List<Pedido>();
        readonly Func<bool> hayTablet;
        readonly Action avisar;
        int cambios;

        public Permisos(Func<bool> hayTablet, Action avisar) { this.hayTablet = hayTablet; this.avisar = avisar; }

        /// Cambia cada vez que hay algo nuevo que mostrar.
        public int Cambios { get { lock (candado) return cambios; } }

        public void Iniciar()
        {
            new Thread(Escuchar) { IsBackground = true, Name = "permisos" }.Start();
        }

        // ---------- del lado de Claude Code ----------

        /// Lo que corre el hook: pasa el pedido a la Botonera abierta y escribe su respuesta. Callado significa "preguntar en la PC".
        public static int Hook()
        {
            try
            {
                MemoryStream m = new MemoryStream();
                using (Stream e = Console.OpenStandardInput()) e.CopyTo(m);
                if (m.Length == 0 || m.Length > MaxPedido) return 0;
                using (NamedPipeClientStream c = new NamedPipeClientStream(".", Nombre, PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification))
                {
                    c.Connect(700);
                    byte[] largo = BitConverter.GetBytes((int)m.Length);
                    c.Write(largo, 0, 4);
                    c.Write(m.GetBuffer(), 0, (int)m.Length);
                    c.Flush();
                    int r = c.ReadByte();
                    if (r != 'p' && r != 'r') return 0;
                    string t = new JavaScriptSerializer().Serialize(new
                    {
                        hookSpecificOutput = new
                        {
                            hookEventName = "PermissionRequest",
                            decision = r == 'p' ? (object)new { behavior = "allow" } : new { behavior = "deny", message = "La persona lo rechazó desde la tablet." }
                        }
                    });
                    byte[] b = new UTF8Encoding(false).GetBytes(t);
                    using (Stream s = Console.OpenStandardOutput()) { s.Write(b, 0, b.Length); s.Flush(); }
                }
            }
            catch (TimeoutException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return 0;
        }

        // ---------- del lado de Botonera ----------

        void Escuchar()
        {
            // El canal es de esta PC y de este usuario de Windows: nadie más puede inventar pedidos.
            PipeSecurity solo = new PipeSecurity();
            solo.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
            solo.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            while (true)
            {
                try
                {
                    NamedPipeServerStream s = new NamedPipeServerStream(Nombre, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65536, 65536, solo);
                    s.WaitForConnection();
                    new Thread(delegate() { using (s) Atender(s); }) { IsBackground = true, Name = "permiso" }.Start();
                }
                catch (IOException e) { Programa.Anotar("Permisos: " + e.Message); Thread.Sleep(2000); }
            }
        }

        void Atender(NamedPipeServerStream s)
        {
            Pedido p = null;
            try
            {
                int n = BitConverter.ToInt32(Leer(s, 4), 0);
                if (n < 2 || n > MaxPedido) return;
                p = Armar(Encoding.UTF8.GetString(Leer(s, n)));
                if (p == null || !hayTablet()) { s.WriteByte((byte)'n'); s.Flush(); return; }
                lock (candado) { pendientes.Add(p); cambios++; }
                avisar();
                // Si se contesta en la PC, Claude Code corta el hook y el canal se cierra: el pedido se retira de la tablet.
                IAsyncResult corte = s.BeginRead(new byte[1], 0, 1, null, null);
                WaitHandle[] que = { p.Listo, corte.AsyncWaitHandle };
                int cual;
                while ((cual = WaitHandle.WaitAny(que, 1000)) == WaitHandle.WaitTimeout)
                {
                    // Un corte de wifi tarda en notarse: si la tablet no confirma que lo recibió, no se la espera.
                    double lleva = (DateTime.UtcNow - p.Llego).TotalSeconds;
                    if (lleva > Espera || !hayTablet() || !p.Recibido && lleva > 10) break;
                }
                string r;
                lock (candado)
                {
                    if (p.Resultado == "") p.Resultado = cual == 1 ? "pc" : "vencido";
                    r = p.Resultado;
                    pendientes.Remove(p);
                    anteriores.Insert(0, p);
                    if (anteriores.Count > 30) anteriores.RemoveAt(30);
                    cambios++;
                }
                avisar();
                if (cual != 1) { s.WriteByte((byte)(r == "permitido" ? 'p' : r == "rechazado" ? 'r' : 'n')); s.Flush(); s.WaitForPipeDrain(); }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (Exception e) { Programa.Anotar("Permiso: " + e.Message); }
            finally { if (p != null) lock (candado) if (pendientes.Remove(p)) cambios++; }
        }

        static byte[] Leer(Stream s, int n)
        {
            byte[] b = new byte[n];
            for (int i = 0; i < n; )
            {
                int r = s.Read(b, i, n - i);
                if (r <= 0) throw new IOException("Se cortó el pedido");
                i += r;
            }
            return b;
        }

        static Pedido Armar(string json)
        {
            Dictionary<string, object> d = new JavaScriptSerializer { MaxJsonLength = MaxPedido }.Deserialize<Dictionary<string, object>>(json);
            if (d == null || Configuracion.Texto(d, "hook_event_name") != "PermissionRequest") return null;
            string h = Configuracion.Texto(d, "tool_name");
            // Una pregunta o un plan no se contestan con sí o no: siguen en la PC.
            if (h == "" || h == "AskUserQuestion" || h == "ExitPlanMode") return null;
            object o;
            Dictionary<string, object> e = d.TryGetValue("tool_input", out o) ? o as Dictionary<string, object> : null;
            if (e == null) return null;
            string titulo;
            StringBuilder t = new StringBuilder();
            HashSet<string> dicho = new HashSet<string>();
            switch (h)
            {
                case "Bash": case "PowerShell": titulo = "Ejecutar un comando"; Poner(t, e, dicho, "command", null); Poner(t, e, dicho, "description", "Para qué, según Claude"); break;
                case "Write": titulo = "Escribir un archivo"; Poner(t, e, dicho, "file_path", null); Poner(t, e, dicho, "content", "Contenido"); break;
                case "Edit": titulo = "Cambiar un archivo"; Poner(t, e, dicho, "file_path", null); Poner(t, e, dicho, "old_string", "Saca"); Poner(t, e, dicho, "new_string", "Pone"); break;
                case "Read": titulo = "Leer un archivo"; Poner(t, e, dicho, "file_path", null); break;
                case "WebFetch": titulo = "Abrir una página"; Poner(t, e, dicho, "url", null); break;
                case "WebSearch": titulo = "Buscar en internet"; Poner(t, e, dicho, "query", null); break;
                default: titulo = "Usar " + h; break;
            }
            // Todo lo que no se mostró arriba también se muestra: no puede quedar nada escondido.
            foreach (KeyValuePair<string, object> k in e) if (!dicho.Contains(k.Key)) Poner(t, e, dicho, k.Key, k.Key);
            string carpeta = Configuracion.Texto(d, "cwd").TrimEnd('\\', '/');
            string texto = Limpiar(t.ToString().Trim('\n'));
            bool entra = texto.Length <= MaxVisible;
            byte[] azar = Guid.NewGuid().ToByteArray();
            return new Pedido
            {
                Id = Secretos.Hex(azar), Titulo = Limpiar(titulo), Proyecto = Limpiar(Path.GetFileName(carpeta)), Detalle = Limpiar(carpeta),
                Texto = entra ? texto : texto.Substring(0, MaxVisible), Completo = entra, Llego = DateTime.UtcNow, Vence = DateTime.UtcNow.AddSeconds(Espera)
            };
        }

        static void Poner(StringBuilder t, Dictionary<string, object> e, HashSet<string> dicho, string clave, string rotulo)
        {
            object v;
            if (!e.TryGetValue(clave, out v)) return;
            dicho.Add(clave);
            string x = v as string ?? new JavaScriptSerializer { MaxJsonLength = MaxPedido }.Serialize(v);
            if (t.Length > 0) t.Append("\n\n");
            if (rotulo != null) t.Append(rotulo + ":\n");
            t.Append(x.Replace("\r\n", "\n"));
        }

        /// Deja a la vista los caracteres que no se ven o que dan vuelta el texto: con ellos un comando podría parecer otro.
        static string Limpiar(string s)
        {
            StringBuilder b = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                System.Globalization.UnicodeCategory u = char.GetUnicodeCategory(c);
                bool raro = c != '\n' && c != '\t' && (u == System.Globalization.UnicodeCategory.Control || u == System.Globalization.UnicodeCategory.Format
                    || u == System.Globalization.UnicodeCategory.LineSeparator || u == System.Globalization.UnicodeCategory.ParagraphSeparator || u == System.Globalization.UnicodeCategory.PrivateUse);
                if (raro) b.Append("⟨U+" + ((int)c).ToString("X4") + "⟩"); else b.Append(c);
            }
            return b.ToString();
        }

        // ---------- del lado de la tablet ----------

        public object Lista()
        {
            lock (candado)
            {
                List<object> a = new List<object>(), b = new List<object>();
                DateTime ya = DateTime.UtcNow;
                foreach (Pedido p in pendientes)
                    if (p.Resultado == "" && (p.Recibido = true)) a.Add(new { id = p.Id, titulo = p.Titulo, proyecto = p.Proyecto, carpeta = p.Detalle, texto = p.Texto, completo = p.Completo, resta = (int)(p.Vence - ya).TotalSeconds });
                foreach (Pedido p in anteriores)
                    b.Add(new { titulo = p.Titulo, proyecto = p.Proyecto, texto = p.Texto.Length > 160 ? p.Texto.Substring(0, 160) + "…" : p.Texto, resultado = p.Resultado, hace = (int)(ya - p.Llego).TotalSeconds });
                return new { pendientes = a, anteriores = b };
            }
        }

        /// Verdadero si llegó a tiempo.
        public bool Responder(string id, string que)
        {
            if (que != "permitido" && que != "rechazado" && que != "pc") return false;
            lock (candado)
            {
                Pedido p = pendientes.Find(delegate(Pedido x) { return x.Id == id && x.Resultado == ""; });
                if (p == null || que == "permitido" && !p.Completo) return false;
                p.Resultado = que;
                p.Listo.Set();
                return true;
            }
        }
    }
}
