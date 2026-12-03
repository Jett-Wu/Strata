$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
[xml]$logo = Get-Content (Join-Path $root 'assets/strata.svg') -Raw -Encoding UTF8
$shape = [Windows.Media.Geometry]::Parse($logo.svg.path.d)
$icons = foreach ($size in 16,20,24,32,40,48,64,128,256) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $gfx = $visual.RenderOpen()
    $gfx.PushTransform([Windows.Media.ScaleTransform]::new($size / 48.0,$size / 48.0))
    $gfx.DrawRoundedRectangle([Windows.Media.BrushConverter]::new().ConvertFromString('#2D2D34'),$null,[Windows.Rect]::new(0,0,48,48),10,10)
    $gfx.PushTransform([Windows.Media.TranslateTransform]::new(4,4))
    $gfx.PushTransform([Windows.Media.ScaleTransform]::new(0.83,0.83))
    $gfx.DrawGeometry([Windows.Media.BrushConverter]::new().ConvertFromString('#F0EDF8'),$null,$shape)
    $gfx.Pop(); $gfx.Pop(); $gfx.Pop(); $gfx.Close()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.MemoryStream]::new()
    $png.Save($stream)
    [PSCustomObject]@{ Size=$size; Bytes=$stream.ToArray() }
    $stream.Dispose()
}
$stream = [IO.File]::Create((Join-Path $root 'assets/strata.ico'))
$writer = [IO.BinaryWriter]::new($stream)
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$icons.Count)
    $offset = 6 + 16 * $icons.Count
    foreach ($icon in $icons) {
        $sizeByte = [byte]($icon.Size % 256)
        $writer.Write($sizeByte); $writer.Write($sizeByte); $writer.Write([uint16]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$icon.Bytes.Length); $writer.Write([uint32]$offset)
        $offset += $icon.Bytes.Length
    }
    foreach ($icon in $icons) { $writer.Write([byte[]]$icon.Bytes) }
} finally { $writer.Dispose() }
# The OS ships these desktop assemblies. Using them also permits offline builds without a developer pack.
$framework = Join-Path $env:windir 'Microsoft.NET/Framework64/v4.0.30319'
if (!(Test-Path -LiteralPath $framework)) { $framework = Join-Path $env:windir 'Microsoft.NET/Framework/v4.0.30319' }
dotnet build (Join-Path $root 'src/Strata.csproj') -c Release "-p:FrameworkPathOverride=$framework" -p:AutomaticallyUseReferenceAssemblyPackages=false --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$release = Join-Path $root 'src/bin/Release/net48/Strata.exe'
$exe = Join-Path $root 'Strata.exe'
$staged = Join-Path $root ([guid]::NewGuid().ToString('N') + '.tmp')
try {
    [IO.File]::Copy($release, $staged)
    if ([IO.File]::Exists($exe)) {
        [IO.File]::Replace($staged, $exe, [System.Management.Automation.Language.NullString]::Value)
    } else {
        [IO.File]::Move($staged, $exe)
    }
} finally { [IO.File]::Delete($staged) }
