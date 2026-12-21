param([ValidateSet("x64")] [string] $Architecture="x64")
$ErrorActionPreference="Stop"
$version=([xml](Get-Content "src/HQ/HQ.csproj" -Raw)).Project.PropertyGroup.Version
$root="artifacts/win-$Architecture"
foreach ($item in @("HQ.exe","HQ.dll","backend/python/python.exe","backend/hq_speech.py","backend/hq_gpu.py","backend/server/capture.py")) {
    if (!(Test-Path "$root/$item")) { throw "Missing $item" }
}
Copy-Item README.md -Destination $root
$target="artifacts/HQ-$version-win-$Architecture.zip"
[IO.Compression.ZipFile]::CreateFromDirectory((Resolve-Path $root).Path,[IO.Path]::GetFullPath($target),[IO.Compression.CompressionLevel]::Fastest,$false)
Get-FileHash $target
