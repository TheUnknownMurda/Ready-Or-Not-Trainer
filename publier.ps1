# Fabrique l'exe livré dans le dossier TOC (réglages, cartes et sauvegardes qui s'y trouvent sont conservés).
Set-Location $PSScriptRoot
dotnet publish src/Toc.App -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:Apercu=non -p:GenerateDocumentationFile=false -o TOC --nologo -v q
if ($LASTEXITCODE) { exit $LASTEXITCODE }
Get-Item TOC/TOC.exe | Select-Object Name, Length, LastWriteTime
