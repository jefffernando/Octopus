namespace EnCurso;
internal static class SelfTests
{
    public static int Run(string report)
    {
        var lines = new List<string>(); int failed = 0;
        void Test(string name, Action action) { try { action(); lines.Add("PASS: " + name); } catch(Exception e) { lines.Add("FAIL: " + name + " — " + e.Message); failed++; } }
        void Assert(bool ok, string reason = "Resultado incorrecto") { if (!ok) throw new Exception(reason); }
        var now = new DateTimeOffset(2026,11,13,12,0,0,TimeSpan.Zero);
        Test("Tareas simultáneas e independientes", () => { var a=TaskEntry.Create("A",now,20); var b=TaskEntry.Create("B",now.AddMinutes(5),20); Assert(a.ElapsedSeconds(now.AddMinutes(10))==600 && b.ElapsedSeconds(now.AddMinutes(10))==300); });
        Test("Las pausas no cuentan y reanudar crea intervalos", () => { var a=TaskEntry.Create("A",now,20); a.Pause(now.AddMinutes(5)); Assert(a.ElapsedSeconds(now.AddMinutes(20))==300); a.Resume(now.AddMinutes(20)); Assert(a.ElapsedSeconds(now.AddMinutes(25))==600 && a.Segments.Count==2); });
        Test("Pausar/reanudar repetido no duplica intervalos", () => { var a=TaskEntry.Create("A",now,20); a.Resume(now); a.Pause(now.AddMinutes(1)); a.Pause(now.AddMinutes(2)); a.Resume(now.AddMinutes(3)); a.Resume(now.AddMinutes(4)); Assert(a.Segments.Count==2 && a.ElapsedSeconds(now.AddMinutes(5))==180); });
        Test("Umbral exacto y aviso una sola vez", () => { var a=TaskEntry.Create("A",now,20); Assert(!a.IsDue(now.AddSeconds(1199))); Assert(a.IsDue(now.AddMinutes(20))); a.AlertDelivered=true; Assert(!a.IsDue(now.AddMinutes(60))); });
        Test("No se notifica una tarea pausada", () => { var a=TaskEntry.Create("A",now,1); a.Pause(now.AddMinutes(2)); Assert(!a.IsDue(now.AddHours(1))); });
        Test("Posponer cuenta diez minutos adicionales de actividad", () => { var a=TaskEntry.Create("A",now,20); a.AlertDelivered=true; a.Snooze(now.AddMinutes(21),10); Assert(!a.IsDue(now.AddMinutes(30)) && a.IsDue(now.AddMinutes(31))); });
        Test("Cambiar umbral vuelve a evaluar el aviso", () => { var a=TaskEntry.Create("A",now,20); a.AlertDelivered=true; a.SetThreshold(5); Assert(a.IsDue(now.AddMinutes(6))); });
        Test("Completar congela el total y bloquea avisos", () => { var a=TaskEntry.Create("A",now,1); a.Complete(now.AddMinutes(3)); Assert(!a.Running && !a.IsDue(now.AddHours(1)) && a.ElapsedSeconds(now.AddHours(1))==180); });
        Test("Reabrir conserva el total anterior sin contar el cierre", () => { var a=TaskEntry.Create("A",now,20); a.Complete(now.AddMinutes(3)); a.Reopen(now.AddHours(1)); Assert(a.ElapsedSeconds(now.AddMinutes(62))==300 && a.Running); });
        Test("Duraciones mayores a 24 horas", () => Assert(TaskEntry.Duration(90061)=="25:01:01"));
        Test("Cambio de zona horaria no cambia duración", () => { var a=TaskEntry.Create("A",now.ToOffset(TimeSpan.FromHours(-3)),20); Assert(a.ElapsedSeconds(now.AddHours(1).ToOffset(TimeSpan.FromHours(1)))==3600); });
        Test("Ajuste del reloj hacia atrás no produce tiempos negativos", () => Assert(TaskEntry.Create("A",now,20).ElapsedSeconds(now.AddMinutes(-5))==0));
        Test("Atajos válidos e inválidos", () => { Assert(Hotkey.TryParse("Ctrl+Alt+Space",out var a)); Assert(Hotkey.TryParse("Ctrl+Alt+Espacio",out var b) && a==b); Assert(Hotkey.TryParse("Ctrl+Shift+F8",out _)); Assert(!Hotkey.TryParse("N",out _) && !Hotkey.TryParse("Ctrl+Nada",out _)); });
        Test("CSV protege fórmulas y escapa comillas", () => { var csv=MainWindow.Csv(new[]{TaskEntry.Create("=CMD(\"x\")",now,20)},now); Assert(csv.Contains("'=CMD(") && csv.Contains("\"\"x\"\"")); });
        string testRoot=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!,"test-data-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(testRoot);
        Test("Persistencia de intervalos y continuación tras reinicio", () => { var s=new StateStore(Path.Combine(testRoot,"roundtrip")); var state=new AppState(); var a=TaskEntry.Create("Árbol y revisión",now,20); state.Tasks.Add(a); s.Save(state); var restored=s.Load().Tasks.Single(); Assert(restored.Title==a.Title && restored.ElapsedSeconds(now.AddHours(2))==7200); });
        Test("Importación de sprint: @Me, lotes y títulos, sin iniciar relojes ni duplicar historial", () =>
        {
            var source = new SprintSource("https://dev.azure.com/Example/", "Proyecto A", @"Proyecto A\Equipo\Sprint d'été");
            var requests = new List<string>();
            var ids = Enumerable.Range(1000, 201).ToArray();
            System.Threading.Tasks.Task<JsonElement> Reply(string url, object body, System.Threading.CancellationToken token)
            {
                Assert(url.StartsWith("https://dev.azure.com/example/Proyecto%20A/_apis/wit/"));
                var json = JsonSerializer.SerializeToElement(body);
                requests.Add(url);
                if (url.Contains("/wiql?"))
                {
                    var query = json.GetProperty("query").GetString()!;
                    Assert(query.Contains("[System.AssignedTo] = @Me") && query.Contains("[System.TeamProject] = @project") &&
                        query.Contains("[System.WorkItemType] = 'Task'") && query.Contains($"[System.IterationPath] = \"{source.Iteration}\""));
                    return System.Threading.Tasks.Task.FromResult(JsonSerializer.SerializeToElement(new { workItems = ids.Select(id => new { id }) }));
                }
                var batch = json.GetProperty("ids").EnumerateArray().Select(e => e.GetInt32()).ToList();
                Assert(batch.Count == (requests.Count == 2 ? 200 : 1));
                return System.Threading.Tasks.Task.FromResult(JsonSerializer.SerializeToElement(new {
                    value = batch.AsEnumerable().Reverse().Select(id => new { id, fields = new Dictionary<string,string> { ["System.Title"] = "Revisión" } })
                }));
            }
            var items = SprintImport.FetchAsync(source, default, Reply).GetAwaiter().GetResult();
            Assert(items.Select(i => i.Id).SequenceEqual(ids) && requests.Count == 3);
            var local = new StateStore(Path.Combine(testRoot, "sprint"));
            var data = new AppState();
            data.Settings.Sprint = source.Normalize();
            data.Tasks.AddRange(SprintImport.NewTasks(data, source, items, now));
            Assert(data.Tasks.Count == 201 && data.Tasks.All(t => !t.Running && t.ElapsedSeconds(now) == 0));
            data.Tasks[0].Resume(now); data.Tasks[1].Complete(now);
            local.Save(data);
            var restored = local.Load();
            Assert(restored.Settings.Sprint == source.Normalize() && SprintImport.NewTasks(restored, source, items, now).Count == 0);
            Assert(restored.Tasks[0].Running && restored.Tasks[1].CompletedUtc.HasValue && restored.Tasks[0].Title == "#1000 Revisión");
        });
        Test("Sprint vacío no consulta detalles", () =>
        {
            int calls = 0;
            var items = SprintImport.FetchAsync(new SprintSource("org", "Demo", @"Demo\Sprint 1"), default, (_, _, _) => {
                calls++;
                return System.Threading.Tasks.Task.FromResult(JsonSerializer.SerializeToElement(new { workItems = Array.Empty<object>() }));
            }).GetAwaiter().GetResult();
            Assert(calls == 1 && items.Count == 0);
        });
        Test("Selector de sprint conserva la jerarquía del proyecto y normaliza las barras", () =>
        {
            var root = JsonSerializer.SerializeToElement(new { name = "Mi proyecto", children = new[] {
                new { name = "Equipo", children = new[] { new { name = "Sprint 1" } } }
            } });
            var paths = SprintImport.IterationPaths(root);
            Assert(paths.SequenceEqual(new[] { @"Mi proyecto\Equipo", @"Mi proyecto\Equipo\Sprint 1" }));
            foreach (var input in new[] { paths[1], "Equipo/Sprint 1", "/Mi proyecto/Equipo/Sprint 1/" })
                Assert(new SprintSource("org", "Mi proyecto", input).Normalize().Iteration == paths[1]);
        });
        Test("Error de importación identifica operación y conserva código de Azure", () =>
        {
            var message = AzureCli.DescribeError("ERROR: TF51011: iteration path does not exist", "Buscar tareas asignadas", 1);
            Assert(message.Contains("TF51011") && message.Contains("Buscar sprints") && message.Contains("Buscar tareas asignadas"));
            Assert(AzureCli.DescribeError("401 Unauthorized", "Consultar sprints", 1).Contains("az login"));
        });
        Test("Pausa persiste al reiniciar", () => { var s=new StateStore(Path.Combine(testRoot,"paused")); var state=new AppState(); var a=TaskEntry.Create("A",now,20); a.Pause(now.AddMinutes(1)); state.Tasks.Add(a); s.Save(state); Assert(!s.Load().Tasks[0].Running && s.Load().Tasks[0].ElapsedSeconds(now.AddDays(1))==60); });
        Test("Aviso emitido persiste y no se repite al reiniciar", () => { var s=new StateStore(Path.Combine(testRoot,"alert")); var state=new AppState(); var a=TaskEntry.Create("A",now,1); a.AlertDelivered=true; state.Tasks.Add(a); s.Save(state); Assert(!s.Load().Tasks[0].IsDue(now.AddHours(1))); });
        Test("Recuperación desde copia de seguridad sin perder el archivo dañado", () => { var s=new StateStore(Path.Combine(testRoot,"recovery")); var state=new AppState(); state.Tasks.Add(TaskEntry.Create("A",now,20)); s.Save(state); state.Tasks.Add(TaskEntry.Create("B",now,20)); s.Save(state); File.WriteAllText(s.FilePath,"{broken"); var result=s.Load(); Assert(result.Tasks.Count==1 && s.LoadWarning!=null && Directory.GetFiles(Path.GetDirectoryName(s.FilePath)!,"*.damaged-*").Length==1); s.Save(result); Assert(s.Load().Tasks.Count==1); });
        Test("Archivo dañado sin backup no se reemplaza por datos vacíos", () => { var s=new StateStore(Path.Combine(testRoot,"corrupt")); File.WriteAllText(s.FilePath,"broken"); bool threw=false; try {s.Load();} catch(InvalidDataException){threw=true;} Assert(threw && File.ReadAllText(s.FilePath)=="broken"); });
        Test("Versión desconocida rechazada", () => { bool threw=false; try {new AppState{Version=2}.Validate();}catch(InvalidDataException){threw=true;} Assert(threw); });
        Test("Intervalos superpuestos rechazados", () => { var state=new AppState(); var a=TaskEntry.Create("A",now,20); a.Pause(now.AddMinutes(5)); a.Segments.Add(new TimeSegment{StartUtc=now.AddMinutes(1)}); state.Tasks.Add(a); bool threw=false; try{state.Validate();}catch(InvalidDataException){threw=true;} Assert(threw); });
        WorkflowTests.Run(Test, testRoot);
        lines.Add($"{lines.Count-failed} passed; {failed} failed"); Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report))!); File.WriteAllLines(report,lines); return failed==0?0:1;
    }
}
