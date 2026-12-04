using System.Windows.Interop;
namespace EnCurso;

public readonly record struct Hotkey(uint Modifiers, uint KeyCode)
{
    public static bool TryParse(string text, out Hotkey value)
    {
        value = default;
        try
        {
            var parts = text.Replace(" ", "").Split('+', StringSplitOptions.RemoveEmptyEntries);
            uint mods = 0;
            for (int i = 0; i < parts.Length - 1; i++)
                mods |= parts[i].ToLowerInvariant() switch { "ctrl" or "control" => 2u, "alt" => 1u, "shift" => 4u, _ => throw new FormatException() };
            if ((mods & 3) == 0 || parts.Length < 2) return false;
            var last = parts[^1]; if (last.Equals("Espacio", StringComparison.OrdinalIgnoreCase)) last = "Space";
            var key = (Key)new KeyConverter().ConvertFromInvariantString(last)!;
            if (key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return false;
            value = new Hotkey(mods | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(key)); return true;
        }
        catch { return false; }
    }
}

public sealed class HotkeyManager : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    private readonly HwndSource source;
    private readonly Action toggle, add, show;
    private readonly uint showMessage;
    private Hotkey? currentToggle, currentAdd;
    public HotkeyManager(Window window, uint message, Action toggle, Action add, Action show)
    {
        this.toggle = toggle; this.add = add; this.show = show; showMessage = message;
        source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)!; source.AddHook(Hook);
    }
    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if ((uint)msg == showMessage) { show(); handled = true; }
        if (msg == 0x0312) { if (wParam.ToInt32() == 101) toggle(); else if (wParam.ToInt32() == 102) add(); handled = true; }
        return IntPtr.Zero;
    }
    public bool TryApply(string toggleText, string addText, out string error)
    {
        if (!Hotkey.TryParse(toggleText, out var t) || !Hotkey.TryParse(addText, out var a)) { error = "Usá Ctrl o Alt y una tecla. Ejemplo: Ctrl+Alt+Space."; return false; }
        if (t == a) { error = "Los dos atajos deben ser diferentes."; return false; }
        if (currentToggle == t && currentAdd == a) { error = ""; return true; }
        UnregisterHotKey(source.Handle, 101); UnregisterHotKey(source.Handle, 102);
        bool one = RegisterHotKey(source.Handle, 101, t.Modifiers, t.KeyCode);
        bool two = one && RegisterHotKey(source.Handle, 102, a.Modifiers, a.KeyCode);
        if (!two)
        {
            UnregisterHotKey(source.Handle, 101); UnregisterHotKey(source.Handle, 102);
            bool recovered = true;
            if (currentToggle is Hotkey oldT) recovered &= RegisterHotKey(source.Handle, 101, oldT.Modifiers, oldT.KeyCode);
            if (currentAdd is Hotkey oldA) recovered &= RegisterHotKey(source.Handle, 102, oldA.Modifiers, oldA.KeyCode);
            error = "Un atajo ya está en uso por otra aplicación. Elegí otra combinación.";
            if (!recovered) error += " No se pudieron recuperar los anteriores; podés abrir Octopus desde la bandeja.";
            return false;
        }
        currentToggle = t; currentAdd = a; error = ""; return true;
    }
    public void Dispose() { UnregisterHotKey(source.Handle, 101); UnregisterHotKey(source.Handle, 102); source.RemoveHook(Hook); }
}
