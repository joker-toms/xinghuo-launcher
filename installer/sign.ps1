# 星火启动器 GNN 代码签名脚本
# 用法：pwsh -NoProfile -ExecutionPolicy Bypass -File installer\sign.ps1 <文件1> [<文件2> ...]
# 证书：当前用户证书库 Cert:\CurrentUser\My 中的 "CN=GNN Spark Launcher"（自签名代码签名证书）
# 算法：SHA-256 + RFC3161/Authenticode 时间戳（DigiCert）
param(
    [Parameter(Mandatory = $true, ValueFromRemainingArguments = $true)]
    [string[]]$Path
)

$ErrorActionPreference = 'Stop'
$thumbprint = '43B75CB40911AEA1380850B695F49D3C7ED6330B'
$cert = Get-ChildItem Cert:\CurrentUser\My |
    Where-Object { $_.Thumbprint -eq $thumbprint -and $_.HasPrivateKey } |
    Select-Object -First 1
if (-not $cert) {
    throw "未找到代码签名证书（Thumbprint=$thumbprint）。请先导入或重新创建 GNN 代码签名证书。"
}

foreach ($p in $Path) {
    if (-not (Test-Path -LiteralPath $p)) {
        throw "待签名文件不存在：$p"
    }
    $sig = Set-AuthenticodeSignature -FilePath $p -Certificate $cert -HashAlgorithm SHA256 -TimestampServer 'http://timestamp.digicert.com'
    if ($sig.Status -notin @('Valid', 'UnknownError')) {
        throw "签名失败：$p → $($sig.Status) $($sig.StatusMessage)"
    }
    Write-Output "已签名 $p [$($sig.Status)]"
}