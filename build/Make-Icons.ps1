<#
.SYNOPSIS
  Gera os rasters do logo a partir dos SVG de assets\brand, usando o Edge headless que já vem no Windows.

.DESCRIPTION
  Saídas:
    assets\brand\png\macdock-{16,20,24,32,40,48,64,128,256,512}.png
    src\MacDock.App\Assets\MacDock.ico   (16, 20, 24, 32, 40, 48, 64 em BMP 32 bits e 256 em PNG)
    docs\img\macdock-logo-macos-dock-windows-11.svg (cópia de assets\brand\macdock-icon.svg)
    docs\img\macdock-banner-macos-dock-windows-11.png (1280x640, de assets\brand\banner.svg)
  De 16 a 32 px usa assets\brand\macdock-icon-small.svg (desenho simplificado para ficar legível).
  Cada SVG é desenhado pelo Edge no tamanho final (sem reduzir de 512), com fundo transparente.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build\Make-Icons.ps1
#>
[CmdletBinding()]
param([string]$Edge)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$raiz  = Split-Path -Parent $PSScriptRoot
$brand = Join-Path $raiz 'assets\brand'
$pngs  = Join-Path $brand 'png'
$ico   = Join-Path $raiz 'src\MacDock.App\Assets\MacDock.ico'
$img   = Join-Path $raiz 'docs\img'

if (-not $Edge) {
    $Edge = @(
        "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
        "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe",
        "$env:LOCALAPPDATA\Microsoft\Edge\Application\msedge.exe"
    ) | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
}
if (-not $Edge) { throw 'msedge.exe não encontrado. Passe o caminho com -Edge.' }

$tmp = Join-Path ([IO.Path]::GetTempPath()) ('macdock-icons-' + [guid]::NewGuid().ToString('N'))
$perfil = Join-Path $tmp 'perfil'
New-Item -ItemType Directory -Force -Path $tmp, $pngs, (Split-Path -Parent $ico), $img | Out-Null

