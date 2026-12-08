# ⚡ CorePulse v1.5.1 - Zoom-Aware Minimum Window Size & Resize Border Fix / Yakınlaştırmaya Duyarlı Alt Boyut Sınırı & Kenar Boyutlandırma Düzeltmesi

---

### 🇹🇷 Türkçe Açıklama

**CorePulse v1.5.1 Sürüm Notları:**  
Pencere küçültülürken tek kart genişliğinin altına düşme, alt durum çubuğunun (`#app-footer`) kesilmesi ve WebView2 çocuk penceresinin alt/kenar yeniden boyutlandırma tutamaçlarını yutması sorunu çözüldü; `v1.5.0` ile gelen tüm özellikleri içerir.

#### 🔧 v1.5.1 Düzeltmeleri:
* **Win32 `WM_GETMINMAXINFO` Alt Boyut Sınırı (`ptMinTrackSize`) & Zoom Duyarlılığı:**
  * Dikey ve çoklu monitör ekran kaplama (`Maximize`) desteğini bozmadan `ptMinTrackSize` Win32 değerleri eklendi.
  * `MainWebView.ZoomFactorChanged` olayına bağlanan dinamik ölçekleme sayesinde pencere minimum boyutu `100%` ölçekte tek kart sığacak şekilde **`360×440`** olarak korunur; sayfa içeriği zoom ile küçültüldüğünde alt limit de orantılı biçimde (`220×280` tabanına kadar) uyarlanır.
* **Alt Kenar Tutamaçları & Dar Başlık Düzeni:**
  * Normal pencere modunda `MainWebView` ve Pop-out HUD kenar boşluğu `4 px` (tam ekranda `0 px`) ve `ResizeBorderThickness="6"` yapılarak alt kenar ile köşe boyutlandırma tutamaçlarının WebView2 tarafından yutulması engellendi.
  * Tek kartlık dar genişlikte (`≤ 390 px`) üst başlık kontrol düğmeleri kırpılmadan alt satıra sarılır ve `≤ 350 px` genişlikte alt durum çubuğunda durum/sürüm bilgisi korunarak yalnızca marka eki gizlenir.

#### ✨ Öne Çıkan Özellikler (v1.5.0):
* **CPU Kartı Standardizasyonu & Canlı En Yoğun Çekirdek (`%`):**
  * Tekrarlanan `CPU VCore` değeri CPU kartından kaldırıldı (anakart voltaj kartında kalmaya devam eder) ve **`Güç Tüketimi` (`W`)** GPU kartıyla simetrik biçimde sağ alt kutuya taşındı.
  * Frekans çubuğunun altında canlı **`En Yoğun Çekirdek` (`cpu_max_core_load` — `%`)** barı eklendi (tüm mantıksal/fiziksel çekirdek yüklerinin maksimumunu gösterir).
* **Canlı Sistem Tepsisi Sıcaklık İkonu (`Logo` / `CPU °C` / `GPU °C`):**
  * Özelleştir → Ayarlar sekmesinden veya sistem tepsisi sağ tık menüsünden görev çubuğunda renk kodlu **16×16 canlı CPU/GPU sıcaklık sayısı** gösterilebilir.
* **En Çok CPU / RAM Kullanan İlk 5 İşlem Modalı (`📋`) & Hızlı RAM Temizliği (`⚡`):**
  * CPU ve RAM kart başlıklarına **İlk 5 İşlem Modalı** (`📋`), RAM kart başlığına ise tek tık **Standby Bellek Temizle** (`⚡`) kısayolu eklendi; GPU başlığına ise canlı **GPU Fan Devri (`🌀 RPM`)** rozeti eklendi.
* **Oyun / Uygulama Otomatik HUD & Polling Otomasyonu:**
  * Ayarlar sekmesinden tanımlanan `.exe` süreçleri (ör. `cs2.exe`) çalıştığında seçilen özel HUD otomatik olarak **Sabitlenmiş + Saydam Overlay** olarak açılır ve sensör yenileme hızı **`500 ms`** moduna geçer; oyun kapandığında otomatik geri alınır.
* **Tek Tıkla Oturum Özeti Raporu (`📋`), SMBIOS RAM & Hata Düzeltmeleri:**
  * Grafik modalı ve Ayarlar sekmesinden donanım + Min/Max özet raporu Markdown olarak panoya kopyalanabilir; kart altındaki trend çubuklarına hızlı tepe sıfırlama (`↺`) ve yeni sürüm uyarısı için belirgin alt **⬆ Güncelle** rozeti eklendi.
  * SMBIOS Type 17 ile RAM başlığında gerçek toplam modül kapasitesi (`64 GB DDR5` gibi, OS ayrılmış kesinti olmadan) hesaplanır.
  * Mini sparkline şeritleri her zaman son **60** ölçümü gösterirken genişletilebilir grafik modalı **300** örneği korur; dinamik eklenen `3.–6.` disk kartlarına sürükle-bırak ve tam TR/EN yerelleştirmesi bağlandı; Kart Ayarları ve Özel Dashboard modalları İngilizceye çevrildi.

