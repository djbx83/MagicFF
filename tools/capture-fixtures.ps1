<#
.SYNOPSIS
  Captures real ffmpeg output into test fixtures.
.EXAMPLE
  ./tools/capture-fixtures.ps1 -Ffmpeg "C:\path\to\ffmpeg.exe"
#>
param(
    [Parameter(Mandatory = $true)][string]$Ffmpeg,
    [string]$OutDir = (Join-Path $PSScriptRoot "..\tests\MagicFF.Core.Tests\Fixtures")
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $OutDir | Out-Null

function Invoke-Ff([string[]]$ArgList) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Ffmpeg
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    $psi.Arguments = (@('-hide_banner') + $ArgList | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $p = [System.Diagnostics.Process]::Start($psi)
    $errTask = $p.StandardError.ReadToEndAsync()
    $out = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit()
    return $out + $errTask.Result
}

$lists = 'version','buildconf','encoders','decoders','muxers','demuxers','filters','bsfs','protocols','pix_fmts','sample_fmts','hwaccels'
foreach ($l in $lists) {
    $text = Invoke-Ff @("-$l")
    [System.IO.File]::WriteAllText((Join-Path $OutDir "$l.txt"), $text, (New-Object System.Text.UTF8Encoding($false)))
}

$helps = 'encoder=libx264','encoder=aac','encoder=h264_nvenc','encoder=libsvtav1','decoder=h264','decoder=libdav1d',
         'muxer=mp4','demuxer=hls','filter=scale','filter=amix','filter=overlay','bsf=h264_mp4toannexb','protocol=http',
         'filter=buffersink','filter=abuffersink','filter=swapuv','bsf=side_data'
foreach ($h in $helps) {
    $text = Invoke-Ff @('-h', $h)
    $name = 'help_' + ($h -replace '=', '_') + '.txt'
    [System.IO.File]::WriteAllText((Join-Path $OutDir $name), $text, (New-Object System.Text.UTF8Encoding($false)))
}
Get-ChildItem $OutDir | Select-Object Name, Length
