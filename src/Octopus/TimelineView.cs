using System.Globalization;
namespace EnCurso;
public sealed class TimelineView : FrameworkElement
{
    public bool IsAxis { get; set; }
    public TaskEntry? Entry { get; set; }
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset Now { get; set; }
    public Brush BarBrush { get; set; } = Brushes.Turquoise;
    private void Text(DrawingContext dc, string text, double x, double y, Brush brush, double size = 11, bool alignRight = false)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(formatted, new Point(Math.Max(0, alignRight ? x - formatted.Width : x), y));
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc); if (ActualWidth < 40 || Now <= Start) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
        double left = 12, right = ActualWidth - 12, width = right - left;
        var muted = new SolidColorBrush(Color.FromRgb(162, 179, 198));
        var line = new Pen(new SolidColorBrush(Color.FromArgb(75, 139, 161, 181)), 1) { DashStyle = DashStyles.Dash };
        var teal = new SolidColorBrush(Color.FromRgb(55, 223, 207));
        int divisions = width > 260 ? 3 : 2;
        for (int i = 0; i <= divisions; i++)
        {
            double x = left + width * i / divisions;
            var time = Start + TimeSpan.FromTicks((Now - Start).Ticks * i / divisions);
            if (IsAxis)
            {
                string format = (Now - Start).TotalDays >= 1 ? "dd/MM HH:mm" : "HH:mm";
                Text(dc, time.ToLocalTime().ToString(format), x, 23, muted, 10, i == divisions);
            }
            else dc.DrawLine(line, new Point(x, 0), new Point(x, ActualHeight));
        }
        if (IsAxis) Text(dc, "Ahora", right, 3, teal, 11, true);
        else if (Entry != null)
        {
            double X(DateTimeOffset t) => Math.Clamp(left + (t - Start).TotalSeconds / (Now - Start).TotalSeconds * width, left, right);
            foreach (var segment in Entry.Segments)
            {
                double x1 = X(segment.StartUtc), x2 = X(segment.EndUtc ?? Now);
                if ((segment.EndUtc ?? Now) < Start || segment.StartUtc > Now) continue;
                var rect = new Rect(x1, (ActualHeight - 25) / 2, Math.Max(2, x2 - x1), 25);
                dc.DrawRoundedRectangle(BarBrush, null, rect, 5, 5);
            }
            dc.DrawLine(new Pen(teal, 1.3), new Point(right, 0), new Point(right, ActualHeight));
        }
        dc.Pop();
    }
}

public sealed class TaskRow : Border
{
    public TaskEntry Entry { get; }
    private readonly TextBlock time;
    private readonly TextBlock status;
    private readonly TimelineView timeline;
    private readonly Button pause;
    private readonly Brush normal;
    public TaskRow(TaskEntry entry, bool compact, bool history, int index, Action<TaskEntry> toggle, Action<TaskEntry> complete, Action<TaskEntry> edit, Action<TaskEntry,int> snooze, Action<TaskEntry> reopen)
    {
        Entry = entry;
        BorderBrush = new SolidColorBrush(Color.FromRgb(54,70,87)); BorderThickness = new Thickness(0,0,0,1); Padding = new Thickness(0,9,0,9);
        normal = new SolidColorBrush(index % 2 == 0 ? Color.FromRgb(35,147,141) : Color.FromRgb(42,112,180));
        var grid = new Grid(); Child = grid;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = compact ? new GridLength(1,GridUnitType.Star) : new GridLength(254) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = compact ? new GridLength(0) : new GridLength(1,GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(compact ? 104 : 112) });
        var details = new StackPanel { Margin = new Thickness(0,0,12,0) }; grid.Children.Add(details);
        var name = new TextBlock { Text = entry.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = entry.Title };
        details.Children.Add(name);
        time = new TextBlock { FontSize = 16, FontFamily = new FontFamily("Cascadia Mono, Consolas"), Margin = new Thickness(0,4,0,3) }; details.Children.Add(time);
        status = new TextBlock { FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis }; details.Children.Add(status);
        timeline = new TimelineView { Entry = entry, BarBrush = normal, Visibility = compact ? Visibility.Collapsed : Visibility.Visible }; Grid.SetColumn(timeline,1); grid.Children.Add(timeline);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right }; Grid.SetColumn(actions,2); grid.Children.Add(actions);
        Button Btn(string label, string tip, Action action)
        {
            var b = new Button { Content = label, Width = 30, Height = 30, Padding = new Thickness(0), Margin = new Thickness(3,0,0,0), ToolTip = tip };
            System.Windows.Automation.AutomationProperties.SetName(b, tip + ": " + entry.Title);
            b.Click += (_,_) => action(); actions.Children.Add(b); return b;
        }
        pause = Btn(history ? "↶" : "Ⅱ", history ? "Reabrir tarea" : "Pausar o reanudar", () => { if(history) reopen(entry); else toggle(entry); });
        if (!history) Btn("✓", "Completar tarea", () => complete(entry));
        var menu = new ContextMenu();
        void Item(string label, Action action) { var item = new MenuItem { Header = label }; item.Click += (_,_) => action(); menu.Items.Add(item); }
        Item("Editar nombre y umbral…", () => edit(entry));
        if (!history) { foreach(int minutes in new[] {5,10,15}) { int m=minutes; Item($"Posponer aviso {m} min", () => snooze(entry,m)); } }
        var more = Btn("···", "Opciones de tarea", () => { menu.IsOpen = true; }); more.ContextMenu = menu; menu.PlacementTarget = more; ContextMenu = menu;
    }
    public void Update(DateTimeOffset now, DateTimeOffset start)
    {
        time.Text = TaskEntry.Duration(Entry.ElapsedSeconds(now));
        bool overdue = Entry.OverThreshold(now);
        string state = Entry.CompletedUtc != null ? "Completada " + Entry.CompletedUtc.Value.ToLocalTime().ToString("dd/MM HH:mm") : !Entry.Running ? "En pausa" : "En curso";
        string alert = !Entry.AlertDelivered && Entry.NextAlertSeconds > Entry.AlertMinutes * 60 ? $" · aviso en {Math.Max(0,(int)Math.Ceiling((Entry.NextAlertSeconds-Entry.ElapsedSeconds(now))/60))} min" : overdue ? " · Umbral alcanzado" : $" · aviso a los {Entry.AlertMinutes} min";
        status.Text = state + (Entry.CompletedUtc != null ? "" : alert);
        status.Foreground = new SolidColorBrush(overdue && Entry.CompletedUtc == null ? Color.FromRgb(255,199,89) : Color.FromRgb(162,179,198));
        if (Entry.CompletedUtc == null) pause.Content = Entry.Running ? "Ⅱ" : "▶";
        timeline.Start = start; timeline.Now = now;
        timeline.BarBrush = Entry.CompletedUtc != null ? new SolidColorBrush(Color.FromRgb(91,113,127)) : overdue ? new SolidColorBrush(Color.FromRgb(176,119,25)) : normal;
        timeline.InvalidateVisual();
    }
}