#### ✨ Önceki Öne Çıkan Özellikler (v1.4.x):
* **Overlay HUD Kontrolleri (Pin, Saydamlık & Tıklama Geçirgenlik):**
  * Pop-out HUD pencere başlığına **📌 Her Zaman Üstte**, **◐ Saydamlık (%100–%55)** ve **👻 Tıklama Geçirgen Overlay** butonları eklendi (DWM katmanlı mod — WebView2 ile tam uyumlu).
  * Kilitli overlay pencereleri üst çubuktan, Özelleştir → Ayarlar sekmesinden veya sistem tepsisinden tek tıkla geri açılabilir.
* **Canlı Performans Grafikleri & Tepe Değer (Peak) Takibi:**
  * Sparkline geçmişi `300` örneğe (~5 dakika) çıkarıldı; kartların altındaki trend şeritlerinde oturum içi **Max/Peak** değerleri görünür.
  * Herhangi bir trend şeridine tıklayarak detaylı grafik modalını (Min/Ort/Max/Anlık, metrik sekmeleri, hover değer okuyucu) açabilirsiniz.
* **CSV Telemetri Kaydı, Örnekleme Hızı & JSON Profil Yedekleme:**
  * Özelleştir → **🔧 Ayarlar & Yedek** sekmesinden ve sistem tepsisinden **`500 ms / 1 sn / 2 sn / 5 sn`** örnekleme hızını seçebilir, zaman damgalı `.csv` telemetri kaydı başlatıp durdurabilir ve tüm düzen/limit/uyarı ayarlarınızı `.json` olarak yedekleyip geri yükleyebilirsiniz.
* **Dinamik Fan (5+) & Disk (3–6) Keşfi + Aktif Kart Alarmları:**
  * Sistemdeki 4'ten fazla fan otomatik olarak Soğutma kartında listelenir; 3–6 arasındaki ek sabit diskler otomatik depolama kartları olarak eklenir.
  * Kart ayarlarındaki kritik eşik ve sesli alarm artık aktiftir (15 sn bekleme süreli Web Audio uyarı tonu + görsel çerçeve uyarısı).
* **Kritik Hata Düzeltmeleri:**
  * `UpdateService` ve `PawnIoDriverService` içinde indirme akışları 15 sn'lik API `HttpClient`'ından ayrılarak uzun indirme timeout'una (5–10 dk) alındı.
  * LHM `2500 ms` timeout'u için 2 tick'lik son geçerli snapshot koruması eklendi; ağ bağlantısı koptuğunda veya ping başarısız olduğunda eski ping sıfırlanır (`—`).
  * HUD pencerelerinde silinen sensörler için null kontrolü, HTML escape (`escapeHtml`) koruması ve kapatınca `window` event temizliği eklendi; Standby Eşik penceresi ve sistem tepsisi mesajları İngilizce mod için yerelleştirildi.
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
  * `wlanapi.dll` ile gerçek Wi-Fi sinyal yüzdesi (`%`), Win32 IOCTL ile `C:` / `D:` birebir fiziksel disk eşleşmesi ve disk bazlı I/O okuma/yazma verileri alınır.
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

**CorePulse v1.5.1 Release Notes:**  
Fixes unconstrained shrinking below single-card width, bottom footer clipping, and lost bottom/edge resize handles caused by `WM_GETMINMAXINFO` omitting `ptMinTrackSize` and WebView2 overlapping the resize border; includes all `v1.5.0` features.

#### 🔧 v1.5.1 Fixes:
* **Win32 `WM_GETMINMAXINFO` Minimum Track Size & Zoom-Aware Bounds:**
  * Preserves monitor work-area `Maximize` bounds while enforcing `ptMinTrackSize` in `HandleWmGetMinMaxInfo`.
  * Dynamically ties `MinWidth`/`MinHeight` to `MainWebView.ZoomFactorChanged` (`360×440` DIP base at 100% zoom, scaling proportionally down to a `220×280` floor when zoomed out).
* **Bottom Resize Handles & Narrow Header Wrapping:**
  * Sets `MainWebView` and pop-out HUD `Margin` to `4` in Normal state (`0` when Maximized) with `ResizeBorderThickness="6"` so bottom and corner resize cursors always work reliably.
  * Enables responsive wrapping in the `#app-header` control group at narrow single-card widths (`≤ 390 px`) and hides only the footer brand suffix below `350 px` so status and version controls stay visible.

#### ✨ What's New in v1.5.0:
* **CPU Card Symmetry & Live Peak Core Load (`%`):**
  * Removed duplicate `CPU VCore` from the CPU card (kept inside Motherboard Voltages) and moved **`Power Draw` (`W`)** back to the bottom-right tile to mirror the GPU card layout.
  * Added live **`Peak Core Load` (`cpu_max_core_load` — `%`)** bar beneath CPU Clock Frequency.
