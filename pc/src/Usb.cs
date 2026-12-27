using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Botonera
{
    /// Espera a que se enchufe la tablet y, al verla, abre el túnel USB y le pasa la clave.
    class Usb
    {
        const string Paquete = "com.botonera";
        readonly Configuracion config;
        readonly Secretos secretos;
        readonly string adb = Path.Combine(Programa.Carpeta, "adb", "adb.exe");
        readonly HashSet<string> conectados = new HashSet<string>();

        public Usb(Configuracion config, Secretos secretos) { this.config = config; this.secretos = secretos; }

        public void Iniciar()
        {
            if (!File.Exists(adb)) { Programa.Anotar("Falta adb.exe: solo funcionará el wifi."); return; }
            new Thread(Vigilar) { IsBackground = true, Name = "usb" }.Start();
        }

        /// adb avisa cada cambio de dispositivos: no hace falta preguntar a cada rato.
        void Vigilar()
        {
            while (true)
            {
                try
                {
                    Correr("start-server", null, false);
                    using (TcpClient c = new TcpClient("127.0.0.1", 5037))
                    {
                        NetworkStream s = c.GetStream();
                        byte[] p = Encoding.ASCII.GetBytes("0012host:track-devices");
                        s.Write(p, 0, p.Length);
                        if (Leer(s, 4) != "OKAY") throw new IOException("adb no aceptó el seguimiento");
                        while (true) Actualizar(Leer(s, Convert.ToInt32(Leer(s, 4), 16)));
                    }
                }
                catch (Exception e) { Programa.Anotar("USB: " + e.Message); }
                lock (conectados) conectados.Clear();
                Thread.Sleep(5000);
            }
        }

        static string Leer(Stream s, int n)
        {
            byte[] b = new byte[n];
            for (int i = 0; i < n; )
            {
                int r = s.Read(b, i, n - i);
                if (r <= 0) throw new IOException("adb se cerró");
                i += r;
            }
            return Encoding.UTF8.GetString(b);
        }

        void Actualizar(string lista)
        {
            HashSet<string> ahora = new HashSet<string>();
            foreach (string l in lista.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] c = l.Split('\t');
                if (c.Length == 2 && c[1].Trim() == "device") ahora.Add(c[0]);
            }
            List<string> nuevos = new List<string>();
            lock (conectados)
            {
                foreach (string s in ahora) if (!conectados.Contains(s)) nuevos.Add(s);
                conectados.Clear();
                conectados.UnionWith(ahora);
            }
            foreach (string s in nuevos)
            {
                string serie = s;
                ThreadPool.QueueUserWorkItem(delegate { Preparar(serie); });
            }
        }

        public string Emparejar()
        {
            List<string> l;
            lock (conectados) l = new List<string>(conectados);
            if (l.Count == 0) return "Conectá la tablet por USB y probá de nuevo.";
            foreach (string s in l) if (Preparar(s)) return "Tablet emparejada.";
            return "La tablet no tiene instalada la app Botonera.";
        }

        /// Solo actúa sobre dispositivos autorizados que ya tienen la app.
        bool Preparar(string serie)
        {
            string d = "-s " + serie + " ";
            // Al encender, adb contesta mucho antes de que Android esté listo; a veces pasan minutos.
            for (int i = 0; i < 300 && Correr(d + "shell getprop sys.boot_completed", null, true).Trim() != "1"; i++)
            {
                lock (conectados) if (!conectados.Contains(serie)) return false;
                Thread.Sleep(3000);
            }
            for (int intento = 0; intento < 10; intento++) // recién encendida, Android tarda en responder
            {
                string r = Correr(d + "shell pm path " + Paquete, null, true);
                if (r.Contains("package:"))
                {
                    Correr(d + "reverse tcp:" + config.Puerto + " tcp:" + config.Puerto, null, true);
                    // La clave viaja por la entrada estándar para no quedar en la lista de procesos de Windows.
                    string salida = Correr(d + "shell", "am broadcast -f 32 -n " + Paquete + "/.Emparejar --es clave " + secretos.Clave
                        + " --es huella " + secretos.Huella + " --es ips " + string.Join(",", Direcciones()) + " --ei puerto " + config.Puerto
                        + "\nexit\n", true);
                    if (salida.Contains("result=0") || salida.Contains("result=1")) { Programa.Anotar("Tablet preparada por USB"); return true; }
                }
                else if (!r.Contains("Error") && r.Trim() == "" && intento >= 2) return false;
                Thread.Sleep(3000);
            }
            return false;
        }

        /// Direcciones de las redes con salida (wifi o cable), sin las redes virtuales.
        static List<string> Direcciones()
        {
            List<string> l = new List<string>();
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                IPInterfaceProperties p = n.GetIPProperties();
                if (n.OperationalStatus != OperationalStatus.Up || p.GatewayAddresses.Count == 0) continue;
                foreach (UnicastIPAddressInformation a in p.UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address)) l.Add(a.Address.ToString());
            }
            return l;
        }

        string Correr(string args, string entrada, bool leer)
        {
            ProcessStartInfo p = new ProcessStartInfo(adb, args) { UseShellExecute = false, CreateNoWindow = true };
            p.RedirectStandardOutput = leer;
            p.RedirectStandardInput = entrada != null;
            using (Process x = Process.Start(p))
            {
                StringBuilder t = new StringBuilder();
                if (leer)
                {
                    x.OutputDataReceived += delegate(object o, DataReceivedEventArgs e) { if (e.Data != null) lock (t) t.AppendLine(e.Data); };
                    x.BeginOutputReadLine();
                }
                if (entrada != null)
                {
                    byte[] b = Encoding.ASCII.GetBytes(entrada);
                    x.StandardInput.BaseStream.Write(b, 0, b.Length);
                    x.StandardInput.Close();
                }
                if (!x.WaitForExit(20000)) { try { x.Kill(); } catch (InvalidOperationException) { } }
                else if (leer) x.WaitForExit();
                lock (t) return t.ToString();
            }
        }
    }
}
