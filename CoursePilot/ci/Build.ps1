#requires -Version 7.2
# Build-host orchestration only. The application still targets C# 5 / .NET Framework.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Prepare', 'Compile', 'Runtime', 'Test')]
    [string]$Phase,
    [Parameter(Mandatory = $true)][string]$SourceCheckout,
    [Parameter(Mandatory = $true)][string]$LogDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$PSNativeCommandUseErrorActionPreference = $false
$utf8 = [Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = $utf8
$OutputEncoding = $utf8
$checkout = (Resolve-Path -LiteralPath $SourceCheckout).Path
$project = Join-Path $checkout 'CoursePilot/源码'
$dist = Join-Path $project 'dist'
$runtime = Join-Path $dist 'runtime'
$LogDirectory = [IO.Path]::GetFullPath($LogDirectory)
$null = [IO.Directory]::CreateDirectory($LogDirectory)
$metadataPath = Join-Path $LogDirectory 'build-info.json'
$metadata = $null
$transcript = Join-Path $LogDirectory ($Phase.ToLowerInvariant() + '.transcript.log')

function Save-Metadata {
    $metadata | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $metadataPath -Encoding utf8NoBOM
}

function Assert-NativeSuccess([string]$Description) {
    if ($LASTEXITCODE -ne 0) { throw "$Description failed with exit code $LASTEXITCODE." }
}

function Assert-BundledRuntimes {
    # This is the exact host condition used by the original tests/run.ps1.
    if (![Environment]::Is64BitOperatingSystem -or [Environment]::OSVersion.Version.Major -lt 10) {
        throw 'Run cloud regressions in pwsh on 64-bit Windows 10 / Server 2022 or newer.'
    }
    foreach ($edition in @('modern', 'legacy')) {
        $executable = Join-Path $runtime "$edition/python.exe"
        if (!(Test-Path -LiteralPath $executable -PathType Leaf)) {
            throw "Missing bundled interpreter: $executable. Host Python fallback is forbidden in CI."
        }
        Write-Host "Regression interpreter: $executable"
    }
}

$null = Start-Transcript -LiteralPath $transcript
try {
    if (!$IsWindows -or ![Environment]::Is64BitOperatingSystem -or ![Environment]::Is64BitProcess) {
        throw 'This orchestration requires 64-bit PowerShell 7 on Windows; it is not a Win7 acceptance test.'
    }
    if ($Phase -ne 'Prepare') {
        $metadata = Get-Content -LiteralPath $metadataPath -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
        $currentSha = (& git -C $checkout rev-parse HEAD).Trim()
        Assert-NativeSuccess 'Source revision lookup'
        if ($metadata.source_sha -ne $currentSha) { throw 'The source revision changed between build phases.' }
    }

    switch ($Phase) {
        'Prepare' {
            if ($env:CP_PACKAGE_LABEL -notmatch '\A[A-Za-z0-9][A-Za-z0-9._-]{0,47}\z') {
                throw 'package_label must be 1-48 ASCII letters, digits, dots, underscores or dashes, starting with a letter or digit.'
            }
            if (Test-Path -LiteralPath $dist) { throw 'Use a fresh checkout; dist already exists.' }
            if (Test-Path -LiteralPath $metadataPath) { throw 'Build metadata already exists; use a fresh job.' }
            foreach ($relative in @('build.ps1', 'tests/run.ps1', 'runtime/build_runtime.py', 'runtime/wheels.lock.json')) {
                if (!(Test-Path -LiteralPath (Join-Path $project $relative) -PathType Leaf)) { throw "Missing source file: $relative" }
            }
            $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
            if (!(Test-Path -LiteralPath $compiler)) { throw 'Full .NET Framework C# compiler is missing.' }
            $references = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
            foreach ($library in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Security.dll', 'System.Web.Extensions.dll')) {
                if (!(Test-Path -LiteralPath (Join-Path $references $library))) { throw "Missing .NET Framework 4.8 reference assembly: $library" }
            }
            $release = (Get-ItemProperty -LiteralPath 'HKLM:/SOFTWARE/Microsoft/NET Framework Setup/NDP/v4/Full').Release
            if ($release -lt 528040) { throw 'Full .NET Framework 4.8 or later must be installed on the build host.' }
            $sourceSha = (& git -C $checkout rev-parse HEAD).Trim()
            Assert-NativeSuccess 'Source revision lookup'
            & git -C $checkout diff --exit-code HEAD -- CoursePilot
            Assert-NativeSuccess 'Clean source check'
            $pythonVersion = & python -c 'import platform,struct; assert struct.calcsize("P")==8; print(platform.python_version())'
            Assert-NativeSuccess 'Build Python check'
            $metadata = [ordered]@{
                repository = $env:GITHUB_REPOSITORY
                source_ref = $env:CP_SOURCE_REF
                source_sha = $sourceSha
                workflow_sha = $env:GITHUB_SHA
                run_id = $env:GITHUB_RUN_ID
                run_attempt = $env:GITHUB_RUN_ATTEMPT
                run_url = "$env:GITHUB_SERVER_URL/$env:GITHUB_REPOSITORY/actions/runs/$env:GITHUB_RUN_ID"
                runner_os = [Environment]::OSVersion.VersionString
                runner_image = "$env:ImageOS $env:ImageVersion"
                build_python = [string]$pythonVersion
                compiler = $compiler
                compiler_version = (Get-Item -LiteralPath $compiler).VersionInfo.FileVersion
                reference_directory = $references
                framework_reference_target = '.NETFramework,Version=v4.8'
                csharp_language = '5'
                dotnet_release = $release
                compiled = $false
                runtime_assembled = $false
                cloud_tests = @{ status = 'not_run'; programs = 0; executions = 0; python_test_executions = 0 }
                windows7_acceptance = 'pending'
            }
            Save-Metadata
            Write-Host "Source commit: $sourceSha"
            Write-Host "Compiler: $compiler; .NET reference target: v4.8; installed release: $release"
        }
        'Compile' {
            $compiler = $metadata.compiler
            $referenceDirectory = $metadata.reference_directory
            $references = @('/nostdlib+')
            foreach ($name in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Security.dll', 'System.Web.Extensions.dll')) {
                $references += '/r:' + (Join-Path $referenceDirectory $name)
            }
            $sources = @(Get-ChildItem -LiteralPath (Join-Path $project 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
            $gate = Join-Path $LogDirectory 'CoursePilot.CSharp5.dll'
            try {
                & $compiler /nologo /noconfig /langversion:5 /target:library /platform:anycpu /codepage:65001 "/out:$gate" $references $sources
                Assert-NativeSuccess 'C# 5 / .NET Framework 4.8 compilation gate'
            }
            finally { if (Test-Path -LiteralPath $gate) { Remove-Item -LiteralPath $gate -Force } }
            & (Join-Path $project 'build.ps1') -OutputDirectory $dist -ReferenceDirectory $referenceDirectory
            Assert-NativeSuccess 'Original EXE build'
            if (!(Test-Path -LiteralPath (Join-Path $dist '研码课程助手.exe') -PathType Leaf)) { throw 'Build did not produce the expected EXE.' }
            $metadata.compiled = $true
            Save-Metadata
        }
        'Runtime' {
            if (!$metadata.compiled) { throw 'Compile the application before assembling runtimes.' }
            # Original script validates pinned SHA-256, assembles x86 + x64 and
            # smoke-tests isolation, UTF-8, Flask, SQLAlchemy, SQLite and Waitress.
            & python (Join-Path $project 'runtime/build_runtime.py') --output $runtime
            Assert-NativeSuccess 'Locked runtime build and smoke tests'
            Assert-BundledRuntimes
            $metadata.runtime_assembled = $true
            Save-Metadata
        }
        'Test' {
            if (!$metadata.compiled -or !$metadata.runtime_assembled) { throw 'Compile and assemble both runtimes before testing.' }
            Assert-BundledRuntimes
            $testLog = Join-Path $LogDirectory 'regression.log'
            & (Join-Path $project 'tests/run.ps1') *>&1 | Tee-Object -FilePath $testLog
            Assert-NativeSuccess 'Original regression runner'
            $text = Get-Content -LiteralPath $testLog -Raw -Encoding utf8
            # Validate individual suite completion, not the total number of PASS lines.
            # Changes to the source suite contract must update these markers too.
            $markers = [ordered]@{
                Smoke = '^PASS  Explanation and malformed reply stay read-only\r?$'
                CompletionTests = '^PASS  Cursor completion, local symbols,'
                CompletionEditorTests = '^PASS  Native editor ghost text,'
                EditorScrollTests = '^PASS  (Real two-axis scroll,|High contrast uses native editor scrollbars\.)'
                AiPermissionsTests = '^AI permission tests passed\.\r?$'
                DraftStoreTests = '^Draft recovery tests passed\.\r?$'
                FileManagerTests = '^PASS  file tree create, move, rename,'
                HtmlTagTests = '^PASS  HTML tag pairing,'
                ProjectChangesTests = '^Project changes tests passed\.\r?$'
                ProjectContextTests = '^Project context tests passed\.\r?$'
                ProjectWorkflowTests = '^PASS  Project AI UI, HTTP context,'
                PermissionWorkflowTests = '^PASS  Project AI permissions,'
                NoteReaderTests = '^PASS  HTML notes, rich selection,'
                PythonSessionTests = '^PASS  Python prompt, UTF-8 stdin/stdout/stderr, traceback and process tree shutdown\r?$'
                EnvironmentTests = '^PASS  Room/dorm profiles, copied venv fallback, isolated probing, selected script and dependency versions\r?$'
            }
            $counts = [ordered]@{}
            foreach ($suite in $markers.Keys) {
                $count = [regex]::Matches($text, $markers[$suite], [Text.RegularExpressions.RegexOptions]::Multiline).Count
                $expected = if ($suite -in @('PythonSessionTests', 'EnvironmentTests')) { 2 } else { 1 }
                if ($count -ne $expected) { throw "$suite completion count is $count; expected $expected. Refusing incomplete test coverage." }
                $counts[$suite] = $count
            }
            if ([regex]::Matches($text, '^PASS  Single-file optimize/debug,', [Text.RegularExpressions.RegexOptions]::Multiline).Count -ne 1) {
                throw 'Single-file permission coverage did not complete.'
            }
            $metadata.cloud_tests = @{ status = 'passed'; programs = 15; executions = 17; python_test_executions = 4; by_program = $counts }
            Save-Metadata
            Write-Host 'All 15 programs passed (17 executions); Windows 7 acceptance is still pending.'
        }
    }
}
catch {
    if ($null -ne $metadata -and $Phase -eq 'Test') {
        $metadata.cloud_tests.status = 'failed'
        Save-Metadata
    }
    throw
}
finally { $null = Stop-Transcript }