* **Live System Tray Temperature Icon (`Logo` / `CPU °C` / `GPU °C`):**
  * Switchable in Settings or from the system tray menu to display a crisp color-coded **16×16 live numeric temperature badge** in the Windows taskbar tray.
* **Top 5 CPU / RAM Processes Modal (`📋`) & Quick Standby Purge (`⚡`):**
  * Added **Top 5 Processes** modal buttons to CPU & RAM headers, one-click **⚡ Standby RAM Purge** to the RAM header, and a live **`🌀 GPU Fan RPM`** pill to the GPU header.
* **Game / App Auto-HUD & Polling Automation:**
  * Configure `.exe` process rules in Settings to automatically launch a pinned HUD overlay and boost polling rate (e.g., `500 ms`) when a matched game starts, restoring seamlessly when it exits.
* **One-Click Session Summary (`📋`), SMBIOS RAM & Bug Fixes:**
  * Copy a Markdown hardware + Min/Max telemetry report directly from the Chart Detail modal or Settings tab; added a quick peak reset (`↺`) icon on sparkline strips and a promoted footer **`⬆ Update`** pill when a new version is detected.
  * Computes physical RAM capacity via SMBIOS Type 17 (e.g., `64 GB DDR5` instead of OS-reserved `63 GB`).
  * Scoped mini sparklines to the latest **60** samples while preserving **300** samples in the detail chart modal; wired drag-and-drop, default slot mapping, and TR/EN localization for dynamic drives `3–6` plus Card Config & Custom Dashboard modals.

#### ✨ Previous Highlights (v1.4.x):
* **Overlay HUD Controls (Pin, Opacity & Click-Through):**
  * Added **📌 Always on Top**, **◐ Opacity (100%–55%)**, and **👻 Click-Through Overlay** controls directly on pop-out HUD title bars using DWM-layered composition (compatible with WebView2 HWND rendering).
  * Click-through HUDs can be unlocked anytime from the top header pill, Settings tab, or system tray menu.
* **Expandable Live Charts & Session Peak Tracker:**
  * Increased rolling trend history to `300` samples (~5 minutes) and added live session **Max/Peak** readouts inside card sparkline strips.
  * Click any sparkline strip to open the interactive chart modal (Min/Avg/Max/Current stats, multi-metric tabs, and hover sample tooltip).
* **CSV Telemetry Logger, Polling Rate & Profile Backup:**
  * Configure sensor refresh intervals (**`500 ms / 1 s / 2 s / 5 s`**) from Customize → **🔧 Settings & Backup** or the system tray menu, record timestamped telemetry to `.csv`, and export/import layouts, limits, alerts, and custom HUDs as `.json`.
* **Dynamic Fans (5+), Extra Drives (3–6) & Working Card Alerts:**
  * Automatically lists more than 4 detected fans inside Cooling and dynamically adds storage cards for 3rd–6th fixed physical drives.
  * Wired per-card critical threshold & Web Audio alerts with a 15-second cooldown and visual card border pulse.
* **Bug & Localization Fixes:**
  * Split streaming download `HttpClient` timeouts (5–10 min) from the 15s GitHub API client in `UpdateService` and `PawnIoDriverService`.
  * Added a 2-tick grace snapshot cache for LHM `2500 ms` timeouts, reset stale ping (`-1`) on disconnect/failure, guarded `msiexec` startup checks, fixed null sensor lookups & event listener leaks in HUDs, added HTML escaping, and completed English localization across native dialogs and core services.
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
  * Queries real Wi-Fi signal strength via `wlanapi.dll` and exact Win32 IOCTL physical disk matching (`C:` / `D:`) with per-drive I/O throughput; protects LHM polling with re-entrancy locks and a `2500 ms` timeout guard.
* **Responsive 12-Column Auto-Reflow Grid & `Alt + Click` Sizing:**
  * Cards automatically reflow across 1–4 columns with zero gap on shrink, expand, and fullscreen resize; supports `Alt + Click` quick card width cycling (`Auto / 2x / 3x`) and customizable drag ordering.
* **Live SVG Sparklines & Parametric Background Telemetry:**
  * Added 60-sample mini live trend sparklines to CPU, GPU, iGPU, RAM, LAN, and Wi-Fi cards.
  * Pauses polling automatically while hidden in the tray to save CPU (~0%); enable **`📡 Background Telemetry`** in the tray menu (disabled by default) to accumulate sparkline history in the background.
* **Persistent WebView2 Storage & Codebase Cleanup:**
  * Migrated WebView2 `UserDataFolder` from `%TEMP%` to `%LocalAppData%\CorePulse\WebView2`, removed dead legacy WPF code, and disabled DevTools in Release builds.

---

### 📦 İndirme / Downloads
* **`CorePulse_v1.5.1_Setup.msi`**: Standart Windows Kurulum Paketi / Full Windows Setup MSI.
* **`CorePulse_v1.5.1_Portable.zip`**: Kurulum gerektirmeyen taşınabilir sürüm / Portable Standalone ZIP.