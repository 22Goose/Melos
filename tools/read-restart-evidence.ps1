# 只读。-At 填异常发生的本地时间，不要填重启后写入 6008 的时间。默认检查过去一天。
# No message bodies, dump paths, usernames, player metadata or remote calls.
[CmdletBinding()]
param(
    [datetime] $At = (Get-Date),
    [ValidateRange(1, 168)][int] $Hours = 24
)

function ConvertTo-MelosRestartSignal {
    param($Record)
    $key = '{0}/{1}' -f $Record.ProviderName, $Record.Id
    $detail = switch ($key) {
        'Microsoft-Windows-Kernel-Power/41' {
            $data = ([xml]$Record.ToXml()).Event.EventData.Data
            $field = $data | Where-Object { $_.Name -eq 'BugcheckCode' } | Select-Object -First 1
            [uint32] $code = 0
            if ($field -and [uint32]::TryParse($field.InnerText, [ref]$code) -and $code) {
                '非正常关机，停止代码 0x{0:X8}' -f $code
            } else { '非正常关机，未记录有效停止代码' }
        }
        { $_ -in 'Microsoft-Windows-WER-SystemErrorReporting/1001', 'BugCheck/1001' } {
            $value = [string]$Record.Properties[0].Value
            if ($value -match '^\s*(0x[0-9a-f]{1,8})\b') { '系统错误检查 ' + $Matches[1] }
            else { '系统错误检查' }
        }
        'EventLog/6008' { '上次关机异常' }
        'User32/1074' {
            $issuer = [string]$Record.Properties[0].Value
            if ($issuer -match '(?i)(^|[\\/])AFMediaBar\.exe(\s|$)') { 'Melos 请求关机或重启' }
            else { '其他进程请求关机或重启' }
        }
        'Display/4101' { '显示驱动停止响应后恢复' }
        'Microsoft-Windows-Resource-Exhaustion-Detector/2004' { '系统报告内存资源不足' }
        'Microsoft-Windows-WindowsUpdateClient/20' { '更新安装失败' }
        default {
            if ($key -match '^nvlddmkm/[0-9]+$') { '显示驱动事件' }
            elseif ($key -match '^Microsoft-Windows-WHEA-Logger/[0-9]+$') { '硬件错误记录' }
            else { return }
        }
    }
    [pscustomobject]@{ Time = $Record.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss'); Event = $key; Detail = $detail }
}

$filter = @{
    LogName = 'System'
    Id = @(41, 1001, 1074, 6008, 4101, 2004, 17, 18, 19)
    StartTime = $At.AddHours(-$Hours)
    EndTime = $At.AddMinutes(30)
}
$installed = Join-Path $env:LOCALAPPDATA 'Programs\AFMediaBar\AFMediaBar.exe'
$versionPattern = 'V?[0-9]{1,5}(?:\.[0-9]{1,5}){2,3}(?:-test\.[0-9]{1,5})?'
$startPattern = '^===== 启动 / session start: Melos (' + $versionPattern + ') \((?:Debug|Release)\) =====$'
$version = '未知'
if (Test-Path -LiteralPath $installed) {
    $product = (Get-Item -LiteralPath $installed -ErrorAction SilentlyContinue).VersionInfo.ProductVersion
    if ($product -cmatch ('^' + $versionPattern + '$')) { $version = $product }
}
"Windows $([Environment]::OSVersion.Version)   当前安装版 $version（事发时版本需另核对）"
"系统事件范围 $($filter.StartTime.ToString('s')) 至 $($filter.EndTime.ToString('s'))。6008 的记录时间可能晚于实际关机。"
$eventsAvailable = $true
try {
    # Driver and hardware warnings use multiple IDs. Keep informational shutdown events too.
    $warnings = @{ LogName = 'System'; Level = @(1, 2, 3); StartTime = $filter.StartTime; EndTime = $filter.EndTime }
    $signals = @(Get-WinEvent -FilterHashtable @($filter, $warnings) -ErrorAction Stop |
        ForEach-Object { ConvertTo-MelosRestartSignal $_ })
} catch {
    $eventsAvailable = $_.FullyQualifiedErrorId -like 'NoMatchingEventsFound*'
    $signals = @()
}
if (-not $eventsAvailable) { '无法完整读取系统事件，继续检查本地应用记录。' }
elseif ($signals.Count -eq 0) { '未查到匹配的系统事件。' }
else {
    foreach ($signal in $signals) { '{0}  {1}  {2}' -f $signal.Time, $signal.Event, $signal.Detail }
}
'事件 41 和 6008 只能说明上次关机异常。同一时段的其他记录也不能单独证明原因。'
"应用记录截止 $($At.ToString('yyyy-MM-dd HH:mm:ss.fff'))。启动记录不能证明当时仍在运行，旧版数字版本号无法区分测试批次。"

# Only emit known event fields. The UI might still be unresponsive.
function Read-MelosLogEvidence([string] $logPath, [string] $label) {
    if (-not (Test-Path -LiteralPath $logPath -PathType Leaf)) { "未找到$($label)日志。"; return }
    $format = 'yyyy-MM-dd HH:mm:ss.fff'
    $lastStart = [datetime]::MinValue
    $lastVersion = $null
    $culture = [Globalization.CultureInfo]::InvariantCulture
    $rows = @()
    $delays = [Collections.Generic.List[string]]::new()
    try {
        $rows = @(Get-Content -LiteralPath $logPath -Tail 5000 -Encoding UTF8 -ErrorAction Stop | ForEach-Object {
            if ($_ -match '^(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}) \[(INF|WRN)\] \[(App|Watchdog|PanelOpen|Prune)\] (.*)$') {
                $time = [datetime]::MinValue
                $stamp, $level, $tag, $body = $Matches[1], $Matches[2], $Matches[3], $Matches[4]
                if ([datetime]::TryParseExact($stamp, $format, $culture, [Globalization.DateTimeStyles]::None, [ref]$time) -and
                    $time -ge $filter.StartTime -and $time -le $At) {
                    if ($tag -eq 'App' -and $level -eq 'INF' -and $time -gt $lastStart -and
                        $body -cmatch $startPattern) {
                        $lastStart = $time
                        $lastVersion = $Matches[1]
                    } elseif ($tag -eq 'Watchdog' -and $body -match 'UI thread (unresponsive \(|recovered after )(\d{1,9}) ms') {
                        $state = if ($Matches[1].StartsWith('recovered')) { '界面已恢复' } else { '界面疑似无响应' }
                        $delay = $Matches[2]
                        $phase = if ($body -match 'lastPanel=(ClickQueued|ResumeFromIdle|CheckClickHost|ClickHostRejected|AwaitFirstFrame|FirstFrame|MotionResumed|ShownWithoutActivation|Closed|IdlePruned), ageMs=(\d{1,6})\b') {
                            '  {0} 距记录 {1} ms' -f $Matches[1], $Matches[2]
                        } else { '' }
                        $delays.Add(('{0}  {1}  {2} ms{3}' -f $stamp, $state, $delay, $phase))
                    } elseif ($tag -eq 'PanelOpen' -and $body -match '^(blocked|slow) waitMs=(\d{1,9})\b') {
                        $delays.Add(('{0}  面板 {1}  等待 {2} ms' -f $stamp, $Matches[1], $Matches[2]))
                    } elseif ($tag -eq 'Prune' -and $level -eq 'INF' -and
                        $body -match 'WorkSet (\d+[.,]?\d*) MB / Private (\d+[.,]?\d*) MB / GC \d+[.,]?\d* MB / 句柄 handles (\d+) / 线程 threads (\d+)') {
                        '{0}  工作集 {1} MiB  专用内存 {2} MiB  句柄 {3}  线程 {4}' -f $stamp, $Matches[1], $Matches[2], $Matches[3], $Matches[4]
                    }
                }
            }
        } | Select-Object -Unique)
    } catch { "无法读取$($label)的记录。"; return }
    if ($lastVersion) { "$label 最近一次启动记录  $($lastStart.ToString($format))  Melos $lastVersion" }
    else { "该时段内未找到$($label)启动记录，版本未知。" }
    if ($rows.Count) {
        "$label 回收前的资源快照（最近 5000 行内首尾两次，可能跨进程，不能据此判定泄漏）"
        $rows[0]
        if ($rows.Count -gt 1) { $rows[-1] }
    } else { "时间范围内未读到$label 资源快照。" }
    if ($delays.Count) {
        "$label 最近的界面等待记录（最多 8 条）"
        $delays | Select-Object -Last 8
    }
}
Read-MelosLogEvidence (Join-Path $PSScriptRoot 'TestData\logs\app.log') '测试包'
Read-MelosLogEvidence (Join-Path $env:LOCALAPPDATA 'AFMediaBar\logs\app.log') '日用版'

# A live sample describes only the current process, never a past reboot.
if (-not $PSBoundParameters.ContainsKey('At')) {
    foreach ($process in @(Get-Process -Name AFMediaBar -ErrorAction SilentlyContinue)) {
        try {
            $uptime = (Get-Date) - $process.StartTime
            '当前实例已运行 {0:N1} 小时  工作集 {1:N1} MiB  专用内存 {2:N1} MiB  句柄 {3}  线程 {4}' -f
                $uptime.TotalHours, ($process.WorkingSet64 / 1MB), ($process.PrivateMemorySize64 / 1MB), $process.HandleCount, $process.Threads.Count
            $prefix = "\GPU Process Memory(pid_$($process.Id)_*)\"
            $counters = (Get-Counter -Counter @(($prefix + 'Dedicated Usage'), ($prefix + 'Shared Usage')) -ErrorAction Stop).CounterSamples
            $dedicated = @($counters | Where-Object { $_.Status -eq 0 -and $_.Path.EndsWith('dedicated usage', [StringComparison]::OrdinalIgnoreCase) })
            $shared = @($counters | Where-Object { $_.Status -eq 0 -and $_.Path.EndsWith('shared usage', [StringComparison]::OrdinalIgnoreCase) })
            if ($process.HasExited -or !$dedicated.Count -or !$shared.Count) { throw 'unavailable' }
            '此刻 GPU 专用 {0:N1} MiB  共享 {1:N1} MiB（不代表重启前的用量）' -f
                (($dedicated | Measure-Object CookedValue -Sum).Sum / 1MB), (($shared | Measure-Object CookedValue -Sum).Sum / 1MB)
        } catch { '当前实例或 GPU 计数器不可用。' }
        finally { $process.Dispose() }
    }
}
