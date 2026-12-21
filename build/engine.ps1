param([ValidateSet("x64","arm64")] [string] $Architecture="x64",
      [string] $Destination="artifacts\win-$Architecture")
$ErrorActionPreference="Stop"
$version="1.0.99.0"
$hashes=@{
    x64="ce3f6532f0793d4b7a348a0502d0228b375107cd6d88a0169d38303108b153eb"
    arm64="87dfa694152fd79411f29da135e371ed2416e6fcc72ad98731d11297fef95f23"
}
$name="Sunno_" + $version + "_" + $Architecture + ".msix"
$cache=New-Item -Type Directory -Force -Path ".engine"
$package=Join-Path $cache.FullName $name
if (!(Test-Path -LiteralPath $package) -or (Get-FileHash -LiteralPath $package).Hash -ne $hashes[$Architecture]) {
    Invoke-WebRequest "https://github.com/desigrit/sunno/releases/download/v$version/$name" -OutFile $package
}
if ((Get-FileHash -LiteralPath $package).Hash -ne $hashes[$Architecture]) { throw "Unexpected speech package digest" }
$target=(New-Item -Type Directory -Force -Path "$Destination\backend").FullName
$zip=[IO.Compression.ZipFile]::OpenRead($package)
try {
    foreach ($entry in $zip.Entries) {
        $path=[Uri]::UnescapeDataString($entry.FullName.Replace('\','/'))
        if (!$path.StartsWith("backend/") -or $path.EndsWith('/')) { continue }
        $file=[IO.Path]::GetFullPath([IO.Path]::Combine($target,$path.Substring(8)))
        if (!$file.StartsWith($target+'\',[StringComparison]::OrdinalIgnoreCase)) {throw "Unexpected path in backend"}
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file)) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$file,$true)
    }
} finally { $zip.Dispose() }
Copy-Item -Path "engine\*" -Destination $target -Force
if (!(Test-Path "$target\python\python.exe") -or !(Test-Path "$target\server\capture.py")) {throw "Incomplete speech engine"}
Write-Host "Packaged Sunno $version for $Architecture"
