param([string]$OutputDirectory, [string]$ReferenceDirectory)
$ErrorActionPreference = 'Stop'
$projectDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $projectDirectory 'dist' }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'Install the full .NET Framework 4.x before building.' }
$null = [IO.Directory]::CreateDirectory($OutputDirectory)
$output = Join-Path $OutputDirectory '研码课程助手.exe'
$icon = Join-Path $projectDirectory 'assets\CoursePilot.ico'
$manifest = Join-Path $projectDirectory 'assets\CoursePilot.manifest'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $projectDirectory 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
$libraries = @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Security.dll','System.Web.Extensions.dll')
if ($ReferenceDirectory) {
    $references = @('/nostdlib+')
    foreach ($name in (@('mscorlib.dll') + $libraries)) { $references += '/r:' + (Join-Path $ReferenceDirectory $name) }
} else {
    $references = @($libraries | ForEach-Object { '/r:' + $_ })
}
& $compiler /nologo /noconfig /target:winexe /platform:anycpu /optimize+ /codepage:65001 /warn:4 /subsystemversion:6.00 "/win32icon:$icon" "/win32manifest:$manifest" "/out:$output" $references $sources
if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed.' }
Write-Output $output
