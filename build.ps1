param([string]$Target='Mods\QueensMap\QueensMap.exe',[string]$Main='QueensMap.App',[string]$Kind='winexe',[string]$Extra='')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
if ($Extra -and (![IO.Path]::IsPathRooted($Target) -or
    ![IO.Path]::GetFullPath($Target).StartsWith([IO.Path]::GetTempPath(),[StringComparison]::OrdinalIgnoreCase))) {
    throw 'Additional entry points must use a temporary build directory.'
}
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$sdk = (dotnet --list-sdks | Select-Object -Last 1) -replace '^(\S+) \[(.+)\]$','$2\$1'
$refs = @('mscorlib','System','System.Core','System.Drawing','System.Numerics','System.Windows.Forms','System.Xml') | ForEach-Object { "/r:$framework\$_.dll" }
$files = @(Get-ChildItem -LiteralPath 'src' -Filter '*.cs' | ForEach-Object FullName)
if ($Extra) { $files += $Extra }
dotnet "$sdk\Roslyn\bincore\csc.dll" /nologo /noconfig /nostdlib /platform:x64 /optimize+ /deterministic /codepage:65001 /target:$Kind /out:$Target /main:$Main @refs @files
if($LASTEXITCODE -ne 0) { throw "Build failed" }
