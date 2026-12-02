# `-reportfileaccesses`: file accesses reported under the wrong request, or dropped

Repro for dotnet/msbuild#15741 and dotnet/msbuild#15742: with `-graph -reportfileaccesses`, a file access made while request Q runs on a node can be reported to project cache plugins under another request, or not at all, when Q blocks on another project.

## What it does

`repro.ps1` builds `plugin\LoggingCachePlugin.csproj`, a project cache plugin that is never a hit. It logs, in order:
- each `HandleFileAccess` with the request it receives;
- each `HandleProjectFinishedAsync`;
- `EndBuildAsync`, as `END`.

It then builds `repro\Q.proj` with `-graph -reportfileaccesses -m:<NodeCount>`:

- `P.proj` and `S.proj` build first, as graph dependencies of `Q.proj`.
- `Q.proj` runs `type files\*.txt`: 3,000 files, so 6,000 accesses (an enumeration probe and a read per file), all made by Q's `type` process.
- Then Q calls the MSBuild task on P or S (`-BlockOn`) for a target that project has not built, `Extra`, which runs `ping` for about 3 s. Q blocks, and the new request runs on the node that built that project.
- `-HandlerDelayUs` makes the plugin spend that long in each `HandleFileAccess` call (a busy wait), as a plugin does under load. MSBuild calls it on the thread that reads the node's sandbox pipe, so reports queue behind it.

For each run, the script prints:
- the 6,000 accesses, by the request they were reported under;
- how many were never reported (`dropped`);
- the reports delivered after `END`;
- the node of each request, from the build log.

```powershell
.\repro.ps1 -Runs 10 -BlockOn P -NodeCount 1 -HandlerDelayUs 5000
.\repro.ps1 -Runs 10 -BlockOn S -NodeCount 2 -HandlerDelayUs 5000
```

## Results

MSBuild 18.12.3.55912 (Visual Studio 2026, .NET Framework, x64), Windows 11, full output in `sweep-results.txt`:

| Setup | Delay | Runs | Q's accesses |
|---|---|---|---|
| `-m:1`, Q blocks on P | 0 | 20 | all reported under Q |
| `-m:1`, Q blocks on P | 2 ms | 10 | 9 runs: 2–3 reported under `P.proj [Extra]` |
| `-m:1`, Q blocks on P | 5 ms | 10 | 10 runs: 2–5 reported under `P.proj [Extra]` |
| `-m:2`, Q blocks on S | 0 | 20 | all reported under Q |
| `-m:2`, Q blocks on S, `S [Extra]` on Q's node | 2–5 ms | 10 | 10 runs: 1–5 reported under `S.proj [Extra]` |
| `-m:2`, Q blocks on S, `S [Extra]` on the other node | 2–5 ms | 10 | 10 runs: 2–5 never reported |

The misattributed accesses are the last ones of the `type` process. For example (`-m:1`):

```
ACCESS   Q.proj [Build] Read pid=3448 <repo>\repro\files\f996.txt
ACCESS   P.proj [Extra] EnumerationProbe pid=3448 <repo>\repro\files\f997.txt
ACCESS   P.proj [Extra] Read pid=3448 <repo>\repro\files\f997.txt
...
ACCESS   P.proj [Extra] Read pid=3448 <repo>\repro\files\f999.txt
```

P's own build had finished (`HandleProjectFinishedAsync`) before Q started. Without a delay, the window is narrower but not closed: in a large build, a busy plugin or a busy machine makes the reports queue the same way.

In 2 runs with a 5 ms delay, a report reached `HandleFileAccess` after `EndBuildAsync` (`reports after END=1`). With a slower handler (~15 ms per call), one run called `HandleFileAccess` after `EndBuildAsync` had closed the plugin's log, and the build process crashed.
