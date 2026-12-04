namespace EnCurso;
public partial class MainWindow
{
    private async System.Threading.Tasks.Task RunCompactTests(string output,List<string> results)
    {
        var original=state.Tasks;bool notifications=state.Settings.Notifications;
        double expandedWidth=Width,expandedHeight=Height;
        void Assert(bool ok,string message){if(!ok)throw new Exception(message);}
        async System.Threading.Tasks.Task Layout(){await System.Threading.Tasks.Task.Delay(100);UpdateLayout();}
        try
        {
            state.Settings.Notifications=false;
            var now=DateTimeOffset.UtcNow;
            state.Tasks=new List<TaskEntry>{TaskEntry.Create("Revisar API",now.AddMinutes(-45),45),TaskEntry.Create("Preparar release",now.AddMinutes(-12),30),TaskEntry.Create("Responder consulta",now.AddMinutes(-3),20)};
            state.Tasks[0].AlertDelivered=true;RebuildRows();SetCompactMode(true);await Layout();
            Assert(Width==320 && Math.Abs(Height-158)<1,"La tarjeta no mide 320 × 158 con tres tareas.");
            Assert(!ExpandedView.IsVisible && CompactView.IsVisible && compactRows.All(r=>Math.Abs(r.ActualHeight-36)<1),"No se muestra una línea por tarea.");
            results.Add("PASS: tarjeta de 320 × 158 con tres filas de 36 px");
            UiRegressionTests.CheckHeader(this,"compacta",results);
            Capture(Path.Combine(output,"compact.png"));
            var row=compactRows[1];
            double before=row.TimeLabel.TranslatePoint(new Point(0,0),this).X;
            row.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseEnterEvent});await Layout();
            Assert(row.Actions.IsVisible,"No aparecen las acciones al entrar el mouse.");
            Assert(Math.Abs(row.TimeLabel.TranslatePoint(new Point(0,0),this).X-before)<.1,"Los botones desplazan el tiempo.");
            var nameRight=row.NameLabel.TranslatePoint(new Point(row.NameLabel.ActualWidth,0),this).X;
            var actionLeft=row.Actions.TranslatePoint(new Point(0,0),this).X;
            Assert(nameRight<=actionLeft,"El nombre se superpone con los botones.");
            Capture(Path.Combine(output,"compact-hover.png"));
            row.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseLeaveEvent});await Layout();
            Assert(!row.Actions.IsVisible,"No se ocultan las acciones al salir el mouse.");
            results.Add("PASS: hover muestra y oculta acciones sin desplazar tiempos ni superponer texto");
            row.Focus();await Layout();Assert(row.Actions.IsVisible,"El teclado no puede acceder a las acciones.");
            results.Add("PASS: acciones accesibles con foco de teclado");
            row.PauseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert(!row.Entry.Running,"El botón de pausa compacto no funciona.");
            row.PauseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert(row.Entry.Running,"El botón de reanudar compacto no funciona.");
            row.CompleteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
            Assert(compactRows.Count==2 && Math.Abs(Height-122)<1,"Completar no retira la tarea ni reduce la tarjeta.");
            results.Add("PASS: pausar, reanudar y completar desde los botones compactos");
            CompactAddButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
            Assert(CompactCapture.IsVisible && CompactNewTask.IsKeyboardFocused && Width==320,"El botón + no abre la captura compacta.");
            CompactNewTask.Text="Nueva desde la tarjeta";await Layout();
            var enter=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this)!,Environment.TickCount,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent};
            CompactNewTask.RaiseEvent(enter);await Layout();
            Assert(state.Tasks.Last().Title=="Nueva desde la tarjeta" && state.Tasks.Last().Running && !CompactCapture.IsVisible && !ExpandedView.IsVisible,"Agregar con Enter no conserva el modo compacto.");
            results.Add("PASS: + y Enter agregan una tarea sin abrir la vista grande");
            Hide();ShowAndFocus(true);await Layout();
            Assert(Width==320 && CompactNewTask.IsKeyboardFocused,"La captura global no enfoca el campo compacto.");
            CompactNewTask.Text="Borrador conservado";
            CompactNewTask.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this)!,Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});await Layout();
            Assert(IsVisible && !CompactCapture.IsVisible && NewTask.Text=="Borrador conservado","Escape pierde el borrador u oculta toda la app.");
            NewTask.Clear();results.Add("PASS: captura global y Escape conservan el modo y el borrador");
            for(int i=0;i<8;i++)state.Tasks.Add(TaskEntry.Create("Tarea adicional "+i,now,20));
            RebuildRows();await Layout();CompactTaskScroll.ScrollToBottom();await Layout();
            Assert(Height==266 && CompactTaskScroll.ComputedVerticalScrollBarVisibility==Visibility.Visible && CompactTaskScroll.VerticalOffset>0,"La tarjeta crece sin límite o no desplaza tareas adicionales.");
            results.Add("PASS: altura limitada a seis filas con desplazamiento para el resto");
            var longTask=state.Tasks.Last();longTask.Title=new string('W',120);longTask.Segments[0].StartUtc=now.AddHours(-125);RebuildRows();await Layout();
            var longRow=compactRows.Single(r=>r.Entry.Id==longTask.Id);longRow.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseEnterEvent});await Layout();
            Assert(longRow.TimeLabel.Text.StartsWith("125:") && longRow.NameLabel.ActualWidth>20 && longRow.TimeLabel.ActualWidth>=60,"Los nombres largos o tiempos de más de 99 horas no caben.");
            results.Add("PASS: nombres largos y tiempos de más de 99 horas sin superposición");
            SetNotice("Aviso de prueba");await Layout();Assert(CompactNotice.IsVisible,"El modo compacto oculta avisos de guardado.");ClearNotice();
            results.Add("PASS: avisos visibles también en modo compacto");
            state.Tasks.Clear();RebuildRows();await Layout();Assert(Height==86 && CompactEmptyState.IsVisible,"El estado vacío no es compacto.");
            ShowAndFocus(true);CompactNewTask.Text="Primera tarea";await Layout();AddTask();await Layout();Assert(compactRows.Count==1 && Height==86,"No se puede agregar desde el estado vacío.");
            results.Add("PASS: estado vacío mínimo y primera tarea");
            Save();var persisted=store.Load();Assert(persisted.Settings.Compact && Math.Abs(persisted.Settings.Width-expandedWidth)<1 && Math.Abs(persisted.Settings.Height-expandedHeight)<1,"El tamaño compacto sobrescribe el tamaño completo guardado.");
            ExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Layout();
            Assert(Math.Abs(Width-expandedWidth)<1 && Math.Abs(Height-expandedHeight)<1 && ExpandedView.IsVisible,"Expandir no recupera el tamaño original.");
            results.Add("PASS: preferencias y tamaño expandido conservados al alternar");
        }
        finally
        {
            state.Tasks=original;state.Settings.Notifications=notifications;
            NewTask.Clear();SetCompactCapture(false);SetCompactMode(false);history=false;RebuildRows();Save();
        }
    }
}
