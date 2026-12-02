using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Build.Execution;
using Microsoft.Build.Experimental.FileAccess;
using Microsoft.Build.FileSystem;
using Microsoft.Build.Framework;
using Microsoft.Build.ProjectCache;

namespace LateAccessRepro
{
    // Never a cache hit. Logs, in order, each project finish and each reported file access
    // with the request MSBuild attributed it to. Keeps logging after EndBuildAsync ("END"),
    // to show the reports MSBuild still delivers after the end of the build.
    public sealed class LoggingCachePlugin : ProjectCachePluginBase
    {
        private readonly object _lock = new object();
        private StreamWriter _log;

        // REPRO_HANDLER_DELAY_US: time spent in each HandleFileAccess call, in microseconds, like a plugin under load.
        // MSBuild calls it on the thread that reads the node's sandbox pipe, so reports queue behind it.
        // A busy wait: Thread.Sleep(1) waits ~15 ms on Windows.
        private readonly long _delayTicks =
            long.TryParse(Environment.GetEnvironmentVariable("REPRO_HANDLER_DELAY_US"), out long delay) ? delay * Stopwatch.Frequency / 1_000_000 : 0;

        public override Task BeginBuildAsync(CacheContext context, PluginLoggerBase logger, CancellationToken cancellationToken)
        {
            string path = Environment.GetEnvironmentVariable("REPRO_LOG") ?? "attribution.log";
            _log = new StreamWriter(path, append: false) { AutoFlush = true };
            return Task.CompletedTask;
        }

        public override Task<CacheResult> GetCacheResultAsync(BuildRequestData buildRequest, PluginLoggerBase logger, CancellationToken cancellationToken)
            => Task.FromResult(CacheResult.IndicateNonCacheHit(CacheResultType.CacheMiss));

        public override Task EndBuildAsync(PluginLoggerBase logger, CancellationToken cancellationToken)
        {
            Write("END");
            return Task.CompletedTask;
        }

        public override void HandleFileAccess(FileAccessContext fileAccessContext, FileAccessData fileAccessData)
        {
            if (_delayTicks > 0)
            {
                long start = Stopwatch.GetTimestamp();
                while (Stopwatch.GetTimestamp() - start < _delayTicks)
                {
                }
            }

            Write($"ACCESS   {Describe(fileAccessContext)} {fileAccessData.RequestedAccess} pid={fileAccessData.ProcessId} {fileAccessData.Path}");
        }

        public override Task HandleProjectFinishedAsync(FileAccessContext fileAccessContext, BuildResult buildResult, PluginLoggerBase logger, CancellationToken cancellationToken)
        {
            Write($"FINISHED {Describe(fileAccessContext)}");
            return Task.CompletedTask;
        }

        private static string Describe(FileAccessContext context)
            => $"{Path.GetFileName(context.ProjectFullPath)} [{string.Join(";", context.Targets)}]";

        private void Write(string line)
        {
            lock (_lock)
            {
                _log?.WriteLine($"{DateTime.UtcNow:HH:mm:ss.fffffff} {line}");
            }
        }
    }
}
