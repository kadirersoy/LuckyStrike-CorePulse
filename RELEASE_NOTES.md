# ⚡ CorePulse v1.2.4 - System Tray, Auto-Start, Single-Instance, Smart Upgrade & Live Status Footer / Sistem Tepsisi, Başlangıç, Tekil Çalışma, Akıllı Güncelleme & Canlı Durum Çubuğu

---

### 🇹🇷 Türkçe Açıklama

**CorePulse v1.2.4 Sürüm Notları:**  
Bu güncelleme; kurulum sonrası otomatik sistem tepsisi başlatma, Windows açılışında UAC sormadan otomatik başlatma (varsayılan açık), tekil çalışma (single-instance) koruması, güncellemede açık uygulamayı otomatik kapatma, akıllı kısayol/simge yenileme ve gerçek zamanlı durum izleyen alt durum çubuğunu getirir.

#### ✨ Yeni Özellikler & İyileştirmeler:
* **Gerçek Zamanlı Canlı Alt Durum Çubuğu (`Status Footer`):**
  * Sol alt bölüm, statik etiket yerine gerçek bir canlı sağlık göstergesine dönüştürüldü: aktif donanım sensör sayısı, telemetri heartbeat kesinti algılayıcı (>4 sn), CPU/GPU sıcaklık durum eşikleri (*Canlı* / *Yük Altında* / *Yüksek Sıcaklık*) ve açıksa canlı *Oto RAM <%X* rozeti.
  * Sağ alt bölümde derleme sürümü doğrudan **`v1.2.4 • Powered by LuckyStrike`** biçiminde dinamik olarak gösterilir.
* **Akıllı Kısayol & Simge Senkronizasyonu (`ShortcutSyncService`):**
  * Her MSI kurulum ve sürüm yükseltmesi sonrasında masaüstünde (alt klasörler dahil), Başlat Menüsü'nde ve görev çubuğu sabitlerinde bulunan mevcut CorePulse kısayolları **bulundukları yerde** güncellenir; simgeleri doğrudan `CorePulse.exe` gömülü ikonuna bağlanarak güncelleme sonrası simge bozulması tamamen önlenir.
  * Masaüstünde (veya alt klasörlerinde) hiç CorePulse kısayolu yoksa masaüstüne otomatik olarak yeni `CorePulse.lnk` kısayolu oluşturulur ve simge önbelleği anında yenilenir (`SHChangeNotify`).
* **Sorunsuz MSI Yükseltme (Açık Uygulamayı Otomatik Kapatma):**
  * MSI kurulum/yükseltme sırasında dosya kopyalama ve eski sürümü kaldırma adımlarından önce çalışan `CorePulse.exe` otomatik olarak kapatılır (`Wix4CloseApplications` + `TerminateProcess="0"` ve `Schedule="afterInstallExecute"`).
  * Uygulama tarafında `ChangeWindowMessageFilterEx` ile `WM_QUERYENDSESSION` ve `WM_ENDSESSION` desteği eklenerek Windows Restart Manager ve kurulum sihirbazı tarafından manuel müdahale gerekmeden temizce kapanması sağlandı.
* **Kurulum Sonrası Otomatik Sistem Tepsisi Başlatma (`--tray`):**
  * MSI kurulumu veya yükseltmesi tamamlandığında CorePulse otomatik olarak doğrudan saatin yanındaki sistem tepsisinde (tray) sessizce başlar.
  * `TaskbarCreated` mesaj desteği sayesinde Explorer yeniden başlasa veya hızlı Windows açılışında gecikse bile tepsi simgesi otomatik geri yüklenir.
