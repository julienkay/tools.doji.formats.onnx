param(
    [string]$EditorPath = $env:UNITY_EDITOR_PATH,
    [ValidateSet('IL2CPP','Mono')][string]$Backend = 'IL2CPP',
    [ValidateRange(1,1024)][int]$MiB = 512,
    [ValidateRange(1,25)][int]$Iterations = 5,
    [ValidateRange(60,3600)][int]$TimeoutSeconds = 1800
)
$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..')).Replace('\','/')
if (-not $EditorPath) {
    $version = ((Get-Content "$repository/projects/Onnx/ProjectSettings/ProjectVersion.txt" | Select-Object -First 1) -split ': ')[1]
    $EditorPath = Join-Path ${env:ProgramFiles} "Unity/Hub/Editor/$version/Editor/Unity.exe"
}
if (-not (Test-Path -LiteralPath $EditorPath)) { throw 'Pass -EditorPath pointing to the Unity 6000.6 Editor.' }
$project = "$repository/projects/Onnx/Logs/PlayerBenchmarks-$Backend"
if (Test-Path "$project/Temp/UnityLockfile") { throw "Player benchmark project is locked: $project" }
$active = Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object {
    $_.CommandLine -and $_.CommandLine.Replace('\','/').Contains($project)
}
if ($active) { throw 'Player benchmark project is already running.' }
New-Item -ItemType Directory -Force "$project/Assets/Editor","$project/Packages","$project/ProjectSettings","$project/Logs","$project/Build" | Out-Null
@{dependencies=@{'com.unity.burst'='2.0.0';'com.unity.collections'='6.6.0';'com.unity.modules.jsonserialize'='1.0.0';'tools.doji.formats.onnx'="file:$repository/tools.doji.formats.onnx";'tools.doji.formats.onnx.burst'="file:$repository/tools.doji.formats.onnx.burst"}} | ConvertTo-Json -Depth 5 | Set-Content "$project/Packages/manifest.json"
Copy-Item "$repository/projects/Onnx/ProjectSettings/ProjectVersion.txt" "$project/ProjectSettings/ProjectVersion.txt"
# The native parser is internal. Its InternalsVisibleTo names this benchmark assembly.
New-Item -ItemType Directory -Force "$project/Assets/Benchmarks" | Out-Null
@{name='Doji.Onnx.Burst.Benchmarks';references=@('Doji.Onnx','Doji.Onnx.Burst','Unity.Burst','Unity.Collections');allowUnsafeCode=$true} | ConvertTo-Json -Depth 5 | Set-Content "$project/Assets/Benchmarks/Doji.Onnx.Burst.Benchmarks.asmdef"
foreach ($name in @('NativeParserBenchmarks.cs','BenchmarkDigest.cs','Wire.cs')) {
    # Remove copies from older script versions, which compiled into Assembly-CSharp.
    Remove-Item "$project/Assets/$name","$project/Assets/$name.meta" -Force -ErrorAction SilentlyContinue
    Copy-Item "$repository/tools.doji.formats.onnx.burst/Tests/Editor/$name" "$project/Assets/Benchmarks/$name" -Force
}
Copy-Item "$PSScriptRoot/player/PlayerBuild.cs" "$project/Assets/Editor/PlayerBuild.cs" -Force
Copy-Item "$PSScriptRoot/player/PlayerBootstrap.cs" "$project/Assets/PlayerBootstrap.cs" -Force
$tag = Get-Date -Format 'yyyyMMdd-HHmmss'
$executable = "$project/Build/OnnxBenchmark.exe"
$saved = @{}
foreach ($name in @('DOJI_ONNX_PLAYER_BACKEND','DOJI_ONNX_PLAYER_EXECUTABLE','DOJI_ONNX_BENCHMARK_DIRECTORY','DOJI_ONNX_BENCHMARK_MIB','DOJI_ONNX_BENCHMARK_ITERATIONS')) {
    $saved[$name] = [Environment]::GetEnvironmentVariable($name)
}
function Wait-ProcessResult($Process, $Label) {
    if (-not $Process.WaitForExit($TimeoutSeconds * 1000)) { $Process.Kill(); throw "$Label timed out after ${TimeoutSeconds}s" }
    if ($Process.ExitCode -ne 0) { throw "$Label exited $($Process.ExitCode); logs: $project/Logs" }
}
try {
    $env:DOJI_ONNX_PLAYER_BACKEND = $Backend
    $env:DOJI_ONNX_PLAYER_EXECUTABLE = $executable
    $env:DOJI_ONNX_BENCHMARK_DIRECTORY = "$project/Logs/Results"
    $env:DOJI_ONNX_BENCHMARK_MIB = [string]$MiB
    $env:DOJI_ONNX_BENCHMARK_ITERATIONS = [string]$Iterations
    $started = [DateTime]::UtcNow
    $build = Start-Process -FilePath $EditorPath -ArgumentList '-batchmode','-nographics','-quit','-projectPath',('"'+$project+'"'),'-executeMethod','Doji.ONNX.Benchmarks.PlayerBuild.Run','-logFile',('"'+$project+"/Logs/build-$tag.log"+'"') -WindowStyle Hidden -PassThru
    Wait-ProcessResult $build 'Player build'
    $status = Get-Item "$executable.build.json"
    if ($status.LastWriteTimeUtc -lt $started -or -not (Get-Content $status.FullName | ConvertFrom-Json).success) { throw 'Missing successful fresh build report' }
    $started = [DateTime]::UtcNow
    $player = Start-Process -FilePath $executable -ArgumentList '-batchmode','-nographics','-logFile',('"'+$project+"/Logs/player-$tag.log"+'"') -WindowStyle Hidden -PassThru
    Wait-ProcessResult $player 'Benchmark player'
    $report = Get-ChildItem "$project/Logs/Results" -Filter 'results-*.json' | Where-Object LastWriteTimeUtc -GE $started | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if (-not $report) { throw 'No fresh benchmark report' }
    $data = Get-Content $report.FullName | ConvertFrom-Json
    if (-not $data.success) { throw "Benchmarks failed: $($report.FullName)" }
    $data.measurements | Format-Table workload,operation,medianMilliseconds,gigabytesPerSecond
    Write-Output "Report: $($report.FullName)"
}
finally {
    foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name,$saved[$name]) }
}
