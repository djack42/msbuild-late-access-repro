param(
    [int]$Runs = 1,
    [int]$NodeCount = 1,
    # The project Q blocks on: P or S. P and S are independent; with -m:2 they may build on different nodes.
    [ValidateSet("P", "S")] [string]$BlockOn = "P",
    # Time the plugin spends in each HandleFileAccess call, in microseconds, like a plugin under load.
    [int]$HandlerDelayUs = 0,
    [int]$TimeoutSeconds = 180,
    [string]$MSBuild = "C:\Program Files\Microsoft Visual Studio\18\Professional\MSBuild\Current\Bin\amd64\MSBuild.exe"
)

# Builds the logging plugin, then builds repro\Q.proj with -graph -reportfileaccesses $Runs times.
# Q's `type files\*.txt` makes 6000 accesses (an enumeration probe and a read per file), all Q's.
# For each run, prints them by the request MSBuild reported them under, those never reported (dropped),
# the reports delivered after EndBuildAsync, and the node of each request.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
& $MSBuild "$root\plugin\LoggingCachePlugin.csproj" -restore -v:q -nologo
if ($LASTEXITCODE -ne 0) { throw "plugin build failed" }

$files = "$root\repro\files"
if (-not (Test-Path $files)) {
    New-Item -ItemType Directory $files | Out-Null
    1..3000 | ForEach-Object { Set-Content "$files\f$_.txt" $_ }
}

$expected = 6000
for ($run = 1; $run -le $Runs; $run++) {
    $log = "$root\repro\attribution-$run.log"
    $output = "$root\repro\build-$run.txt"
    $env:REPRO_LOG = $log
    $env:REPRO_HANDLER_DELAY_US = $HandlerDelayUs

    $arguments = "`"$root\repro\Q.proj`" -graph -reportfileaccesses -m:$NodeCount -nr:false -v:n -nologo -p:BlockOn=$BlockOn"
    $process = Start-Process $MSBuild $arguments -NoNewWindow -PassThru -RedirectStandardOutput $output -RedirectStandardError "$output.err"
    if ($process.WaitForExit($TimeoutSeconds * 1000)) {
        $exitCode = $process.ExitCode
    }
    else {
        taskkill /T /F /PID $process.Id | Out-Null
        $exitCode = "timeout"
    }

    $lines = @(Get-Content $log)
    $groups = @($lines |
        Where-Object { $_ -match '^\S+ ACCESS +(\S+ \[[^\]]*\]) .*\\files\\f\d+\.txt$' } |
        ForEach-Object { $Matches[1] } |
        Group-Object)
    $reported = ($groups | Measure-Object Count -Sum).Sum
    $counts = ($groups | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ', '

    $endIndex = -1
    for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i] -match ' END$') { $endIndex = $i; break } }
    $afterEnd = if ($endIndex -ge 0) { $lines.Count - $endIndex - 1 } else { "no END" }

    $nodes = (Select-String -Path $output -Pattern 'repro\\(\w+\.proj)" (?:\(\d+\) is building "[^"]*repro\\(\w+\.proj)" \(\S+\) )?on node (\d+) \((\w+) target' |
        ForEach-Object {
            $g = $_.Matches[0].Groups
            $name = if ($g[2].Success) { $g[2].Value } else { $g[1].Value }
            "$name[$($g[4].Value)]@node$($g[3].Value)"
        }) -join ' '

    "run $run (BlockOn=$BlockOn, -m:$NodeCount, delay $HandlerDelayUs us): $counts, dropped=$($expected - $reported), exit=$exitCode, reports after END=$afterEnd; $nodes"
}
