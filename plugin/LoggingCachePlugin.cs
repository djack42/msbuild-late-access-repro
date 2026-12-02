using System;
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
    // with the request MSBuild attributed it to.
    public sealed class LoggingCachePlugin : ProjectCachePluginBase
    {
        private readonly object _lock = new object();
        private StreamWriter _log;

        // REPRO_HANDLER_DELAY_MS: time spent in each HandleFileAccess call, like a plugin under load.
        // MSBuild calls it on the thread that reads the node's sandbox pipe, so reports queue behind it.
        private readonly int _delayMs = int.TryParse(Environment.GetEnvironmentVariable("REPRO_HANDLER_DELAY_MS"), out int delay) ? delay : 0;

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
            _log?.Dispose();
            return Task.CompletedTask;
        }

        public override void HandleFileAccess(FileAccessContext fileAccessContext, FileAccessData fileAccessData)
        {
            if (_delayMs > 0)
            {
                Thread.Sleep(_delayMs);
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
