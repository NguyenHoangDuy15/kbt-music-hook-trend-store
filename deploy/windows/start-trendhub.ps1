# Chạy MỖI LẦN Windows khởi động (Task Scheduler gọi, do install-autostart.ps1 đăng ký).
#  1. Bật Ubuntu (WSL2) và GIỮ nó chạy mãi → systemd trong Ubuntu tự bật Docker → container "restart: unless-stopped" tự lên.
#  2. Chuyển cổng: máy khác trong LAN gọi http://<IP-Windows>:8080 → Windows chuyển vào IP của WSL.
#     Windows 10 không có chế độ "mirrored networking" của Windows 11, và IP của WSL ĐỔI sau mỗi lần khởi động
#     → phải đặt lại mỗi lần, nên việc này nằm trong script khởi động.
param(
  [string]$Distro = "Ubuntu-24.04",
  [int[]]$Ports = @(8080)
)
# "Continue": lệnh ngoài (wsl, netsh) ghi ra stderr là chuyện thường (vd xóa đường chuyển cổng chưa tồn tại).
# Với "Stop", PowerShell 5.1 coi đó là lỗi và dừng cả script → máy khởi động xong mà không ai vào được.
$ErrorActionPreference = "Continue"
$log = Join-Path $PSScriptRoot "start-trendhub.log"
function Log($m) { "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $m" | Out-File -Append -Encoding utf8 $log }

Log "Bật WSL $Distro"
# Tiến trình "sleep infinity" giữ máy ảo WSL sống. Không có nó, WSL tự tắt vài giây sau khi không còn cửa sổ nào mở.
$keeper = Start-Process -PassThru -WindowStyle Hidden -FilePath "wsl.exe" -ArgumentList "-d $Distro --exec sleep infinity"

$ip = $null
for ($i = 0; $i -lt 60 -and -not $ip; $i++) {
  Start-Sleep -Seconds 2
  $ip = ((wsl.exe -d $Distro --exec hostname -I 2>$null) -split '\s+' | Where-Object { $_ -match '^\d+\.\d+\.\d+\.\d+$' } | Select-Object -First 1)
}
if (-not $ip) { Log "LỖI: không lấy được IP của WSL"; exit 1 }
Log "IP WSL = $ip"

foreach ($p in $Ports) {
  cmd /c "netsh interface portproxy delete v4tov4 listenport=$p listenaddress=0.0.0.0 >nul 2>&1"
  cmd /c "netsh interface portproxy add v4tov4 listenport=$p listenaddress=0.0.0.0 connectport=$p connectaddress=$ip >nul 2>&1"
  Log "Chuyển cổng 0.0.0.0:$p → ${ip}:$p"
}

# Chờ tiến trình giữ WSL (chạy mãi) → tác vụ trong Task Scheduler ở trạng thái Running suốt.
Wait-Process -Id $keeper.Id
Log "WSL keeper đã dừng"
