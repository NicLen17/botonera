using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Web.Script.Serialization;

namespace Botonera
{
    class Boton
    {
        public string Id, Nombre, Abrir, Argumentos;
        public string Original; // tal como está escrito en config.json, con %VARIABLES%
    }

    /// Lee config.json y lo relee solo cuando el archivo cambia.
    class Configuracion
    {
        public static readonly string[] Temas = { "oscuro", "claro" }, TodasLasMedidas = { "cpu", "gpu", "ram", "bat" };
        public readonly string Ruta;
        readonly object candado = new object();
        DateTime fecha;
        List<Boton> botones = new List<Boton>();
        int puerto = 8770;
        string version = "", tema = Temas[0];
        List<string> medidas = new List<string>(TodasLasMedidas);

        public Configuracion(string ruta) { Ruta = ruta; Releer(); }

        public int Puerto { get { return puerto; } }
        public List<Boton> Botones { get { Releer(); lock (candado) return botones; } }
        public string Tema { get { Releer(); lock (candado) return tema; } }
        public List<string> Medidas { get { Releer(); lock (candado) return medidas; } }
        public string Version { get { Releer(); lock (candado) return version; } }

        void Releer()
        {
            lock (candado)
            {
                try
                {
                    DateTime f = File.GetLastWriteTimeUtc(Ruta);
                    if (f == fecha) return;
                    fecha = f;
                    string texto = File.ReadAllText(Ruta, Encoding.UTF8);
                    Dictionary<string, object> raiz = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(texto);
                    List<Boton> lista = new List<Boton>();
                    foreach (object o in (IEnumerable)raiz["botones"])
                    {
                        Dictionary<string, object> d = (Dictionary<string, object>)o;
                        Boton b = new Boton();
                        b.Nombre = Texto(d, "nombre");
                        b.Original = Texto(d, "abrir");
                        b.Abrir = Environment.ExpandEnvironmentVariables(b.Original);
                        b.Argumentos = Texto(d, "argumentos");
                        if (b.Abrir == "") continue;
                        b.Id = Secretos.Hex(Secretos.Sha256(Encoding.UTF8.GetBytes(b.Nombre + "|" + b.Abrir + "|" + b.Argumentos))).Substring(0, 12);
                        lista.Add(b);
                    }
                    if (raiz.ContainsKey("puerto")) puerto = Convert.ToInt32(raiz["puerto"]);
                    string t = Texto(raiz, "tema");
                    tema = Array.IndexOf(Temas, t) >= 0 ? t : Temas[0];
                    List<string> m = new List<string>(TodasLasMedidas);
                    if (raiz.ContainsKey("medidas"))
                    {
                        m.Clear();
                        foreach (object o in (IEnumerable)raiz["medidas"])
                            if (Array.IndexOf(TodasLasMedidas, o as string) >= 0 && !m.Contains((string)o)) m.Add((string)o);
                    }
                    medidas = m;
                    botones = lista;
                    version = Secretos.Hex(Secretos.Sha256(Encoding.UTF8.GetBytes(texto))).Substring(0, 8);
                }
                catch (Exception e)
                {
                    // Un error de escritura en el archivo no borra los botones que ya funcionaban.
                    Programa.Anotar("config.json no se pudo leer: " + e.Message);
                }
            }
        }

        public static string Texto(Dictionary<string, object> d, string k)
        {
            object v;
            return d.TryGetValue(k, out v) && v != null ? v.ToString().Trim() : "";
        }

        /// Reescribe lo que maneja el editor y conserva cualquier otra opción del archivo.
        public void Guardar(string tema, List<string> medidas, List<Boton> botones)
        {
            lock (candado)
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> raiz = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(Ruta, Encoding.UTF8));
                StringBuilder t = new StringBuilder("{\r\n");
                foreach (KeyValuePair<string, object> k in raiz)
                    if (k.Key != "tema" && k.Key != "medidas" && k.Key != "botones")
                        t.Append("  " + js.Serialize(k.Key) + ": " + js.Serialize(k.Value) + ",\r\n");
                t.Append("  \"tema\": " + js.Serialize(tema) + ",\r\n  \"medidas\": " + js.Serialize(medidas) + ",\r\n  \"botones\": [");
                for (int i = 0; i < botones.Count; i++)
                    t.Append((i == 0 ? "" : ",") + "\r\n    { \"nombre\": " + js.Serialize(botones[i].Nombre) + ", \"abrir\": " + js.Serialize(botones[i].Original)
                        + (botones[i].Argumentos == "" ? "" : ", \"argumentos\": " + js.Serialize(botones[i].Argumentos)) + " }");
                t.Append("\r\n  ]\r\n}\r\n");
                // Se escribe aparte y se cambia de golpe: un corte de luz no deja el archivo a medias.
                string nuevo = Ruta + ".nuevo";
                File.WriteAllText(nuevo, t.ToString(), new UTF8Encoding(false));
                File.Replace(nuevo, Ruta, null);
                fecha = DateTime.MinValue;
            }
        }
    }

    /// Clave de emparejamiento y certificado, guardados cifrados para este usuario de Windows.
    class Secretos
    {
        public string Clave;
        public X509Certificate2 Certificado;
        public string Huella;

        public static Secretos Cargar(string carpeta)
        {
            Directory.CreateDirectory(carpeta);
            string ruta = Path.Combine(carpeta, "secreto.bin");
            JavaScriptSerializer js = new JavaScriptSerializer();
            Dictionary<string, string> d;
            if (File.Exists(ruta))
            {
                byte[] claro = ProtectedData.Unprotect(File.ReadAllBytes(ruta), null, DataProtectionScope.CurrentUser);
                d = js.Deserialize<Dictionary<string, string>>(Encoding.UTF8.GetString(claro));
            }
            else
            {
                byte[] azar = new byte[32];
                using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(azar);
                d = new Dictionary<string, string>();
                d["clave"] = Hex(azar);
                using (RSA rsa = new RSACng(2048))
                {
                    CertificateRequest pedido = new CertificateRequest("CN=Botonera", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                    using (X509Certificate2 c = pedido.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow.AddYears(20)))
                        d["pfx"] = Convert.ToBase64String(c.Export(X509ContentType.Pfx, ""));
                }
                File.WriteAllBytes(ruta, ProtectedData.Protect(Encoding.UTF8.GetBytes(js.Serialize(d)), null, DataProtectionScope.CurrentUser));
            }
            Secretos s = new Secretos();
            s.Clave = d["clave"];
            s.Certificado = new X509Certificate2(Convert.FromBase64String(d["pfx"]), "", X509KeyStorageFlags.UserKeySet);
            s.Huella = Hex(Sha256(s.Certificado.RawData));
            return s;
        }

        public byte[] Firmar(string prefijo, byte[] azar)
        {
            byte[] p = Encoding.ASCII.GetBytes(prefijo);
            byte[] todo = new byte[p.Length + azar.Length];
            p.CopyTo(todo, 0);
            azar.CopyTo(todo, p.Length);
            using (HMACSHA256 h = new HMACSHA256(Encoding.ASCII.GetBytes(Clave))) return h.ComputeHash(todo);
        }

        public static bool Iguales(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int dif = 0;
            for (int i = 0; i < a.Length; i++) dif |= a[i] ^ b[i];
            return dif == 0;
        }

        public static byte[] Sha256(byte[] b) { using (SHA256 h = SHA256.Create()) return h.ComputeHash(b); }
        public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
    }
}
