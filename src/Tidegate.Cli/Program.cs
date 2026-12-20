using System.Text;
using System.Text.Json;
using Tidegate.Core;
using Tidegate.Platform;

Console.OutputEncoding = new UTF8Encoding(false);
const string help = """
    tidegate snapshot|watch [--all] [--search NAME] [--json]
    tidegate limits [--json]
    tidegate set NAME DOWN_KB/s UP_KB/s
    tidegate remove NAME
    tidegate apply
    tidegate clear (macOS)
    tidegate --help | --version

    snapshot 顯示一次，watch 持續觀測。--all 包含閒置程式。
    set 只儲存設定，單一方向不限速請填 -。apply 在前景套用，Ctrl+C 停止。
    """;
if (args is [] or ["--help"] or ["-h"])
{
    Console.WriteLine(help);
    return 0;
}
if (args is ["--version"])
{
    Console.WriteLine(typeof(Program).Assembly.GetName().Version!.ToString(3));
    return 0;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

try
{
    var store = new JsonLimitStore(Environment.GetEnvironmentVariable("TIDEGATE_HOME"));
    var limits = args is not ["clear"] && File.Exists(store.FilePath)
        ? LimitCatalog.FromJson(File.ReadAllText(store.FilePath))
        : new LimitCatalog();

    switch (args)
    {
        case ["limits", "--json"]:
            Console.WriteLine(JsonSerializer.Serialize(limits.Rules));
            return 0;
        case ["limits"]:
            Console.WriteLine("DOWN\tUP\tAPP");
            foreach (var rule in limits.Rules)
                Console.WriteLine($"{Cap(rule.DownloadBytesPerSecond)}\t{Cap(rule.UploadBytesPerSecond)}\t{TerminalText.Clean(rule.AppName)}");
            return 0;
        case ["remove", var name] when !string.IsNullOrWhiteSpace(name):
            limits.Set(name, null, null);
            store.Save(limits);
            return 0;
        case ["set", var app, var down, var up] when !string.IsNullOrWhiteSpace(app):
            if (!ParseCap(down, out var download) || !ParseCap(up, out var upload)
                || (download == null && upload == null))
                return Usage("請至少指定一個方向的上限，範圍為 1 到 10000000 KB/s。");
            limits.Set(app, download, upload);
            store.Save(limits);
            return 0;
        case ["snapshot" or "watch", ..]:
        case ["apply"]:
        case ["clear"] when OperatingSystem.IsMacOS():
            return await MonitorAsync(args, store, limits, stop.Token);
        default:
            return Usage(help);
    }
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    return 130;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static int Usage(string message)
{
    Console.Error.WriteLine(message);
    return 2;
}

static string Cap(double? value) => value is double rate ? RateText.Format(rate) : "-";

static bool ParseCap(string text, out double? value)
{
    value = null;
    return text == "-" || (!string.IsNullOrWhiteSpace(text)
        && RateText.TryParseKilobytes(text, out value, out _));
}

static async Task<int> MonitorAsync(string[] args, JsonLimitStore store, LimitCatalog limits, CancellationToken token)
{
    var board = new TrafficBoard(limits);
    var json = false;
    for (var i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--all": board.WithHideIdle(false); break;
            case "--json": json = true; break;
            case "--search" when i + 1 < args.Length && !args[i + 1].StartsWith("--"):
                board.WithSearch(args[++i]);
                break;
            default: return Usage(help);
        }
    }

    var apply = args[0] == "apply";
    if (apply && limits.Rules.Count == 0)
        return Usage("沒有已儲存的上限。請先執行 set。");

    var platform = PlatformServices.Create(store.DirectoryPath);
    using var traffic = platform.Traffic as IDisposable;
    if (platform.Capabilities.RequiresElevation && !platform.Elevation.IsElevated)
        throw new InvalidOperationException("請以系統管理員身分開啟 CMD 或 PowerShell。");
    if (args[0] == "clear")
        return Report(await platform.Gateway.ClearAsync(token));

    var active = false;
    try
    {
        await foreach (var sample in platform.Traffic.WatchAsync(token))
        {
            var at = DateTimeOffset.UtcNow;
            var processes = await platform.Catalog.ProcessesAsync(token);
            var state = board.Ingest(sample, processes, at);
            if (!state.HasSample) continue;
            if (!apply)
            {
                Print(state, at, json);
                if (args[0] == "snapshot") return 0;
                continue;
            }

            var apps = board.LimitedApps();
            var ids = apps.SelectMany(a => a.ProcessIds).Where(id => id > 0).Distinct().ToArray();
            IReadOnlyList<FlowSocket> sockets = OperatingSystem.IsMacOS() && ids.Length > 0
                ? await platform.Connections.LookupAsync(ids, token) : [];
            var plan = platform.Planner.Build(apps, sockets, ProcessTable.CommandPaths(processes));
            if (active)
                platform.Gateway.Stage(plan);
            else
            {
                token.ThrowIfCancellationRequested();
                var result = await platform.Gateway.ApplyAsync(plan, CancellationToken.None);
                active = result.Applied;
                if (Report(result) != 0) return 1;
                Console.Error.WriteLine("按 Ctrl+C 停止限速。");
            }
        }
        token.ThrowIfCancellationRequested();
        throw new IOException("流量來源已中斷。");
    }
    finally
    {
        if (active)
        {
            platform.Gateway.StopTracking();
            var result = await platform.Gateway.ClearAsync(CancellationToken.None);
            if (!result.Applied) throw new IOException(result.Message);
        }
    }
}

static int Report(LimitApplyResult result)
{
    Console.Error.WriteLine(result.Message);
    return result.Applied ? 0 : 1;
}

static void Print(TrafficBoardState state, DateTimeOffset at, bool json)
{
    if (json)
    {
        var rows = state.Rows.Select(r => new { r.Name, r.ProcessIds, r.DownloadBytesPerSecond, r.UploadBytesPerSecond });
        Console.WriteLine(JsonSerializer.Serialize(new { at, rows }));
        return;
    }

    Console.WriteLine($"{at.ToLocalTime():HH:mm:ss}  DOWN\tUP\tAPP");
    foreach (var r in state.Rows)
        Console.WriteLine($"{RateText.Format(r.DownloadBytesPerSecond)}\t{RateText.Format(r.UploadBytesPerSecond)}\t{TerminalText.Clean(r.Name)}");
}
