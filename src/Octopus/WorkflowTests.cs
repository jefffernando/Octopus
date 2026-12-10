using System.Threading;
using System.Threading.Tasks;

namespace EnCurso;

internal static class WorkflowTests
{
    internal static void Run(Action<string, Action> test, string testRoot)
    {
        void Require(bool condition) { if (!condition) throw new Exception("Resultado inesperado del flujo."); }
        var example = WorkflowDefinition.Parse(WorkflowDefinition.Example());
        test("El perfil del proyecto conserva las reglas y los merges procesados al reabrir", () =>
        {
            var store = new StateStore(Path.Combine(testRoot, "workflow-profile"));
            var state = new AppState();
            var source = new SprintSource("org", "Demo");
            var key = WorkflowProfile.Key(source);
            var since = DateTimeOffset.UtcNow;
            var profile = new WorkflowProfile { Enabled = true, Since = since, Definition = WorkflowDefinition.Example() };
            profile.HandledMerges.Add("10:repo/pr/13:resolver");
            state.Settings.Workflows[key] = profile;
            store.Save(state);
            var profiles = store.Load().Settings.Workflows;
            var restored = profiles[WorkflowProfile.Key(new SprintSource("ORG", "DEMO"))];
            Require(restored.Enabled && restored.Since == since && restored.Definition == profile.Definition);
            Require(restored.HandledMerges.Contains("10:repo/pr/13:resolver"));
            Require(!profiles.ContainsKey(WorkflowProfile.Key(new SprintSource("org", "Otro"))));
        });
        test("Release note de QA muestra únicamente Tasks enlazadas y deduplica entre módulos", () =>
        {
            string line = @"- Task #10 - [Revisar \[API\] (#56)](https://dev.azure.com/org/Demo/_workitems/edit/10)";
            string[] note = {
                "### User Story #56 - [Historia](https://dev.azure.com/org/Demo/_workitems/edit/56)",
                line, line, line.Replace("Task", "Bug"), line.Replace("#10", "#14"),
                line.Replace("org/Demo", "otra/Demo"), line.Replace("/edit/", "/delete/")
            };
            var tasks = ReleaseNoteTasks.Read(note, new SprintSource("org", "Demo"));
            Require(tasks.SequenceEqual(new[] { new ReleaseNoteTask(10, "Revisar [API] (#56)") }));
        });
        test("Play actualiza solo estado, usa revisión y no escribe de nuevo si ya está activo", () =>
        {
            var fake = new FakeDevOps();
            var start = example.Rules.Single(r => r.On == "timer.started");
            fake.Apply(start);
            Require(fake.Patches.Count == 1 && fake.Patches[0].GetArrayLength() == 2);
            Require(fake.Patches[0][0].GetProperty("path").GetString() == "/rev");
            Require(fake.Patches[0][1].GetProperty("value").GetString() == "Active");
            fake.Apply(start);
            Require(fake.Patches.Count == 1);
        });
        test("Merge exige PR completado, rama configurada y fecha posterior a activación", () =>
        {
            var rule = example.Rules.Single(r => r.On == "pr.merged");
            var now = DateTimeOffset.UtcNow;
            JsonElement Pr(string branch, string status, int minutes) => JsonSerializer.SerializeToElement(new {
                status, targetRefName = "refs/heads/" + branch, closedDate = now.AddMinutes(minutes)
            });
            Require(!WorkflowClient.MatchesMerge(Pr("develop","active",1),rule,now));
            Require(!WorkflowClient.MatchesMerge(Pr("develop","completed",-1),rule,now));
            Require(!WorkflowClient.MatchesMerge(Pr("main","completed",1),rule,now));
            Require(WorkflowClient.MatchesMerge(Pr("develop","completed",1),rule,now));
            var key = "00000000-0000-0000-0000-000000000001%2F00000000-0000-0000-0000-000000000002%2F13";
            var item = JsonSerializer.SerializeToElement(new { relations = new[] { new { rel="ArtifactLink", url="vstfs:///Git/PullRequestId/"+key } } });
            Require(WorkflowClient.PullRequestKeys(item).Single().EndsWith("/13"));
        });
        test("Play, merge, recepción por QA y relectura del merge desde otra PC", () =>
        {
            var fake = new FakeDevOps();
            var started = example.Rules.Single(r => r.On == "timer.started");
            var merged = example.Rules.Single(r => r.On == "pr.merged");
            var received = example.Rules.Single(r => r.On == "manual");
            fake.Apply(started);
            var closed = fake.ChangedAt.AddMinutes(1);
            fake.Apply(merged, mergedAt: closed);
            Require(fake.State == "Resolved" && fake.Iteration == @"Demo\Desarrollo");
            fake.ChangedAt = closed.AddMinutes(5);
            fake.Apply(received, @"QA\Sprint 3");
            fake.Apply(merged, mergedAt: closed);
            Require(fake.Patches.Count == 3 && fake.State == "Active" && fake.Iteration == @"Demo\QA\Sprint 3");
        });
        test("QA cambia sprint y estado en una única actualización", () =>
        {
            var fake = new FakeDevOps { State = "Resolved" };
            fake.Apply(example.Rules.Single(r => r.On == "manual"), "QA/Sprint 3");
            Require(fake.Patches.Count == 1 && fake.Patches[0].GetArrayLength() == 3);
            Require(fake.Patches[0][2].GetProperty("value").GetString() == @"Demo\QA\Sprint 3");
        });
        test("Un flujo alternativo actualiza la etiqueta del padre", () =>
        {
            var custom = WorkflowDefinition.Parse("""{"version":1,"rules":[{"id":"tag","on":"timer.paused","target":"parent","addTag":"Revisar"}]}""");
            var fake = new FakeDevOps();
            fake.Apply(custom.Rules.Single());
            Require(fake.LastTarget == 20 && fake.Patches[0][1].GetProperty("path").GetString() == "/fields/System.Tags");
        });
        test("El editor rechaza condiciones desconocidas en vez de ejecutar la regla", () =>
        {
            try { WorkflowDefinition.Parse("""{"version":1,"rules":[{"id":"x","on":"manual","target":"task","when":{"brnch":"main"},"setState":"X"}]}"""); }
            catch(JsonException) { return; }
            throw new Exception("Se aceptó una condición mal escrita");
        });
    }

