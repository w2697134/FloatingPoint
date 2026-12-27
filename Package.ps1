$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
$stage=$null
try{
    & ./src/Build.ps1 -TestBuild
    & ./tests/ProductTests.exe
    if($LASTEXITCODE){throw 'Test failed'}
    & ./src/Build.ps1
    $stage=New-Item -Type Directory -Path ("dist/stage-"+[guid]::NewGuid().ToString('N')) -Force
    Copy-Item src/浮点.exe,src/FloatingPoint.ico,src/native,README.md -Destination $stage.FullName -Recurse
    Copy-Item src/lib/Notices.txt "$stage/Library-Notices.txt"
    Copy-Item src/web/dist/notices.txt "$stage/Web-Notices.txt"
    $zip='dist/FloatingPoint-win-x64.zip'
    Compress-Archive "$stage/*" $zip -Force
    $exe='dist/FloatingPoint-Setup.exe'
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /codepage:65001 /t:winexe /platform:x64 /win32icon:src/FloatingPoint.ico /win32manifest:src/app.manifest /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:Microsoft.CSharp.dll "/resource:$zip,app.zip" "/out:$exe" Installer.cs
    if($LASTEXITCODE){throw 'Installer build failed'}
    $proc=Start-Process -FilePath (Resolve-Path $exe).Path -ArgumentList '--verify' -Wait -PassThru -WindowStyle Hidden
    if($proc.ExitCode){throw 'Installer verification failed'}
    Get-FileHash $exe,$zip|ForEach-Object {"$($_.Hash)  $(Split-Path $_.Path -Leaf)"}|Set-Content dist/SHA256SUMS.txt -Encoding ascii
}finally{
    if($stage -and (Test-Path $stage.FullName)){Remove-Item -LiteralPath $stage.FullName -Recurse -Force -ErrorAction SilentlyContinue}
    Pop-Location
}

