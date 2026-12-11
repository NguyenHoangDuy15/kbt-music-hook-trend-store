# Chạy 1 LẦN, trong PowerShell "Run as administrator":
#   powershell -ExecutionPolicy Bypass -File C:\trendhub\install-autostart.ps1
# Việc làm:
#   1. Đăng ký tác vụ "TrendHub" chạy start-trendhub.ps1 lúc Windows khởi động — KỂ CẢ khi chưa ai đăng nhập.
#   2. Mở firewall cổng 8080 cho mạng Domain/Private (mạng công ty), KHÔNG mở cho mạng Public.
#   3. Tắt chế độ ngủ / ngủ đông khi cắm điện (server ngủ = job thứ 2 không chạy).
param(
  [string]$Distro = "Ubuntu-24.04",
  [int]$Port = 8080
)
$ErrorActionPreference = "Stop"
$script = Join-Path $PSScriptRoot "start-trendhub.ps1"
if (-not (Test-Path $script)) { throw "Không thấy $script. Chép cả thư mục deploy\windows vào C:\trendhub trước." }

# WSL được cài THEO TỪNG USER → tác vụ phải chạy bằng đúng user đã cài Ubuntu, cần mật khẩu của user đó
# để Windows chạy được khi chưa ai đăng nhập.
$user = "$env:USERDOMAIN\$env:USERNAME"
Write-Host "Nhập mật khẩu Windows của $user (để tác vụ chạy được khi chưa đăng nhập):"
$cred = Get-Credential -UserName $user -Message "Mật khẩu Windows của $user"

$action = New-ScheduledTaskAction -Execute "powershell.exe" `
  -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$script`" -Distro $Distro -Ports $Port"
$trigger = New-ScheduledTaskTrigger -AtStartup
$trigger.Delay = "PT1M"   # đợi 1 phút sau khi khởi động cho mạng + dịch vụ Windows sẵn sàng
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) `
  -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable
Register-ScheduledTask -TaskName "TrendHub" -Action $action -Trigger $trigger -Settings $settings `
  -User $user -Password $cred.GetNetworkCredential().Password -RunLevel Highest -Force | Out-Null
Write-Host "✔ Đã đăng ký tác vụ 'TrendHub' (Task Scheduler → Task Scheduler Library)."

if (-not (Get-NetFirewallRule -DisplayName "TrendHub $Port" -ErrorAction SilentlyContinue)) {
  New-NetFirewallRule -DisplayName "TrendHub $Port" -Direction Inbound -Protocol TCP -LocalPort $Port `
    -Action Allow -Profile Domain,Private | Out-Null
}
Write-Host "✔ Firewall: mở cổng $Port cho mạng Domain/Private."

powercfg /change standby-timeout-ac 0
powercfg /change hibernate-timeout-ac 0
Write-Host "✔ Tắt ngủ/ngủ đông khi cắm điện."
Write-Host "Chạy thử ngay không cần khởi động lại:  Start-ScheduledTask -TaskName TrendHub"
