# ⚡ CorePulse v1.3.1 - Authentic Telemetry, Responsive 12-Col Grid, PawnIO MSI & Fixes / Gerçek Telemetri, Duyarlı Grid, PawnIO MSI & İyileştirmeler

---

### 🇹🇷 Türkçe Açıklama

**CorePulse v1.3.1 Sürüm Notları:**  
`v1.3.0` iyileştirmelerinin yanı sıra bu güncelleme; DDR5 RAM yüksek sıcaklık eşik sensörünün (`85 °C High Limit`) gerçek sıcaklıkla karışmasını önler, normal çalışma metriklerindeki gereksiz kırmızı renk uyarılarını düzeltir, manuel güncelleme denetimini yeniler ve imzalı PawnIO sürücüsünü doğrudan MSI paketinin içine dahil eder.

#### ✨ Yeni Özellikler & Düzeltmeler:
* **Dahili GitHub Güncelleyici & Renkli Sürüm Göstergesi:**
  * Uygulama açılışında GitHub Releases üzerinden tek seferlik sürüm kontrolü yapılır: alt çubuktaki sürüm numarası güncelse **yeşil**, yeni sürüm çıkmışsa **kırmızı** görünür.
  * Sürüm numarasına tıklanarak güncelleme penceresi açılır; **MSI kurulumda** doğrudan güncel `.msi` indirilip kurulum sihirbazı başlatılır, **Portable sürümde** ise kullanıcıya kayıt konumu sorulup güncel Portable ZIP indirilir.
* **Tam Türkçe / İngilizce Dil Desteği (`🌐 TR / EN`):**
  * Üst çubuktaki `🌐 TR / EN` düğmesiyle tüm arayüz, sensör etiketleri, kart başlıkları, modallar, alt durum çubuğu ve sistem tepsisi menüsü anında Türkçe veya İngilizce'ye çevrilir ve `config.json` içinde saklanır.
* **Ayrık Harici GPU & Dahili iGPU Kartı:**
  * Sistemde hem harici ekran kartı hem dahili işlemci grafiği (iGPU) varsa artık birbirinin üzerine yazılmaz; iGPU için otomatik açılan ayrı **`🧩 Dahili GPU (iGPU)`** kartı sunulur.
* **Gerçek Sensör Okumaları (Sıfır Sahte Fallback), MSI PawnIO & Timeout Koruması:**
  * Sahte/uydurma fallback değerler tamamen kaldırıldı; okunamayan veya sistemde bulunmayan donanım kartları/metrikleri otomatik gizlenir ya da `—` olarak gösterilir.
  * **Gömülü PawnIO v2.2.0:** MSI kurulum paketi imzalı PawnIO çekirdek sürücüsünü içerir; sürücü kurulu değilse sessizce yükler, zaten yüklüyse atlar (Portable sürümde uygulama içi tek-tık buton bulunur).
  * `wlanapi.dll` ile gerçek Wi-Fi sinyal yüzdesi (`%`), `GetLogicalProcessorInformationEx` ile gerçek L3 / 3D V-Cache boyutu (MB), Win32 IOCTL ile `C:` / `D:` birebir fiziksel disk eşleşmesi ve disk bazlı I/O okuma/yazma verileri alınır.
  * Sensör sorgularına re-entrancy kilidi (`Interlocked`) ve `2500 ms` timeout koruması eklendi.
* **Responsive 12-Kolon Grid & Alt + Tık Kart Boyutlandırma:**
  * Pencere daraltma, genişletme ve tam ekran modlarında kartlar `12` kolonluk akışkan grid üzerinde boşluksuz olarak otomatik yeniden hizalanır; `Alt + Tıklama` veya kart altındaki genişlik çubuğu ile anlık boyut değiştirilebilir.
