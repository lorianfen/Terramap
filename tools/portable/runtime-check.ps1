param([switch]$TestMode)

$title = 'Terramap - 缺少 .NET 运行时'
$message = @'
未检测到 Microsoft .NET 8 Desktop Runtime（x64）。

Terramap 需要它才能启动。

点击“确定”后会打开微软官方 .NET 下载页面。
请安装 .NET 8 Desktop Runtime（x64），然后重新运行
“启动Terramap.cmd”。
'@

if ($TestMode) {
    Write-Output $message
    exit 0
}

try {
    $shell = New-Object -ComObject WScript.Shell
    [void]$shell.Popup($message, 0, $title, 48)
}
catch {
    # 即使弹窗不可用，仍然尝试打开官方下载页面。
}

Start-Process 'https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0'
