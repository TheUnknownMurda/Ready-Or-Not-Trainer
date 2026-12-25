# Assemble gate.asm -> gate.bin (necessite les Build Tools Visual Studio 2022, inutile pour compiler l'application)
$ErrorActionPreference = 'Stop'
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
$msvc = Get-ChildItem "$vs\VC\Tools\MSVC" | Sort-Object Name -Descending | Select-Object -First 1
$bin = "$($msvc.FullName)\bin\Hostx64\x64"
$tmp = Join-Path $env:TEMP "toc-gate"
New-Item -ItemType Directory -Force $tmp | Out-Null
& "$bin\ml64.exe" /nologo /c /Fo "$tmp\gate.obj" "$PSScriptRoot\gate.asm"
if ($LASTEXITCODE) { throw "ml64" }
& "$bin\link.exe" /nologo /DLL /NOENTRY /NODEFAULTLIB /MACHINE:X64 /SECTION:.text,ERW /OUT:"$tmp\gate.dll" "$tmp\gate.obj"
if ($LASTEXITCODE) { throw "link" }
$pe = [IO.File]::ReadAllBytes("$tmp\gate.dll")
$e = [BitConverter]::ToInt32($pe, 0x3C)
$n = [BitConverter]::ToUInt16($pe, $e + 6)
$o = $e + 24 + [BitConverter]::ToUInt16($pe, $e + 20)
for ($i = 0; $i -lt $n; $i++, ($o += 40)) {
    $name = [Text.Encoding]::ASCII.GetString($pe, $o, 8).TrimEnd([char]0)
    if ($name -eq '.text') {
        $vs_ = [BitConverter]::ToInt32($pe, $o + 8); $raw = [BitConverter]::ToInt32($pe, $o + 20); $rs = [BitConverter]::ToInt32($pe, $o + 16)
        $out = New-Object byte[] 0x1060
        [Array]::Copy($pe, $raw, $out, 0, [Math]::Min($rs, $out.Length))
        [IO.File]::WriteAllBytes("$PSScriptRoot\gate.bin", $out)
        "gate.bin : $($out.Length) octets (section $vs_)"
    }
}
