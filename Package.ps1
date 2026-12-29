$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try{
    & ./src/Build.ps1
    $out=New-Item -ItemType Directory -Path 'dist' -Force
    $dir=New-Item -ItemType Directory -Path (Join-Path $out.FullName ([guid]::NewGuid().ToString('N')))
    Copy-Item src/浮点.exe,src/FloatingPoint.ico,src/native,src/reference,README.md,AGENTS.md $dir.FullName -Recurse
    Copy-Item src/lib/Notices.txt "$dir/Library-Notices.txt"
    Copy-Item src/web/dist/notices.txt "$dir/Web-Notices.txt"
    $name='FloatingPoint-Desktop-2.3.1-win-x64.zip'
    Compress-Archive "$dir/*" "dist/$name" -Force
    "$((Get-FileHash "dist/$name").Hash)  $name"|Set-Content dist/SHA256SUMS.txt -Encoding ascii
}finally{Pop-Location}
