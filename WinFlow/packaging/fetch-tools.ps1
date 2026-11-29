# Downloads the bundled engines listed in tools.lock.json, verifies each
# SHA-256 and copies only the programs WinFlow needs into <out>\tools.
# Usage: ./fetch-tools.ps1 -Out <publish folder>
param([Parameter(Mandatory)] [string] $Out)
$ErrorActionPreference = 'Stop'
$lock = Get-Content (Join-Path $PSScriptRoot 'tools.lock.json') -Raw | ConvertFrom-Json
$cache = Join-Path ([IO.Path]::GetTempPath()) 'winflow-tools'
New-Item -ItemType Directory -Force $cache | Out-Null
$tools = Join-Path $Out 'tools'
New-Item -ItemType Directory -Force $tools | Out-Null

foreach ($t in $lock.tools) {
    $file = Join-Path $cache ([IO.Path]::GetFileName($t.url))
    if (-not (Test-Path $file)) { Invoke-WebRequest -Uri $t.url -OutFile $file -UseBasicParsing }
    $hash = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -ne $t.sha256) { Remove-Item $file; throw "SHA-256 mismatch for $($t.name): $hash" }
    Write-Host "verified $($t.name) $($t.version) ($hash)"
    $unpacked = Join-Path $cache ($t.name + '-' + $t.version)
    if (-not (Test-Path $unpacked)) {
        if ($file.EndsWith('.7z')) { & 7z x -y "-o$unpacked" $file | Out-Null; if ($LASTEXITCODE) { throw "7z failed" } }
        else { Expand-Archive $file $unpacked -Force }
    }
    $target = Join-Path $tools $t.name
    New-Item -ItemType Directory -Force $target | Out-Null
    switch ($t.name) {
        'ffmpeg' {
            Get-ChildItem $unpacked -Recurse -Include ffmpeg.exe, ffprobe.exe | Copy-Item -Destination $target
            Get-ChildItem $unpacked -Recurse -Include LICENSE, LICENSE.txt, README.txt | Select-Object -First 2 | Copy-Item -Destination $target
        }
        'qpdf' {
            $bin = Get-ChildItem $unpacked -Recurse -Directory -Filter bin | Select-Object -First 1
            Copy-Item (Join-Path $bin.FullName '*') $target -Recurse
            Get-ChildItem $unpacked -Recurse -Include LICENSE.txt, NOTICE.md | Copy-Item -Destination $target
        }
        '7za' {
            $exe = Get-ChildItem $unpacked -Recurse -Filter 7za.exe | Where-Object { $_.DirectoryName -notmatch 'arm' -and $_.DirectoryName -match 'x64' } | Select-Object -First 1
            if (-not $exe) { $exe = Get-ChildItem $unpacked -Recurse -Filter 7za.exe | Select-Object -First 1 }
            Copy-Item $exe.FullName $target
            Get-ChildItem $unpacked -Recurse -Include License.txt, readme.txt | Select-Object -First 2 | Copy-Item -Destination $target
        }
    }
    Get-ChildItem $target | ForEach-Object { Write-Host "  $($t.name)\$($_.Name)" }
}
& (Join-Path $tools 'ffmpeg\ffmpeg.exe') -hide_banner -version | Select-Object -First 1
& (Join-Path $tools 'qpdf\qpdf.exe') --version | Select-Object -First 1
& (Join-Path $tools '7za\7za.exe') i | Select-Object -First 2
