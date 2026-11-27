$ErrorActionPreference = 'Stop'
$expected = Join-Path $PSScriptRoot 'build\com.linereader.desktop.json'
foreach ($browser in @('Microsoft\Edge', 'Google\Chrome')) {
    $key = 'HKCU:\Software\' + $browser + '\NativeMessagingHosts\com.linereader.desktop'
    if (Test-Path -LiteralPath $key) {
        $actual = (Get-Item -LiteralPath $key).GetValue('')
        if ($actual -eq $expected) { Remove-Item -LiteralPath $key -ErrorAction Stop }
        else { Write-Output ('此浏览器已指向其他安装位置，保留其设置：' + $browser) }
    }
}
Write-Output '本安装位置的本机连接已解除。可在浏览器扩展页移除“行间”。'
Write-Output '阅读进度保存在当前用户 LocalAppData\LineReader，应用源码和进度均已保留。'