* **Windows ile Otomatik Başlatma (Varsayılan Açık):**
  * Sistem tepsisi sağ tık menüsüne tek tıkla açılıp kapatılabilen **`🚀 Windows ile Başlat: Açık / Kapalı`** seçeneği eklendi (**varsayılan olarak Açık**).
  * Windows Görev Zamanlayıcı COM API'si (`Schedule.Service`) üzerinden `CorePulse_AutoStart` görevi oluşturularak Windows açılışında UAC penceresi çıkarmadan yönetici yetkisiyle doğrudan sistem tepsisinde başlatılır.
  * Ayar `%LocalAppData%\CorePulse\config.json` dosyasında kalıcı olarak saklanır.
* **Tekil Çalışma (Single-Instance) Koruması:**
  * Uygulama zaten açıkken veya saatin yanında arka planda çalışırken masaüstü / başlat menüsü kısayoluna tekrar tıklandığında ikinci bir pencere ve çift tepsi simgesi oluşturulmaz; mevcut çalışan CorePulse penceresi anında öne getirilir.

---

### 🇬🇧 English Description

**CorePulse v1.2.4 Release Notes:**  
This release delivers automatic post-install System Tray startup, UAC-free Windows startup integration (enabled by default), bulletproof single-instance enforcement, automatic closing during MSI upgrades, smart in-place shortcut & icon synchronization, and a genuinely live health-monitoring status footer.

#### ✨ New Features & Improvements:
* **Live Health-Monitoring Status Footer:**
  * Left indicator actively tracks telemetry heartbeat (stall watchdog >4s), active sensor count, live CPU/GPU thermal states (*Canlı* / *Yük Altında* / *Yüksek Sıcaklık*), and active *Auto RAM <%X* badge.
  * Right side dynamically displays the assembly version right before the brand signature: **`v1.2.4 • Powered by LuckyStrike`**.
* **Smart Shortcut & Icon Synchronization (`ShortcutSyncService`):**
  * After every MSI install or upgrade, scans Desktop (including subfolders), Start Menu, and Taskbar pinned shortcuts to update any moved/existing CorePulse shortcut **in place** with a direct `CorePulse.exe,0` icon reference (eliminating broken icons after upgrades).
  * Automatically creates a fresh `CorePulse.lnk` on the Desktop if no Desktop shortcut exists and notifies Windows Shell (`SHChangeNotify`) to refresh icons immediately.
* **Seamless MSI Upgrades (Automatic App Shutdown):**
  * Automatically closes or terminates any running `CorePulse.exe` before updating files and removing previous versions (`Schedule="afterInstallExecute"`, `Wix4CloseApplications`, `ElevatedEndSessionMessage="yes"`, `TerminateProcess="0"`).
  * Added `ChangeWindowMessageFilterEx` allowlisting for `WM_QUERYENDSESSION` and `WM_ENDSESSION` so CorePulse responds immediately and cleanly to Windows Restart Manager and installer shutdown requests without manual intervention.
* **Automatic Post-Install System Tray Launch (`--tray`):**
  * Automatically launches CorePulse quietly into the System Tray right after MSI installation or upgrade completes.
  * Added `TaskbarCreated` recovery in `NativeTrayIcon` so the tray icon automatically reappears after Explorer restarts or fast boots.
* **Start with Windows Toggle (Enabled by Default):**
  * Added a one-click **`🚀 Windows ile Başlat`** toggle in the System Tray context menu (**enabled by default**), persisted in `%LocalAppData%\CorePulse\config.json`.
  * Uses the native Windows Task Scheduler COM API (`Schedule.Service`) to launch CorePulse elevated with `--tray` at logon without UAC prompts.
* **Single-Instance Enforcement:**
  * Clicking the Desktop or Start Menu shortcut while CorePulse is already running (visible, minimized, or hidden in the System Tray) now activates and restores the existing instance instead of spawning duplicate windows and duplicate tray icons.

---

### 📦 İndirme / Downloads
* **`CorePulse_v1.2.4_Setup.msi`**: Standart Windows Kurulum Paketi / Full Windows Setup MSI.
* **`CorePulse_v1.2.4_Portable.zip`**: Kurulum gerektirmeyen taşınabilir sürüm / Portable Standalone ZIP.
