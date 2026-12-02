$ErrorActionPreference = 'Stop'
$testDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
$sourceDirectory = Join-Path (Split-Path -Parent $testDirectory) 'src'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw '.NET Framework 4.x compiler was not found.' }

$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$testName = 'CoursePilot-Smoke-' + [Guid]::NewGuid().ToString('N')
$stage = Join-Path $tempRoot $testName
if (Test-Path -LiteralPath $stage) { throw 'Temporary directory already exists.' }
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    $binary = Join-Path $stage 'Smoke.exe'
    $sources = @('Assistant.cs', 'Diff.cs', 'ProjectFiles.cs', 'Provider.cs') |
        ForEach-Object { Join-Path $sourceDirectory $_ }
    $testSource = Join-Path $testDirectory 'Smoke.cs'
    & $compiler /nologo /codepage:65001 /target:exe /r:System.dll /r:System.Core.dll /r:System.Security.dll /r:System.Web.Extensions.dll "/out:$binary" $sources $testSource
    if ($LASTEXITCODE -ne 0) { throw 'Smoke test compilation failed.' }
    & $binary (Join-Path $stage 'project')
    if ($LASTEXITCODE -ne 0) { throw 'Smoke tests failed.' }

    $completionTest = Join-Path $stage 'CompletionTests.exe'
    $completionSources = @('Syntax.cs','Provider.cs','CodeCompletion.cs') | ForEach-Object { Join-Path $sourceDirectory $_ }
    & $compiler /nologo /codepage:65001 /target:exe /r:System.dll /r:System.Core.dll /r:System.Security.dll /r:System.Web.Extensions.dll "/out:$completionTest" $completionSources (Join-Path $testDirectory 'CompletionTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Completion test compilation failed.' }
    & $completionTest
    if ($LASTEXITCODE -ne 0) { throw 'Completion tests failed.' }

    $editorTest = Join-Path $stage 'CompletionEditorTests.exe'
    $editorSources = @('Syntax.cs','Design.cs','StudioStyle.cs','CompletionOverlay.cs','HtmlTagPairing.cs','EditorScrollHost.cs','EditorScrollMetrics.cs') | ForEach-Object { Join-Path $sourceDirectory $_ }
    & $compiler /nologo /codepage:65001 /target:exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$editorTest" $editorSources (Join-Path $testDirectory 'CompletionEditorTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Editor completion test compilation failed.' }
    & $editorTest
    if ($LASTEXITCODE -ne 0) { throw 'Editor completion tests failed.' }

    $scrollTest = Join-Path $stage 'EditorScrollTests.exe'
    & $compiler /nologo /codepage:65001 /target:exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$scrollTest" $editorSources (Join-Path $testDirectory 'EditorScrollTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Editor scrollbar test compilation failed.' }
    & $scrollTest
    if ($LASTEXITCODE -ne 0) { throw 'Editor scrollbar tests failed.' }

    $featureTests = @{
        AiPermissionsTests = @('AiPermissions.cs', 'ProjectChanges.cs', 'ProjectFiles.cs', 'Diff.cs')
        DraftStoreTests = @('Diff.cs', 'ProjectFiles.cs', 'DraftStore.cs')
        FileManagerTests = @('Diff.cs', 'ProjectFiles.cs', 'FileManagerStorage.cs')
        HtmlTagTests = @('HtmlTagPairing.cs')
        ProjectChangesTests = @('Diff.cs', 'ProjectFiles.cs', 'ProjectChanges.cs')
        ProjectContextTests = @('Diff.cs', 'ProjectFiles.cs', 'ProjectChanges.cs', 'Assistant.cs', 'ProjectContext.cs')
    }
    foreach ($entry in $featureTests.GetEnumerator()) {
        $featureBinary = Join-Path $stage ($entry.Key + '.exe')
        $featureSources = @($entry.Value | ForEach-Object { Join-Path $sourceDirectory $_ })
        & $compiler /nologo /codepage:65001 /target:exe /r:System.dll /r:System.Core.dll /r:System.Security.dll /r:System.Web.Extensions.dll "/out:$featureBinary" $featureSources (Join-Path $testDirectory ($entry.Key + '.cs'))
        if ($LASTEXITCODE -ne 0) { throw ($entry.Key + ' compilation failed.') }
        & $featureBinary
        if ($LASTEXITCODE -ne 0) { throw ($entry.Key + ' failed.') }
    }

    $appSources = @(Get-ChildItem -LiteralPath $sourceDirectory -Filter '*.cs' | ForEach-Object { $_.FullName })
    foreach ($suite in @('ProjectWorkflowTests', 'PermissionWorkflowTests')) {
        $workflowTest = Join-Path $stage ($suite + '.exe')
        $testSources = @((Join-Path $testDirectory 'ProjectWorkflowTests.cs'))
        if ($suite -eq 'PermissionWorkflowTests') {
            $testSources += (Join-Path $testDirectory 'PermissionWorkflowTests.cs')
            $testSources += (Join-Path $testDirectory 'SingleFilePermissionTests.cs')
        }
        & $compiler /nologo /codepage:65001 /target:exe "/main:CoursePilot.$suite" /r:System.dll /r:System.Core.dll /r:System.Security.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll "/out:$workflowTest" $appSources $testSources
        if ($LASTEXITCODE -ne 0) { throw ($suite + ' compilation failed.') }
        & $workflowTest
        if ($LASTEXITCODE -ne 0) { throw ($suite + ' failed.') }
    }

    $readerTest = Join-Path $stage 'NoteReaderTests.exe'
    & $compiler /nologo /codepage:65001 /target:exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$readerTest" (Join-Path $sourceDirectory 'HtmlNote.cs') (Join-Path $sourceDirectory 'StudioCombo.cs') (Join-Path $testDirectory 'NoteReaderTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Note reader test compilation failed.' }
    & $readerTest $stage
    if ($LASTEXITCODE -ne 0) { throw 'Note reader test failed.' }

    $runnerTest = Join-Path $stage 'PythonSessionTests.exe'
    & $compiler /nologo /codepage:65001 /target:exe /r:System.dll /r:System.Core.dll "/out:$runnerTest" (Join-Path $sourceDirectory 'PythonSession.cs') (Join-Path $testDirectory 'PythonSessionTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Python runner test compilation failed.' }
    $envTest = Join-Path $stage 'EnvironmentTests.exe'
    & $compiler /nologo /codepage:65001 /target:exe /r:System.dll /r:System.Core.dll /r:System.Web.Extensions.dll "/out:$envTest" (Join-Path $sourceDirectory 'PythonSession.cs') (Join-Path $sourceDirectory 'PythonEnvironments.cs') (Join-Path $sourceDirectory 'EnvironmentPreferences.cs') (Join-Path $testDirectory 'EnvironmentTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Python environment test compilation failed.' }
    $projectDir = Split-Path -Parent $testDirectory
    $runtimeDirs = @((Join-Path $projectDir 'dist\runtime'), (Join-Path (Split-Path -Parent $projectDir) 'runtime'))
    $runtimes = @()
    foreach ($runtimeDir in $runtimeDirs) {
        foreach ($edition in @('modern','legacy')) {
            $python = Join-Path $runtimeDir ($edition + '\python.exe')
            if ((Test-Path -LiteralPath $python) -and ($edition -ne 'modern' -or ([Environment]::Is64BitOperatingSystem -and [Environment]::OSVersion.Version.Major -ge 10))) {
                $runtimes += $python
            }
        }
        if ($runtimes.Count -gt 0) { break }
    }
    if ($runtimes.Count -eq 0) {
        & $runnerTest $stage
        if ($LASTEXITCODE -ne 0) { throw 'Python runner test failed.' }
        & $envTest $stage
        if ($LASTEXITCODE -ne 0) { throw 'Environment selection test failed.' }
    } else {
        foreach ($python in $runtimes) {
            & $runnerTest $stage $python
            if ($LASTEXITCODE -ne 0) { throw 'Packaged Python runner test failed.' }
            & $envTest $stage $python
            if ($LASTEXITCODE -ne 0) { throw 'Packaged environment selection test failed.' }
        }
    }
}
finally {
    $ownedPath = (Get-Item -LiteralPath $stage).FullName
    if ([IO.Path]::GetDirectoryName($ownedPath) -ne $tempRoot -or [IO.Path]::GetFileName($ownedPath) -ne $testName) {
        throw 'Unexpected temporary directory path.'
    }
    Remove-Item -LiteralPath $ownedPath -Recurse -Force
}
