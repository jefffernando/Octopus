using System.ComponentModel;
using System.Text;
namespace EnCurso;
public partial class MainWindow : Window
{
    private readonly AppState state;
    private readonly StateStore store;
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer saveDelay = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly List<TaskRow> rows = new();
    private Forms.NotifyIcon? tray;
    private HotkeyManager? hotkeys;
    private bool ready, history, exiting, changingLayout, saveFailed;
    private string? persistentNotice;
    private DateTimeOffset lastSave = DateTimeOffset.UtcNow;
    public MainWindow(AppState state, StateStore store, uint showMessage)
    {
        this.state = state; this.store = store;
        InitializeComponent();
        SetupCompactMenu();
        Topmost = state.Settings.Topmost;
        OpacitySlider.Value = state.Settings.Opacity * 100; AlwaysVisible.IsChecked = Topmost;
        Width = state.Settings.Width; Height = state.Settings.Height;
        var area = SystemParameters.WorkArea;
        Left = state.Settings.Left == -99999 ? Math.Max(area.Left, area.Right - Width - 32) : state.Settings.Left;
        Top = state.Settings.Top == -99999 ? area.Top + Math.Max(24,(area.Height-Height)/3) : state.Settings.Top;
        if (Left + Width < SystemParameters.VirtualScreenLeft + 100 || Left > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 || Top < SystemParameters.VirtualScreenTop || Top > SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80)
        { Left = area.Left + 24; Top = area.Top + 24; }
        SourceInitialized += (_,_) => {
            hotkeys = new HotkeyManager(this, showMessage, ToggleVisibility, () => ShowAndFocus(true), () => ShowAndFocus());
            if (!hotkeys.TryApply(state.Settings.ToggleShortcut, state.Settings.AddShortcut, out var error)) SetNotice(error);
            SetupTray();
        };
        Loaded += (_,_) => { ready = true; ApplyCompact(); RefreshSettings(); RebuildRows(); if(state.Settings.Compact) CompactAddButton.Focus(); else NewTask.Focus(); };
        MouseEnter += (_,_) => ApplyOpacity(); MouseLeave += (_,_) => ApplyOpacity();
        LocationChanged += (_,_) => QueueSaveGeometry(); SizeChanged += (_,_) => QueueSaveGeometry();
        StateChanged += (_,_) => { if (WindowState == WindowState.Minimized) { Hide(); WindowState = WindowState.Normal; } };
        PreviewKeyDown += (_,e) => {
            if (e.Key == Key.Escape) { if(state.Settings.Compact && compactCaptureOpen) SetCompactCapture(false); else Hide(); e.Handled = true; }
            else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { ShowAndFocus(true); e.Handled = true; }
        };
        Closing += OnClosing;
        TaskScroll.LayoutUpdated += (_,_) => { double reserve = TaskScroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? SystemParameters.VerticalScrollBarWidth : 0; if (AxisGrid.Margin.Right != reserve) AxisGrid.Margin = new Thickness(0,0,reserve,0); };
        saveDelay.Tick += (_,_) => { saveDelay.Stop(); Save(); };
        clock.Tick += (_,_) => Tick(); clock.Start();
    }
    private void SetupTray()
    {
        tray = new Forms.NotifyIcon { Text = "Octopus · tareas y tiempo", Visible = true, Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application };
        var menu = new Forms.ContextMenuStrip();
        void Add(string label, Action action) => menu.Items.Add(label, null, (_,_) => Dispatcher.BeginInvoke(action));
        Add("Mostrar / ocultar", ToggleVisibility); Add("Agregar tarea", () => ShowAndFocus(true));
        Add("Vista compacta / completa", () => { ShowAndFocus(); SetCompactMode(!state.Settings.Compact); });
        Add("Configuración", () => { ShowAndFocus(); OpenSettings(this,new RoutedEventArgs()); });
        menu.Items.Add(new Forms.ToolStripSeparator()); Add("Salir de Octopus", ExitApp);
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_,_) => Dispatcher.BeginInvoke(() => ShowAndFocus());
        tray.BalloonTipClicked += (_,_) => Dispatcher.BeginInvoke(() => { history = false; RebuildRows(); ShowAndFocus(); });
    }
    public void SetNotice(string text) { persistentNotice = text; Notice.Text = text; NoticeBox.Visibility = Visibility.Visible; UpdateCompactSize(); }
    private void ClearNotice() { persistentNotice = null; if (!saveFailed) NoticeBox.Visibility = Visibility.Collapsed; UpdateCompactSize(); }
    private bool Save()
    {
        try { store.Save(state); lastSave = DateTimeOffset.UtcNow; saveFailed = false; if (persistentNotice == null) NoticeBox.Visibility = Visibility.Collapsed; UpdateCompactSize(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        { saveFailed = true; Notice.Text = "No se pudieron guardar los cambios: " + e.Message; NoticeBox.Visibility = Visibility.Visible; UpdateCompactSize(); return false; }
    }
    private void QueueSaveGeometry()
    {
        if (!ready || changingLayout || WindowState != WindowState.Normal) return;
        state.Settings.Left = Left; state.Settings.Top = Top;
        if (!state.Settings.Compact) { state.Settings.Width = Width; state.Settings.Height = Height; }
        saveDelay.Stop(); saveDelay.Start();
    }
    private void Tick()
    {
        var now = DateTimeOffset.UtcNow;
        if (IsVisible) UpdateRows(now);
        if (ready && now >= nextMergeCheck && !pollingMerges) CheckMerges();
        if (state.Settings.Notifications)
        {
            var due = state.Tasks.Where(t => t.IsDue(now)).ToList();
            if (due.Count > 0)
            {
                foreach (var t in due) t.AlertDelivered = true;
                Save();
                string title = due.Count == 1 ? due[0].Title : $"{due.Count} tareas alcanzaron su umbral";
                string message = due.Count == 1 ? $"Tiempo en curso: {TaskEntry.Duration(due[0].ElapsedSeconds(now))}. Hacé clic para revisar o posponer el aviso." : string.Join("\n", due.Take(5).Select(t => t.Title)) + "\nHacé clic para revisar las tareas.";
                Notify(title, message);
            }
        }
        if ((now - lastSave).TotalSeconds >= 30) Save();
    }
    private void Notify(string title, string text) => tray?.ShowBalloonTip(10000, title.Length > 60 ? title[..57] + "…" : title, text.Length > 240 ? text[..237] + "…" : text, Forms.ToolTipIcon.Info);
    private void UpdateRows(DateTimeOffset now)
    {
        var entries = rows.Select(r => r.Entry).ToList();
        var first = entries.Count > 0 ? entries.Min(t => t.CreatedUtc) : now.AddMinutes(-15);
        var span = Math.Max(60,(now-first).TotalSeconds);
        var start = now.AddSeconds(-span);
        Axis.Start = start; Axis.Now = now; Axis.InvalidateVisual();
        foreach (var row in rows) row.Update(now,start);
        foreach (var row in compactRows) row.Update(now);
        int open = state.Tasks.Count(t => t.CompletedUtc == null), running = state.Tasks.Count(t => t.Running);
        Subtitle.Text = history ? $"Historial · {state.Tasks.Count(t => t.CompletedUtc != null)} completadas" : $"{open} {(open == 1 ? "tarea abierta" : "tareas abiertas")} · {running} en curso";
    }
    private void RebuildRows()
    {
        TaskRows.Children.Clear(); rows.Clear();
        var entries = history ? state.Tasks.Where(t => t.CompletedUtc != null).OrderByDescending(t => t.CompletedUtc) : state.Tasks.Where(t => t.CompletedUtc == null).OrderBy(t => t.CreatedUtc);
        foreach (var entry in entries)
        {
            var row = new TaskRow(entry,false,history,rows.Count,ToggleTask,CompleteTask,EditTask,SnoozeTask,ReopenTask);
            rows.Add(row); TaskRows.Children.Add(row);
        }
        EmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = history ? "Todavía no hay tareas completadas." : "Dale un lugar a cada interrupción.";
        EmptyDescription.Text = history ? "Las tareas que completes van a aparecer acá." : "Escribí una tarea arriba y presioná Enter.";
        EmptyTitle.FontSize = 19;
        HistoryButton.Content = history ? "← En curso" : "Historial";
        ExportButton.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
        ListHeading.Text = history ? "COMPLETADAS" : "TAREA";
        BuildCompactRows();
        UpdateRows(DateTimeOffset.UtcNow);
    }
    private void AddTaskClick(object sender, RoutedEventArgs e) => AddTask();
    private void NewTaskKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { AddTask(); e.Handled = true; } }
    private void AddTask()
    {
        string name = NewTask.Text.Trim(); if (name.Length == 0) { FocusNewTask(); return; }
        state.Tasks.Add(TaskEntry.Create(name, DateTimeOffset.UtcNow, state.Settings.DefaultAlertMinutes));
        NewTask.Clear(); history = false;
        if(state.Settings.Compact) SetCompactCapture(false);
        Save(); RebuildRows();
        if(state.Settings.Compact) { CompactTaskScroll.ScrollToBottom(); CompactAddButton.Focus(); }
        else { TaskScroll.ScrollToBottom(); NewTask.Focus(); }
    }
    private void ToggleTask(TaskEntry t)
    {
        if (t.Running) t.Pause(DateTimeOffset.UtcNow); else t.Resume(DateTimeOffset.UtcNow);
        bool saved = Save();
        UpdateRows(DateTimeOffset.UtcNow);
        if (saved) RunTimerRules(t);
    }
    private void CompleteTask(TaskEntry t) { t.Complete(DateTimeOffset.UtcNow); Save(); RebuildRows(); }
    private void ReopenTask(TaskEntry t) { t.Reopen(DateTimeOffset.UtcNow); history = false; bool saved = Save(); RebuildRows(); if (saved) RunTimerRules(t); }
    private void SnoozeTask(TaskEntry t, int minutes) { t.Snooze(DateTimeOffset.UtcNow, minutes); Save(); UpdateRows(DateTimeOffset.UtcNow); }
    private void EditTask(TaskEntry t)
    {
        var dialog = new TaskDialog(t) { Owner = this };
        if (dialog.ShowDialog() == true) { t.Title = dialog.TaskTitle; if (t.AlertMinutes != dialog.AlertMinutes) t.SetThreshold(dialog.AlertMinutes); Save(); RebuildRows(); }
    }
    private void ToggleHistory(object sender, RoutedEventArgs e) { history = !history; RebuildRows(); }
    public void ShowAndFocus(bool add = false)
    {
        Show(); WindowState = WindowState.Normal; Activate();
        if (add) { history = false; RebuildRows(); FocusNewTask(); }
        UpdateRows(DateTimeOffset.UtcNow);
    }
    private void ToggleVisibility() { if (IsVisible) Hide(); else ShowAndFocus(); }
    private void HideWindow(object sender, RoutedEventArgs e) => Hide();
    internal bool IsHeaderDragTarget(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is System.Windows.Controls.Primitives.ButtonBase) return false;
            if (source == TitleBar || source == CompactTitleBar) return true;
            source = source is FrameworkContentElement content ? content.Parent : VisualTreeHelper.GetParent(source);
        }
        return false;
    }
    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || !IsHeaderDragTarget(e.OriginalSource as DependencyObject)) return;
        e.Handled = true;
        // Delegate movement to the native Windows window-drag operation.
        try { DragMove(); } catch (InvalidOperationException) { /* The button was released before the move started. */ }
    }
    private void ToggleCompact(object sender, RoutedEventArgs e) => SetCompactMode(!state.Settings.Compact);
    private void ApplyOpacity() { Opacity = state.Settings.HoverOpaque && IsMouseOver ? 1 : state.Settings.Opacity; }
    private void OpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityLabel == null) return;
        OpacityLabel.Text = $"{OpacitySlider.Value:0}%";
        if (!ready) return;
        state.Settings.Opacity = OpacitySlider.Value / 100; ApplyOpacity(); saveDelay.Stop(); saveDelay.Start();
    }
    private void TopmostChanged(object sender, RoutedEventArgs e) { if (!ready) return; Topmost = AlwaysVisible.IsChecked == true; state.Settings.Topmost = Topmost; Save(); }
    private void RefreshSettings()
    {
        ThresholdButton.Content = $"Aviso: {state.Settings.DefaultAlertMinutes} min";
        ShortcutText.Text = state.Settings.Compact ? state.Settings.ToggleShortcut + " · mostrar / ocultar" : state.Settings.ToggleShortcut + " · mostrar / ocultar     " + state.Settings.AddShortcut + " · agregar";
        ApplyOpacity();
    }
    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsDialog(state.Settings, store.FilePath, (string toggle, string add) => hotkeys != null && !hotkeys.TryApply(toggle,add,out var error) ? error : null, () => Notify("Notificación de prueba", "Los avisos de Octopus llegan al escritorio de Windows.")) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            state.Settings.DefaultAlertMinutes = dialog.AlertMinutes; state.Settings.ToggleShortcut = dialog.ToggleShortcut; state.Settings.AddShortcut = dialog.AddShortcut;
            state.Settings.HoverOpaque = dialog.HoverOpaque; state.Settings.Notifications = dialog.Notifications;
            state.Settings.Sprint = dialog.Sprint;
            state.Settings.Workflows = dialog.Workflows;
            ResetWorkflowSession();
            ClearNotice(); Save(); RefreshSettings();
        }
    }
    private void OnClosing(object? sender, CancelEventArgs e) { if (!exiting) { e.Cancel = true; Hide(); Save(); } }
    private System.Threading.CancellationTokenSource? sprintImport;

    private async void ImportSprint(object sender, RoutedEventArgs e)
    {
        if (sprintImport != null) return;
        if (string.IsNullOrWhiteSpace(state.Settings.Sprint.Iteration)) OpenSettings(this, e);
        var source = state.Settings.Sprint;
        if (string.IsNullOrWhiteSpace(source.Iteration)) return;
        using var cancel = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(2));
        sprintImport = cancel;
        SprintButton.IsEnabled = false;
        SetNotice("Consultando tus tareas en Azure DevOps…");
        try
        {
            var items = await SprintImport.FetchAsync(source, cancel.Token);
            if (exiting || source != state.Settings.Sprint) return;
            var added = SprintImport.NewTasks(state, source, items, DateTimeOffset.UtcNow);
            if (added.Count > 0)
            {
                state.Tasks.AddRange(added);
                if (!Save()) { state.Tasks.RemoveRange(state.Tasks.Count - added.Count, added.Count); return; }
                history = false;
                RebuildRows();
            }
            SetNotice(items.Count == 0 ? "Este sprint no tiene tareas asignadas a tu usuario." : $"Sprint: {added.Count} tareas nuevas en pausa · {items.Count - added.Count} ya cargadas.");
        }
        catch (OperationCanceledException) { if (!exiting) SetNotice("La consulta superó el tiempo de espera. Volvé a intentar."); }
        catch (Exception ex) { if (!exiting) SetNotice(ex is IOException or ArgumentException ? ex.Message : "No se pudo leer la respuesta de Azure CLI. Revisá la configuración y volvé a intentar."); }
        finally { sprintImport = null; SprintButton.IsEnabled = true; }
    }

    private void ExitApp()
    {
        if (!Save() && MessageBox.Show(this,"No se pudieron guardar los cambios. ¿Salir de todos modos?","Octopus",MessageBoxButton.YesNo,MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        exiting = true; workflowSession.Cancel(); sprintImport?.Cancel(); clock.Stop(); saveDelay.Stop(); hotkeys?.Dispose(); tray?.Dispose(); Close(); System.Windows.Application.Current.Shutdown();
    }
    internal static string Csv(IEnumerable<TaskEntry> tasks, DateTimeOffset now)
    {
        string Cell(string s) { if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s; return "\"" + s.Replace("\"","\"\"") + "\""; }
        var lines = new List<string> { "Tarea,Inicio,Fin,SegundosEnCurso,Estado,UmbralMinutos" };
        foreach (var t in tasks) lines.Add(string.Join(",", Cell(t.Title), Cell(t.CreatedUtc.ToLocalTime().ToString("O")), Cell(t.CompletedUtc?.ToLocalTime().ToString("O") ?? ""), ((long)t.ElapsedSeconds(now)).ToString(System.Globalization.CultureInfo.InvariantCulture), Cell(t.CompletedUtc != null ? "Completada" : t.Running ? "En curso" : "En pausa"), t.AlertMinutes.ToString()));
        return string.Join("\r\n", lines);
    }
    private void ExportCsv(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "Octopus-" + DateTime.Now.ToString("yyyyMMdd") + ".csv" };
        if (dialog.ShowDialog(this) == true)
            try { File.WriteAllText(dialog.FileName,Csv(state.Tasks,DateTimeOffset.UtcNow),new UTF8Encoding(true)); }
            catch (Exception ex) { MessageBox.Show(this,ex.Message,"No se pudo exportar",MessageBoxButton.OK,MessageBoxImage.Error); }
    }
    private void Capture(string path)
    {
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(ActualWidth),(int)Math.Ceiling(ActualHeight),96,96,PixelFormats.Pbgra32);
        bitmap.Render(this); var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap)); using var stream=File.Create(path); encoder.Save(stream);
    }
    public async void RunUiTest(string report)
    {
        var results = new List<string>();
        try
        {
            await System.Threading.Tasks.Task.Delay(300);
            UpdateLayout(); Capture(Path.Combine(Path.GetDirectoryName(report)!, "expanded.png"));
            await UiRegressionTests.Run(this, store.FilePath, Path.GetDirectoryName(report)!, results);
            NewTask.Text = "Prueba de interfaz"; AddTask(); var t = state.Tasks.Last();
            if (!t.Running || rows.Count == 0) throw new Exception("Alta de tarea falló"); results.Add("PASS: agregar tarea");
            ToggleTask(t); if (t.Running) throw new Exception("Pausa falló"); ToggleTask(t); if(!t.Running) throw new Exception("Reanudar falló"); results.Add("PASS: pausar y reanudar");
            SnoozeTask(t,10); if(t.NextAlertSeconds<600) throw new Exception("Posponer falló"); results.Add("PASS: posponer aviso");
            CompleteTask(t); if(rows.Any(r=>r.Entry.Id==t.Id)) throw new Exception("Completar falló");
            ToggleHistory(this,new RoutedEventArgs()); if(!rows.Any(r=>r.Entry.Id==t.Id)) throw new Exception("Historial falló"); ReopenTask(t); results.Add("PASS: completar, historial y reabrir");
            await RunCompactTests(Path.GetDirectoryName(report)!,results);
            OpacitySlider.Value=65; if(state.Settings.Opacity!=.65) throw new Exception("Opacidad falló"); OpacitySlider.Value=100; results.Add("PASS: opacidad");
            if(hotkeys==null || !hotkeys.TryApply(state.Settings.ToggleShortcut,state.Settings.AddShortcut,out _)) throw new Exception("Atajos no registrados"); results.Add("PASS: registro de atajos globales");
            Hide(); if(IsVisible) throw new Exception("Ocultar falló"); ShowAndFocus(); results.Add("PASS: ocultar y mostrar");
            t.SetThreshold(1); t.Segments[0].StartUtc=DateTimeOffset.UtcNow.AddMinutes(-2); Tick(); if(!t.AlertDelivered) throw new Exception("Aviso no emitido"); results.Add("PASS: umbral y envío de notificación a Windows");
            Save(); var loaded=store.Load(); if(!loaded.Tasks.Any(x=>x.Id==t.Id)) throw new Exception("Persistencia falló"); results.Add("PASS: persistencia de acciones");
            File.WriteAllLines(report,results); ExitApp();
        }
        catch(Exception e) { results.Add("FAIL: "+e); File.WriteAllLines(report,results); exiting=true; tray?.Dispose(); hotkeys?.Dispose(); System.Windows.Application.Current.Shutdown(1); }
    }
}
