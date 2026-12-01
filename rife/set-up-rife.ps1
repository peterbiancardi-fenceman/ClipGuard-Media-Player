# ClipGuard Media Player 1.2.3: sets up RIFE 48p on this PC from the vs-mlrt files the user
# downloaded (https://github.com/AmusementClub/vs-mlrt/releases/tag/v15.16):
#   vsmlrt-cuda.v15.16.7z.001, vsmlrt-cuda.v15.16.7z.002, VSTRT-Windows-x64.v15.16.7z, models.v15.16.7z
# It unpacks NVIDIA TensorRT, trtexec and the RIFE v4.6 model into %LOCALAPPDATA%\ClipGuard\rife,
# builds the 1080p engine for this GPU (1920x1088, fp16) and tells the renderer where TensorRT is.
# Nothing is downloaded here.
$ErrorActionPreference = 'Continue'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$z = Join-Path $here '7zr.exe'
$names = 'vsmlrt-cuda.v15.16.7z.001', 'vsmlrt-cuda.v15.16.7z.002', 'VSTRT-Windows-x64.v15.16.7z', 'models.v15.16.7z'

function Fail($m) { Write-Host ''; Write-Host ('FAILED: ' + $m) -ForegroundColor Yellow; Read-Host 'Press Enter to close'; exit 1 }
function HasAll($d) { foreach ($n in $names) { if (-not (Test-Path (Join-Path $d $n))) { return $false } }; return $true }

if (-not (Test-Path $z)) { Fail '7zr.exe is missing next to this script. Reinstall ClipGuard Media Player.' }

# the folder with the 4 files: Downloads if they are there, else ask
$src = Join-Path $env:USERPROFILE 'Downloads'
if (-not (HasAll $src)) {
  Add-Type -AssemblyName System.Windows.Forms
  $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
  $dlg.Description = 'Choose the folder with the 4 vs-mlrt v15.16 files'
  if ($dlg.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) { Fail 'no folder chosen' }
  $src = $dlg.SelectedPath
}
$missing = $names | Where-Object { -not (Test-Path (Join-Path $src $_)) }
if ($missing) { Fail ('not in ' + $src + ': ' + ($missing -join ', ')) }

$dst = Join-Path $env:LOCALAPPDATA 'ClipGuard\rife'
$cuda = Join-Path $dst 'tensorrt'
$tools = Join-Path $dst 'vstrt'
$models = Join-Path $dst 'models'
New-Item -ItemType Directory -Force -Path $dst, $cuda, $tools, $models | Out-Null
$log = Join-Path $dst 'setup-log.txt'
Set-Content -Path $log -Value ('ClipGuard RIFE setup ' + (Get-Date)) -Encoding UTF8

Write-Host 'Unpacking NVIDIA TensorRT (a few minutes)...'
$o = & $z x (Join-Path $src 'vsmlrt-cuda.v15.16.7z.001') ('-o' + $cuda) -y 2>&1 | Out-String
Add-Content -Path $log -Value ("===== tensorrt`r`n" + $o)
$dll = Get-ChildItem -Path $cuda -Recurse -Filter 'nvinfer_10.dll' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $dll) { Fail ('TensorRT was not unpacked. See ' + $log) }

Write-Host 'Unpacking trtexec...'
$o = & $z x (Join-Path $src 'VSTRT-Windows-x64.v15.16.7z') ('-o' + $tools) -y 2>&1 | Out-String
Add-Content -Path $log -Value ("===== vstrt`r`n" + $o)
$te = Get-ChildItem -Path $tools -Recurse -Filter 'trtexec.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $te) { Fail ('trtexec.exe not found in VSTRT-Windows-x64.v15.16.7z. See ' + $log) }
Copy-Item $te.FullName (Join-Path $dll.DirectoryName 'trtexec.exe') -Force
$trt = Get-Item (Join-Path $dll.DirectoryName 'trtexec.exe')

Write-Host 'Unpacking the RIFE model...'
$o = & $z x (Join-Path $src 'models.v15.16.7z') ('-o' + $models) -y -r 'rife_v4.6.onnx' 2>&1 | Out-String
Add-Content -Path $log -Value ("===== models`r`n" + $o)
$onnx = Get-ChildItem -Path $models -Recurse -Filter 'rife_v4.6.onnx' -ErrorAction SilentlyContinue | Where-Object { $_.Directory.Name -eq 'rife' } | Select-Object -First 1
if (-not $onnx) { $onnx = Get-ChildItem -Path $models -Recurse -Filter 'rife_v4.6.onnx' -ErrorAction SilentlyContinue | Select-Object -First 1 }
if (-not $onnx) { Fail ('rife_v4.6.onnx not found in models.v15.16.7z. See ' + $log) }

Write-Host 'Building RIFE for this GPU (1920x1088, fp16): a few minutes...'
$engine = Join-Path $dst 'rife.engine'
if (Test-Path $engine) { Remove-Item -Force $engine }
$env:PATH = $trt.DirectoryName + ';' + $env:PATH
$a = @(('--onnx=' + $onnx.FullName), '--shapes=input:1x11x1088x1920', '--fp16', '--inputIOFormats=fp16:chw', '--outputIOFormats=fp16:chw',
       ('--saveEngine=' + $engine), '--skipInference', ('--timingCacheFile=' + (Join-Path $dst 'timing.cache')))
$o = & $trt.FullName @a 2>&1 | Out-String
Add-Content -Path $log -Value ("===== build`r`n" + $o)
if (-not (Test-Path $engine) -or (Get-Item $engine).Length -lt 100000) { Fail ('the engine was not built. See ' + $log) }
[IO.File]::WriteAllText((Join-Path $dst 'path.txt'), $trt.DirectoryName, (New-Object Text.UTF8Encoding($false)))

Write-Host ''
Write-Host 'Done: RIFE is set up.' -ForegroundColor Green
Write-Host 'Windows: use a custom 3840 x 2160 47.952 Hz mode, Match frame rate off.'
Write-Host 'Settings > RIFE 48p: 20-30% is a good start. The downloaded files can be deleted now.'
Read-Host 'Press Enter to close'
