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
    }

    /// Lee config.json y lo relee solo cuando el archivo cambia.
    class Configuracion
    {
        public readonly string Ruta;
        readonly object candado = new object();
        DateTime fecha;
        List<Boton> botones = new List<Boton>();
        int puerto = 8770;
        string version = "";

        public Configuracion(string ruta) { Ruta = ruta; Releer(); }

        public int Puerto { get { return puerto; } }
        public List<Boton> Botones { get { Releer(); lock (candado) return botones; } }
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
                        b.Abrir = Environment.ExpandEnvironmentVariables(Texto(d, "abrir"));
                        b.Argumentos = Texto(d, "argumentos");
                        if (b.Abrir == "") continue;
                        b.Id = Secretos.Hex(Secretos.Sha256(Encoding.UTF8.GetBytes(b.Nombre + "|" + b.Abrir + "|" + b.Argumentos))).Substring(0, 12);
                        lista.Add(b);
                    }
                    if (raiz.ContainsKey("puerto")) puerto = Convert.ToInt32(raiz["puerto"]);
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

        static string Texto(Dictionary<string, object> d, string k)
        {
            object v;
            return d.TryGetValue(k, out v) && v != null ? v.ToString().Trim() : "";
        }

        public void Agregar(string nombre, string abrir)
        {
            lock (candado)
            {
                string texto = File.ReadAllText(Ruta, Encoding.UTF8);
                int fin = texto.LastIndexOf(']');
                if (fin < 0) throw new InvalidDataException("config.json no tiene la lista de botones.");
                JavaScriptSerializer js = new JavaScriptSerializer();
                string antes = texto.Substring(0, fin).TrimEnd();
                string nuevo = antes + (antes.EndsWith("[") ? "" : ",") + "\r\n    { \"nombre\": " + js.Serialize(nombre)
                    + ", \"abrir\": " + js.Serialize(abrir) + " }\r\n  " + texto.Substring(fin);
                js.Deserialize<Dictionary<string, object>>(nuevo);
                File.WriteAllText(Ruta, nuevo, new UTF8Encoding(false));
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
