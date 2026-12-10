namespace EnCurso;
public static class DialogUi
{
    public static TextBlock Text(string text, double size = 13, bool muted = false) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(muted ? Color.FromRgb(162,179,198) : Color.FromRgb(237,244,252)), Margin = new Thickness(0,0,0,8) };
    public static TextBox Input(string value) => new() { Text = value, Margin = new Thickness(0,0,0,14) };
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    public static void Setup(Window w, string title, double width)
    {
        // Window subclasses do not pick up an implicit Window style reliably.
        w.SetResourceReference(FrameworkElement.StyleProperty, "AppWindowStyle");
        w.Title = title; w.Width = width; w.SizeToContent = SizeToContent.Height;
        w.MaxHeight = SystemParameters.WorkArea.Height - 40;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        w.ResizeMode = ResizeMode.NoResize; w.ShowInTaskbar = false;
        w.SourceInitialized += (_, _) => {
            int enabled = 1;
            DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(w).Handle, 20, ref enabled, sizeof(int));
        };
    }
}
public sealed class TaskDialog : Window
{
    private readonly TextBox name, minutes;
    public string TaskTitle => name.Text.Trim();
    public int AlertMinutes => int.Parse(minutes.Text);
    public TaskDialog(TaskEntry task)
    {
        DialogUi.Setup(this,"Editar tarea",470);
        var panel = new StackPanel { Margin = new Thickness(24) }; Content = panel;
        panel.Children.Add(DialogUi.Text("Nombre de la tarea")); panel.Children.Add(name = DialogUi.Input(task.Title)); name.MaxLength = 160;
        panel.Children.Add(DialogUi.Text("Avisar después de (minutos en curso)")); panel.Children.Add(minutes = DialogUi.Input(task.AlertMinutes.ToString()));
        panel.Children.Add(DialogUi.Text("El umbral cuenta desde el inicio, descontando las pausas. Si ya se superó, se avisará al guardar.",12,true));
        var error = DialogUi.Text(""); error.Foreground = Brushes.Orange; panel.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancelar", IsCancel = true, Margin = new Thickness(0,0,8,0) }; buttons.Children.Add(cancel);
        var save = new Button { Content = "Guardar", IsDefault = true }; buttons.Children.Add(save); panel.Children.Add(buttons);
        save.Click += (_,_) => { if (string.IsNullOrWhiteSpace(name.Text) || !int.TryParse(minutes.Text,out int value) || value < 1 || value > 10080) { error.Text = "Ingresá un nombre y un umbral entre 1 y 10080 minutos."; return; } DialogResult = true; };
        Loaded += (_,_) => { name.Focus(); name.SelectAll(); };
    }
}
public sealed class SettingsDialog : Window
{
    private readonly TextBox minutes, toggle, add, organization, project, iteration;
    public SprintSource Sprint { get; private set; } = new();
    public Dictionary<string, WorkflowProfile> Workflows { get; }
    private readonly CheckBox hover, notifications;
    public int AlertMinutes => int.Parse(minutes.Text);
    public string ToggleShortcut => toggle.Text.Trim();
    public string AddShortcut => add.Text.Trim();
    public bool HoverOpaque => hover.IsChecked == true;
    public bool Notifications => notifications.IsChecked == true;
    public SettingsDialog(Settings settings, string filePath, Func<string,string,string?> applyHotkeys, Action testNotification)
    {
        DialogUi.Setup(this,"Configuración · Octopus",540);
        Workflows = new(settings.Workflows);
        var panel = new StackPanel { Margin = new Thickness(24) }; Content = new ScrollViewer { Content = panel };
        panel.Children.Add(DialogUi.Text("A tu ritmo",22));
        panel.Children.Add(DialogUi.Text("Umbral para nuevas tareas (minutos)")); panel.Children.Add(minutes = DialogUi.Input(settings.DefaultAlertMinutes.ToString()));
        panel.Children.Add(DialogUi.Text("Cada tarea conserva su propio umbral. Podés cambiarlo desde sus opciones.",12,true));
        panel.Children.Add(DialogUi.Text("Atajo global · mostrar / ocultar")); panel.Children.Add(toggle = DialogUi.Input(settings.ToggleShortcut));
        panel.Children.Add(DialogUi.Text("Atajo global · agregar tarea")); panel.Children.Add(add = DialogUi.Input(settings.AddShortcut));
        panel.Children.Add(DialogUi.Text("Ejemplos: Ctrl+Alt+Space, Ctrl+Shift+F8. Si otra aplicación usa el atajo, te avisaremos.",12,true));
        hover = new CheckBox { Content = "Volver opaca al pasar el mouse", IsChecked = settings.HoverOpaque }; panel.Children.Add(hover);
        notifications = new CheckBox { Content = "Notificaciones de escritorio", IsChecked = settings.Notifications }; panel.Children.Add(notifications);
        var test = new Button { Content = "Probar notificación", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,0,0,12) }; test.Click += (_,_) => testNotification(); panel.Children.Add(test);
        panel.Children.Add(DialogUi.Text("Windows puede silenciar avisos cuando No molestar está activado.",12,true));
        panel.Children.Add(DialogUi.Text("Azure DevOps · importar sprint", 17));
        panel.Children.Add(DialogUi.Text("Organización (nombre o URL)")); panel.Children.Add(organization = DialogUi.Input(settings.Sprint.Organization));
        panel.Children.Add(DialogUi.Text("Proyecto")); panel.Children.Add(project = DialogUi.Input(settings.Sprint.Project));
        panel.Children.Add(DialogUi.Text(@"Ruta del sprint (Proyecto\Equipo\Sprint 12)")); panel.Children.Add(iteration = DialogUi.Input(settings.Sprint.Iteration));
        var lookup = new Button { Content = "Buscar sprints", HorizontalAlignment = HorizontalAlignment.Left };
        var lookupStatus = DialogUi.Text("", 12, true);
        var choices = new ListBox { MaxHeight = 160, Visibility = Visibility.Collapsed };
        panel.Children.Add(lookup);
        panel.Children.Add(lookupStatus);
        panel.Children.Add(choices);
        var lookupLifetime = new System.Threading.CancellationTokenSource();
        Closed += (_, _) => { lookupLifetime.Cancel(); lookupLifetime.Dispose(); };
        organization.TextChanged += ClearChoices;
        project.TextChanged += ClearChoices;
        void ClearChoices(object sender, TextChangedEventArgs args)
        {
            choices.ItemsSource = null;
            choices.Visibility = Visibility.Collapsed;
            lookupStatus.Text = "";
        }
        choices.SelectionChanged += (_, _) => {
            if (choices.SelectedItem is string selected) iteration.Text = selected;
        };
        lookup.Click += async (_, _) => {
            var source = new SprintSource(organization.Text, project.Text);
            using var timeout = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(lookupLifetime.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(1));
            lookup.IsEnabled = false;
            choices.Visibility = Visibility.Collapsed;
            lookupStatus.Text = "Buscando sprints del proyecto…";
            try
            {
                var paths = await SprintImport.ListIterationsAsync(source, timeout.Token);
                if (!IsVisible || organization.Text != source.Organization || project.Text != source.Project) return;
                choices.ItemsSource = paths;
                choices.Visibility = paths.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                lookupStatus.Text = paths.Count == 0 ? "El proyecto no tiene iteraciones." : "Elegí el sprint y pulsá Guardar.";
            }
            catch (OperationCanceledException) { if (IsVisible) lookupStatus.Text = "Se agotó el tiempo de consulta."; }
            catch (Exception ex) { if (IsVisible) lookupStatus.Text = ex.Message; }
            finally { lookup.IsEnabled = true; }
        };
        panel.Children.Add(DialogUi.Text("Se usa la sesión de az login. Las tareas importadas quedan en pausa.", 12, true));
        panel.Children.Add(DialogUi.Text("Tus datos se guardan automáticamente. Para llevarlos a otra PC, copiá esta carpeta junto con el ejecutable:",12,true));
        var path = new TextBox { Text = Path.GetDirectoryName(filePath), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0,0,0,12) }; panel.Children.Add(path);
        var error = DialogUi.Text(""); error.Foreground = Brushes.Orange; panel.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(new Button { Content = "Cancelar", IsCancel = true, Margin = new Thickness(0,0,8,0) });
        var flows = new Button { Content = "Flujos de trabajo" };
        buttons.Children.Add(flows);
        flows.Click += (_, _) => {
            try {
                var source = new SprintSource(organization.Text, project.Text).NormalizeProject();
                var key = WorkflowProfile.Key(source);
                var editor = new WorkflowEditor(source, Workflows.GetValueOrDefault(key) ?? new WorkflowProfile()) { Owner = this };
                if (editor.ShowDialog() == true) Workflows[key] = editor.Profile;
            }
            catch (ArgumentException ex) { error.Text = ex.Message; }
        };
        var save = new Button { Content = "Guardar", IsDefault = true }; buttons.Children.Add(save); panel.Children.Add(buttons);
        save.Click += (_,_) => {
            if(!int.TryParse(minutes.Text,out int value) || value < 1 || value > 10080) { error.Text = "Ingresá un umbral entre 1 y 10080 minutos."; return; }
            var source = new SprintSource(organization.Text.Trim(), project.Text.Trim(), iteration.Text.Trim());
            try
            {
                if (!source.Empty)
                    source = source.Iteration.Length == 0 ? source.NormalizeProject() : source.Normalize();
                Sprint = source;
            }
            catch (ArgumentException ex) { error.Text = ex.Message; return; }
            string? problem = applyHotkeys(ToggleShortcut,AddShortcut); if(problem != null) { error.Text = problem; return; }
            DialogResult = true;
        };
    }
}
