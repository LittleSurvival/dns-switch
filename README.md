# DNS Switch

DNS Switch 是 Windows 通知區的 DNS 開關。點一下工作列右下角的紫色圖示，就能在指定網卡上切換自訂 DNS 與原有設定。程式預設會在登入 Windows 後於背景啟動，點圖示時才展開面板。

## 安裝與更新

1. 在 Windows 11 x64 電腦下載 [最新版 installer.exe](https://github.com/LittleSurvival/dns-switch/releases/latest/download/installer.exe)。
2. 雙擊安裝程式並依精靈完成安裝。安裝包已包含 .NET 桌面執行環境，可離線安裝。
3. 安裝完成後，從工作列右下角的通知區開啟 DNS Switch。之後也可從「開始」選單搜尋 DNS Switch。

更新時，先對通知區圖示按右鍵，選「結束 DNS Switch」，再執行新版安裝程式。原有 DNS 設定及登入啟動偏好會保留。先前使用單檔版的使用者也可用相同步驟安裝。

若要移除程式，結束 DNS Switch 後，前往 Windows「設定 → 應用程式 → 已安裝的應用程式」，找到 DNS Switch 並選「解除安裝」。若當時已套用自訂 DNS，解除安裝程式會先嘗試還原，必要時 Windows 會要求授權。個人設定會留在 `%LOCALAPPDATA%\DnsSwitch`，供再次安裝時使用。

## 切換 DNS

<img src="docs/screenshots/dns-control.png" width="366" alt="DNS 控制面板，開關處於關閉狀態，下方顯示乙太網路與預設的 Google DNS 位址">

1. 在工作列通知區找到紫色分岔圖示。如果圖示已收合，先點右下角的「︿」。
2. 點圖示展開面板，確認網卡名稱與準備套用的 DNS。首次使用時開關為關閉，預設的 IPv4 首選是 `8.8.8.8`，備用是 `8.8.4.4`。
3. 開啟「DNS 控制」並依 Windows 提示授權，即可套用設定。再次關閉開關，就會還原啟用前的 DNS，包括原先透過 DHCP 自動取得的設定。

點面板右上角的「×」會收合小窗，DNS 設定會繼續生效。若要還原 DNS 並結束程式，先關閉開關，再對通知區圖示按右鍵，選擇「結束 DNS Switch」。

## 自訂網卡與 DNS 伺服器

<img src="docs/screenshots/dns-settings.png" width="366" alt="DNS 設定頁，可選網卡、IPv4 或 IPv6、首選與備用伺服器、DNS over HTTPS 和登入啟動">

在面板點「DNS 設定」，或對通知區圖示按右鍵直接進入設定頁。

| 設定 | 用途 |
| --- | --- |
| 網路介面 | 選擇要套用設定的網卡，例如 Wi-Fi 或乙太網路。 |
| IPv4／IPv6 | 分頁設定兩種通訊協定。勾選要管理的版本，填入首選 DNS，備用位址可留白。預設只管理 IPv4。 |
| DNS over HTTPS | 每個伺服器可各自選擇「關閉」、「自動範本」或「手動範本」。手動模式可填入 HTTPS 範本網址，啟用加密時也可選擇是否允許回復為未加密 DNS。 |
| 登入時啟動 | 勾選「登入 Windows 時在背景啟動」，下次登入即可從通知區開啟面板。 |

開關關閉時，點「儲存設定」會保存下次啟用要使用的位址。開關已開啟時，點「儲存並套用」會立即更新所選網卡的 DNS。

## 從原始碼執行

在 Windows 11 安裝 .NET 10 SDK 後，於專案目錄執行以下指令。

```powershell
dotnet run --project DnsSwitch.csproj
```

下列指令會產生單一執行檔，適用於已安裝 .NET 10 Desktop Runtime 的 Windows x64 電腦。

```powershell
dotnet publish DnsSwitch.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

將 `publish/DnsSwitch.exe` 放在預計長期使用的位置後再啟動，讓登入啟動項目指向該位置。

## 建置安裝程式與發布版本

在 Windows 上安裝 .NET 10 SDK 與 Inno Setup 6，於專案根目錄使用 PowerShell 執行下列指令。產物位於 `artifacts/installer.exe`。

```powershell
./installer/build.ps1 -Version 1.0.0
```

要發布新版，將形如 `v1.0.1` 的 Git 標籤推送至 GitHub。Release 工作流程會在 Windows runner 建置安裝包，驗證安裝、背景啟動、覆蓋更新與解除安裝，再將通過測試的同一份 `installer.exe` 上傳到對應版本的 GitHub Release。在分支上手動執行工作流程可取得測試過的安裝包。
