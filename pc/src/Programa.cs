using System;
using System.Drawing;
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
            if (Array.IndexOf(args, "--permiso") >= 0) return Permisos.Hook();
            Demo = Array.IndexOf(args, "--demo") >= 0;
            bool nueva;
            using (new Mutex(true, Demo ? "Local\\Botonera.Demo" : "Local\\Botonera", out nueva))
            {
                // Abrirla otra vez no lanza otra copia: le pide a la que ya está que muestre el editor.
                EventWaitHandle pedido = Demo ? null : new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\Botonera.Editar");
                if (!nueva) { if (pedido != null) pedido.Set(); return 0; }
                Application.EnableVisualStyles();
                Configuracion config = new Configuracion(Path.Combine(Carpeta, "config.json"));
                Estado estado = new Estado(config);
                if (Demo)
                {
                    // Vista previa: solo esta PC, sin clave, y los botones no ejecutan nada.
                    new Servidor(config, estado, null, null, null).Iniciar(8771);
                    Thread.Sleep(Timeout.Infinite);
                    return 0;
                }
                Secretos secretos = Secretos.Cargar(Path.Combine(Carpeta, "datos"));
                Escala.Iniciar();
                Pantalla pantalla = new Pantalla(Path.Combine(Carpeta, "datos", "pantalla.txt"));
                pantalla.Cambio = estado.Avisar;
                estado.Pantalla = pantalla;
                Servidor servidor = new Servidor(config, estado, secretos, null, pantalla);
                Permisos permisos = new Permisos(delegate { return servidor.HayTablet; }, estado.Avisar);
                servidor.Permisos = estado.Permisos = permisos;
                permisos.Iniciar();
                Notificaciones notificaciones = new Notificaciones(Path.Combine(Carpeta, "datos", "notificaciones.txt"), delegate { return servidor.HayTablet; }, estado.Avisar);
                servidor.Notificaciones = estado.Notificaciones = notificaciones;
                try { servidor.Iniciar(config.Puerto); }
                catch (Exception e)
                {
                    MessageBox.Show("No se pudo usar el puerto " + config.Puerto + ".\n" + e.Message, "Botonera");
                    return 1;
                }
                Usb usb = new Usb(config, secretos);
                usb.Iniciar();
                Editor editor = new Editor(config, estado, pantalla);
                new Thread(delegate() { while (true) { pedido.WaitOne(); editor.Abrir(); } }) { IsBackground = true, Name = "editar" }.Start();
                if (Array.IndexOf(args, "--editar") >= 0) pedido.Set();
                using (Bandeja bandeja = new Bandeja(editor, servidor, usb, pantalla)) Application.Run();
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

        public Bandeja(Editor editor, Servidor servidor, Usb usb, Pantalla pantalla)
        {
            ToolStripMenuItem estado = new ToolStripMenuItem("") { Enabled = false };
            ToolStripMenuItem inicio = new ToolStripMenuItem("Iniciar con Windows");
            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem cortar = new ToolStripMenuItem("Cortar la vista de la tablet", null, delegate { pantalla.Cerrar("Se cortó desde la PC."); });
            menu.Items.Add(estado);
            menu.Items.Add(cortar);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Personalizar…", null, delegate { editor.Abrir(); });
            menu.Items.Add("Crear acceso en el escritorio", null, delegate { CrearAcceso(); });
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
                cortar.Visible = pantalla.Abierta;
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
            Icon normal = Icon.ExtractAssociatedIcon(Application.ExecutablePath), mirando = ConPunto(normal);
            icono.Icon = normal;
            // Mientras la tablet mira o controla, quien esté en la PC lo ve en el ícono.
            pantalla.Aviso = delegate(string texto, bool abierta)
            {
                icono.Icon = abierta ? mirando : normal;
                icono.Text = abierta ? texto : "Botonera";
                icono.ShowBalloonTip(4000, "Botonera", texto, ToolTipIcon.None);
            };
            icono.DoubleClick += delegate { editor.Abrir(); };
            icono.Text = "Botonera";
            icono.ContextMenuStrip = menu;
            icono.Visible = true;
        }

        static Icon ConPunto(Icon i)
        {
            using (Bitmap b = i.ToBitmap())
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.FillEllipse(Brushes.White, 12, 12, 20, 20);
                    g.FillEllipse(Brushes.Red, 14, 14, 16, 16);
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }

        static string Comando { get { return "\"" + Application.ExecutablePath + "\""; } }

        static string LeerInicio()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ClaveInicio))
                return k == null ? null : k.GetValue("Botonera") as string;
        }

        static void CrearAcceso()
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic a = shell.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Botonera.lnk"));
                a.TargetPath = Application.ExecutablePath;
                a.Arguments = "--editar";
                a.WorkingDirectory = Programa.Carpeta;
                a.IconLocation = Path.Combine(Programa.Carpeta, "icono.ico");
                a.Description = "Personalizar el panel de la tablet";
                a.Save();
            }
            catch (Exception e) { MessageBox.Show("No se pudo crear el acceso.\n" + e.Message, "Botonera"); }
        }

        public void Dispose() { icono.Dispose(); }
    }
}
