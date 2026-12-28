using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Botonera
{
    /// Copia a la tablet los avisos que están en el centro de notificaciones de Windows.
    /// En la lista va solo la app y la hora; el contenido sale cuando alguien toca ese aviso, y nunca se guarda ni se anota.
    class Notificaciones
    {
        class Aviso { public uint Id; public string App, Titulo, Texto; public DateTimeOffset Llego; }

        readonly string ruta;
        readonly Func<bool> hayTablet;
        readonly Action avisar;
        readonly object candado = new object();
        readonly AutoResetEvent ya = new AutoResetEvent(false);
        List<Aviso> lista = new List<Aviso>();
        int cambios;
        volatile bool activas;

        public Notificaciones(string ruta, Func<bool> hayTablet, Action avisar)
        {
            this.ruta = ruta; this.hayTablet = hayTablet; this.avisar = avisar;
            try { activas = File.Exists(ruta) && File.ReadAllText(ruta).Trim() == "si"; } catch (IOException) { }
            new Thread(Mirar) { IsBackground = true, Name = "notificaciones" }.Start();
        }

        public bool Activas { get { return activas; } }
        public int Cambios { get { lock (candado) return cambios; } }

        /// Devuelve null si salió bien, o por qué no.
        public string Configurar(bool si)
        {
            if (si)
            {
                string falta = "Windows no permite leer las notificaciones. Se habilita en Configuración, Privacidad y seguridad, Notificaciones.";
                try
                {
                    UserNotificationListener l = UserNotificationListener.Current;
                    if (l.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed && Esperar(l.RequestAccessAsync()) != UserNotificationListenerAccessStatus.Allowed) return falta;
                }
                catch (Exception e) { Programa.Anotar("Notificaciones: " + e.Message); return falta; }
            }
            try { File.WriteAllText(ruta, si ? "si" : "no"); }
            catch (IOException) { return "No se pudo guardar el cambio."; }
            activas = si;
            if (!si) Cambiar(new List<Aviso>());
            ya.Set();
            return null;
        }

        void Cambiar(List<Aviso> nueva)
        {
            lock (candado) { lista = nueva; cambios++; }
            avisar();
        }

        void Mirar()
        {
            string error = "";
            while (true)
            {
                ya.WaitOne(2000);
                if (!activas || !hayTablet()) continue;
                try
                {
                    List<Aviso> antes, nueva = new List<Aviso>();
                    lock (candado) antes = lista;
                    bool cambio = false;
                    foreach (UserNotification n in Esperar(UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast)))
                    {
                        // Lo que ya se conoce no se vuelve a leer.
                        Aviso a = antes.Find(delegate(Aviso x) { return x.Id == n.Id && x.Llego == n.CreationTime; });
                        if (a == null) { a = Leer(n); cambio = true; }
                        nueva.Add(a);
                    }
                    if (cambio || nueva.Count != antes.Count)
                    {
                        if (!activas) continue;
                        nueva.Sort(delegate(Aviso x, Aviso y) { return y.Llego.CompareTo(x.Llego); });
                        Cambiar(nueva);
                    }
                    error = "";
                }
                catch (Exception e)
                {
                    if (e.Message != error) Programa.Anotar("Notificaciones: " + e.Message);
                    error = e.Message;
                    Thread.Sleep(10000);
                }
            }
        }

        static Aviso Leer(UserNotification n)
        {
            Aviso a = new Aviso { Id = n.Id, Llego = n.CreationTime, App = "Otra aplicación", Titulo = "", Texto = "" };
            try { a.App = Corto(n.AppInfo.DisplayInfo.DisplayName, 60); } catch (Exception) { }
            try
            {
                NotificationBinding b = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                if (b != null)
                {
                    StringBuilder t = new StringBuilder();
                    foreach (AdaptiveNotificationText x in b.GetTextElements())
                    {
                        if (a.Titulo == "") { a.Titulo = Corto(x.Text, 200); continue; }
                        if (t.Length > 0) t.Append('\n');
                        t.Append(x.Text);
                    }
                    a.Texto = Corto(t.ToString(), 2000);
                }
            }
            catch (Exception) { }
            return a;
        }

        static string Corto(string s, int n) { return s == null ? "" : s.Length > n ? s.Substring(0, n) + "…" : s; }

        static T Esperar<T>(IAsyncOperation<T> op)
        {
            using (ManualResetEvent listo = new ManualResetEvent(false))
            {
                op.Completed = delegate { try { listo.Set(); } catch (ObjectDisposedException) { } };
                if (!listo.WaitOne(10000)) { op.Cancel(); throw new TimeoutException("Windows no contestó"); }
                return op.GetResults();
            }
        }

        public object Lista()
        {
            List<object> l = new List<object>();
            lock (candado)
                foreach (Aviso a in lista)
                {
                    if (l.Count == 40) break;
                    l.Add(new { id = a.Id, app = a.App, hace = (int)(DateTimeOffset.Now - a.Llego).TotalSeconds });
                }
            return l;
        }

        /// El contenido de un aviso, o null si ya no está.
        public object Ver(string id)
        {
            lock (candado)
            {
                Aviso a = lista.Find(delegate(Aviso x) { return x.Id.ToString() == id; });
                return a == null ? null : new { titulo = a.Titulo, texto = a.Texto };
            }
        }
    }
}