# Desenha o SVG em $Largura x $Altura com fundo transparente e devolve um Bitmap 32 bpp.
function Render-Svg([string]$Svg, [int]$Largura, [int]$Altura) {
    $uri  = ([Uri](Resolve-Path -LiteralPath $Svg).Path).AbsoluteUri
    $html = Join-Path $tmp "r-$Largura-$Altura.html"
    $shot = Join-Path $tmp "r-$Largura-$Altura.png"
    # Janela maior que a imagem: o Edge pode reservar alguns pixels; recorta-se o canto superior esquerdo.
    $jl = [Math]::Max($Largura, 600) + 40
    $ja = [Math]::Max($Altura, 600) + 40
    @"
<!doctype html><html><head><meta charset="utf-8"><style>
html,body{margin:0;padding:0;background:transparent;overflow:hidden}
img{display:block;width:${Largura}px;height:${Altura}px}
</style></head><body><img src="$uri"></body></html>
"@ | Set-Content -LiteralPath $html -Encoding UTF8
    if (Test-Path -LiteralPath $shot) { Remove-Item -LiteralPath $shot -Force }
    $argsEdge = @(
        '--headless=new', '--disable-gpu', '--hide-scrollbars', '--no-first-run', '--no-default-browser-check',
        '--disable-extensions', '--force-device-scale-factor=1', '--default-background-color=00000000',
        "--user-data-dir=`"$perfil`"", "--window-size=$jl,$ja", "--screenshot=`"$shot`"",
        "`"$(([Uri]$html).AbsoluteUri)`""
    )
    $p = Start-Process -FilePath $Edge -ArgumentList $argsEdge -PassThru -WindowStyle Hidden
    if (-not $p.WaitForExit(60000)) { $p.Kill(); throw "Edge não terminou ao desenhar $Svg" }
    for ($i = 0; $i -lt 50 -and -not (Test-Path -LiteralPath $shot); $i++) { Start-Sleep -Milliseconds 100 }
    if (-not (Test-Path -LiteralPath $shot)) { throw "Edge não gerou o print de $Svg" }

    $bruto = [System.Drawing.Bitmap]::FromFile($shot)
    try {
        $saida = New-Object System.Drawing.Bitmap($Largura, $Altura, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($saida)
        $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
        $g.DrawImage($bruto, (New-Object System.Drawing.Rectangle(0, 0, $Largura, $Altura)),
            0, 0, $Largura, $Altura, [System.Drawing.GraphicsUnit]::Pixel)
        $g.Dispose()
        return $saida
    } finally { $bruto.Dispose() }
}

# Entrada do ICO em BMP 32 bits (BITMAPINFOHEADER + pixels de baixo para cima + máscara AND).
function Get-IcoDib([System.Drawing.Bitmap]$Bmp) {
    $n = $Bmp.Width
    $ms = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter($ms)
    $w.Write([int]40); $w.Write([int]$n); $w.Write([int]($n * 2)); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
    $rect = New-Object System.Drawing.Rectangle(0, 0, $n, $n)
    $data = $Bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bytes = New-Object byte[] ($data.Stride * $n)
    [Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
    $Bmp.UnlockBits($data)
    for ($y = $n - 1; $y -ge 0; $y--) { $w.Write($bytes, $y * $data.Stride, $n * 4) }
    $linhaMascara = [int]([Math]::Ceiling($n / 32.0) * 4)
    for ($y = $n - 1; $y -ge 0; $y--) {
        $linha = New-Object byte[] $linhaMascara
        for ($x = 0; $x -lt $n; $x++) {
            if ($bytes[$y * $data.Stride + $x * 4 + 3] -eq 0) { $linha[[int][Math]::Floor($x / 8)] = $linha[[int][Math]::Floor($x / 8)] -bor (0x80 -shr ($x % 8)) }
        }
        $w.Write($linha)
    }
    $w.Flush()
    return ,$ms.ToArray()
}

function Get-PngBytes([System.Drawing.Bitmap]$Bmp) {
    $ms = New-Object IO.MemoryStream
    $Bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return ,$ms.ToArray()
}

try {
    $grande  = Join-Path $brand 'macdock-icon.svg'
    $pequeno = Join-Path $brand 'macdock-icon-small.svg'
    $tamanhos = 16, 20, 24, 32, 40, 48, 64, 128, 256, 512
    $tamanhosIco = 16, 20, 24, 32, 40, 48, 64, 256
    $bitmaps = @{}
    foreach ($t in $tamanhos) {
        $fonte = if ($t -le 32) { $pequeno } else { $grande }
        $bmp = Render-Svg $fonte $t $t
        $destino = Join-Path $pngs "macdock-$t.png"
        $bmp.Save($destino, [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmaps[$t] = $bmp
        Write-Host "PNG $t px  <- $(Split-Path -Leaf $fonte)"
    }

    # ICO: ICONDIR (6 bytes) + ICONDIRENTRY (16 bytes cada) + imagens.
    $imagens = foreach ($t in $tamanhosIco) { , $(if ($t -ge 256) { Get-PngBytes $bitmaps[$t] } else { Get-IcoDib $bitmaps[$t] }) }
    $fs = [IO.File]::Create($ico)
    try {
        $w = New-Object IO.BinaryWriter($fs)
        $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$tamanhosIco.Count)
        $offset = 6 + 16 * $tamanhosIco.Count
        for ($i = 0; $i -lt $tamanhosIco.Count; $i++) {
            $t = $tamanhosIco[$i]
            $lado = if ($t -ge 256) { 0 } else { $t }
            $w.Write([byte]$lado); $w.Write([byte]$lado); $w.Write([byte]0); $w.Write([byte]0)
            $w.Write([int16]1); $w.Write([int16]32)
            $w.Write([int]$imagens[$i].Length); $w.Write([int]$offset)
            $offset += $imagens[$i].Length
        }
        foreach ($b in $imagens) { $w.Write([byte[]]$b) }
        $w.Flush()
    } finally { $fs.Dispose() }
    Write-Host "ICO $ico ($($tamanhosIco -join ', ') px)"

    Copy-Item -LiteralPath $grande -Destination (Join-Path $img 'macdock-logo-macos-dock-windows-11.svg') -Force
    $banner = Render-Svg (Join-Path $brand 'banner.svg') 1280 640
    $banner.Save((Join-Path $img 'macdock-banner-macos-dock-windows-11.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    $banner.Dispose()
    Write-Host "Banner $(Join-Path $img 'macdock-banner-macos-dock-windows-11.png') (1280x640) e macdock-logo-macos-dock-windows-11.svg"
} finally {
    foreach ($b in $bitmaps.Values) { $b.Dispose() }
    Start-Sleep -Milliseconds 300
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
