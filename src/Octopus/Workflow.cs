using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace EnCurso;

public sealed class WorkflowProfile
{
    public bool Enabled { get; set; }
    public string Definition { get; set; } = "";
    public DateTimeOffset Since { get; set; }
    public HashSet<string> HandledMerges { get; set; } = new();

    internal static string Key(SprintSource source) =>
        (source.Organization + "/" + source.Project).ToLowerInvariant();
}

internal sealed class WorkflowDefinition
{
    public required int Version { get; init; }
    public required List<WorkflowRule> Rules { get; init; }

    internal static string Example()
    {
        using var stream = typeof(WorkflowDefinition).Assembly.GetManifestResourceStream("workflow.example.json")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static WorkflowDefinition Parse(string json)
    {
        var options = new JsonSerializerOptions {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        var flow = JsonSerializer.Deserialize<WorkflowDefinition>(json, options);
        if (flow?.Version != 1 || flow.Rules == null) throw new InvalidDataException("Se requiere version 1 y una lista rules.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in flow.Rules)
        {
            if (rule == null || string.IsNullOrWhiteSpace(rule.Id) || !ids.Add(rule.Id))
                throw new InvalidDataException("Cada regla necesita un id único.");
            rule.Validate();
        }
        return flow;
    }
}

internal sealed class WorkflowWhen
{
    public string? Branch { get; init; }
    public List<string> States { get; init; } = new();
    public string? Iteration { get; init; }
    public bool StateUnchangedSinceMerge { get; init; }
}

internal sealed class WorkflowRule
{
    public required string Id { get; init; }
    public required string On { get; init; }
    public required string Target { get; init; }
    public string? Label { get; init; }
    public WorkflowWhen When { get; init; } = new();
    public string? SetState { get; init; }
    public string? SetIteration { get; init; }
    public string? AddTag { get; init; }
    public bool Enabled { get; init; } = true;

    internal void Validate()
    {
        string? issue = null;
        if (On is not ("timer.started" or "timer.paused" or "pr.merged" or "manual")) issue = "evento on desconocido";
        else if (Target is not ("task" or "parent")) issue = "target debe ser task o parent";
        else if (When?.States == null || When.States.Any(string.IsNullOrWhiteSpace)) issue = "condiciones de estado inválidas";
        else if (When.Branch != null && (On != "pr.merged" || string.IsNullOrWhiteSpace(When.Branch))) issue = "branch requiere un evento pr.merged y una rama";
        else if (When.StateUnchangedSinceMerge && On != "pr.merged") issue = "stateUnchangedSinceMerge requiere pr.merged";
        else if ((SetIteration == "$selectedSprint" || When.Iteration == "$selectedSprint") && On != "manual") issue = "$selectedSprint requiere un evento manual";
        else if (new[] { SetIteration, When.Iteration }.Any(path => path?.StartsWith('$') == true && path is not ("$selectedSprint" or "$configuredSprint"))) issue = "variable de sprint desconocida";
        else if (SetState == null && SetIteration == null && AddTag == null) issue = "falta una acción";
        else if (new[] { SetState, SetIteration, AddTag, When.Iteration }.Any(s => s != null && string.IsNullOrWhiteSpace(s)) || AddTag?.Contains(';') == true) issue = "valor de acción o condición inválido";
        if (issue != null) throw new InvalidDataException($"{Id}: {issue}.");
    }
}

internal sealed class WorkflowClient
{
    private readonly SprintSource source;
    private readonly string projectApi;
    private readonly Func<string, string, object?, CancellationToken, Task<JsonElement>> send;
    public WorkflowClient(SprintSource source, Func<string, string, object?, CancellationToken, Task<JsonElement>>? send = null)
    {
        this.source = source.NormalizeProject();
        projectApi = $"https://dev.azure.com/{this.source.Organization}/{Uri.EscapeDataString(this.source.Project)}/_apis/";
        this.send = send ?? AzureCli.RequestAsync;
    }

    internal async Task<JsonElement> ReadItem(int id, CancellationToken token)
    {
        var item = await send(projectApi + $"wit/workitems/{id}?$expand=relations&api-version=7.1", "get", null, token);
        if (!Equal(Field(item, "System.TeamProject"), source.Project) || item.GetProperty("id").GetInt32() != id)
            throw new InvalidDataException($"El work item #{id} no pertenece al proyecto del flujo.");
        return item;
    }
    private static string Field(JsonElement item, string field) =>
        item.GetProperty("fields").TryGetProperty(field, out var value) ? value.GetString() ?? "" : "";

    internal static bool IsTask(JsonElement item) => Equal(Field(item, "System.WorkItemType"), "Task");
    internal async Task<List<JsonElement>> ReadLinkedTasks(int[] ids, CancellationToken token)
    {
        var request = new Dictionary<string, object> { ["ids"] = ids, ["$expand"] = "Relations", ["errorPolicy"] = "Omit" };
        var json = await send(projectApi + "wit/workitemsbatch?api-version=7.1", "post", request, token);
        return json.GetProperty("value").EnumerateArray()
            .Where(t => IsTask(t) && Equal(Field(t, "System.TeamProject"), source.Project)).ToList();
    }
    private static bool Equal(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static IEnumerable<JsonElement> Relations(JsonElement item) =>
        item.TryGetProperty("relations", out var relations) && relations.ValueKind == JsonValueKind.Array ? relations.EnumerateArray().ToArray() : Array.Empty<JsonElement>();

    internal async Task<string> ApplyAsync(int taskId, WorkflowRule rule, string? selectedSprint, CancellationToken token, DateTimeOffset? mergedAt = null)
    {
        var item = await ReadItem(taskId, token);
        if (!IsTask(item)) throw new InvalidDataException($"#{taskId} no es una Task.");
        if (rule.Target == "parent")
        {
            var parent = Relations(item).FirstOrDefault(r => r.GetProperty("rel").GetString() == "System.LinkTypes.Hierarchy-Reverse");
            if (parent.ValueKind == JsonValueKind.Undefined) throw new InvalidDataException($"La Task #{taskId} no tiene padre.");
            var uri = new Uri(parent.GetProperty("url").GetString()!);
            if (!int.TryParse(uri.Segments.Last(), out int parentId)) throw new InvalidDataException("Vínculo al padre inválido.");
            item = await ReadItem(parentId, token);
        }
        var id = item.GetProperty("id").GetInt32();
        var state = Field(item, "System.State");
        var iteration = Field(item, "System.IterationPath");
        if (rule.When.StateUnchangedSinceMerge)
        {
            var fields = item.GetProperty("fields");
            if (mergedAt == null || !fields.TryGetProperty("Microsoft.VSTS.Common.StateChangeDate", out var changed) ||
                changed.ValueKind != JsonValueKind.String || !changed.TryGetDateTimeOffset(out var changedAt))
                throw new InvalidDataException($"#{id}: falta la fecha del último cambio de estado para evaluar la regla «{rule.Id}».");
            if (changedAt > mergedAt) return $"#{id}: el estado cambió después del merge";
        }
        if (rule.When.States.Count > 0 && !rule.When.States.Contains(state, StringComparer.OrdinalIgnoreCase))
            return $"#{id}: omitida por estado ({state})";
        if (rule.When.Iteration != null && !Equal(iteration, Iteration(rule.When.Iteration, selectedSprint)))
            return $"#{id}: omitida por sprint";

        var patch = new List<object> { new { op = "test", path = "/rev", value = item.GetProperty("rev").GetInt32() } };
        void Set(string field, string? value)
        {
            if (value != null && !Equal(Field(item, field), value))
                patch.Add(new { op = "add", path = "/fields/" + field, value });
        }
        Set("System.State", rule.SetState);
        if (rule.SetIteration != null) Set("System.IterationPath", Iteration(rule.SetIteration, selectedSprint));
        if (rule.AddTag != null)
        {
            var tags = Field(item, "System.Tags").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (!tags.Contains(rule.AddTag, StringComparer.OrdinalIgnoreCase))
                Set("System.Tags", string.Join("; ", tags.Append(rule.AddTag)));
        }
        if (patch.Count == 1) return $"#{id}: ya estaba actualizado";
        token.ThrowIfCancellationRequested();
        await send(projectApi + $"wit/workitems/{id}?api-version=7.1", "patch", patch, token);
        return $"#{id}: regla «{rule.Id}» aplicada";
    }

    private string Iteration(string path, string? selected) => (source with {
        Iteration = path switch { "$configuredSprint" => source.Iteration, "$selectedSprint" => selected ?? "", _ => path }
    }).Normalize().Iteration;

    internal static IEnumerable<string> PullRequestKeys(JsonElement task)
    {
        const string prefix = "vstfs:///Git/PullRequestId/";
        foreach (var link in Relations(task))
        {
            var url = link.GetProperty("url").GetString() ?? "";
            if (link.GetProperty("rel").GetString() != "ArtifactLink" || !url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var parts = Uri.UnescapeDataString(url[prefix.Length..]).Split('/');
            if (parts.Length == 3 && Guid.TryParse(parts[0], out var project) && Guid.TryParse(parts[1], out var repo)
                && int.TryParse(parts[2], out int pr) && pr > 0) yield return $"{project}/{repo}/{pr}";
        }
    }

    internal Task<JsonElement> ReadPr(string key, CancellationToken token)
    {
        var parts = key.Split('/');
        return send($"https://dev.azure.com/{source.Organization}/{parts[0]}/_apis/git/repositories/{parts[1]}/pullRequests/{parts[2]}?api-version=7.1", "get", null, token);
    }

    internal static bool MatchesMerge(JsonElement pr, WorkflowRule rule, DateTimeOffset since)
    {
        if (pr.GetProperty("status").GetString() != "completed" || !pr.TryGetProperty("closedDate", out var closed) ||
            !closed.TryGetDateTimeOffset(out var at) || at < since) return false;
        var branch = rule.When.Branch;
        return branch == null || pr.GetProperty("targetRefName").GetString() ==
            (branch.StartsWith("refs/heads/", StringComparison.Ordinal) ? branch : "refs/heads/" + branch);
    }
}
