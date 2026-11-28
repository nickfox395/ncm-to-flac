param([string]$OutputFile = (Join-Path $PSScriptRoot 'build\CloudAudio.exe'))
$ErrorActionPreference = 'Stop'
$OutputFile = [IO.Path]::GetFullPath($OutputFile)
$src = Join-Path $PSScriptRoot 'src'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$manifest = Join-Path $src 'app.manifest'
$sources = (Get-ChildItem -LiteralPath $src -Filter '*.cs').FullName
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($OutputFile)) | Out-Null
& $compiler /nologo /optimize+ /target:winexe /platform:anycpu /codepage:65001 "/win32manifest:$manifest" "/out:$OutputFile" /r:System.Runtime.Serialization.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll $sources
if ($LASTEXITCODE -ne 0) { throw "Compilation failed ($LASTEXITCODE)" }
Copy-Item -LiteralPath (Join-Path $src 'App.config') -Destination ($OutputFile + '.config') -Force
Write-Output $OutputFile
