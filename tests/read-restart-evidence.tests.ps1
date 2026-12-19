# BUG-592. Simulated local data only. Run with Windows PowerShell 5.1 and PowerShell 7.
$ErrorActionPreference = 'Stop'
$reader = Join-Path $PSScriptRoot '..\tools\read-restart-evidence.ps1'
function Test-Path([string]$LiteralPath, $PathType) { $LiteralPath -like '*\AFMediaBar\logs\app.log' }
function Get-Content([string]$LiteralPath, $Tail, $Encoding, $ErrorAction) {
    if ($Tail -ne 5000 -or $Encoding -ne 'UTF8') { throw 'Unexpected query' }
    @(
        '2026-12-18 18:03:00.000 [INF] [App] ===== 启动 / session start: Melos 2.0.10.0 (Release) ====='
        '2026-12-18 17:55:00.000 [INF] [App] ===== 启动 / session start: Melos 2.0.9.0 (Release) ====='
        '2026-12-18 18:11:00.000 [INF] [Media] ===== 启动 / session start: Melos 2.0.7.0 (Release) ====='
        '2026-12-18 19:24:34.010 [INF] [App] ===== 启动 / session start: Melos 2.0.8.0 (Release) ===== secret'
        '2026-12-18 19:24:34.450 [INF] [Prune] secret WorkSet 123 MB / Private 210 MB / GC 77 MB / 句柄 handles 160 / 线程 threads 25'
        '2026-12-18 17:57:35.000 [INF] [Prune] WorkSet 999 MB / Private 999 MB / GC 77 MB / 句柄 handles 160 / 线程 threads 25'
        '2026-12-18 19:24:34.500 [INF] [Prune] WorkSet 122 MB / Private 210 MB / GC 77 MB / 句柄 handles 160 / 线程 threads 25 → （WorkSet 11,4 MB / Private 101 MB / GC 12 MB / 句柄 handles 150 / 线程 threads 22）'
        '2026-12-18 19:24:34.999 [WRN] [Watchdog] UI thread unresponsive (6999 ms, operation=Panel.Show\secret)'
        '2026-12-18 19:24:35.000 [WRN] [Watchdog] UI thread unresponsive (7000 ms, operation=Panel.Layout, lastPanel=CheckClickHost, ageMs=321)'
        '2026-12-18 19:24:35.001 [INF] [App] ===== 启动 / session start: Melos 2.0.10.1 (Release) ====='
        '2026-12-18 19:24:35.002 [INF] [PanelOpen] slow waitMs=222 secret'
        '2026-12-18 22:05:00.000 [INF] [App] ===== 启动 / session start: Melos V2.0.11-test.17 (Release) ====='
        '2026-12-18 22:32:00.000 [INF] [App] ===== 启动 / session start: Melos V2.0.11-test.18 (Release) ====='
    )
}
function Get-WinEvent($FilterHashtable, $ErrorAction) {
    if ($deny) { throw 'secret' }
    foreach ($pair in @(@('EventLog',6008), @('nvlddmkm',153), @('Microsoft-Windows-WHEA-Logger',1),
        @('Microsoft-Windows-WHEA-Logger',18), @('Microsoft-Windows-WindowsUpdateClient',20), @('secret',41))) {
        [pscustomobject]@{ ProviderName=$pair[0]; Id=$pair[1]; TimeCreated=[datetime]'2026-12-18 19:25:53'; Message='secret' }
    }
}
$deny = $false
$first = & $reader -At '2026-12-18 19:24:35' -Hours 3 | Out-String
foreach ($token in 'Melos 2.0.10.0', '19:25:53', 'EventLog/6008', 'nvlddmkm/153', 'WHEA-Logger/1 ', 'WHEA-Logger/18 ', 'WindowsUpdateClient/20', '123 MiB', '7000 ms') {
    if (!$first.Contains($token)) { throw "Missing $token" }
}
if ($first -match '2\.0\.(7|8|9|10\.1|11)|secret|222 ms|当前实例') { throw 'Unexpected event, log contents or future data' }
$deny = $true
if ($first -match '999 MiB|Panel.Show' -or $first -notmatch '122 MiB.*→.*11,4 MiB' -or
    $first -notmatch 'CheckClickHost.*operation=Panel.Layout') { throw 'BUG-602 scope or memory mismatch' }
$second = & $reader -At '2026-12-18 22:31' -Hours 3 | Out-String
if (!$second.Contains('Melos V2.0.11-test.17') -or !$second.Contains('无法完整读取') -or
    $second -match 'secret|test\.18|2\.0\.10|未查到匹配|123 MiB') { throw 'Event log failure hid app data or leaked error' }
$missing = & $reader -At '2026-12-18 17:00' -Hours 1 | Out-String
if (!$missing.Contains('版本未知') -or $missing.Contains('最近一次启动记录')) { throw 'Missing logs treated as evidence' }
"BUG-592 OK on PowerShell $($PSVersionTable.PSVersion)"
