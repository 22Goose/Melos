# 只读。默认检查过去一天，也可用 -At '2026-12-18 21:00' 指定重启前后的本地时间。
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
        'Microsoft-Windows-WHEA-Logger/17' { '硬件错误记录' }
        'Microsoft-Windows-WHEA-Logger/18' { '硬件错误记录' }
        'Microsoft-Windows-WHEA-Logger/19' { '硬件错误记录' }
        default { return }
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
$version = if (Test-Path -LiteralPath $installed) { (Get-Item -LiteralPath $installed).VersionInfo.ProductVersion } else { '未知' }
"Windows $([Environment]::OSVersion.Version)   当前安装版 $version（事发时版本需另核对）"
"系统事件范围 $($filter.StartTime.ToString('s')) 至 $($filter.EndTime.ToString('s'))"
try {
    $signals = @(Get-WinEvent -FilterHashtable $filter -ErrorAction Stop |
        ForEach-Object { ConvertTo-MelosRestartSignal $_ })
} catch {
    if ($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound*') { throw }
    $signals = @()
}
if ($signals.Count -eq 0) { '未查到匹配的系统事件。' }
else {
    foreach ($signal in $signals) { '{0}  {1}  {2}' -f $signal.Time, $signal.Event, $signal.Detail }
}
'事件 41 和 6008 只能说明上次关机异常。请结合发生时间和停止代码分析。'
