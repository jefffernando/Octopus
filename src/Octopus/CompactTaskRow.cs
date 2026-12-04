namespace EnCurso;
public sealed class CompactTaskRow : Border
{
    public const double RowHeight = 36;
    public TaskEntry Entry { get; }
    internal TextBlock NameLabel { get; }
    internal TextBlock TimeLabel { get; }
    internal StackPanel Actions { get; }
    internal Button PauseButton { get; }
    internal Button CompleteButton { get; }
    private readonly System.Windows.Shapes.Ellipse dot;
    private readonly TextBlock pausedMark;
    private readonly Brush normal;
    public CompactTaskRow(TaskEntry entry, int index, Action<TaskEntry> toggle, Action<TaskEntry> complete, Action<TaskEntry> edit, Action<TaskEntry,int> snooze)
    {
        Entry=entry; Height=RowHeight; Focusable=true;
        Padding=new Thickness(5,0,5,0); BorderThickness=new Thickness(0,0,0,1);
        BorderBrush=new SolidColorBrush(Color.FromArgb(100,54,70,87)); Background=Brushes.Transparent;
        normal=new SolidColorBrush(index%2==0?Color.FromRgb(55,223,207):Color.FromRgb(63,153,241));
        var grid=new Grid(); Child=grid;
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(18)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var mark=new Grid{VerticalAlignment=VerticalAlignment.Center}; grid.Children.Add(mark);
        dot=new System.Windows.Shapes.Ellipse{Width=8,Height=8,Fill=normal,HorizontalAlignment=HorizontalAlignment.Left};mark.Children.Add(dot);
        pausedMark=new TextBlock{Text="Ⅱ",FontSize=12,Foreground=new SolidColorBrush(Color.FromRgb(162,179,198)),Visibility=Visibility.Collapsed};mark.Children.Add(pausedMark);
        NameLabel=new TextBlock{Text=entry.Title,FontSize=13,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,4,0),ToolTip=entry.Title};Grid.SetColumn(NameLabel,1);grid.Children.Add(NameLabel);
        Actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};Grid.SetColumn(Actions,2);grid.Children.Add(Actions);
        Button Btn(string label,string tip,Action action)
        {
            var b=new Button{Content=label,Width=24,Height=24,Padding=new Thickness(0),Margin=new Thickness(2,0,0,0),FontSize=12,ToolTip=tip};
            System.Windows.Automation.AutomationProperties.SetName(b,tip+": "+entry.Title);b.Click+=(_,_)=>action();Actions.Children.Add(b);return b;
        }
        PauseButton=Btn("Ⅱ","Pausar o reanudar",()=>toggle(entry));
        CompleteButton=Btn("✓","Completar tarea",()=>complete(entry));
        TimeLabel=new TextBlock{MinWidth=66,TextAlignment=TextAlignment.Right,FontSize=12.5,FontFamily=new FontFamily("Cascadia Mono, Consolas"),FontWeight=FontWeights.Medium,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,0,0)};Grid.SetColumn(TimeLabel,3);grid.Children.Add(TimeLabel);
        var menu=new ContextMenu();
        void Item(string label,Action action){var item=new MenuItem{Header=label};item.Click+=(_,_)=>action();menu.Items.Add(item);}
        Item("Pausar / reanudar",()=>toggle(entry));Item("Completar tarea",()=>complete(entry));Item("Editar nombre y umbral…",()=>edit(entry));
        foreach(int minutes in new[]{5,10,15}){int m=minutes;Item($"Posponer aviso {m} min",()=>snooze(entry,m));}
        ContextMenu=menu;
        MouseEnter+=(_,_)=>SetActionsVisible(true);
        MouseLeave+=(_,_)=>SetActionsVisible(IsKeyboardFocusWithin);
        IsKeyboardFocusWithinChanged+=(_,_)=>SetActionsVisible(IsMouseOver||IsKeyboardFocusWithin);
        KeyDown+=(_,e)=>{if(e.Key==Key.Space && e.OriginalSource==this){toggle(entry);e.Handled=true;}};
        System.Windows.Automation.AutomationProperties.SetName(this,entry.Title);
    }
    internal void SetActionsVisible(bool visible)=>Actions.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
    public void Update(DateTimeOffset now)
    {
        TimeLabel.Text=TaskEntry.Duration(Entry.ElapsedSeconds(now));
        bool overdue=Entry.OverThreshold(now);
        var amber=new SolidColorBrush(Color.FromRgb(255,195,70));
        dot.Fill=overdue?amber:normal;
        dot.Visibility=Entry.Running?Visibility.Visible:Visibility.Collapsed;
        pausedMark.Visibility=Entry.Running?Visibility.Collapsed:Visibility.Visible;
        PauseButton.Content=Entry.Running?"Ⅱ":"▶";
        PauseButton.ToolTip=Entry.Running?"Pausar tarea":"Reanudar tarea";
        TimeLabel.Foreground=overdue?amber:new SolidColorBrush(Color.FromRgb(237,244,252));
        Background=overdue?new SolidColorBrush(Color.FromArgb(36,240,168,38)):Brushes.Transparent;
        string state=Entry.Running?"En curso":"En pausa";
        string next=!Entry.AlertDelivered?$" · aviso en {Math.Max(0,(int)Math.Ceiling((Entry.NextAlertSeconds-Entry.ElapsedSeconds(now))/60))} min":" · aviso enviado";
        ToolTip=Entry.Title+"\n"+state+" · "+TimeLabel.Text+next+"\nClic derecho para editar o posponer";
        TimeLabel.ToolTip=ToolTip;
    }
}
