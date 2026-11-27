param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '未找到 Windows .NET Framework C# 编译器。' }
$out = Join-Path $root 'build'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$core = Join-Path $root 'desktop\Core.cs'
& $compiler /nologo /target:library /out:"$out\LineReader.Core.dll" /reference:System.Web.Extensions.dll /reference:System.Security.dll $core (Join-Path $root 'desktop\Bridge.cs')
if ($LASTEXITCODE -ne 0) { throw '核心编译失败。' }
if ($Test) {
    & $compiler /nologo /out:"$out\CoreTests.exe" /reference:"$out\LineReader.Core.dll" (Join-Path $root 'tests\CoreTests.cs')
    if ($LASTEXITCODE -ne 0) { throw '测试编译失败。' }
    & "$out\CoreTests.exe"
    if ($LASTEXITCODE -ne 0) { throw '核心行为测试失败。' }
}
$manifest = Get-Content -LiteralPath (Join-Path $root 'extension\manifest.json') -Raw | ConvertFrom-Json
$sha = [System.Security.Cryptography.SHA256]::Create()
try { $hash = $sha.ComputeHash([Convert]::FromBase64String($manifest.key)) } finally { $sha.Dispose() }
$id = -join ($hash[0..15] | ForEach-Object { [char](97 + ($_ -shr 4)); [char](97 + ($_ -band 15)) })
[System.IO.File]::WriteAllText((Join-Path $out 'ExtensionIdentity.cs'), 'namespace LineReader { public static class ExtensionIdentity { public const string Id = "' + $id + '"; } }')
& $compiler /nologo /target:exe /out:"$out\LineReader.NativeHost.exe" /reference:"$out\LineReader.Core.dll" (Join-Path $out 'ExtensionIdentity.cs') (Join-Path $root 'desktop\NativeHost.cs')
if ($LASTEXITCODE -ne 0) { throw '本机连接程序编译失败。' }
$wpf = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
$uiFiles = @('Program.cs', 'OverlayWindow.cs', 'ControlWindow.cs', 'Hotkeys.cs') | ForEach-Object { Join-Path $root ('desktop\' + $_) }
& $compiler /nologo /target:winexe /out:"$out\LineReader.exe" /win32manifest:"$root\desktop\app.manifest" /reference:"$out\LineReader.Core.dll" /reference:"$wpf\PresentationFramework.dll" /reference:"$wpf\PresentationCore.dll" /reference:"$wpf\WindowsBase.dll" /reference:System.Xaml.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll $uiFiles
if ($LASTEXITCODE -ne 0) { throw '桌面程序编译失败。' }
Write-Output ('构建完成。扩展 ID：' + $id)
