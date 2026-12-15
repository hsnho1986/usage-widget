# 서비스별 응답 해석과 깜짝 초기화 판정을 확인한다. build.ps1을 먼저 실행해야 한다.
$ErrorActionPreference = 'Stop'
$env:USAGE_WIDGET_HOME = Join-Path $env:TEMP ('usage-widget-test-' + $PID)
Add-Type -AssemblyName System.Web.Extensions
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $PSScriptRoot '..\build\UsageWidget.exe')))
$any = [Reflection.BindingFlags]'Public,NonPublic,Static,Instance'
$script:failed = 0

function Assert-Equal($name, $expected, $actual) {
    if ("$expected" -eq "$actual") { "ok    $name" }
    else { $script:failed++; "FAIL  $name`n      expected: $expected`n      actual:   $actual" }
}

# 결과를 "상태|기간:남은%@초기화시각(UTC),..." 꼴의 한 줄로 만든다.
function Format-Result($r) {
    $w = foreach ($x in $r.Windows) {
        $reset = if ($x.ResetsAtUtc) { $x.ResetsAtUtc.ToString('MM-dd HH:mm') } else { '-' }
        "$($x.Period):$($x.RemainingPercent())@$reset"
    }
    "$($r.Status)|$($w -join ',')"
}

function Read-Sample($source, $json) {
    $type = $asm.GetType("UsageWidget.$source")
    $map = $asm.GetType('UsageWidget.Json').GetMethod('Parse').Invoke($null, @($json))
    $method = $type.GetMethod('Parse', $any)
    $target = if ($method.IsStatic) { $null } else { [Activator]::CreateInstance($type) }
    $method.Invoke($target, @(, $map))
}

Assert-Equal 'claude' 'Ok|FiveHour:59@12-15 05:50,Weekly:90@12-20 06:00' (Format-Result (Read-Sample ClaudeSource '{"subscription_type":"pro","rate_limits_available":true,"rate_limits":{"five_hour":{"utilization":41,"resets_at":"2026-12-15T05:50:00Z"},"seven_day":{"utilization":10,"resets_at":"2026-12-20T06:00:00Z"}}}'))
Assert-Equal 'claude logged out' 'LoginRequired|' (Format-Result (Read-Sample ClaudeSource '{"rate_limits_available":false,"rate_limits":null}'))

$codex = Read-Sample CodexSource '{"rateLimits":{"planType":"plus","primary":{"usedPercent":4,"windowDurationMins":10080,"resetsAt":1797663608},"secondary":null},"rateLimitResetCredits":{"availableCount":2,"credits":[{"id":"a","status":"available","expiresAt":1798600000},{"id":"b","status":"available","expiresAt":1798000000}]}}'
Assert-Equal 'codex weekly only' 'Ok|Weekly:96@12-19 07:00' (Format-Result $codex)
Assert-Equal 'codex reset credits' '2 12-23' "$($codex.ResetCredits) $($codex.ResetCreditExpiresUtc.ToString('MM-dd'))"

Assert-Equal 'gemini' 'Ok|FiveHour:100@12-15 10:00,Weekly:62@12-20 06:00' (Format-Result (Read-Sample GeminiSource '{"status":"SUCCESS","command":{"name":"usage","data":{"groups":[{"display_name":"Claude and GPT models","buckets":[{"bucket_id":"3p-weekly","remaining_fraction":0.1}]},{"display_name":"Gemini models","buckets":[{"bucket_id":"gemini-weekly","remaining_fraction":0.62,"reset_time":"2026-12-20T06:00:00Z"},{"bucket_id":"gemini-5h","remaining":{"remaining_fraction":1},"reset_time":"2026-12-15T10:00:00Z"}]}]}}}'))
Assert-Equal 'grok' 'Ok|Weekly:75@12-20 06:00' (Format-Result (Read-Sample GrokSource '{"status":"ok","usedPercent":25,"period":"weekly","resetsAt":"2026-12-20T06:00:00Z","partialFailure":null}'))
Assert-Equal 'copilot' 'Ok|Monthly:68@01-01 00:00' (Format-Result (Read-Sample CopilotSource '{"quotaSnapshots":{"premium_interactions":{"isUnlimitedEntitlement":false,"entitlementRequests":300,"usedRequests":96,"remainingPercentage":68,"resetDate":"2027-01-01T00:00:00Z"}}}'))
Assert-Equal 'glm' 'Ok|FiveHour:70@12-15 05:50,Weekly:88@12-20 06:00' (Format-Result (Read-Sample GlmSource '{"code":200,"success":true,"data":{"level":"pro","limits":[{"type":"TIME_LIMIT","unit":5,"number":1,"percentage":50},{"type":"TOKENS_LIMIT","unit":6,"number":1,"percentage":12,"nextResetTime":1797746400000},{"type":"TOKENS_LIMIT","unit":3,"number":5,"percentage":30,"nextResetTime":1797313800000}]}}'))
Assert-Equal 'kimi ratio' 'Ok|FiveHour:80@12-15 05:50,Weekly:55@-,Monthly:45@-' (Format-Result (Read-Sample KimiSource '{"usages":{"limit_5h":{"used_ratio":0.2,"reset_time":"2026-12-15T05:50:00Z"},"limit_7d":{"used_ratio":0.45},"limit_month_total":{"used_ratio":0.5531}}}'))
Assert-Equal 'kimi count' 'Ok|FiveHour:30@01-06 13:33,Weekly:90@01-09 15:23' (Format-Result (Read-Sample KimiSource '{"usage":{"limit":"2048","used":"214","remaining":"1834","resetTime":"2026-01-09T15:23:13.716839300Z"},"limits":[{"window":{"duration":300,"timeUnit":"TIME_UNIT_MINUTE"},"detail":{"limit":"200","used":"139","remaining":"61","resetTime":"2026-01-06T13:33:02.717479433Z"}}]}'))
Assert-Equal 'minimax' 'Ok|FiveHour:92@12-08 12:00,Weekly:81@12-14 18:52' (Format-Result (Read-Sample MiniMaxSource '{"model_remains":[{"model_name":"general","current_interval_used_percent":"8%","current_interval_status":1,"end_time":1796731215319,"current_weekly_used_percent":"19%","current_weekly_status":1,"weekly_end_time":1797274352477}],"base_resp":{"status_code":0}}'))
Assert-Equal 'minimax bad key' 'KeyRequired|' (Format-Result (Read-Sample MiniMaxSource '{"base_resp":{"status_code":1016,"status_msg":"invalid api key"}}'))
Assert-Equal 'unknown shape fails' 'Failed|' (Format-Result (Read-Sample GlmSource '{"data":{}}'))

