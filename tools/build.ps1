[CmdletBinding()]
param(
    [string]$InnoCompiler
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = (Get-Content -LiteralPath (Join-Path $root 'VERSION') -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'VERSION must contain major.minor.patch.' }
$build = Join-Path $root ('_smoking\build-' + [Guid]::NewGuid().ToString('N'))
$bin = Join-Path $build 'bin'
$payload = Join-Path $build 'payload'
$output = Join-Path $root 'dist'
foreach ($directory in @($bin, $payload, $output)) {
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
}
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) { throw 'The system .NET Framework C# compiler was not found.' }
if (-not $InnoCompiler) {
    $programFiles32 = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path $programFiles32 'Inno Setup 7\ISCC.exe'),
        (Join-Path $programFiles32 'Inno Setup 6\ISCC.exe')
    )
    $InnoCompiler = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}
if (-not $InnoCompiler -or -not (Test-Path -LiteralPath $InnoCompiler -PathType Leaf)) {
    throw 'Install Inno Setup or pass its absolute ISCC.exe path through -InnoCompiler.'
}
$InnoCompiler = (Resolve-Path -LiteralPath $InnoCompiler).Path
$assembly = Join-Path $build 'AssemblyInfo.cs'
$metadata = @"
using System.Reflection;
[assembly: AssemblyTitle("potplayer-speed3x")]
[assembly: AssemblyProduct("potplayer-speed3x")]
[assembly: AssemblyDescription("Hold the right arrow for 3x playback in PotPlayer")]
[assembly: AssemblyCompany("potplayer-speed3x contributors")]
[assembly: AssemblyCopyright("Copyright (c) 2026 potplayer-speed3x contributors")]
[assembly: AssemblyVersion("$version.0")]
[assembly: AssemblyFileVersion("$version.0")]
[assembly: AssemblyInformationalVersion("$version")]
"@
[IO.File]::WriteAllText($assembly, $metadata, [Text.UTF8Encoding]::new($false))
$helper = Join-Path $bin 'potplayer-speed3x.exe'
$compilerArguments = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001',
    '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll',
    ('/out:' + $helper), (Join-Path $root 'src\Program.cs'), $assembly
)
& $csc @compilerArguments
if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed.' }
$selfTest = Start-Process -FilePath $helper -ArgumentList '--self-test' -PassThru -WindowStyle Hidden
if (-not $selfTest.WaitForExit(15000)) { throw 'Self-test timed out.' }
$selfTest.Refresh()
$testResult = Join-Path $bin 'self-test-result.txt'
if ($selfTest.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $testResult)) { throw 'Self-test failed.' }
$result = (Get-Content -LiteralPath $testResult -Raw).Trim()
if ($result -ne 'PASS 41 assertions') { throw ('Unexpected self-test result. ' + $result) }
Write-Output $result

$sourceFiles = @('VERSION', 'src\Program.cs', 'installer\setup.iss', 'installer\install-info.txt', 'tools\build.ps1', 'README.md', 'LICENSE', '.gitignore')
foreach ($relative in $sourceFiles) {
    $content = Get-Content -LiteralPath (Join-Path $root $relative) -Raw
    $patterns = @(
        '(?i)C:\\Users\\(?!Public(?:\\|$)|Default(?:\\|$))[^\\\s]+',
        'D:\\PythonApps\\',
        'gh[pousr]_[A-Za-z0-9]{20,}',
        'github_pat_[A-Za-z0-9_]{20,}',
        '(?i)Authorization\s*[:=]\s*["'']?Bearer\s+[A-Za-z0-9_.-]{12,}',
        '-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----'
    )
    foreach ($pattern in $patterns) {
        if ($content -match $pattern) { throw ('Privacy scan failed for ' + $relative) }
    }
}
Copy-Item -LiteralPath $helper -Destination $payload
foreach ($relative in @('README.md','LICENSE')) { Copy-Item -LiteralPath (Join-Path $root $relative) -Destination $payload }
Copy-Item -LiteralPath (Join-Path $root 'installer\install-info.txt') -Destination $payload
$expected = @('install-info.txt','LICENSE','potplayer-speed3x.exe','README.md') | Sort-Object
$actual = @(Get-ChildItem -LiteralPath $payload -Force | Select-Object -ExpandProperty Name | Sort-Object)
if (@(Compare-Object -ReferenceObject $expected -DifferenceObject $actual).Count -ne 0) { throw 'Payload whitelist failed.' }
foreach ($file in Get-ChildItem -LiteralPath $payload -Force) {
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected payload directory or link.' }
}
$innoArguments = @(('/DAppVersion=' + $version), ('/DPayloadDir=' + $payload), ('/DOutputPath=' + $output), (Join-Path $root 'installer\setup.iss'))
& $InnoCompiler @innoArguments
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
$installer = Join-Path $output ('potplayer-speed3x-Setup-' + $version + '.exe')
if (-not (Test-Path -LiteralPath $installer -PathType Leaf) -or (Get-Item -LiteralPath $installer).Length -eq 0) { throw 'Installer output is missing.' }
$digest = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $output 'SHA256SUMS.txt'), ($digest + '  ' + [IO.Path]::GetFileName($installer) + [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
Write-Output ('Installer ' + $installer)
Write-Output ('SHA-256 ' + $digest)
Write-Output ('Build workspace ' + $build)
