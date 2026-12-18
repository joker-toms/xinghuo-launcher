#requires -Version 5.1
<#
.SYNOPSIS
  Decrypt protected/core-source.enc into src/GNN.Core and src/GNN.Rules.
.PARAMETER Password
  Decryption password (if omitted, prompted securely).
.PARAMETER OutputDir
  Extraction root. Defaults to <repo>/src.
#>
param(
    [string]$Password,
    [string]$OutputDir
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

if (-not $Password) {
    $sec = Read-Host '请输入核心源码解密密码' -AsSecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec)
    try { $Password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$encPath = Join-Path $repoRoot 'protected\core-source.enc'
if (-not (Test-Path -LiteralPath $encPath)) { throw "找不到加密文件: $encPath" }
if (-not $OutputDir) { $OutputDir = Join-Path $repoRoot 'src' }

$data = [IO.File]::ReadAllBytes($encPath)
$magic = [Text.Encoding]::ASCII.GetString($data, 0, 8)
if ($magic -ne 'GNNENC01') { throw '加密文件格式不正确（缺少 GNNENC01 标识）' }

$salt = New-Object byte[] 16
$iv = New-Object byte[] 16
[Array]::Copy($data, 8, $salt, 0, 16)
[Array]::Copy($data, 24, $iv, 0, 16)
$cipher = New-Object byte[] ($data.Length - 40)
[Array]::Copy($data, 40, $cipher, 0, $cipher.Length)

$kdf = [Security.Cryptography.Rfc2898DeriveBytes]::new($Password, $salt, 200000, [Security.Cryptography.HashAlgorithmName]::SHA256)
$key = $kdf.GetBytes(32)
$aes = [Security.Cryptography.Aes]::Create()
$aes.KeySize = 256; $aes.Mode = 'CBC'; $aes.Padding = 'PKCS7'
$aes.Key = $key; $aes.IV = $iv
try {
    $dec = $aes.CreateDecryptor()
    $plain = $dec.TransformFinalBlock($cipher, 0, $cipher.Length)
} catch {
    throw '解密失败：密码错误或文件已损坏'
} finally {
    $aes.Dispose()
}

$zipPath = Join-Path ([IO.Path]::GetTempPath()) ("gnn_core_dec_{0}.zip" -f [Guid]::NewGuid().ToString('N'))
try {
    [IO.File]::WriteAllBytes($zipPath, $plain)
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
    Expand-Archive -LiteralPath $zipPath -DestinationPath $OutputDir -Force
    Write-Host "已解密并解压到: $OutputDir"
} finally {
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
}