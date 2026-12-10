using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EnCurso;

public sealed record SprintSource(string Organization = "", string Project = "", string Iteration = "")
{
    public bool Empty => Organization.Length == 0 && Project.Length == 0 && Iteration.Length == 0;

    public SprintSource NormalizeProject()
    {
        var org = Organization.Trim().TrimEnd('/');
        const string prefix = "https://dev.azure.com/";
        if (org.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) org = org[prefix.Length..];
        if (!Regex.IsMatch(org, @"\A[A-Za-z0-9][A-Za-z0-9-]*\z"))
            throw new ArgumentException("Ingresá el nombre de la organización o https://dev.azure.com/organización.");
        var project = Project.Trim();
        if (project.Length == 0 || project is "." or ".." || project.IndexOfAny(new[] {'/', '\\'}) >= 0 || project.Any(char.IsControl))
            throw new ArgumentException("Ingresá el nombre del proyecto de Azure DevOps.");
        return this with { Organization = org.ToLowerInvariant(), Project = project };
    }

    public SprintSource Normalize()
    {
        var source = NormalizeProject();
        var project = source.Project;
        var iteration = Iteration.Trim().Replace('/', '\\').Trim('\\');
        if (iteration.Length == 0 || iteration.Equals(project, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Elegí un sprint del proyecto.");
        if (!iteration.StartsWith(project + "\\", StringComparison.OrdinalIgnoreCase))
            iteration = project + "\\" + iteration;
        if (
            iteration.Split('\\').Any(string.IsNullOrWhiteSpace) || iteration.Contains('"') || iteration.Any(char.IsControl))
            throw new ArgumentException(@"Usá la ruta completa del sprint, por ejemplo Proyecto\Equipo\Sprint 12.");
        return source with { Iteration = iteration };
    }
}

internal sealed record SprintItem(int Id, string Title);

internal static class SprintImport
{
    public static async Task<List<string>> ListIterationsAsync(SprintSource source, CancellationToken token)
    {
        source = source.NormalizeProject();
        var url = $"https://dev.azure.com/{source.Organization}/{Uri.EscapeDataString(source.Project)}/_apis/wit/classificationnodes/iterations?$depth=14&api-version=7.1";
        return IterationPaths(await AzureCli.SendAsync(url, null, token));
    }

    internal static List<string> IterationPaths(JsonElement root)
    {
        var paths = new List<string>();
        void Visit(JsonElement node, string path)
        {
            if (!node.TryGetProperty("children", out var children) || children.ValueKind == JsonValueKind.Null) return;
            foreach (var child in children.EnumerateArray())
            {
                var next = path + "\\" + child.GetProperty("name").GetString();
                paths.Add(next);
                Visit(child, next);
            }
        }
        Visit(root, root.GetProperty("name").GetString()!);
        paths.Sort(StringComparer.OrdinalIgnoreCase);
        return paths;
    }

    public static async Task<List<SprintItem>> FetchAsync(SprintSource source, CancellationToken token,
        Func<string, object, CancellationToken, Task<JsonElement>>? post = null)
    {
        source = source.Normalize();
        post ??= AzureCli.SendAsync;
        var api = $"https://dev.azure.com/{source.Organization}/{Uri.EscapeDataString(source.Project)}/_apis/wit/";
        var query = "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project " +
            "AND [System.AssignedTo] = @Me AND [System.WorkItemType] = 'Task' " +
            $"AND [System.IterationPath] = \"{source.Iteration}\" ORDER BY [System.Id]";
        var result = await post(api + "wiql?api-version=7.1", new { query }, token);
        var ids = result.GetProperty("workItems").EnumerateArray().Select(row => row.GetProperty("id").GetInt32()).Distinct().ToArray();
        var items = new List<SprintItem>();
        foreach (var batch in ids.Chunk(200))
        {
            var response = await post(api + "workitemsbatch?api-version=7.1",
                new { ids = batch, fields = new[] { "System.Title" }, errorPolicy = "Fail" }, token);
            var titles = response.GetProperty("value").EnumerateArray().ToDictionary(
                row => row.GetProperty("id").GetInt32(), row => row.GetProperty("fields").GetProperty("System.Title").GetString());
            foreach (var id in batch)
            {
                if (!titles.TryGetValue(id, out var title) || string.IsNullOrWhiteSpace(title))
                    throw new InvalidDataException("Azure DevOps devolvió una tarea incompleta. Volvé a intentar la importación.");
                items.Add(new SprintItem(id, title));
            }
        }
        return items;
    }

    public static List<TaskEntry> NewTasks(AppState state, SprintSource source, IEnumerable<SprintItem> items, DateTimeOffset now)
    {
        var existing = state.Tasks.Select(t => t.AzureItemKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tasks = new List<TaskEntry>();
        var organization = source.Normalize().Organization;
        foreach (var item in items)
        {
            var key = organization + "/" + item.Id;
            if (!existing.Add(key)) continue;
            tasks.Add(new TaskEntry {
                AzureItemKey = key, AzureProject = source.Project, Title = $"#{item.Id} {item.Title}", CreatedUtc = now,
                AlertMinutes = state.Settings.DefaultAlertMinutes, NextAlertSeconds = state.Settings.DefaultAlertMinutes * 60
            });
        }
        return tasks;
    }
}

internal static class AzureCli
{
    // The Windows MSI's az.cmd invokes its bundled Python. Call that entry point
    // directly so paths and arguments are never interpreted by cmd.exe.
    private static ProcessStartInfo StartInfo()
    {
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(dir => dir.Trim().Trim('"'))
            .Concat(new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
                .Select(folder => Path.Combine(Environment.GetFolderPath(folder), @"Microsoft SDKs\Azure\CLI2\wbin")));
        foreach (var dir in dirs.Where(Path.IsPathFullyQualified))
        {
            var exe = Path.Combine(dir, "az.exe");
            if (File.Exists(exe)) return new ProcessStartInfo(exe);
            if (!File.Exists(Path.Combine(dir, "az.cmd")) && !File.Exists(Path.Combine(dir, "az.bat"))) continue;
            var python = Path.GetFullPath(Path.Combine(dir, "..", "python.exe"));
            if (!File.Exists(python)) continue;
            var info = new ProcessStartInfo(python);
            info.ArgumentList.Add("-I");
            info.ArgumentList.Add("-X");
            info.ArgumentList.Add("utf8");
            info.ArgumentList.Add("-m");
            info.ArgumentList.Add("azure.cli");
            return info;
        }
        throw new FileNotFoundException("Octopus no encontró Azure CLI. Instalá Azure CLI para Windows, ejecutá az login y volvé a abrir Octopus.");
    }

    internal static string DescribeError(string error, string stage, int exitCode)
    {
        bool Has(string text) => error.Contains(text, StringComparison.OrdinalIgnoreCase);
        var code = Regex.Match(error, @"\b(?:AADSTS|TF|VS)\d{4,}\b", RegexOptions.IgnoreCase).Value;
        var hint = Has("az login") || Has("AADSTS") || Has("Unauthorized") || Has("401")
            ? "Revisá la cuenta y el tenant activos con az account show y renová la sesión con az login."
            : Has("403") || Has("Forbidden") || Has("TF401027") ? "La cuenta no tiene acceso a este recurso."
            : Has("TF51011") || Has("iteration path") || Has("tree path") ? "Elegí la ruta desde Configuración → Buscar sprints."
            : Has("404") || Has("TF200016") || Has("VS800075") ? "Comprobá la organización, el proyecto y el acceso de la cuenta."
            : Has("SSL") || Has("proxy") || Has("connection") ? "Revisá la conexión, la VPN o el proxy."
            : "Revisá el detalle que devolvió Azure CLI.";
        var detail = Regex.Replace(error, @"\s+", " ").Trim();
        detail = Regex.Replace(detail, @"(?i)(Bearer|Basic)\s+\S+|[A-Za-z0-9_+/=-]{45,}|\beyJ[\w.-]+", "[oculto]");
        detail = Regex.Replace(detail, @"(?i)([?&](?:sig|token|key)=)[^&\s]+", "$1[oculto]");
        if (detail.Length > 420) detail = detail[..420] + "…";
        return $"{stage} (az {exitCode}{(code.Length == 0 ? "" : ", " + code)}). {hint} {detail}".TrimEnd();
    }

    internal static Task<JsonElement> SendAsync(string url, object? body, CancellationToken token) =>
        RequestAsync(url, body == null ? "get" : "post", body, token);

    internal static async Task<JsonElement> RequestAsync(string url, string method, object? body, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var info = StartInfo();
        info.WorkingDirectory = Path.GetTempPath();
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
        info.StandardOutputEncoding = Encoding.UTF8;
        info.StandardErrorEncoding = Encoding.UTF8;
        info.Environment["AZURE_CORE_NO_COLOR"] = "true";
        // Request UTF-8 when an executable launcher starts Python.
        info.Environment["PYTHONUTF8"] = "1";
        foreach (var arg in new[] { "rest", "--method", method, "--url", url, "--resource", "499b84ac-1321-427f-aa17-267ca6975798", "--output", "json", "--only-show-errors" })
            info.ArgumentList.Add(arg);
        if (body != null)
            foreach (var arg in new[] { "--headers", method == "patch" ? "Content-Type=application/json-patch+json" : "Content-Type=application/json", "--body", JsonSerializer.Serialize(body) })
                info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("No se pudo iniciar Azure CLI.");
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync(token);
        var stderr = process.StandardError.ReadToEndAsync(token);
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException) {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        var output = await stdout;
        var error = await stderr;
        if (process.ExitCode != 0)
        {
            var stage = body == null ? "Consultar sprints" : url.Contains("/wiql?") ? "Buscar tareas asignadas" : "Leer títulos de tareas";
            if (method == "patch") stage = "Actualizar work item";
            else if (method == "get" && !url.Contains("/classificationnodes/")) stage = "Consultar workflow";
            throw new IOException(DescribeError(error, stage, process.ExitCode));
        }
        using var document = JsonDocument.Parse(output);
        return document.RootElement.Clone();
    }
}
