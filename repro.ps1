param(
    [int]$HandlerDelayMs = 1,
    [int]$Runs = 1,
    [string]$MSBuild = "C:\Program Files\Microsoft Visual Studio\18\Professional\MSBuild\Current\Bin\amd64\MSBuild.exe"
)

# Builds the logging plugin, then builds repro\Q.proj with -graph -reportfileaccesses -m:1 $Runs times.
# For each run, counts the reads of repro\files\*.txt (made by Q's Exec) by the request MSBuild attributed them to.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
& $MSBuild "$root\plugin\LoggingCachePlugin.csproj" -restore -v:q -nologo
if ($LASTEXITCODE -ne 0) { throw "plugin build failed" }

$files = "$root\repro\files"
if (-not (Test-Path $files)) {
    New-Item -ItemType Directory $files | Out-Null
    1..3000 | ForEach-Object { Set-Content "$files\f$_.txt" $_ }
}

for ($run = 1; $run -le $Runs; $run++) {
    $log = "$root\repro\attribution-$run.log"
    $env:REPRO_LOG = $log
    $env:REPRO_HANDLER_DELAY_MS = $HandlerDelayMs
    & $MSBuild "$root\repro\Q.proj" -graph -reportfileaccesses -m:1 -nr:false -v:q -nologo
    if ($LASTEXITCODE -ne 0) { throw "repro build failed" }
    $counts = Get-Content $log |
        Where-Object { $_ -match '^\S+ ACCESS +(\S+ \[[^\]]*\]) .*\\files\\f\d+\.txt$' } |
        ForEach-Object { $Matches[1] } |
        Group-Object | ForEach-Object { "$($_.Name)=$($_.Count)" }
    $finished = (Select-String -Path $log -Pattern " FINISHED " | ForEach-Object { ($_.Line -split " +", 3)[2] }) -join ", "
    "run $run`: reads of files\*.txt by attributed request: $($counts -join ', ') (of 6000); finished in order: $finished"
}
