using System.Diagnostics;
using Tidegate.Core;

namespace Tidegate.Core.Tests;

public class MacLimitScriptTests
{
    [Theory]
    [InlineData("loaded", "已套用")]
    [InlineData("numbered", "已套用")]
    [InlineData("empty", "未讀到")]
    [InlineData("query-error", "無法讀取潮閘")]
    [InlineData("main-error", "無法讀取主規則集")]
    [InlineData("missing-anchor", "缺少")]
    [InlineData("bootstrap", "已套用")]
    [InlineData("reload-missing", "仍無法確認")]
    [InlineData("rejected", "拒絕載入")]
    [InlineData("idle", "等待")]
    public async Task Helper_checks_the_dummynet_ruleset(string scenario, string expected)
    {
        if (!OperatingSystem.IsMacOS())
            return;

        var directory = Directory.CreateTempSubdirectory("Tidegate test ");
        try
        {
            var path = directory.FullName;
            var script = LimitScript.BuildApply(path, Path.Combine(path, "pf.token"));
            // 只執行產生的背景腳本，不啟動提權流程或常駐程序。
            var begin = script.IndexOf("#!/bin/bash", 1, StringComparison.Ordinal);
            var end = script.IndexOf("\nEND\n", StringComparison.Ordinal);
            var helper = script[begin..end]
                .Replace("/sbin/pfctl", "test_pfctl")
                .Replace("/usr/sbin/dnctl", "true")
                .Replace("/bin/sleep 1", "break");

            var plan = LimitPlanner.Build(
                [new LimitedApp("Test", 1, [7], 1000, 2000)],
                [new FlowSocket(7, "tcp", "192.0.2.1", 50000, "198.51.100.2", 443)]);
            var idle = scenario == "idle";
            File.WriteAllLines(Path.Combine(path, "rules.pf"), idle ? [] : plan.Rules);
            File.WriteAllLines(Path.Combine(path, "pipes.txt"), idle ? [] : plan.Pipes.Select(LimitScript.FormatPipeLine));
            File.WriteAllText(Path.Combine(path, "helper.on"), "");

            var start = new ProcessStartInfo("/bin/bash")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                ArgumentList = { "-c", Pfctl + "\n" + helper, "helper", path },
                Environment = { ["SCENARIO"] = scenario },
            };
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            var status = File.ReadAllText(Path.Combine(path, "live.status"));
            var log = File.ReadAllText(Path.Combine(path, "helper.log"));
            Assert.True(status.Contains(expected, StringComparison.Ordinal), status + log);
            Assert.DoesNotContain("unexpected:", log);
            if (scenario == "loaded" && Environment.GetEnvironmentVariable("TIDEGATE_TEST_PF") == "1")
                Assert.Contains("pfctl: verified test anchor", log);
            if (expected == "已套用")
                Assert.Contains("錨點內規則數：2", log);
            if (scenario != "idle" && expected != "已套用")
                Assert.False(File.Exists(Path.Combine(path, "helper.on")));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private const string Pfctl = """
        # 只有 macOS 發佈工作會啟用。使用主規則集未引用的臨時錨點，
        # 不啟用 pf、不動主規則集，也不配置實際管線。
        anchor=""
        if [[ "$SCENARIO" == loaded && "${TIDEGATE_TEST_PF:-}" == 1 ]]; then
          anchor="tidegate-test-$$"
          trap 'sudo -n /sbin/pfctl -a "$anchor" -F dummynet && echo "pfctl: verified test anchor"' EXIT
        fi
        test_pfctl() {
          if [[ -n "$anchor" && "$1" == -a && "$2" == com.apple/tidegate ]]; then
            shift 2
            sudo -n /sbin/pfctl -a "$anchor" "$@"
            return
          fi
          case "$*" in
            "-s info") echo 'Status: Enabled' ;;
            "-s nat") return 0 ;;
            "-s rules")
              [[ "$SCENARIO" == bootstrap || "$SCENARIO" == reload-missing ]] && return 0
              echo 'anchor "com.apple/*" all' ;;
            "-f /etc/pf.conf")
              if [[ "$SCENARIO" == bootstrap || "$SCENARIO" == reload-missing ]]; then
                touch "$DIR/reloaded"
              else
                echo "unexpected: $*" >> "$DIR/helper.log"; return 1
              fi ;;
            "-s dummynet")
              [[ "$SCENARIO" == main-error ]] && return 1
              [[ "$SCENARIO" == missing-anchor || "$SCENARIO" == reload-missing ]] && return 0
              [[ "$SCENARIO" == bootstrap && ! -f "$DIR/reloaded" ]] && return 0
              echo 'dummynet-anchor "com.apple/*" all' ;;
            "-a com.apple/tidegate -f $RULES")
              [[ "$SCENARIO" == rejected ]] && return 1
              /sbin/pfctl -n -f "$RULES" ;;
            "-a com.apple/tidegate -sr") return 0 ;;
            "-a com.apple/tidegate -s dummynet")
              case "$SCENARIO" in
                query-error) echo 'dummynet out all pipe 2001'; return 1 ;;
                empty) echo 'dummynet-anchor "other" all' ;;
                numbered) sed 's/^/  @1 /' "$RULES" ;;
                *) /sbin/pfctl -nv -f "$RULES" ;;
              esac ;;
            *) echo "unexpected: $*" >> "$DIR/helper.log"; return 1 ;;
          esac
        }
        """;
}
