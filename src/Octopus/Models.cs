namespace EnCurso;

public sealed class TimeSegment
{
    public DateTimeOffset StartUtc { get; set; }
    public DateTimeOffset? EndUtc { get; set; }
}

public sealed class TaskEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? AzureItemKey { get; set; }
    public string? AzureProject { get; set; }
    public string Title { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset? CompletedUtc { get; set; }
    public List<TimeSegment> Segments { get; set; } = new();
    public int AlertMinutes { get; set; } = 20;
    public double NextAlertSeconds { get; set; } = 1200;
    public bool AlertDelivered { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool Running => CompletedUtc == null && Segments.LastOrDefault()?.EndUtc == null && Segments.Count > 0;
    public double ElapsedSeconds(DateTimeOffset now) => Segments.Sum(s => Math.Max(0, ((s.EndUtc ?? now) - s.StartUtc).TotalSeconds));
    public bool IsDue(DateTimeOffset now) => Running && !AlertDelivered && ElapsedSeconds(now) >= NextAlertSeconds;
    public bool OverThreshold(DateTimeOffset now) => ElapsedSeconds(now) >= AlertMinutes * 60;
    public void Pause(DateTimeOffset now) { if (Running) Segments[^1].EndUtc = now < Segments[^1].StartUtc ? Segments[^1].StartUtc : now; }
    public void Resume(DateTimeOffset now) { if (!Running && CompletedUtc == null) Segments.Add(new TimeSegment { StartUtc = Segments.LastOrDefault()?.EndUtc is DateTimeOffset previous && previous > now ? previous : now }); }
    public void Complete(DateTimeOffset now) { Pause(now); CompletedUtc = now; }
    public void Reopen(DateTimeOffset now) { CompletedUtc = null; Resume(now); }
    public void Snooze(DateTimeOffset now, int minutes) { NextAlertSeconds = ElapsedSeconds(now) + minutes * 60; AlertDelivered = false; }
    public void SetThreshold(int minutes) { AlertMinutes = minutes; NextAlertSeconds = minutes * 60; AlertDelivered = false; }
    public static TaskEntry Create(string title, DateTimeOffset now, int minutes) => new() {
        Title = title.Trim(), CreatedUtc = now, AlertMinutes = minutes, NextAlertSeconds = minutes * 60,
        Segments = new List<TimeSegment> { new() { StartUtc = now } }
    };
    public static string Duration(double seconds)
    {
        var total = (long)Math.Max(0, seconds);
        return total >= 3600 ? $"{total / 3600:00}:{total / 60 % 60:00}:{total % 60:00}" : $"{total / 60:00}:{total % 60:00}";
    }
}

public sealed class Settings
{
    public SprintSource Sprint { get; set; } = new();
    public Dictionary<string, WorkflowProfile> Workflows { get; set; } = new();
    public double Opacity { get; set; } = .92;
    public bool Topmost { get; set; } = true;
    public bool HoverOpaque { get; set; } = true;
    public bool Compact { get; set; }
    public bool Notifications { get; set; } = true;
    public int DefaultAlertMinutes { get; set; } = 20;
    public string ToggleShortcut { get; set; } = "Ctrl+Alt+Space";
    public string AddShortcut { get; set; } = "Ctrl+Alt+N";
    public double Left { get; set; } = -99999;
    public double Top { get; set; } = -99999;
    public double Width { get; set; } = 960;
    public double Height { get; set; } = 540;
}

public sealed class AppState
{
    public int Version { get; set; } = 1;
    public Settings Settings { get; set; } = new();
    public List<TaskEntry> Tasks { get; set; } = new();
    public void Validate()
    {
        if (Version != 1 || Settings == null || Tasks == null) throw new InvalidDataException("Formato de datos no compatible.");
        var s = Settings;
        if (s.Workflows == null || s.Workflows.Values.Any(flow => flow?.Definition == null || flow.HandledMerges == null))
            throw new InvalidDataException("La configuración de los flujos de trabajo es inválida.");
        s.Opacity = double.IsFinite(s.Opacity) ? Math.Clamp(s.Opacity, .30, 1) : .92;
        s.DefaultAlertMinutes = Math.Clamp(s.DefaultAlertMinutes, 1, 10080);
        s.Width = double.IsFinite(s.Width) ? Math.Clamp(s.Width, 740, 2400) : 960;
        s.Height = double.IsFinite(s.Height) ? Math.Clamp(s.Height, 390, 1600) : 540;
        if (!double.IsFinite(s.Left)) s.Left = -99999;
        if (!double.IsFinite(s.Top)) s.Top = -99999;
        if (Tasks.Any(t => t == null || t.Segments == null || string.IsNullOrWhiteSpace(t.Title) || t.CreatedUtc == default)) throw new InvalidDataException("Hay tareas inválidas.");
        if (Tasks.Select(t => t.Id).Distinct().Count() != Tasks.Count) throw new InvalidDataException("Hay tareas duplicadas.");
        foreach (var t in Tasks)
        {
            t.AlertMinutes = Math.Clamp(t.AlertMinutes, 1, 10080);
            if (!double.IsFinite(t.NextAlertSeconds) || t.NextAlertSeconds < 0) t.NextAlertSeconds = t.AlertMinutes * 60;
            for (int i = 0; i < t.Segments.Count; i++)
            {
                var segment = t.Segments[i];
                if (segment == null || segment.StartUtc == default || segment.EndUtc < segment.StartUtc ||
                    (i < t.Segments.Count - 1 && segment.EndUtc == null) ||
                    (t.CompletedUtc != null && segment.EndUtc == null) ||
                    (i > 0 && segment.StartUtc < t.Segments[i - 1].EndUtc))
                    throw new InvalidDataException("Hay intervalos de tiempo inválidos.");
            }
        }
    }
}

public sealed class StateStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string FilePath { get; }
    public string? LoadWarning { get; private set; }
    public StateStore(string directory) { Directory.CreateDirectory(directory); FilePath = Path.Combine(directory, "encurso.json"); }
    public AppState Load()
    {
        if (!File.Exists(FilePath)) return new();
        try { return Read(FilePath); }
        catch (Exception e) when (e is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            var preserved = FilePath + ".damaged-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
            File.Copy(FilePath, preserved, false);
            if (File.Exists(FilePath + ".bak"))
            {
                var backup = Read(FilePath + ".bak");
                // Preserve the good backup when the next save rotates it.
                File.Copy(FilePath + ".bak", FilePath, true);
                LoadWarning = "Se recuperó una copia de seguridad. El archivo dañado se conservó en la carpeta de datos.";
                return backup;
            }
            throw new InvalidDataException("No se pudieron leer los datos. Se conservó una copia del archivo dañado en " + preserved, e);
        }
    }
    private static AppState Read(string path)
    {
        var state = JsonSerializer.Deserialize<AppState>(File.ReadAllText(path)) ?? throw new InvalidDataException("Datos vacíos.");
        state.Validate(); return state;
    }
    public void Save(AppState state)
    {
        state.Validate();
        var temp = FilePath + ".tmp";
        var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(state, Json));
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) { stream.Write(bytes); stream.Flush(true); }
        if (File.Exists(FilePath)) File.Replace(temp, FilePath, FilePath + ".bak", true);
        else File.Move(temp, FilePath);
    }
}