* **Canlı Sparkline Grafikler & Arka Plan Veri Toplama:**
  * CPU, GPU, iGPU, RAM, LAN ve Wi-Fi kartlarına 60 noktalı mini canlı trend grafikleri (SVG sparkline) eklendi.
  * Varsayılan olarak pencere gizliyken sensör okuması uyku moduna geçer (~%0 CPU); sistem tepsisi sağ tık menüsündeki **`📡 Arka Planda Veri Topla`** (varsayılan kapalı) açıldığında arka planda grafik geçmişi toplanmaya devam eder.
* **Kalıcı WebView2 Profili & Temiz Kod Tabanı:**
  * WebView2 profili `%TEMP%` yerine `%LocalAppData%\CorePulse\WebView2` dizinine taşındı (mevcut ayarlar ilk açılışta otomatik göçürülür); kullanılmayan eski WPF bileşenleri projeden temizlendi ve Release derlemesinde DevTools kapatıldı.

---

### 🇬🇧 English Description

**CorePulse v1.3.1 Release Notes:**  
Includes all `v1.3.0` capabilities plus fixes for DDR5 SPD thermal threshold filtering (`85 °C High Limit`), calm non-warning color profiles for normal boost/cache/throughput metrics, forced live manual update refresh, and automated CI bundling of signed PawnIO into the MSI installer.

#### ✨ New Features & Fixes:
* **Built-in GitHub Updater & Color-Coded Version Badge:**
  * Checks GitHub Releases once on startup: footer version displays in **green** when up to date and **red** when a newer release exists.
  * Clicking the version opens the Update Center dialog to re-check manually or download updates directly (launches the `.msi` installer when installed via MSI, or prompts for save location for Portable ZIP).
* **Full Turkish / English UI Localization (`🌐 TR / EN`):**
  * Switch seamlessly between Turkish and English from the top bar (`🌐 TR / EN`); translates cards, sensor labels, modals, footer status, and the system tray menu while persisting across restarts.
* **Discrete GPU vs. Dedicated iGPU Card:**
  * Prevents integrated GPUs from overwriting discrete GPU sensors and automatically reveals a dedicated **`🧩 Integrated GPU (iGPU)`** card when both are present.
* **Authentic Sensors Only (Zero Fake Fallbacks), Bundled PawnIO & Timeout Guard:**
  * Removed all hardcoded/fabricated fallbacks (`—` is displayed when a sensor is absent and unavailable hardware cards auto-hide cleanly).
  * **Bundled Signed PawnIO v2.2.0:** The MSI installer bundles the signed PawnIO driver and installs it silently if missing (skipping cleanly when already present; Portable mode includes a one-click in-app banner).
  * Queries real Wi-Fi signal strength via `wlanapi.dll`, real CPU L3 / 3D V-Cache size via `GetLogicalProcessorInformationEx`, and exact Win32 IOCTL physical disk matching (`C:` / `D:`) with per-drive I/O throughput; protects LHM polling with re-entrancy locks and a `2500 ms` timeout guard.
* **Responsive 12-Column Auto-Reflow Grid & `Alt + Click` Sizing:**
  * Cards automatically reflow across 1–4 columns with zero gap on shrink, expand, and fullscreen resize; supports `Alt + Click` quick card width cycling (`Auto / 2x / 3x`) and customizable drag ordering.
* **Live SVG Sparklines & Parametric Background Telemetry:**
  * Added 60-sample mini live trend sparklines to CPU, GPU, iGPU, RAM, LAN, and Wi-Fi cards.
  * Pauses polling automatically while hidden in the tray to save CPU (~0%); enable **`📡 Background Telemetry`** in the tray menu (disabled by default) to accumulate sparkline history in the background.
* **Persistent WebView2 Storage & Codebase Cleanup:**
  * Migrated WebView2 `UserDataFolder` from `%TEMP%` to `%LocalAppData%\CorePulse\WebView2`, removed dead legacy WPF code, and disabled DevTools in Release builds.

---

### 📦 İndirme / Downloads
* **`CorePulse_v1.3.1_Setup.msi`**: Standart Windows Kurulum Paketi / Full Windows Setup MSI.
* **`CorePulse_v1.3.1_Portable.zip`**: Kurulum gerektirmeyen taşınabilir sürüm / Portable Standalone ZIP.