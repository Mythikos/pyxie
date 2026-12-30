# The Windows side of start.cmd; start.sh does the same elsewhere. Runs in Windows PowerShell 5.1, which every Windows has.
$ErrorActionPreference = 'Stop'

function Stop-Start([string]$Message) {
	[Console]::Error.WriteLine("start.cmd: $Message")
	exit 1
}

$root = Split-Path -Parent $PSScriptRoot
$options = @($args)
if ($options.Count -gt 0 -and -not $options[0].StartsWith('-')) {
	if (-not (Test-Path -LiteralPath $options[0] -PathType Container)) { Stop-Start "There is no folder $($options[0])." }
	$repository = (Resolve-Path -LiteralPath $options[0]).ProviderPath
	$options = @("--Workspace:Repository=$repository") + @($options | Select-Object -Skip 1)
}

if (-not (Get-Command git -ErrorAction SilentlyContinue)) { Stop-Start 'Git is not installed. Install it from https://git-scm.com/downloads.' }
if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { Stop-Start 'Docker is not installed. Install Docker Desktop from https://docs.docker.com/get-started/get-docker/.' }
# Windows PowerShell turns what a program writes to standard error into an error, so docker runs with errors that do not stop the script.
$ErrorActionPreference = 'Continue'
$engine = docker info --format '{{.OSType}}' 2>$null
if ($LASTEXITCODE -ne 0) { Stop-Start 'Docker does not answer. Start Docker Desktop and run this again.' }
if ($engine -ne 'linux') { Stop-Start 'Docker is running Windows containers. Switch Docker Desktop to Linux containers.' }

$processor = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
$runtime = if ($processor -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
$app = Join-Path $root "artifacts\start\$runtime"
$program = Join-Path $app 'Pyxie.Web.exe'
if (Get-Process -Name 'Pyxie.Web' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $program }) {
	Stop-Start 'Pyxie is already running from this folder. Stop it first with Ctrl+C in its terminal.'
}

Write-Host "Building Pyxie for $runtime. The first build takes a few minutes."
$image = "pyxie-start:$runtime"
docker build --build-arg "RUNTIME=$runtime" --tag $image --file (Join-Path $root 'build\Dockerfile') $root
if ($LASTEXITCODE -ne 0) { Stop-Start 'The build failed. Its last lines above say why.' }

# The image holds files and no program, so the container is only made to copy from.
$new = "$app.new"
if (Test-Path -LiteralPath $new) { Remove-Item -LiteralPath $new -Recurse -Force }
New-Item -ItemType Directory -Force -Path $new | Out-Null
$container = docker create $image none
if ($LASTEXITCODE -ne 0) { Stop-Start 'The build could not be copied out of Docker.' }
docker cp "${container}:/app/." $new
$copied = $LASTEXITCODE
docker rm $container | Out-Null
if ($copied -ne 0) { Stop-Start 'The build could not be copied out of Docker.' }
if (Test-Path -LiteralPath $app) { Remove-Item -LiteralPath $app -Recurse -Force }
Move-Item -LiteralPath $new -Destination $app

# Pyxie's output is watched for the address it listens on.
Set-Location -LiteralPath $app
& $program @options 2>&1 | ForEach-Object {
	$line = "$_"
	Write-Host $line
	if ($line -match 'Now listening on: (\S+)') {
		Write-Host "`nPyxie is running. The board is at $($Matches[1])`nPress Ctrl+C to stop it.`n"
		if (-not $env:PYXIE_NO_BROWSER) { Start-Process $Matches[1] }
	}
	elseif ($line -match 'address already in use') {
		Write-Host "`nAnother program, or another Pyxie, uses that address. Choose one with --urls http://localhost:5290`n"
	}
}
exit $LASTEXITCODE
