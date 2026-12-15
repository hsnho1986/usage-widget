# 윈도우에 내장된 C# 컴파일러로 위젯과 설치 파일을 만든다. 별도 설치가 필요 없다.
param([string]$Version)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
# release.json: 버전, 깃허브 저장소("계정/이름"), 업데이트 서명 확인용 공개 키
$release = Get-Content (Join-Path $root 'release.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $Version) { $Version = $release.version }
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$build = New-Item -ItemType Directory -Force (Join-Path $root 'build')
$dist = New-Item -ItemType Directory -Force (Join-Path $root 'dist')
$icon = Join-Path $root 'assets\app.ico'

$versionFile = Join-Path $build 'Version.cs'
@"
[assembly: System.Reflection.AssemblyVersion("$Version.0")]
[assembly: System.Reflection.AssemblyFileVersion("$Version.0")]
static class BuildInfo
{
    public static readonly string Repo = "$($release.repo)";
    public static readonly string PublicKey = "$($release.publicKey)";
}
"@ | Out-File $versionFile -Encoding utf8

function Invoke-Csc($out, $sources, $resources) {
    $refs = 'PresentationFramework', 'PresentationCore', 'WindowsBase', 'System.Xaml', 'UIAutomationTypes',
            'System.Web.Extensions', 'System.Security', 'System.Windows.Forms', 'System.Drawing' |
        ForEach-Object { "/r:$_.dll" }
    & (Join-Path $framework 'csc.exe') /nologo /target:winexe /optimize+ /warnaserror+ /codepage:65001 /utf8output `
        "/out:$out" "/win32icon:$icon" "/lib:$framework,$framework\WPF" $refs $resources $versionFile $sources
    if ($LASTEXITCODE -ne 0) { throw "build failed: $out" }
}

$widget = Join-Path $build 'UsageWidget.exe'
$marks = Get-ChildItem (Join-Path $root 'assets\marks') -Filter *.png | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" }
Invoke-Csc $widget (Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }) (@("/resource:$icon,app.ico") + $marks)

$setup = Join-Path $dist 'UsageWidget-Setup.exe'
Invoke-Csc $setup (Join-Path $root 'setup\Setup.cs') @("/resource:$icon,app.ico", "/resource:$widget,UsageWidget.exe")
Write-Output "OK: $setup"