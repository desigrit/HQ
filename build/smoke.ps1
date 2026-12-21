$ErrorActionPreference="Stop"
if ($env:GITHUB_ACTIONS -ne "true") { throw "Run the window test on a GitHub-hosted Windows runner." }
$folder=(New-Item -ItemType Directory -Force -Path "diagnostics").FullName
$exe=Resolve-Path "artifacts/win-x64/HQ.exe"
$p=Start-Process -FilePath $exe -ArgumentList "--smoke" -WorkingDirectory $folder -PassThru -WindowStyle Hidden
if (!$p.WaitForExit(80000)) {
    $p.Kill($true)
    throw "The window test timed out."
}
if ($p.ExitCode -ne 0 -or !(Test-Path "$folder/smoke.ok")) {
    if (Test-Path "$folder/crash.txt") { Get-Content "$folder/crash.txt" }
    Get-WinEvent -FilterHashtable @{LogName='Application';StartTime=(Get-Date).AddMinutes(-3)} -ErrorAction SilentlyContinue |
      Where-Object { $_.Message -like '*HQ.exe*' } | Select-Object -First 4 | Format-List Message
    throw "Window test failed with exit code $($p.ExitCode)."
}
Get-Content "$folder/smoke.ok"
