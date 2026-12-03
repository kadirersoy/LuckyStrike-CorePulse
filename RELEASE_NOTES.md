# ⚡ CorePulse v1.1.1 - Feature & UI Polish Release / Özellik & Arayüz Güncellemesi

---

### 🇹🇷 Türkçe Açıklama

**CorePulse v1.1.1 Sürüm Notları:**  
Bu güncelleme, Standby RAM temizleyicisini tamamen **"Saf Standby"** (takılmasız / stutter-free) moduna taşır, sistem tepsisine kalıcı ayarlı **Otomatik Standby RAM Temizliği** ekler ve pencere alt kenarına ince, modern bir durum çubuğu (status footer) kazandırır.

#### ✨ Yeni Özellikler & Arayüz İyileştirmeleri:
* **İnce Alt Durum Çubuğu (Slim Status Footer & App Shell):**
  * Pencere yapısı sabit üst başlık + kaydırılabilir içerik alanı + sabit ince alt durum çubuğu (`26px`) olacak şekilde güncellendi; kaydırma sırasında alt kartların pencere kenarında aniden kesilmiş gibi görünmesi engellendi.
  * Sol tarafta canlı durum göstergesi (`● Canlı • v1.1.1`), sağ tarafta zarif **`Powered by LuckyStrike`** imzası eklendi.
* **Otomatik Standby RAM Temizliği (Sistem Tepsisi Menüsü):**
  * Saat yanındaki CorePulse sistem tepsisi simgesine sağ tıklandığında `⚡ Standby Bellek Temizle` seçeneğinin hemen altında tek tıkla açılıp kapatılabilen **Otomatik Standby Temizliği** eklendi (varsayılan olarak **Kapalı** başlar).
  * **Gerçek Boş (Free + Zero) RAM Takibi:** Windows NT çekirdek API'si (`NtQuerySystemInformation` / `SystemMemoryListInformation`) ile gerçek boş RAM yüzdesi izlenir. Boş RAM toplam fiziksel RAM'in belirlenen eşiğinin altına düştüğünde (varsayılan **`%5`**) yalnızca Standby önbelleği arka planda sessizce temizlenir.
  * **Manuel Özelleştirilebilir Eşik (`%1 - %50`) & Kalıcı Hafıza:** Hazır yüzdeler (`%3`, `%5`, `%10`, `%15`, `%20`) veya **✏️ Özel Yüzde Gir...** penceresiyle eşik değeri manuel olarak değiştirilebilir. Açık/Kapalı durumu ve seçilen yüzde değeri `%LocalAppData%\CorePulse\config.json` dosyasında saklanır; uygulama kapatılıp açılsa da ayarlar korunur.
  * **Akıllı Koruma (Anti-Thrashing):** Yalnızca anlamlı miktarda Standby önbelleği biriktiğinde (≥ 256 MB) ve 15 saniyelik bekleme süresiyle (cooldown) çalışarak gereksiz sistem çağrılarını engeller.

#### 🔧 İyileştirmeler & Düzeltmeler:
* **Saf Standby RAM Temizliği (`MemoryEmptyWorkingSets` Kaldırıldı):**
  * `MemoryEmptyWorkingSets (2)`, süreç içi `EmptyWorkingSet`, zorunlu `GC.Collect` ve gereksiz `SeIncreaseQuotaPrivilege` yetkisi tamamen kaldırıldı.
  * Açık oyunların ve çalışan uygulamaların aktif RAM çalışma kümelerine (Working Set) ve SSD üzerindeki `pagefile.sys` dosyasına dokunulmaz; oyun içi hard page fault takılmaları (stutter) ve gereksiz SSD yazımları önlendi.
* **Token Handle Sızıntısı Düzeltmesi:**
  * `MemoryOptimizer.EnablePrivilege()` içinde `OpenProcessToken` ile açılan Windows token handle'ının her koşulda `CloseHandle` ile kapatılması (`try / finally`) sağlandı.
* **Kurulum Paketi (MSI):**
  * Önceki sürümlerin (`v1.0.0`, `v1.0.1`, `v1.1.0`) üzerine doğrudan otomatik yükseltme (in-place upgrade) desteklenir.

---

### 🇬🇧 English Description

**CorePulse v1.1.1 Release Notes:**  
This release upgrades the Standby Memory Cleaner to **"Pure Standby"** (stutter-free) mode, adds a persistent configurable **Automatic Standby RAM Cleaner** to the System Tray menu, and introduces a sleek slim bottom status bar (`Powered by LuckyStrike`).

#### ✨ New Features & UI Polish:
* **Slim Bottom Status Bar & App Shell Framing:**
  * Refactored the viewport into a clean fixed-header + scrollable content + slim fixed `26px` bottom status bar so bottom cards clip neatly against a framed footer instead of ending abruptly at the window edge.
  * Features a live telemetry indicator (`● Canlı • v1.1.1`) on the left and a subtle **`Powered by LuckyStrike`** signature on the right.
* **Automatic Standby RAM Cleaner (System Tray Menu):**
  * Right-clicking the CorePulse tray icon now provides a one-click **Auto Standby Cleaner** toggle directly beneath `⚡ Standby Bellek Temizle` (**Off** by default).
  * **Native Free RAM Monitoring:** Queries exact Free + Zeroed and Standby page lists directly from the Windows NT kernel (`NtQuerySystemInformation` / `SystemMemoryListInformation`). When true Free RAM falls below the configured threshold (default **`5%`** of total physical RAM), only the Standby cache is silently flushed.
  * **Customizable Threshold (`1% - 50%`) & Persistence:** Choose from quick presets (`3%`, `5%`, `10%`, `15%`, `20%`) or enter any custom integer percentage via the built-in dark dialog. Both the on/off toggle and custom percentage persist across restarts in `%LocalAppData%\CorePulse\config.json`.
  * **Built-in Anti-Thrashing Protection:** Triggers only when meaningful Standby cache is present (≥ 256 MB) with a 15-second cooldown to avoid unnecessary kernel calls.

#### 🔧 Improvements & Fixes:
* **Pure Standby Memory Cleaning (`MemoryEmptyWorkingSets` Removed):**
  * Completely removed `MemoryEmptyWorkingSets (2)`, process `EmptyWorkingSet`, forced `GC.Collect`, and `SeIncreaseQuotaPrivilege`.
  * Active application and game working sets remain untouched and zero pages are forced to `pagefile.sys`, eliminating hard page fault stutters and unnecessary SSD writes.
* **Native Token Handle Leak Fix:**
  * Added `CloseHandle` cleanup inside a `try / finally` block in `MemoryOptimizer.EnablePrivilege()` so process token handles are never leaked.
* **Installer (MSI):**
  * Supports seamless in-place major upgrades over previous versions (`v1.0.0`, `v1.0.1`, `v1.1.0`).

---

### 📦 İndirme / Downloads
* **`CorePulse_v1.1.1_Setup.msi`**: Standart Windows Kurulum Paketi / Full Windows Setup MSI.
* **`CorePulse_v1.1.1_Portable.zip`**: Kurulum gerektirmeyen taşınabilir sürüm / Portable Standalone ZIP.
