using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FinestSteelCalculator.App.Wpf.Services;

/// <summary>A stand-in for tools\step_import\worker.py (coming in 2.7.27): the test executable itself, started as a child process with
/// <see cref="Flag"/>, speaks the worker's protocol (request.json in; progress.json, results.jsonl and response.json out) without
/// Python or OpenCascade. The "STEP file" the service is given is a small text file that tells the stub what to do with it:
/// <list type="bullet">
/// <item>a JSON object - the result line of that file (the real worker's output of a fixture, tests\Step.Import\Golden);</item>
/// <item><c>CRASH</c> - the process dies with 0xC0000005 while working on the file; <c>HANG</c> - it never finishes the file;</item>
/// <item><c>FAIL</c> - a failed-file line; <c>GARBAGE</c> - an unreadable line first, then the valid line; <c>NOLINE</c> - no line at all;</item>
/// <item><c>SLOW:&lt;ms&gt;</c> - works that long, then answers an empty file.</item>
/// </list>
/// Scenario words in the arguments before the request path: <c>global:&lt;code&gt;</c> or <c>global:&lt;code&gt;=&lt;error text&gt;</c> (answer with a global error, exit 1),
/// <c>silent-exit:&lt;n&gt;</c> (exit before the first file without any answer), <c>start-hang</c> (never reach the first file).
/// The stub writes its process id to <c>stub.pid</c> next to request.json, so a test can prove that it was ended.</summary>
public static class StepStubWorker
{
    public const string Flag = "--step-stub-worker";

    /// <summary>The command that starts this executable as the stub (dotnet.exe + dll when the host is dotnet, else the apphost).</summary>
    public static StepWorkerCommand Command(params string[] scenario)
    {
        string host = Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
        var arguments = new List<string>();
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            arguments.Add(System.Reflection.Assembly.GetEntryAssembly()!.Location);
        arguments.Add(Flag);
        arguments.AddRange(scenario);
        return new StepWorkerCommand(host, arguments);
    }

    public static int Run(string[] args)
    {
        var words = args.Skip(1).ToList();
        string responsePath = words[^1], requestPath = words[^2];
        words.RemoveRange(words.Count - 2, 2);
        string dir = Path.GetDirectoryName(Path.GetFullPath(requestPath))!;
        File.WriteAllText(Path.Combine(dir, "stub.pid"), Environment.ProcessId.ToString());
        foreach (string word in words)
        {
            if (word.StartsWith("global:", StringComparison.Ordinal))
            {
                // global:<code> or global:<code>=<the worker's error text>
                string spec = word[7..];
                int eq = spec.IndexOf('=');
                string code = eq < 0 ? spec : spec[..eq], error = eq < 0 ? "stub: " + spec : spec[(eq + 1)..];
                File.WriteAllText(responsePath, JsonSerializer.Serialize(new { error, code }));
                return 1;
            }
            if (word.StartsWith("silent-exit:", StringComparison.Ordinal)) return int.Parse(word[12..]);
            if (word == "start-hang") Thread.Sleep(Timeout.Infinite);
        }

        var request = JsonNode.Parse(File.ReadAllText(requestPath, Encoding.UTF8))!;
        var inputs = request["inputs"]!.AsArray();
        string results = (string?)request["results"] ?? Path.Combine(dir, "results.jsonl");
        string progress = (string?)request["progress"] ?? Path.Combine(dir, "progress.json");
        var clock = Stopwatch.StartNew();
        var summary = new JsonArray();
        for (int n = 0; n < inputs.Count; n++)
        {
            string id = (string)inputs[n]!["id"]!, path = (string)inputs[n]!["path"]!;
            WriteAtomic(progress, new JsonObject { ["done"] = n, ["total"] = inputs.Count, ["current"] = id, ["started"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
            string text = File.ReadAllText(path, Encoding.UTF8).Trim();
            if (text == "CRASH") Environment.Exit(unchecked((int)0xC0000005));
            if (text == "HANG") Thread.Sleep(Timeout.Infinite);
            if (text.StartsWith("SLOW:", StringComparison.Ordinal)) Thread.Sleep(int.Parse(text[5..]));
            string line;
            bool ok = true;
            if (text == "NOLINE") continue;
            if (text == "FAIL") { line = new JsonObject { ["id"] = id, ["ok"] = false, ["error"] = "stub: unreadable STEP" }.ToJsonString(); ok = false; }
            else if (text.StartsWith('{'))
            {
                var node = JsonNode.Parse(text)!.AsObject();
                node["id"] = id;
                line = node.ToJsonString();
            }
            else line = new JsonObject { ["id"] = id, ["ok"] = true, ["parts"] = new JsonArray() }.ToJsonString();
            using (var writer = new StreamWriter(results, append: true, new UTF8Encoding(false)))
            {
                if (text == "GARBAGE") writer.Write("this is { not json\n");
                writer.Write(line + "\n");
            }
            summary.Add(new JsonObject { ["id"] = id, ["ok"] = ok });
        }
        WriteAtomic(progress, new JsonObject { ["done"] = inputs.Count, ["total"] = inputs.Count, ["current"] = null, ["started"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
        WriteAtomic(responsePath, new JsonObject
        {
            ["schema"] = 1,
            ["engine"] = new JsonObject { ["name"] = "stub", ["version"] = "1", ["ocp"] = "0", ["python"] = "0", ["numpy"] = "0" },
            ["elapsed_s"] = clock.Elapsed.TotalSeconds, ["done"] = inputs.Count, ["total"] = inputs.Count, ["cancelled"] = false, ["files"] = summary,
        });
        return 0;
    }

    /// <summary>Replaces the file like the real worker (write .tmp, replace); a reader that has the old file open can make the replace fail
    /// for a moment (Windows), so it is retried and finally given up quietly: progress.json is advisory.</summary>
    private static void WriteAtomic(string path, JsonNode node)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, node.ToJsonString(), new UTF8Encoding(false));
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try { File.Move(temp, path, overwrite: true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(20 * (attempt + 1)); }
        }
    }
}
