param([Parameter(Mandatory)][string]$PhotoFolder,[Parameter(Mandatory)][string]$VideoFolder,[Parameter(Mandatory)][string]$AnimatedWebp)
$ErrorActionPreference = 'Stop'
$qa = Join-Path ([IO.Path]::GetTempPath()) ('FolderSlideShow-Split-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $qa | Out-Null
foreach ($file in 'FolderSlideShow.exe','libsharpyuv.dll','libwebp.dll','libwebpdemux.dll') {
    Copy-Item -LiteralPath (Join-Path (Split-Path $PSScriptRoot) $file) -Destination $qa
}
$webpDir = Join-Path $qa 'WebP'
New-Item -ItemType Directory -Path $webpDir | Out-Null
Copy-Item -LiteralPath $AnimatedWebp -Destination $webpDir
$test = Join-Path $qa 'SplitPlaybackTests.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/out:$test" (Join-Path $PSScriptRoot 'SplitPlaybackTests.cs')
if ($LASTEXITCODE) { throw 'Compilation failed' }
& $test (Resolve-Path -LiteralPath $PhotoFolder).Path (Resolve-Path -LiteralPath $VideoFolder).Path $webpDir
if ($LASTEXITCODE) { throw "Split playback failed. Trace in $qa" }
