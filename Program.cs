using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DnsSwitch;

public static class Program
{
    const string Instance = @"Local\DnsSwitch.5B6937A0";
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--apply", var plan]) return Worker.Run(plan);
        using var mutex = new Mutex(true, Instance, out bool first);
        if (!first)
        {
            if (args is ["--prepare-uninstall"]) return 170;
            if (!args.Contains("--background"))
                try { using var signal = EventWaitHandle.OpenExisting(Instance + ".Show"); signal.Set(); }
                catch (WaitHandleCannotBeOpenedException) { }
            return 0;
        }
        try
        {
            if (args is ["--prepare-uninstall"])
            {
                var state = Control.Load();
                if (state.Pending || state.Owned.Length != 0)
                    Control.Apply(state, state.Profile, false).GetAwaiter().GetResult();
                Startup.RemoveIfCurrentExecutable();
            }
            else Run();
            return 0;
        }
        catch (Exception ex)
        {
            if (args is not ["--prepare-uninstall"])
                System.Windows.MessageBox.Show(ex.Message, "DNS Switch", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        finally { mutex.ReleaseMutex(); }
    }
    static void Run()
    {
        var state = Control.Load();
        if (!File.Exists(Path.Combine(Control.Folder, "settings.json")))
        {
            Startup.Set(true);
            Control.Save(state);
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var uri = new Uri("pack://application:,,,/switch.ico");
        using var stream = Application.GetResourceStream(uri).Stream;
        using var icon = new Icon(stream, Forms.SystemInformation.SmallIconSize);
        using var tray = new Forms.NotifyIcon { Icon = icon, Text = "DNS Switch" };
        using var menu = new Forms.ContextMenuStrip();
        Panel? panel = null;
        void Open(bool settings = false)
        {
            panel ??= new Panel(Control.Load(), s => tray.Text = s);
            panel.Anchor(); panel.Open(settings);
        }
        menu.Items.Add("DNS 控制", null, (_, _) => Open());
        menu.Items.Add("DNS 設定", null, (_, _) => Open(true));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("結束 DNS Switch", null, (_, _) => { if (panel?.Busy != true) app.Shutdown(); });
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Open(); };
        tray.Text = state.Pending ? "DNS Switch · 待還原" : state.Owned.Length == 0 ? "DNS Switch · 關閉" : "DNS Switch · 開啟";
        tray.Visible = true;
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, Instance + ".Show");
        var wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => app.Dispatcher.BeginInvoke(new Action(() => Open())), null, -1, false);
        try { app.Run(); }
        finally { wait.Unregister(null); tray.Visible = false; }
    }
}
