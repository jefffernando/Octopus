namespace EnCurso;

internal sealed class WorkflowEditor : Window
{
    internal WorkflowProfile Profile { get; private set; }
    public WorkflowEditor(SprintSource source, WorkflowProfile profile)
    {
        Profile = profile;
        DialogUi.Setup(this, "Flujo de trabajo · " + source.Project, 720);
        var panel = new DockPanel { Margin = new Thickness(16) };
        Content = panel;
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        var enabled = new CheckBox { Content = $"Ejecutar reglas en {source.Organization} / {source.Project}", IsChecked = profile.Enabled };
        header.Children.Add(enabled);
        header.Children.Add(DialogUi.Text("Editá las reglas JSON. Se evalúan en orden. Al habilitar el flujo, las acciones actualizan Azure DevOps con tu sesión.", 12, true));
        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        var error = DialogUi.Text("");
        error.Foreground = Brushes.Orange;
        footer.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var validate = new Button { Content = "Validar" };
        var accept = new Button { Content = "Aceptar" };
        buttons.Children.Add(validate);
        buttons.Children.Add(new Button { Content = "Cancelar", IsCancel = true });
        buttons.Children.Add(accept);
        footer.Children.Add(buttons);
        var editor = new TextBox {
            Text = profile.Definition.Length == 0 ? WorkflowDefinition.Example() : profile.Definition,
            AcceptsReturn = true, AcceptsTab = true, FontFamily = new FontFamily("Consolas"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap, Height = Math.Clamp(SystemParameters.WorkArea.Height - 280, 160, 450)
        };
        panel.Children.Add(editor);
        void Check(bool save)
        {
            try
            {
                var flow = WorkflowDefinition.Parse(editor.Text);
                error.Text = $"Definición válida · {flow.Rules.Count} reglas.";
                if (!save) return;
                if (profile.Definition != editor.Text || profile.Enabled != (enabled.IsChecked == true))
                    Profile = new WorkflowProfile { Enabled = enabled.IsChecked == true, Definition = editor.Text, Since = DateTimeOffset.UtcNow };
                DialogResult = true;
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException) { error.Text = ex.Message; }
        }
        validate.Click += (_, _) => Check(false);
        accept.Click += (_, _) => Check(true);
    }
}

internal sealed class ManualWorkflowDialog : Window
{
    internal WorkflowRule Rule => (WorkflowRule)rules.SelectedValue;
    internal int WorkItemId { get; private set; }
    internal string? SelectedSprint { get; private set; }
    private readonly ComboBox rules;
    public ManualWorkflowDialog(SprintSource source, List<WorkflowRule> actions, int? initialId = null)
    {
        DialogUi.Setup(this, "Acción de flujo · " + source.Project, 470);
        var panel = new StackPanel { Margin = new Thickness(18) };
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(DialogUi.Text("Acción"));
        rules = new ComboBox { ItemsSource = actions.Select(a => new ComboBoxItem { Content = a.Label ?? a.Id, Tag = a }).ToList() };
        // Select the configured rule itself as the value.
        rules.SelectedValuePath = "Tag";
        panel.Children.Add(rules);
        panel.Children.Add(DialogUi.Text("ID de la Task vinculada"));
        var id = DialogUi.Input(initialId?.ToString() ?? "");
        panel.Children.Add(id);
        var openNote = new Button { Content = "Elegir tarea de una release note…", HorizontalAlignment = HorizontalAlignment.Left };
        var noteTasks = new ComboBox { Visibility = Visibility.Collapsed };
        var error = DialogUi.Text("");
        panel.Children.Add(openNote);
        panel.Children.Add(noteTasks);
        openNote.Click += (_, _) => {
            var file = new Microsoft.Win32.OpenFileDialog { Title = "Release note de Rls Notes AZ", Filter = "Release note (*.md)|*.md" };
            if (file.ShowDialog(this) != true) return;
            id.Clear();
            noteTasks.ItemsSource = null;
            noteTasks.Visibility = Visibility.Collapsed;
            try
            {
                var tasks = ReleaseNoteTasks.Read(File.ReadLines(file.FileName), source);
                error.Text = tasks.Count == 0 ? "Esta nota no contiene enlaces a Tasks de la organización configurada." : "";
                if (tasks.Count == 0) return;
                noteTasks.ItemsSource = tasks;
                noteTasks.Visibility = Visibility.Visible;
                noteTasks.IsDropDownOpen = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error.Text = ex.Message; }
        };
        noteTasks.SelectionChanged += (_, _) => {
            if (noteTasks.SelectedItem is ReleaseNoteTask task) id.Text = task.Id.ToString();
        };
        id.TextChanged += (_, _) => {
            if (noteTasks.SelectedItem is ReleaseNoteTask task && id.Text != task.Id.ToString()) noteTasks.SelectedIndex = -1;
        };
        var pathLabel = DialogUi.Text("Sprint destino (ruta de iteración)");
        var path = new ComboBox { IsEditable = true };
        var lookup = new Button { Content = "Buscar sprints", HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(pathLabel);
        panel.Children.Add(path);
        panel.Children.Add(lookup);
        var lifetime = new System.Threading.CancellationTokenSource();
        Closed += (_, _) => { lifetime.Cancel(); lifetime.Dispose(); };
        lookup.Click += async (_, _) => {
            lookup.IsEnabled = false;
            using var timeout = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(1));
            try
            {
                var paths = await SprintImport.ListIterationsAsync(source, timeout.Token);
                if (!IsVisible || !path.IsVisible) return;
                path.ItemsSource = paths;
                path.IsDropDownOpen = paths.Count > 0;
                error.Text = paths.Count == 0 ? "El proyecto no tiene iteraciones." : "";
            }
            catch (OperationCanceledException) { if (IsVisible) error.Text = "Se agotó el tiempo de consulta de sprints."; }
            catch (Exception ex) { if (IsVisible) error.Text = ex.Message; }
            finally { lookup.IsEnabled = true; }
        };
        rules.SelectionChanged += (_, _) => {
            var rule = (WorkflowRule?)rules.SelectedValue;
            lookup.Visibility = path.Visibility = pathLabel.Visibility = rule?.SetIteration == "$selectedSprint" || rule?.When.Iteration == "$selectedSprint" ? Visibility.Visible : Visibility.Collapsed;
        };
        rules.SelectedIndex = 0;
        panel.Children.Add(error);
        var run = new Button { Content = "Aplicar en Azure DevOps" };
        panel.Children.Add(run);
        run.Click += (_, _) => {
            if (!int.TryParse(id.Text.Trim(), out int value) || value < 1) { error.Text = "Ingresá un ID de Task válido."; return; }
            try { if (path.IsVisible) SelectedSprint = (source with { Iteration = path.Text }).Normalize().Iteration; }
            catch (ArgumentException ex) { error.Text = ex.Message; return; }
            WorkItemId = value;
            DialogResult = true;
        };
    }
}
