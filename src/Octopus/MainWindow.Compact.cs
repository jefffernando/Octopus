namespace EnCurso;
public partial class MainWindow
{
    private readonly List<CompactTaskRow> compactRows=new();
    private bool compactCaptureOpen;
    private const double CompactWidth=320;
    private void BuildCompactRows()
    {
        CompactTaskRows.Children.Clear();compactRows.Clear();
        foreach(var entry in state.Tasks.Where(t=>t.CompletedUtc==null).OrderBy(t=>t.CreatedUtc))
        {
            var row=new CompactTaskRow(entry,compactRows.Count,ToggleTask,CompleteTask,EditTask,SnoozeTask);
            compactRows.Add(row);CompactTaskRows.Children.Add(row);
        }
        CompactEmptyState.Visibility=compactRows.Count==0?Visibility.Visible:Visibility.Collapsed;
        UpdateCompactSize();
    }
    private double CompactHeight()
    {
        int count=state.Tasks.Count(t=>t.CompletedUtc==null);
        double desired=50+Math.Clamp(count,1,6)*CompactTaskRow.RowHeight+(compactCaptureOpen?44:0)+(NoticeBox.Visibility==Visibility.Visible?36:0);
        return Math.Min(desired,Math.Max(86,CurrentWorkArea().Height-24));
    }
    private Rect CurrentWorkArea()
    {
        var handle=new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if(handle==IntPtr.Zero) return SystemParameters.WorkArea;
        var area=Forms.Screen.FromHandle(handle).WorkingArea;
        var transform=PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice??Matrix.Identity;
        return new Rect(transform.Transform(new Point(area.Left,area.Top)),transform.Transform(new Point(area.Right,area.Bottom)));
    }
    private void ClampToScreen()
    {
        var area=CurrentWorkArea();
        Left=Math.Clamp(Left,area.Left,Math.Max(area.Left,area.Right-Width));
        Top=Math.Clamp(Top,area.Top,Math.Max(area.Top,area.Bottom-Height));
    }
    private void UpdateCompactSize()
    {
        if(!ready||!state.Settings.Compact) return;
        bool previous=changingLayout;changingLayout=true;
        try { Height=CompactHeight();ClampToScreen();state.Settings.Left=Left;state.Settings.Top=Top; }
        finally { changingLayout=previous; }
    }
    private void ApplyCompact()
    {
        changingLayout=true;
        try
        {
            bool compact=state.Settings.Compact;
            ExpandedView.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            CompactView.Visibility=compact?Visibility.Visible:Visibility.Collapsed;
            ShellBorder.Padding=compact?new Thickness(0):new Thickness(22,14,22,12);
            MinWidth=compact?CompactWidth:740;MinHeight=compact?86:390;
            ResizeMode=compact?ResizeMode.NoResize:ResizeMode.CanResizeWithGrip;
            Width=compact?CompactWidth:state.Settings.Width;
            Height=compact?CompactHeight():state.Settings.Height;
            ClampToScreen();
        }
        finally { changingLayout=false; }
    }
    private void SetCompactMode(bool compact)
    {
        if(state.Settings.Compact==compact) return;
        double right=Left+Width;
        if(compact){state.Settings.Width=Width;state.Settings.Height=Height;history=false;}
        compactCaptureOpen=false;CompactCapture.Visibility=Visibility.Collapsed;
        state.Settings.Compact=compact;
        ApplyCompact();
        changingLayout=true;
        try {Left=right-Width;ClampToScreen();state.Settings.Left=Left;state.Settings.Top=Top;}
        finally {changingLayout=false;}
        RebuildRows();Save();RefreshSettings();TaskScroll.ScrollToTop();CompactTaskScroll.ScrollToTop();
        if(compact)CompactAddButton.Focus();else CompactButton.Focus();
    }
    private void FocusNewTask()
    {
        if(state.Settings.Compact){SetCompactCapture(true);CompactNewTask.Focus();}
        else NewTask.Focus();
    }
    private void ToggleCompactCapture(object sender,RoutedEventArgs e)
    {
        SetCompactCapture(!compactCaptureOpen);
        if(compactCaptureOpen)CompactNewTask.Focus();else CompactAddButton.Focus();
    }
    private void SetCompactCapture(bool open)
    {
        compactCaptureOpen=open;CompactCapture.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        UpdateCompactSize();
        if(!open) CompactAddButton.Focus();
    }
    private void ExpandForNotice(object sender,RoutedEventArgs e)=>SetCompactMode(false);
    private void SetupCompactMenu()
    {
        var menu=new ContextMenu();
        void Item(string label,Action action){var item=new MenuItem{Header=label};item.Click+=(_,_)=>action();menu.Items.Add(item);}
        Item("Agregar tarea",()=>ShowAndFocus(true));
        Item("Importar sprint",()=>ImportSprint(this,new RoutedEventArgs()));
        Item("Acciones de flujo",()=>ManualWorkflow(this,new RoutedEventArgs()));
        Item("Vista completa",()=>SetCompactMode(false));
        Item("Historial",()=>{SetCompactMode(false);history=true;RebuildRows();});
        Item("Configuración",()=>OpenSettings(this,new RoutedEventArgs()));
        var top=new MenuItem{Header="Siempre visible",IsCheckable=true};
        top.Click+=(_,_)=>{AlwaysVisible.IsChecked=top.IsChecked;};menu.Items.Add(top);
        var opacity=new MenuItem{Header="Opacidad"};menu.Items.Add(opacity);
        foreach(int percent in new[]{30,50,70,85,100}){int p=percent;var item=new MenuItem{Header=p+" %",IsCheckable=true,Tag=p};item.Click+=(_,_)=>OpacitySlider.Value=p;opacity.Items.Add(item);}
        menu.Opened+=(_,_)=>{top.IsChecked=state.Settings.Topmost;foreach(MenuItem item in opacity.Items)item.IsChecked=Math.Abs(state.Settings.Opacity*100-(int)item.Tag)<.5;};
        menu.Items.Add(new Separator());Item("Ocultar",Hide);Item("Salir de Octopus",ExitApp);
        CompactTitleBar.ContextMenu=menu;
    }
}
