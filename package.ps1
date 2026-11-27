$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$manifestPath = Join-Path $root 'extension\manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($manifest.version -notmatch '^\d+\.\d+\.\d+(?:\.\d+)?$') { throw '扩展版本号格式不正确。' }
$version = $manifest.version
$runtime = @('LineReader.exe', 'LineReader.Core.dll', 'LineReader.NativeHost.exe')
foreach ($name in $runtime) {
    if (-not (Test-Path -LiteralPath (Join-Path $root ('build\' + $name)) -PathType Leaf)) { throw ('缺少运行文件：' + $name) }
}
$sha = [System.Security.Cryptography.SHA256]::Create()
try { $hash = $sha.ComputeHash([Convert]::FromBase64String($manifest.key)) } finally { $sha.Dispose() }
$extensionId = -join ($hash[0..15] | ForEach-Object { [char](97 + ($_ -shr 4)); [char](97 + ($_ -band 15)) })
$identity = Get-Content -LiteralPath (Join-Path $root 'build\ExtensionIdentity.cs') -Raw -Encoding UTF8
if (-not $identity.Contains('"' + $extensionId + '"')) { throw '扩展与本机连接程序的 ID 不一致，请重新构建。' }

$temporaryRoot = [System.IO.Path]::GetFullPath((Join-Path $root 'tmp'))
$stageParent = Join-Path $temporaryRoot ('package-' + [guid]::NewGuid().ToString('N'))
$stage = Join-Path $stageParent '行间阅读'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Path (Join-Path $stage 'build'), (Join-Path $stage 'extension'), $dist -Force | Out-Null
$zip = Join-Path $dist ('LineReader-' + $version + '.zip')
$temporaryZip = Join-Path $dist ('LineReader-' + $version + '.' + [guid]::NewGuid().ToString('N') + '.tmp.zip')
try {
    foreach ($name in $runtime) { Copy-Item -LiteralPath (Join-Path $root ('build\' + $name)) -Destination (Join-Path $stage ('build\' + $name)) }
    foreach ($name in @('manifest.json', 'extractor.js', 'background.js', 'popup.html', 'popup.js', 'popup.css')) {
        Copy-Item -LiteralPath (Join-Path $root ('extension\' + $name)) -Destination (Join-Path $stage ('extension\' + $name))
    }
    foreach ($name in @('install.ps1', 'uninstall.ps1')) {
        $content = [System.IO.File]::ReadAllText((Join-Path $root $name)) -replace "`r?`n", "`r`n"
        [System.IO.File]::WriteAllText((Join-Path $stage $name), $content, [System.Text.UTF8Encoding]::new($true))
    }
    foreach ($name in @('安装本机连接.cmd', '启动阅读器.cmd', '卸载本机连接.cmd')) {
        $content = [System.IO.File]::ReadAllText((Join-Path $root $name)) -replace "`r?`n", "`r`n"
        [System.IO.File]::WriteAllText((Join-Path $stage $name), $content, [System.Text.Encoding]::ASCII)
    }
    Copy-Item -LiteralPath (Join-Path $root '分享与安装说明.md') -Destination (Join-Path $stage '使用说明.md')
    $checksums = Get-ChildItem -LiteralPath $stage -Recurse -File | Sort-Object FullName | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash + '  ' + $_.FullName.Substring($stage.Length + 1)
    }
    [System.IO.File]::WriteAllLines((Join-Path $stage '文件校验.txt'), [string[]]$checksums, [System.Text.UTF8Encoding]::new($true))
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stageParent, $temporaryZip, [System.IO.Compression.CompressionLevel]::Optimal, $false, [System.Text.Encoding]::UTF8)
    if (Test-Path -LiteralPath $zip) { [System.IO.File]::Replace($temporaryZip, $zip, [NullString]::Value) }
    else { [System.IO.File]::Move($temporaryZip, $zip) }
    $zipHash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
    [System.IO.File]::WriteAllText($zip + '.sha256', $zipHash + '  ' + [System.IO.Path]::GetFileName($zip) + "`r`n", [System.Text.Encoding]::ASCII)
    Write-Output ('分享包：' + $zip)
    Write-Output ('扩展 ID：' + $extensionId)
    Write-Output ('SHA256：' + $zipHash)
} finally {
    if (Test-Path -LiteralPath $temporaryZip -PathType Leaf) { Remove-Item -LiteralPath $temporaryZip -Force }
    $resolved = [System.IO.Path]::GetFullPath($stageParent)
    if ($resolved.StartsWith($temporaryRoot + '\', [System.StringComparison]::OrdinalIgnoreCase) -and [System.IO.Path]::GetFileName($resolved) -match '^package-[0-9a-f]{32}$') {
        if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
    }
}