    private sealed class FakeDevOps
    {
        internal string State = "New";
        internal string Iteration = @"Demo\Desarrollo";
        internal DateTimeOffset ChangedAt = DateTimeOffset.UtcNow;
        internal readonly List<JsonElement> Patches = new();
        internal int LastTarget;
        internal void Apply(WorkflowRule rule, string? sprint = null, DateTimeOffset? mergedAt = null)
        {
            var client = new WorkflowClient(new SprintSource("org","Demo",@"Demo\Desarrollo"), Send);
            client.ApplyAsync(10, rule, sprint, default, mergedAt).GetAwaiter().GetResult();
        }
        private Task<JsonElement> Send(string url, string method, object? body, CancellationToken token)
        {
            int id = int.Parse(new Uri(url).Segments.Last());
            if (method == "patch")
            {
                LastTarget = id;
                var ops = JsonSerializer.SerializeToElement(body);
                Patches.Add(ops);
                foreach (var op in ops.EnumerateArray())
                    if (op.GetProperty("path").GetString() == "/fields/System.State")
                        State = op.GetProperty("value").GetString()!;
                    else if (op.GetProperty("path").GetString() == "/fields/System.IterationPath")
                        Iteration = op.GetProperty("value").GetString()!;
            }
            return Task.FromResult(JsonSerializer.SerializeToElement(new {
                id, rev = 7, fields = new Dictionary<string,string> {
                    ["System.WorkItemType"] = id == 10 ? "Task" : "User Story", ["System.State"] = State,
                    ["System.IterationPath"] = Iteration, ["System.TeamProject"] = "Demo",
                    ["Microsoft.VSTS.Common.StateChangeDate"] = ChangedAt.ToString("O")
                }, relations = new[] { new { rel = "System.LinkTypes.Hierarchy-Reverse", url = "https://dev.azure.com/org/_apis/wit/workItems/20" } }
            }));
        }
    }
}
