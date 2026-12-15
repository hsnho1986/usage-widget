# 설치 파일에 서명하고 자동 업데이트용 update.json을 만든다.
# 깃허브에서는 SIGNING_KEY 비밀 값을, 내 PC에서는 %USERPROFILE%\.usage-widget-release의 키를 쓴다.
# 개인 키는 저장소에 올리지 않는다. 잃어버리면 이미 설치된 위젯에
# 업데이트를 보낼 수 없고, 새어 나가면 남이 업데이트를 위조할 수 있다.
param([string]$Setup = (Join-Path $PSScriptRoot 'dist\UsageWidget-Setup.exe'))
$ErrorActionPreference = 'Stop'

$keyFile = Join-Path $env:USERPROFILE '.usage-widget-release\signing-key.xml'
$releaseFile = Join-Path $PSScriptRoot 'release.json'
$release = Get-Content $releaseFile -Raw -Encoding UTF8 | ConvertFrom-Json

# SHA-256 서명을 지원하는 공급자(24)를 지정한다.
$csp = New-Object Security.Cryptography.CspParameters 24
$rsa = New-Object Security.Cryptography.RSACryptoServiceProvider 3072, $csp
$rsa.PersistKeyInCsp = $false
try {
    if ($env:SIGNING_KEY) {
        $rsa.FromXmlString($env:SIGNING_KEY)
    }
    elseif (Test-Path $keyFile) {
        $rsa.FromXmlString([IO.File]::ReadAllText($keyFile))
    }
    elseif ($release.publicKey) {
        throw "서명 키가 없습니다: $keyFile (백업해 둔 키를 이 위치에 넣으세요)"
    }
    else {
        New-Item -ItemType Directory -Force (Split-Path $keyFile) | Out-Null
        [IO.File]::WriteAllText($keyFile, $rsa.ToXmlString($true))
        $release.publicKey = $rsa.ToXmlString($false)
        [IO.File]::WriteAllText($releaseFile, ($release | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
        Write-Output "새 서명 키를 만들었습니다: $keyFile"
        Write-Output 'build.ps1을 다시 실행해 공개 키를 넣은 뒤 서명하세요.'
        return
    }
    if ($rsa.ToXmlString($false) -ne $release.publicKey) { throw '서명 키가 release.json의 공개 키와 다릅니다' }

    $signature = [Convert]::ToBase64String($rsa.SignData([IO.File]::ReadAllBytes($Setup), 'SHA256'))
    $version = [Reflection.AssemblyName]::GetAssemblyName($Setup).Version.ToString(3)
    $out = Join-Path (Split-Path $Setup) 'update.json'
    [IO.File]::WriteAllText($out, (@{ version = $version; signature = $signature } | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
    Write-Output "OK: $version $out"
}
finally { $rsa.Dispose() }
