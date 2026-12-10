using System.Threading;
using System.Threading.Tasks;

namespace EnCurso;

public partial class MainWindow
{
    private CancellationTokenSource workflowSession = new();
    private readonly SemaphoreSlim workflowWrites = new(1, 1);
    private bool pollingMerges;
    private DateTimeOffset nextMergeCheck = DateTimeOffset.MinValue;
    private WorkflowProfile? ActiveWorkflow => state.Settings.Workflows.GetValueOrDefault(WorkflowProfile.Key(state.Settings.Sprint)) is { Enabled: true } flow ? flow : null;

    private void ResetWorkflowSession()
    {
        workflowSession.Cancel();
        workflowSession.Dispose();
        workflowSession = new();
        nextMergeCheck = DateTimeOffset.MinValue;
    }

    private static int? LinkedTaskId(TaskEntry task, SprintSource source)
    {
        var parts = task.AzureItemKey?.Split('/');
        if (parts is not { Length: 2 } || !string.Equals(parts[0], source.Organization, StringComparison.OrdinalIgnoreCase) ||
            (task.AzureProject != null && !string.Equals(task.AzureProject, source.Project, StringComparison.OrdinalIgnoreCase))) return null;
        return int.TryParse(parts[1], out int id) && id > 0 ? id : null;
    }

    private async Task<string> ApplyRule(WorkflowClient client, int id, WorkflowRule rule, string? sprint, CancellationToken token, DateTimeOffset? mergedAt = null)
    {
        await workflowWrites.WaitAsync(token);
        try { return await client.ApplyAsync(id, rule, sprint, token, mergedAt); }
        finally { workflowWrites.Release(); }
    }

    private CancellationTokenSource RequestTimeout(CancellationToken session)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(session);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        return timeout;
    }

    private async void RunTimerRules(TaskEntry task)
    {
        var profile = ActiveWorkflow;
        var source = state.Settings.Sprint;
        if (profile == null || LinkedTaskId(task, source) is not int id) return;
        var session = workflowSession.Token;
        using var timeout = RequestTimeout(session);
        try
        {
            var trigger = task.Running ? "timer.started" : "timer.paused";
            var rules = WorkflowDefinition.Parse(profile.Definition).Rules.Where(r => r.Enabled && r.On == trigger).ToArray();
            if (rules.Length == 0) return;
            var client = new WorkflowClient(source);
            await workflowWrites.WaitAsync(timeout.Token);
            try
            {
                foreach (var rule in rules)
                    SetNotice(await client.ApplyAsync(id, rule, null, timeout.Token));
            }
            finally { workflowWrites.Release(); }
        }
        catch (Exception ex) { if (!session.IsCancellationRequested) SetNotice($"Flujo de #{id}: {ex.Message}"); }
    }

    private async void ManualWorkflow(object sender, RoutedEventArgs args)
    {
        if (ActiveWorkflow == null) OpenSettings(sender, args);
        if (ActiveWorkflow is not WorkflowProfile profile) return;
        var source = state.Settings.Sprint;
        var session = workflowSession.Token;
        try
        {
            var rules = WorkflowDefinition.Parse(profile.Definition).Rules.Where(r => r.Enabled && r.On == "manual").ToList();
            if (rules.Count == 0) { SetNotice("Este flujo no tiene acciones manuales habilitadas."); return; }
            var dialog = new ManualWorkflowDialog(source, rules) { Owner = this };
            if (dialog.ShowDialog() != true || session.IsCancellationRequested) return;
            using var timeout = RequestTimeout(session);
            SetNotice(await ApplyRule(new WorkflowClient(source), dialog.WorkItemId, dialog.Rule, dialog.SelectedSprint, timeout.Token));
        }
        catch (Exception ex) { if (!session.IsCancellationRequested) SetNotice("Acción de flujo: " + ex.Message); }
    }

    private async void CheckMerges()
    {
        nextMergeCheck = DateTimeOffset.UtcNow.AddMinutes(3);
        if (ActiveWorkflow is not WorkflowProfile profile) return;
        var source = state.Settings.Sprint;
        var session = workflowSession.Token;
        pollingMerges = true;
        try
        {
            var rules = WorkflowDefinition.Parse(profile.Definition).Rules.Where(r => r.Enabled && r.On == "pr.merged").ToArray();
            if (rules.Length == 0) return;
            var client = new WorkflowClient(source);
            var prs = new Dictionary<string, JsonElement>();
            var tasks = state.Tasks.Select(t => (Id: LinkedTaskId(t, source), t.CreatedUtc))
                .Where(t => t.Id.HasValue).GroupBy(t => t.Id!.Value)
                .Select(g => (Id: g.Key, Since: g.Min(t => t.CreatedUtc))).ToArray();
            foreach (var batch in tasks.Chunk(200))
            {
                using var timeout = RequestTimeout(session);
                var since = batch.ToDictionary(t => t.Id, t => t.Since > profile.Since ? t.Since : profile.Since);
                var rows = await client.ReadLinkedTasks(since.Keys.ToArray(), timeout.Token);
                foreach (var row in rows)
                {
                    int id = row.GetProperty("id").GetInt32();
                    if (!since.TryGetValue(id, out var start)) continue;
                    foreach (var key in WorkflowClient.PullRequestKeys(row).Distinct())
                    {
                        foreach (var rule in rules)
                        {
                            var receipt = $"{id}:{key}:{rule.Id}";
                            if (profile.HandledMerges.Contains(receipt)) continue;
                            try
                            {
                                using var request = RequestTimeout(session);
                                if (!prs.TryGetValue(key, out var pr)) prs[key] = pr = await client.ReadPr(key, request.Token);
                                if (!WorkflowClient.MatchesMerge(pr, rule, start)) continue;
                                var result = await ApplyRule(client, id, rule, null, request.Token, pr.GetProperty("closedDate").GetDateTimeOffset());
                                session.ThrowIfCancellationRequested();
                                profile.HandledMerges.Add(receipt);
                                if (!Save()) return;
                                SetNotice(result);
                            }
                            catch (Exception ex) when (!session.IsCancellationRequested && ex is IOException or InvalidDataException or OperationCanceledException)
                            {
                                SetNotice($"PR de #{id}: {ex.Message}");
                                break;
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex) { if (!session.IsCancellationRequested) SetNotice("Seguimiento de PR: " + ex.Message); }
        finally
        {
            pollingMerges = false;
            if (!session.IsCancellationRequested) nextMergeCheck = DateTimeOffset.UtcNow.AddMinutes(3);
        }
    }
}
