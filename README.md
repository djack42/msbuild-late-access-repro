# File accesses attributed to the wrong request with `-reportfileaccesses`

Repro for an MSBuild issue: with `-graph -reportfileaccesses`, a file access made while request Q runs on a node can be reported to project cache plugins as made by another request, here a later request for project P, which had already finished.

## Run

Windows, Visual Studio 2026 (MSBuild 18.x, .NET Framework):

```powershell
.\repro.ps1 -Runs 3 -HandlerDelayMs 5
```

`repro.ps1` builds `plugin\LoggingCachePlugin.csproj` (a project cache plugin that is never a hit and logs each `HandleFileAccess` with the request it gets, and each `HandleProjectFinishedAsync`), then builds `repro\Q.proj` with `-graph -reportfileaccesses -m:1`:

- `P.proj` builds first (graph dependency of Q), then its `HandleProjectFinishedAsync` runs.
- `Q.proj` runs `type files\*.txt` (3,000 files), then calls the MSBuild task on `P.proj` for its `Extra` target. Q blocks, and the node runs a new request for P's configuration.

Every read of `files\*.txt` is made by Q's `type` process, so every one should be attributed to `Q.proj [Build]`.

## Result (MSBuild 18.12.3)

```
run 1: reads of files\*.txt by attributed request: P.proj [Extra]=6, Q.proj [Build]=5994 (of 6000); finished in order: P.proj [Build], Q.proj [Build]
run 2: reads of files\*.txt by attributed request: P.proj [Extra]=3, Q.proj [Build]=5997 (of 6000); finished in order: P.proj [Build], Q.proj [Build]
```

The last reads of the `type` process (pid 3448 below) go to `P.proj [Extra]`:

```
01:48:39.5177371 ACCESS   Q.proj [Build] Read pid=3448 <repo>\repro\files\f996.txt
01:48:39.5328845 ACCESS   P.proj [Extra] EnumerationProbe pid=3448 <repo>\repro\files\f997.txt
01:48:39.5481608 ACCESS   P.proj [Extra] Read pid=3448 <repo>\repro\files\f997.txt
...
01:48:39.6101440 ACCESS   P.proj [Extra] Read pid=3448 <repo>\repro\files\f999.txt
```

`-HandlerDelayMs` makes the plugin spend that long in each `HandleFileAccess`, as a real plugin does under load. With `-HandlerDelayMs 0`, 5 runs out of 5 attribute all reads to Q on this machine: the window is narrower, not closed.
