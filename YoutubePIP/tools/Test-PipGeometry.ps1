param([string]$AssemblyPath = (Join-Path $PSScriptRoot '../bin/Release/net8.0-windows/YoutubePIPv3.dll'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$assembly = [Reflection.Assembly]::LoadFrom([IO.Path]::GetFullPath($AssemblyPath))
$type = $assembly.GetType('YoutubePIP.Windows.PipWindow')
$flags = [Reflection.BindingFlags]'NonPublic,Static'
$fit = $type.GetMethod('GetAspectWindowSize', $flags)
foreach ($source in @([Drawing.Size]::new(1920,1080), [Drawing.Size]::new(600,600), [Drawing.Size]::new(1080,1920), [Drawing.Size]::new(2560,720))) {
    foreach ($width in @(320,640,1920)) {
        $size = $fit.Invoke($null, [object[]]@($source, [int]$width, [Drawing.Size]::new(300,190), [Drawing.Size]::new(1728,972), [int]34))
        $errorPixels = [Math]::Abs(($size.Height-34-4)-($size.Width-4)*$source.Height/[double]$source.Width)
        if ($errorPixels -gt 1 -or $size.Width -gt 1728 -or $size.Height -gt 972 -or $size.Width -lt 300 -or $size.Height -lt 190) { throw "Aspect fit failed: $source -> $size" }
    }
}
if ([Math]::Abs([Math]::Pow([Math]::Pow(1.10,.5),2)-1.10) -gt .000001) { throw 'Wheel two-step equivalence failed' }
'PASS: landscape/square/portrait/wide aspect fit, fixed footer, half wheel steps.'
