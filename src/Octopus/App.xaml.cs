using System.Threading;
using System.Security.Cryptography;
namespace EnCurso;
public partial class App : System.Windows.Application
{
    private Mutex? mutex;
    public static string? Option(string[] args, string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--self-test"))
        {
            int result = SelfTests.Run(Option(e.Args, "--report") ?? Path.Combine(AppContext.BaseDirectory, "test-results.txt"));
            Shutdown(result); return;
        }
        try
        {
            string? custom = Option(e.Args, "--data-dir");
            string directory = custom ?? Path.Combine(AppContext.BaseDirectory, "EnCurso-datos");
            bool fallback = false;
            try { Directory.CreateDirectory(directory); string probe = Path.Combine(directory, ".write-" + Guid.NewGuid().ToString("N")); File.WriteAllText(probe, ""); File.Delete(probe); }
            catch when (custom == null) { directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EnCurso"); fallback = true; }
            string identity = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(directory).ToUpperInvariant())))[..20];
            uint message = HotkeyManager.RegisterWindowMessage("EnCurso.Show." + identity);
            mutex = new Mutex(true, "Local\\EnCurso." + identity, out bool created);
            if (!created) { HotkeyManager.PostMessage(new IntPtr(0xffff), message, IntPtr.Zero, IntPtr.Zero); Shutdown(); return; }
            var store = new StateStore(directory);
            var state = store.Load();
            if (e.Args.Contains("--demo") && state.Tasks.Count == 0)
            {
                var now = DateTimeOffset.UtcNow;
                state.Tasks.Add(TaskEntry.Create("Revisar error de API", now.AddMinutes(-45), 45));
                state.Tasks[0].AlertDelivered = true;
                state.Tasks.Add(TaskEntry.Create("Preparar release", now.AddMinutes(-30), 60));
                state.Tasks.Add(TaskEntry.Create("Responder consulta", now.AddMinutes(-20), 30));
                state.Settings.Opacity = 1;
            }
            if (e.Args.Contains("--ui-test")) { state.Settings.ToggleShortcut = "Ctrl+Alt+Shift+F11"; state.Settings.AddShortcut = "Ctrl+Alt+Shift+F12"; }
            var window = new MainWindow(state, store, message);
            MainWindow = window; window.Show();
            if (fallback) window.SetNotice("Datos en " + directory + ": la carpeta del ejecutable no permite escritura.");
            if (store.LoadWarning != null) window.SetNotice(store.LoadWarning);
            if (e.Args.Contains("--ui-test")) window.Dispatcher.BeginInvoke(() => window.RunUiTest(Option(e.Args, "--report") ?? Path.Combine(directory, "ui-test.txt")));
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Octopus · No se pudo iniciar", MessageBoxButton.OK, MessageBoxImage.Error); Shutdown(1); }
    }
    protected override void OnExit(ExitEventArgs e) { mutex?.Dispose(); base.OnExit(e); }
}
