using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Botonera
{
    static class Programa
    {
        public static readonly string Carpeta = AppDomain.CurrentDomain.BaseDirectory;
        public static bool Demo;

        [STAThread]
        static int Main(string[] args)
        {
            Demo = Array.IndexOf(args, "--demo") >= 0;
            bool nueva;
            using (new Mutex(true, Demo ? "Local\\Botonera.Demo" : "Local\\Botonera", out nueva))
            {
                if (!nueva) return 0;
                Application.EnableVisualStyles();
                Configuracion config = new Configuracion(Path.Combine(Carpeta, "config.json"));
                Estado estado = new Estado(config);
                if (Demo)
                {
                    // Vista previa: solo esta PC, sin clave, y los botones no ejecutan nada.
                    new Servidor(config, estado, null).Iniciar(8771);
                    Thread.Sleep(Timeout.Infinite);
                    return 0;
                }
                Secretos secretos = Secretos.Cargar(Path.Combine(Carpeta, "datos"));
                Servidor servidor = new Servidor(config, estado, secretos);
                try { servidor.Iniciar(config.Puerto); }
                catch (Exception e)
                {
                    MessageBox.Show("No se pudo usar el puerto " + config.Puerto + ".\n" + e.Message, "Botonera");
                    return 1;
                }
                Usb usb = new Usb(config, secretos);
                usb.Iniciar();
                using (Bandeja bandeja = new Bandeja(config, servidor, usb)) Application.Run();
                return 0;
            }
        }

        public static void Anotar(string texto)
        {
            try
            {
                string ruta = Path.Combine(Carpeta, "datos", "registro.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(ruta));
                FileInfo f = new FileInfo(ruta);
                if (f.Exists && f.Length > 200000) f.Delete();
                File.AppendAllText(ruta, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + texto + "\r\n");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    class Bandeja : IDisposable
    {
        const string ClaveInicio = @"Software\Microsoft\Windows\CurrentVersion\Run";
        readonly NotifyIcon icono = new NotifyIcon();
        readonly Configuracion config;

        public Bandeja(Configuracion config, Servidor servidor, Usb usb)
        {
            this.config = config;
            ToolStripMenuItem estado = new ToolStripMenuItem("") { Enabled = false };
            ToolStripMenuItem inicio = new ToolStripMenuItem("Iniciar con Windows");
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add(estado);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Agregar programa…", null, delegate { AgregarPrograma(); });
            menu.Items.Add("Editar botones", null, delegate { Process.Start("notepad.exe", "\"" + config.Ruta + "\""); });
            menu.Items.Add("Emparejar por USB", null, delegate
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string r = usb.Emparejar();
                    icono.ShowBalloonTip(4000, "Botonera", r, ToolTipIcon.None);
                });
            });
            menu.Items.Add(inicio);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Salir", null, delegate { icono.Visible = false; Application.Exit(); });
            menu.Opening += delegate
            {
                estado.Text = servidor.DescribirConexion();
                inicio.Checked = LeerInicio() == Comando;
            };
            inicio.Click += delegate
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ClaveInicio))
                {
                    if (inicio.Checked) k.DeleteValue("Botonera", false);
                    else k.SetValue("Botonera", Comando);
                }
            };
            icono.Icon = Dibujar();
            icono.Text = "Botonera";
            icono.ContextMenuStrip = menu;
            icono.Visible = true;
        }

        static string Comando { get { return "\"" + Application.ExecutablePath + "\""; } }

        static string LeerInicio()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ClaveInicio))
                return k == null ? null : k.GetValue("Botonera") as string;
        }

        void AgregarPrograma()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Elegí el programa para la botonera";
                d.Filter = "Programas y accesos directos|*.exe;*.lnk;*.url|Todos los archivos|*.*";
                d.DereferenceLinks = false;
                d.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
                if (d.ShowDialog() != DialogResult.OK) return;
                try { config.Agregar(Path.GetFileNameWithoutExtension(d.FileName), d.FileName); }
                catch (Exception e) { MessageBox.Show("No se pudo guardar el botón.\n" + e.Message, "Botonera"); }
            }
        }

        static Icon Dibujar()
        {
            using (Bitmap b = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < 4; i++)
                    using (Brush p = new SolidBrush(i == 0 ? Color.FromArgb(255, 176, 120) : Color.FromArgb(235, 240, 248)))
                        g.FillEllipse(p, 3 + (i % 2) * 14, 3 + (i / 2) * 14, 12, 12);
                return Icon.FromHandle(b.GetHicon());
            }
        }

        public void Dispose() { icono.Dispose(); }
    }
}