# ---- 깜짝 초기화 ----
$now = [DateTime]::new(2026, 12, 15, 4, 40, 0, [DateTimeKind]::Utc)
function New-Usage($five, $week, $credits, $plan = 'plus', $fiveReset = $now.AddHours(2)) {
    $r = [Activator]::CreateInstance($asm.GetType('UsageWidget.UsageResult'))
    $r.Plan = $plan
    $r.ResetCredits = $credits
    $p = $asm.GetType('UsageWidget.Period')
    [void]$r.Add([Enum]::Parse($p, 'FiveHour'), $five, $fiveReset)
    [void]$r.Add([Enum]::Parse($p, 'Weekly'), $week, $now.AddDays(3))
    $r
}
function Find-Reset($before, $after, $minutes = 2) {
    $asm.GetType('UsageWidget.ResetDetector').GetMethod('Detect').Invoke($null, @($before, $now.AddMinutes(-$minutes), $after, $now))
}
$at = $now.ToLocalTime().ToString('M월 d일 HH:mm')
$from = $now.AddMinutes(-90).ToLocalTime().ToString('M월 d일 HH:mm')
Assert-Equal 'surprise reset' "5시간·주간 한도가 ${at}쯤 깜짝 초기화되었어요!" (Find-Reset (New-Usage 41 60 0) (New-Usage 0 1 0))
Assert-Equal 'surprise reset, wide gap' "주간 한도가 $from~$($now.ToLocalTime().ToString('HH:mm')) 사이에 깜짝 초기화되었어요!" (Find-Reset (New-Usage 0 60 0) (New-Usage 0 0 0) 90)
Assert-Equal 'own credit used' "초기화권을 써서 주간 한도가 ${at}쯤 초기화되었어요" (Find-Reset (New-Usage 0 60 1) (New-Usage 0 0 0))
Assert-Equal 'normal use is not a reset' '' (Find-Reset (New-Usage 41 60 0) (New-Usage 43 61 0))
Assert-Equal 'scheduled reset is not a surprise' '' (Find-Reset (New-Usage 41 60 0 'plus' $now.AddMinutes(-1)) (New-Usage 0 60 0))
Assert-Equal 'plan change is not a reset' '' (Find-Reset (New-Usage 41 60 0) (New-Usage 0 1 0 'pro'))
Assert-Equal 'first run' '' (Find-Reset $null (New-Usage 0 1 0))

# ---- API 키 보관 ----
$keys = $asm.GetType('UsageWidget.KeyStore')
[void]$keys.GetMethod('Set').Invoke($null, @('glm', 'sample-value'))
Assert-Equal 'key round trip' 'sample-value' $keys.GetMethod('Get').Invoke($null, @('glm'))
Assert-Equal 'key not stored in plain text' 'False' ([IO.File]::ReadAllText("$env:USAGE_WIDGET_HOME\keys.json").Contains('sample-value'))
[void]$keys.GetMethod('Set').Invoke($null, @('glm', ''))
Assert-Equal 'key removed' '' $keys.GetMethod('Get').Invoke($null, @('glm'))

$urls = foreach ($s in $asm.GetType('UsageWidget.UsageSource').GetField('All').GetValue($null)) {
    if ($s.UsesKey) { $s.GetType().GetField('Urls', $any).GetValue($s) }
}
Assert-Equal 'keys go only to the vendor over https' 'https://api.kimi.ai https://api.kimi.com https://api.minimax.io https://api.z.ai' ((($urls | ForEach-Object { ([Uri]$_).GetLeftPart('Authority') }) | Sort-Object -Unique) -join ' ')

'{"ShowOnDesktop":false,"ShowInTaskbar":false}' | Out-File "$env:USAGE_WIDGET_HOME\settings.json" -Encoding ascii
$loaded = $asm.GetType('UsageWidget.Settings').GetMethod('Load', $any).Invoke($null, @())
Assert-Equal 'one display place is always on' 'True' ([string]$loaded.ShowOnDesktop)

Remove-Item -Recurse -Force $env:USAGE_WIDGET_HOME
Remove-Item Env:USAGE_WIDGET_HOME
if ($script:failed) { throw "$script:failed test(s) failed" }
'all passed'
