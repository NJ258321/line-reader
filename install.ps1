$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$exe = Join-Path $root 'build\LineReader.NativeHost.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw '请先运行 build.ps1 生成桌面程序。' }
$manifest = Get-Content -LiteralPath (Join-Path $root 'extension\manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$sha = [System.Security.Cryptography.SHA256]::Create()
try { $hash = $sha.ComputeHash([Convert]::FromBase64String($manifest.key)) } finally { $sha.Dispose() }
$id = -join ($hash[0..15] | ForEach-Object { [char](97 + ($_ -shr 4)); [char](97 + ($_ -band 15)) })
$hostManifest = Join-Path $root 'build\com.linereader.desktop.json'
$config = [ordered]@{ name = 'com.linereader.desktop'; description = 'LineReader local desktop bridge'; path = $exe; type = 'stdio'; allowed_origins = @('chrome-extension://' + $id + '/') }
[System.IO.File]::WriteAllText($hostManifest, ($config | ConvertTo-Json -Depth 4), [System.Text.UTF8Encoding]::new($false))
foreach ($browser in @('Microsoft\Edge', 'Google\Chrome')) {
    $key = 'HKCU:\Software\' + $browser + '\NativeMessagingHosts\com.linereader.desktop'
    New-Item -Path $key -Force | Out-Null
    Set-Item -LiteralPath $key -Value $hostManifest
}
Write-Output '本机连接已安装到当前 Windows 用户。'
Write-Output ('扩展目录：' + (Join-Path $root 'extension'))
Write-Output ('扩展 ID：' + $id)
Write-Output '接下来在 Edge 或 Chrome 扩展管理页加载此目录。'
