using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EnCurso;

public sealed record SprintSource(string Organization = "", string Project = "", string Iteration = "")
{
    public bool Empty => Organization.Length == 0 && Project.Length == 0 && Iteration.Length == 0;

    public SprintSource Normalize()
    {
        var org = Organization.Trim().TrimEnd('/');
        const string prefix = "https://dev.azure.com/";
        if (org.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) org = org[prefix.Length..];
        if (!Regex.IsMatch(org, @"\A[A-Za-z0-9][A-Za-z0-9-]*\z"))
            throw new ArgumentException("Ingresá el nombre de la organización o https://dev.azure.com/organización.");
        var project = Project.Trim();
        var iteration = Iteration.Trim();
        if (project.Length == 0 || project is "." or ".." || project.IndexOfAny(new[] {'/', '\\'}) >= 0 || project.Any(char.IsControl))
            throw new ArgumentException("Ingresá el nombre del proyecto de Azure DevOps.");
        if (!iteration.StartsWith(project + "\\", StringComparison.OrdinalIgnoreCase) ||
            iteration.Split('\\').Any(string.IsNullOrWhiteSpace) || iteration.Contains('"') || iteration.Any(char.IsControl))
            throw new ArgumentException(@"Usá la ruta completa del sprint, por ejemplo Proyecto\Equipo\Sprint 12.");
        return new SprintSource(org.ToLowerInvariant(), project, iteration);
    }
}

internal sealed record SprintItem(int Id, string Title);

internal static class SprintImport
{
    public static async Task<List<SprintItem>> FetchAsync(SprintSource source, CancellationToken token,
        Func<string, object, CancellationToken, Task<JsonElement>>? post = null)
    {
        source = source.Normalize();
        post ??= AzureCli.PostAsync;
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
                AzureItemKey = key, Title = $"#{item.Id} {item.Title}", CreatedUtc = now,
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

    internal static async Task<JsonElement> PostAsync(string url, object body, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var info = StartInfo();
        var temp = Directory.CreateTempSubdirectory("octopus-az-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(temp.FullName, "request.json"), JsonSerializer.Serialize(body), token);
            info.WorkingDirectory = temp.FullName;
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
            info.StandardOutputEncoding = Encoding.UTF8;
            info.Environment["AZURE_CORE_NO_COLOR"] = "true";
            // Request UTF-8 when an executable launcher starts Python.
            info.Environment["PYTHONUTF8"] = "1";
            foreach (var arg in new[] { "rest", "--method", "post", "--url", url, "--resource", "499b84ac-1321-427f-aa17-267ca6975798",
                "--headers", "Content-Type=application/json", "--body", "@request.json", "--output", "json", "--only-show-errors" })
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info) ?? throw new IOException("No se pudo iniciar Azure CLI.");
            process.StandardInput.Close();
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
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
                if (error.Contains("az login", StringComparison.OrdinalIgnoreCase) || error.Contains("AADSTS", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("La sesión de Azure CLI requiere autenticación. Ejecutá az login con tu cuenta de Azure DevOps.");
                throw new IOException("Falló la consulta de Azure CLI. Revisá la conexión, el proyecto, la ruta del sprint y los permisos de la cuenta.");
            }
            using var document = JsonDocument.Parse(output);
            return document.RootElement.Clone();
        }
        finally { temp.Delete(recursive: true); }
    }
}
