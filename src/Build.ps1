param([switch]$TestBuild)
$ErrorActionPreference = 'Stop'
Push-Location
try {
Set-Location -LiteralPath $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$libs = @("WindowsBase","PresentationCore","PresentationFramework") | ForEach-Object { "/r:$fx\WPF\$_.dll" }
$flags = @('/nologo','/optimize+','/codepage:65001','/platform:x64','/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll','/r:System.Net.Http.dll','/r:System.Drawing.dll') + $libs
$flags += @('/resource:reference/LOCAL.md,LOCAL.md','/resource:reference/CLOUD.md,CLOUD.md','/resource:lib\Notices.txt,Notices.txt','/r:System.Numerics.dll',"/r:$fx\netstandard.dll",'/resource:extract.py,extract.py')
foreach($file in Get-ChildItem -LiteralPath lib -Filter *.dll | Where-Object Name -NotLike "Microsoft.Web.WebView2*"){
    $flags += @("/r:$($file.FullName)","/resource:$($file.FullName),lib.$($file.Name)")
}
$sources = @('App.cs') + @(Get-ChildItem -LiteralPath Core,Platform,Services,UI -File -Filter '*.cs' | Sort-Object FullName | Select-Object -ExpandProperty FullName)
if($TestBuild) {
    Copy-Item -LiteralPath native -Destination ..\tests -Recurse -Force
    & "$fx\csc.exe" @flags /r:System.Security.dll /define:FLOAT_TEST /win32icon:FloatingPoint.ico /t:exe /main:ProductTests /out:..\tests\ProductTests.exe @sources ..\tests\ProductTests.cs
} else {
    & "$fx\csc.exe" @flags /r:System.Security.dll /t:winexe /win32icon:FloatingPoint.ico /win32manifest:app.manifest /out:浮点.exe @sources
}
if($LASTEXITCODE) {throw "Build failed"}
} finally { Pop-Location }
