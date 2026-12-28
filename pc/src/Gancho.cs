using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Botonera
{
    /// Pone y saca de la configuración de Claude Code el hook que avisa a Botonera. Solo se usa cuando la persona toca el interruptor del editor.
    static class Gancho
    {
        const string Evento = "PermissionRequest", Marca = "--permiso";

        static string Ruta
        {
            get
            {
                string c = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
                return Path.Combine(string.IsNullOrEmpty(c) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude") : c, "settings.json");
            }
        }

        public static bool HayClaude { get { return Directory.Exists(Path.GetDirectoryName(Ruta)); } }

        public static bool Puesto
        {
            get
            {
                try
                {
                    foreach (object g in Grupos(Leer())) foreach (object h in Lista(g, "hooks")) if (EsMio(h, true)) return true;
                }
                catch (Exception e) { if (!(e is IOException || e is ArgumentException || e is InvalidOperationException || e is UnauthorizedAccessException)) throw; }
                return false;
            }
        }

        /// Devuelve null si salió bien, o por qué no. Ante la duda no toca el archivo.
        public static string Poner(bool si)
        {
            try
            {
                if (!HayClaude) return "No se encontró Claude Code en esta PC.";
                Dictionary<string, object> raiz = Leer();
                object x;
                if (raiz.TryGetValue("hooks", out x) && !(x is Dictionary<string, object>)) return "La configuración de Claude Code tiene un formato que no se reconoce. No se cambió nada.";
                // Primero se sacan los propios, también los de una carpeta anterior; los demás hooks quedan como están.
                ArrayList quedan = new ArrayList();
                foreach (object g in Grupos(raiz))
                {
                    ArrayList otros = new ArrayList();
                    bool habia = false;
                    foreach (object h in Lista(g, "hooks")) if (EsMio(h, false)) habia = true; else otros.Add(h);
                    if (habia) { if (otros.Count == 0) continue; ((Dictionary<string, object>)g)["hooks"] = otros; }
                    quedan.Add(g);
                }
                if (si)
                    quedan.Add(new Dictionary<string, object>
                    {
                        { "matcher", "*" },
                        { "hooks", new ArrayList { new Dictionary<string, object> { { "type", "command" }, { "command", Application.ExecutablePath }, { "args", new ArrayList { Marca } }, { "timeout", Permisos.Espera + 30 } } } }
                    });
                if (!raiz.ContainsKey("hooks")) { if (!si) return null; raiz["hooks"] = new Dictionary<string, object>(); }
                Dictionary<string, object> hooks = (Dictionary<string, object>)raiz["hooks"];
                if (quedan.Count > 0) hooks[Evento] = quedan; else hooks.Remove(Evento);
                if (hooks.Count == 0) raiz.Remove("hooks");

                StringBuilder t = new StringBuilder();
                Escribir(t, raiz, "");
                string nuevo = Ruta + ".botonera";
                File.WriteAllText(nuevo, t.Append("\n").ToString(), new UTF8Encoding(false));
                if (File.Exists(Ruta))
                {
                    File.Copy(Ruta, Path.Combine(Programa.Carpeta, "datos", "claude-settings-anterior.json"), true);
                    File.Replace(nuevo, Ruta, null);
                }
                else File.Move(nuevo, Ruta);
                Programa.Anotar("Claude Code: hook de permisos " + (si ? "puesto" : "sacado"));
                return null;
            }
            catch (Exception e)
            {
                Programa.Anotar("Hook: " + e.Message);
                return "No se pudo cambiar la configuración de Claude Code. Quedó como estaba.";
            }
        }

        static Dictionary<string, object> Leer()
        {
            if (!File.Exists(Ruta)) return new Dictionary<string, object>();
            Dictionary<string, object> d = new JavaScriptSerializer { MaxJsonLength = 10000000 }.Deserialize<Dictionary<string, object>>(File.ReadAllText(Ruta, Encoding.UTF8));
            if (d == null) throw new ArgumentException("settings.json no tiene un objeto");
            return d;
        }

        static IList Grupos(Dictionary<string, object> raiz)
        {
            object h;
            return raiz.TryGetValue("hooks", out h) ? Lista(h, Evento) : new ArrayList();
        }

        static IList Lista(object o, string clave)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(clave, out v) && v is IList ? (IList)v : new ArrayList();
        }

        static bool EsMio(object h, bool deEstaCarpeta)
        {
            Dictionary<string, object> d = h as Dictionary<string, object>;
            if (d == null || !Lista(h, "args").Contains(Marca)) return false;
            string c = Configuracion.Texto(d, "command");
            return deEstaCarpeta ? string.Equals(c, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) : c.EndsWith("Botonera.exe", StringComparison.OrdinalIgnoreCase);
        }

        /// Con sangría de dos espacios, como lo deja Claude Code.
        static void Escribir(StringBuilder t, object o, string margen)
        {
            IDictionary d = o as IDictionary;
            IList l = o as IList;
            if (d == null && l == null)
            {
                string s = new JavaScriptSerializer { MaxJsonLength = 10000000 }.Serialize(o);
                t.Append(s.Replace("\\u0027", "'").Replace("\\u003c", "<").Replace("\\u003e", ">").Replace("\\u0026", "&"));
                return;
            }
            int n = d != null ? d.Count : l.Count, i = 0;
            if (n == 0) { t.Append(d != null ? "{}" : "[]"); return; }
            t.Append(d != null ? "{" : "[");
            foreach (object x in d != null ? (IEnumerable)d.Keys : l)
            {
                t.Append((i++ > 0 ? "," : "") + "\n" + margen + "  ");
                if (d != null) { Escribir(t, x, ""); t.Append(": "); }
                Escribir(t, d != null ? d[x] : x, margen + "  ");
            }
            t.Append("\n" + margen + (d != null ? "}" : "]"));
        }
    }
}
