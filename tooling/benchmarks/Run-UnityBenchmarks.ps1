param(
    [string]$EditorPath = $env:UNITY_EDITOR_PATH,
    [ValidateRange(1, 1024)][int]$MiB = 512,
    [ValidateRange(1, 25)][int]$Iterations = 5,
    [switch]$SkipTests,
    [ValidateRange(30, 3600)][int]$TimeoutSeconds = 900
)
$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$project = (Join-Path $repository 'projects/Onnx').Replace('\', '/')
if (-not $EditorPath) {
    $versionLine = Get-Content (Join-Path $project 'ProjectSettings/ProjectVersion.txt') | Select-Object -First 1
    $version = ($versionLine -split ': ')[1]
    $EditorPath = Join-Path ${env:ProgramFiles} "Unity/Hub/Editor/$version/Editor/Unity.exe"
}
if (-not (Test-Path -LiteralPath $EditorPath -PathType Leaf)) { throw "Unity Editor not found: $EditorPath. Pass -EditorPath." }
$normalizedProject = $project.Replace('\', '/').ToLowerInvariant()
$active = Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" | Where-Object {
    $_.CommandLine -and $_.CommandLine.Replace('\', '/').ToLowerInvariant().Contains($normalizedProject)
}
if ($active -or (Test-Path -LiteralPath (Join-Path $project 'Temp/UnityLockfile'))) {
    throw 'The companion project is open or has a lock. Close its Editor before running benchmarks.'
}
$logs = Join-Path $project 'Logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null
$tag = Get-Date -Format 'yyyyMMdd-HHmmss'

function Invoke-Unity([string[]]$Extra, [string]$Log) {
    $arguments = @('-batchmode', '-nographics', '-projectPath', ('"' + $project + '"'), '-logFile', ('"' + $Log + '"')) + $Extra
    $process = Start-Process -FilePath $EditorPath -ArgumentList $arguments -WindowStyle Hidden -PassThru
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        $process.Kill()
        throw "Unity exceeded ${TimeoutSeconds}s. Log: $Log"
    }
    if ($process.ExitCode -ne 0) { throw "Unity exited $($process.ExitCode). Log: $Log" }
}

if (-not $SkipTests) {
    $xml = Join-Path $logs "native-$tag.xml"
    $started = [DateTime]::UtcNow
    Invoke-Unity -Extra @('-runTests', '-testPlatform', 'EditMode', '-testResults', ('"' + $xml + '"')) -Log (Join-Path $logs "native-$tag.log")
    if (-not (Test-Path $xml) -or (Get-Item $xml).LastWriteTimeUtc -lt $started) { throw "Missing fresh results: $xml" }
    [xml]$results = Get-Content -LiteralPath $xml
    if ($results.'test-run'.result -ne 'Passed') { throw "Tests failed: $xml" }
    Write-Output "Tests: $($results.'test-run'.passed) passed, $($results.'test-run'.skipped) skipped. $xml"
}
$previousSize = $env:DOJI_ONNX_BENCHMARK_MIB
$previousIterations = $env:DOJI_ONNX_BENCHMARK_ITERATIONS
try {
    $env:DOJI_ONNX_BENCHMARK_MIB = [string]$MiB
    $env:DOJI_ONNX_BENCHMARK_ITERATIONS = [string]$Iterations
    $started = [DateTime]::UtcNow
    Invoke-Unity -Extra @('-quit', '-executeMethod', 'Doji.ONNX.Editor.Tests.Burst.NativeParserBenchmarks.Run') -Log (Join-Path $logs "benchmark-$tag.log")
    $report = Get-ChildItem (Join-Path $logs 'OnnxBenchmarks') -Filter 'results-*.json' |
        Where-Object LastWriteTimeUtc -GE $started | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if (-not $report) { throw 'Unity did not write a fresh benchmark report.' }
    $data = Get-Content -LiteralPath $report.FullName | ConvertFrom-Json
    if (-not $data.success) { throw "Benchmark failed: $($report.FullName)" }
    $data.measurements | Format-Table workload, operation, medianMilliseconds, gigabytesPerSecond
    Write-Output "Report: $($report.FullName)"
}
finally {
    $env:DOJI_ONNX_BENCHMARK_MIB = $previousSize
    $env:DOJI_ONNX_BENCHMARK_ITERATIONS = $previousIterations
}
