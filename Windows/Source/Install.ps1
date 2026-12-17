$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
if (-not [Environment]::Is64BitOperatingSystem) {throw '64-bit Windows required'}
if (Get-Process -Name Repla -ErrorAction SilentlyContinue) {throw 'Close Repla from the system tray and try again.'}
Write-Host '1/4  Building Repla with Windows .NET Framework'
$source = Join-Path $root 'Source'
$builder = Join-Path $source 'Build.ps1'
& $builder
if (-not (Test-Path -LiteralPath (Join-Path $root 'Repla.exe'))) {throw 'Build failed'}
Write-Host '2/4  Preparing portable Python'
$runtime = Join-Path $root 'runtime'
$python = Join-Path $runtime 'python.exe'
if (-not (Test-Path -LiteralPath (Join-Path $runtime 'python311._pth'))) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $archive = Join-Path $root 'python-3.11.9-embed-amd64.zip'
    $client = New-Object System.Net.WebClient
    try { $client.DownloadFile('https://www.python.org/ftp/python/3.11.9/python-3.11.9-embed-amd64.zip',$archive) }
    finally { $client.Dispose() }
    if ((Get-FileHash -LiteralPath $archive -Algorithm MD5).Hash -ne '6d9aa08531d48fcc261ba667e2df17c4') { throw 'Incomplete Python download' }
    Expand-Archive -LiteralPath $archive -DestinationPath $runtime -Force
    Remove-Item -LiteralPath $archive
}
@('python311.zip','.','Lib\site-packages','import site') | Set-Content -LiteralPath (Join-Path $runtime 'python311._pth') -Encoding Ascii
Write-Host '3/4  Installing CPU engine and language models'
& $python -I -u (Join-Path $source 'setup_models.py')
if ($LASTEXITCODE -ne 0) {throw 'Download or model installation failed. Retry Install.cmd.'}
Write-Host '4/4  Translating two local test phrases without a network connection'
& $python -I -u (Join-Path $source 'engine.py') --check
if ($LASTEXITCODE -ne 0) {throw 'Model test failed. For a DLL error install Microsoft Visual C++ 2015-2022 x64 Runtime.'}
Write-Host 'Ready. Next time run Repla.exe.'
