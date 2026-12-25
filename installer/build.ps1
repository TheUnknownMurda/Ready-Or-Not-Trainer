# Builds dist\Ready-Or-Not-Trainer-Setup.exe : the tool with its own .NET runtime, packed in a per-user installer.
param([string]$Version = "1.1.0", [string]$Runtime = "10.0.15", [string]$Publisher = "TheUnknownMurda", [string]$Site = "https://github.com/TheUnknownMurda/Ready-Or-Not-Trainer", [switch]$Offline)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot
$out = Join-Path $root "dist"
$work = Join-Path $out "work"
$app = Join-Path $work "app"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item $app -ItemType Directory -Force | Out-Null

# 1. l'outil, avec son propre .NET : rien à installer sur le PC du joueur ; tout est recompilé, sans rien reprendre d'un essai précédent
$sources = @()
if ($Offline) { New-Item (Join-Path $work "none") -ItemType Directory | Out-Null; $sources = @("--source", (Join-Path $work "none")) }
dotnet publish (Join-Path $root "src/Toc.App") -c Release -r win-x64 --self-contained true -p:Apercu=non -p:PublishSingleFile=false `
    "-p:RuntimeFrameworkVersion=$Runtime" "-p:Version=$Version" @sources --artifacts-path (Join-Path $work "build") -o $app --nologo -v q
if ($LASTEXITCODE) { throw "dotnet publish : $LASTEXITCODE" }
foreach ($f in "LICENSE.txt", "ThirdPartyNotices.txt") { $from = Join-Path (Split-Path (Get-Command dotnet).Source) $f; if (Test-Path $from) { Copy-Item $from (Join-Path $app "dotnet-$f") } }

# 2. l'installateur, pour le .NET Framework déjà présent dans Windows
$fx = Join-Path $env:windir "Microsoft.NET\Framework64\v4.0.30319"
$sdk = (dotnet --info | Select-String "Base Path:\s*(.+)$").Matches[0].Groups[1].Value.Trim()
$csc = Join-Path $sdk "Roslyn\bincore\csc.dll"
$build = Join-Path $work "Build.cs"
"static class Build { public const string Version = `"$Version`", Publisher = `"$Publisher`", Home = `"$Site`"; }" | Set-Content $build -Encoding UTF8
$refs = "mscorlib", "System", "System.Core", "System.Xaml", "System.Xml", "System.IO.Compression", "System.IO.Compression.FileSystem", "Microsoft.VisualBasic", "WPF\WindowsBase", "WPF\PresentationCore", "WPF\PresentationFramework" | ForEach-Object { "-r:$fx\$_.dll" }
function Compile([string]$to, [string[]]$more) {
    dotnet exec $csc -nologo -noconfig -nostdlib -target:winexe -platform:x64 -optimize -deterministic -langversion:latest "-pathmap:$root=." "-win32icon:$root\src\Toc.App\Assets\toc.ico" "-win32manifest:$PSScriptRoot\setup.manifest" `
        "-resource:$PSScriptRoot\setup.xaml,setup.xaml" "-resource:$root\src\Toc.App\Assets\toc.ico,toc.ico" @refs @more "-out:$to" (Join-Path $PSScriptRoot "Setup.cs") $build
    if ($LASTEXITCODE) { throw "csc : $LASTEXITCODE" }
}
Compile (Join-Path $app "Uninstall.exe") @()

# 3. tout dans un seul fichier
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $work "app.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($app, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$setup = Join-Path $out "Ready-Or-Not-Trainer-Setup.exe"
Compile $setup @("-resource:$zip,app.zip")
Remove-Item $work -Recurse -Force
Get-Item $setup | Select-Object Name, Length, LastWriteTime
(Get-FileHash $setup -Algorithm SHA256).Hash
