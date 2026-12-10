namespace EnCurso;
internal static class UiRegressionTests
{
    public static async System.Threading.Tasks.Task Run(MainWindow main, string dataPath, string output, List<string> results)
    {
        CheckHeader(main, "expandida", results);
        var settings = new SettingsDialog(new Settings(), dataPath, (_, _) => null, () => { }) { Owner = main };
        await CheckDialog(settings, "configuración", Path.Combine(output, "settings.png"), results);
        var edit = new TaskDialog(TaskEntry.Create("Revisar error de API", DateTimeOffset.UtcNow, 20)) { Owner = main };
        await CheckDialog(edit, "edición de tarea", Path.Combine(output, "edit-task.png"), results);
        var source = new SprintSource("org", "Proyecto de prueba");
        var editor = new WorkflowEditor(source, new WorkflowProfile()) { Owner = main };
        try
        {
            editor.Show();
            editor.UpdateLayout();
            var json = Descendants(editor).OfType<TextBox>().Single(box => box.AcceptsReturn);
            var validate = Descendants(editor).OfType<Button>().Single(button => Equals(button.Content, "Validar"));
            json.Text = "{}";
            validate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!Descendants(editor).OfType<TextBlock>().Any(t => t.Text.Contains("version", StringComparison.OrdinalIgnoreCase)))
                throw new Exception("El editor no muestra el error de validación del flujo.");
            json.Text = WorkflowDefinition.Example();
            validate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!Descendants(editor).OfType<TextBlock>().Any(t => t.Text.Contains("3 reglas")))
                throw new Exception("El editor no valida la plantilla.");
            results.Add("PASS: el editor de flujos valida errores y la plantilla editable");
        }
        finally { editor.Close(); }
        var actions = WorkflowDefinition.Parse(WorkflowDefinition.Example()).Rules.Where(r => r.On == "manual").ToList();
        var manual = new ManualWorkflowDialog(source, actions, 17) { Owner = main };
        try
        {
            manual.Show();
            manual.UpdateLayout();
            if (manual.Rule.Id != actions[0].Id || !Descendants(manual).OfType<ComboBox>().Any(box => box.IsVisible && box.IsEditable))
                throw new Exception("La acción de QA no permite elegir el sprint de destino.");
            results.Add("PASS: la acción manual de QA muestra el selector de sprint");
        }
        finally { manual.Close(); }
    }
    public static void CheckHeader(MainWindow main, string mode, List<string> results)
    {
        main.UpdateLayout();
        bool compact=mode=="compacta";
        var header = (Grid)main.FindName(compact?"CompactTitleBar":"TitleBar");
        var content = (FrameworkElement)main.FindName(compact?"CompactTitleContent":"TitleContent");
        var actions = (StackPanel)main.FindName(compact?"CompactTitleActions":"TitleActions");
        var titleWidth = content.ActualWidth;
        // Exercise WPF's actual hit testing at the empty caption, logo and title.
        var samples = new[] { new Point(Math.Max(2,titleWidth-10),header.ActualHeight-3), new Point(15,18), new Point(100,18) };
        foreach (var point in samples)
        {
            var hit = main.InputHitTest(header.TranslatePoint(point,main)) as DependencyObject;
            if (!main.IsHeaderDragTarget(hit)) throw new Exception("La cabecera " + mode + " no recibe el arrastre en " + point);
        }
        results.Add("PASS: cabecera " + mode + " recibe clics en espacio vacío, icono y título");
        foreach (Button button in actions.Children)
        {
            var point = button.TranslatePoint(new Point(button.ActualWidth/2,button.ActualHeight/2),main);
            var hit = main.InputHitTest(point) as DependencyObject;
            if (hit == null || main.IsHeaderDragTarget(hit)) throw new Exception("El arrastre intercepta un botón de la cabecera.");
        }
        results.Add("PASS: botones de cabecera " + mode + " excluidos del arrastre");
    }
    private static async System.Threading.Tasks.Task CheckDialog(Window dialog, string label, string screenshot, List<string> results)
    {
        try
        {
            dialog.Show(); await System.Threading.Tasks.Task.Delay(150); dialog.UpdateLayout();
            if (dialog.Background is not SolidColorBrush background || background.Color != Color.FromRgb(24,35,48)) throw new Exception("Fondo incorrecto en " + label);
            results.Add("PASS: tema oscuro aplicado a " + label);
            var text = Descendants(dialog).OfType<TextBlock>().Where(t => t.IsVisible && !string.IsNullOrWhiteSpace(t.Text)).ToList();
            foreach (var block in text)
            {
                if(block.Foreground is SolidColorBrush foreground && Contrast(foreground.Color,background.Color)<4.5) throw new Exception("Contraste insuficiente en " + label + ": " + block.Text);
            }
            if(text.Count<3) throw new Exception("No se encontraron textos del diálogo.");
            results.Add("PASS: contraste de textos en " + label + " (mínimo 4.5:1)");
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(dialog.ActualWidth),(int)Math.Ceiling(dialog.ActualHeight),96,96,PixelFormats.Pbgra32);
            bitmap.Render(dialog); var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap)); using var stream=File.Create(screenshot); encoder.Save(stream);
        }
        finally { dialog.Close(); }
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) { var child=VisualTreeHelper.GetChild(parent,i); yield return child; foreach(var descendant in Descendants(child)) yield return descendant; }
    }
    private static double Contrast(Color a, Color b)
    {
        double Channel(byte v) { double n=v/255d; return n<=.04045?n/12.92:Math.Pow((n+.055)/1.055,2.4); }
        double L(Color c)=>.2126*Channel(c.R)+.7152*Channel(c.G)+.0722*Channel(c.B);
        return (Math.Max(L(a),L(b))+.05)/(Math.Min(L(a),L(b))+.05);
    }
}
