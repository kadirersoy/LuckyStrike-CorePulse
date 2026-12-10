# ⚡ CorePulse - Modern Hardware & Live Telemetry Monitoring Center
### ⚡ Modern Donanım & Canlı Telemetri İzleme Merkezi

[![Release](https://img.shields.io/github/v/release/kadirersoy/LuckyStrike-CorePulse?color=00f2fe&style=flat-square)](https://github.com/kadirersoy/LuckyStrike-CorePulse/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-blue?style=flat-square)](https://github.com/kadirersoy/LuckyStrike-CorePulse)
[![Framework](https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square)](https://dotnet.microsoft.com/)
[![UI](https://img.shields.io/badge/UI-Pure_WPF_(100%25_Offline)-38bdf8?style=flat-square)](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/)
[![License: MIT](https://img.shields.io/badge/license-MIT-green?style=flat-square)](LICENSE)

---

> 🇹🇷 **Türkçe:** MSI Center, ASUS Armoury Crate veya NZXT CAM gibi şişkin (bloatware) ve üretici bağımlı yazılımlara modern, hafif, yüksek performanslı ve modüler açık kaynak bir alternatif.  
> 🇬🇧 **English:** A modern, lightweight, high-performance, and modular open-source alternative to bloated and proprietary hardware utilities like MSI Center, ASUS Armoury Crate, or NZXT CAM.

---

> [!NOTE]
> ### 🌐 Tam Türkçe / İngilizce Dil Desteği / Full TR / EN Localization
> 🇹🇷 **Uygulama Arayüzü:** CorePulse hem **Türkçe** hem **İngilizce** arayüzü destekler; sağ üstteki `🌐 TR / EN` düğmesiyle tek tıkla geçiş yapılabilir.  
> 🇬🇧 **Application Interface:** CorePulse supports both **Turkish** and **English** interfaces; switch seamlessly anytime from the `🌐 TR / EN` button in the top bar.

---

## 📸 Ekran Görüntüleri / Screenshots

### 🖥️ 1. Standart & Geniş Ekran Kontrol Paneli / Standard & Widescreen Dashboard
* 🇹🇷 Donanımınızdaki tüm aktif sensörleri (CPU, GPU, RAM, AIO/Fanlar, NVMe Diskler, Ağ, Anakart sıcaklık ve voltajları) gerçek zamanlı izleyin.
* 🇬🇧 Monitor all active hardware sensors (CPU, GPU, RAM, AIO/Fans, NVMe Drives, Network, Motherboard temperatures and voltages) in real time.

<p align="center">
  <img src="docs/images/corepulse_main_dashboard.png" alt="CorePulse Ana Dashboard / Main Dashboard" width="95%" />
</p>

---

### 📱 2. Minimal / Yan Panel Görünümü / Minimal & Side Panel View
* 🇹🇷 Pencere daraltıldığında veya minimal moda geçildiğinde akıllı sütun düzenine geçer; ekranınızda az yer kaplayan şık bir dikey HUD sunar.
* 🇬🇧 Automatically switches to a smart column layout when resized or switched to minimal mode; provides a sleek, space-saving vertical HUD.

<p align="center">
  <img src="docs/images/corepulse_minimal_dashboard.png" alt="CorePulse Minimal Görünüm / Minimal View" width="55%" />
</p>

---

### 🪟 3. Pop-out Mini HUD (İkincil Ekran & Oyun İçi Widget) / Pop-out Mini HUD
* 🇹🇷 Seçtiğiniz kritik metrikleri bağımsız, kompakt, çerçevesiz bir mini pencereye (Pop-out) dönüştürerek ikincil monitörünüze veya mini ekranınıza yerleştirebilirsiniz.
* 🇬🇧 Transform selected critical telemetry metrics into an independent, borderless mini window (Pop-out HUD) perfect for secondary monitors or mini displays.

<p align="center">
  <img src="docs/images/corepulse_popout_hud.png" alt="CorePulse Pop-out Mini HUD" width="60%" />
</p>

---

### ⚙️ 4. Sensör Kataloğu & Özel Metrik Atama / Sensor Catalog & Slot Assignment
* 🇹🇷 Sisteminizde keşfedilen tüm sensör havuzunu görüntüleyip kartlardaki slotlara istediğiniz metriği tek tıkla atayabilirsiniz.
* 🇬🇧 Inspect the full hardware sensor pool discovered on your system and assign any metric to card slots with a single click.

<p align="center">
  <img src="docs/images/corepulse_sensor_catalog.png" alt="CorePulse Sensör Kataloğu / Sensor Catalog" width="85%" />
</p>

---

## 📥 İndirme & Kurulum / Download & Installation

En son sürümü projenin **[GitHub Releases](https://github.com/kadirersoy/LuckyStrike-CorePulse/releases/latest)** sayfasından indirebilirsiniz:  
You can download the latest release from the official **[GitHub Releases](https://github.com/kadirersoy/LuckyStrike-CorePulse/releases/latest)** page:

| Paket / Package | Dosya / File | Açıklama / Description |
| :--- | :--- | :--- |
| **Windows Kurulum Paketi** / Setup MSI | `CorePulse_v2.1.0_Setup.msi` | Başlat menüsü ve masaüstü kısayolları ile tam sistem kurulumu.<br>Full installation with Start Menu and desktop shortcuts. |
| **Taşınabilir Sürüm** / Portable ZIP | `CorePulse_v2.1.0_Portable.zip` | Kurulum gerektirmeden ZIP'ten çıkarıp doğrudan çalıştırılabilir.<br>Self-contained standalone archive, runs without installation. |

> [!TIP]
> 🇹🇷 **Yönetici Yetkisi:** Anakart üzerindeki fan devirleri (RPM), pompa hızı ve VRM/Hotspot sıcaklıkları gibi donanım düzeyindeki (Ring 0) sensörlerin okunabilmesi için uygulamanın **Yönetici Olarak Çalıştır** (Run as Administrator) yetkisiyle açılması önerilir.  
> 🇬🇧 **Administrator Privileges:** To read low-level hardware sensors (Ring 0) such as motherboard fan RPMs, AIO pump speeds, and VRM/Hotspot temperatures, running CorePulse as **Administrator** is recommended.

---

## 🎯 Temel Özellikler / Key Features

### 🇹🇷 Türkçe
* **Evrensel Donanım Keşfi (Ring 0):**
  * Intel, AMD, NVIDIA, MSI, ASUS, Gigabyte ayrımı olmaksızın tüm aktif donanımları otomatik olarak algılar.
  * CPU & GPU sıcaklıkları, hotspot, çekirdek frekansları, VRAM kullanımı ve güç tüketimleri (Watt).
  * Anakart sıcaklıkları (VRM, Chipset, PCIe) ve voltaj hatları (+12V, +5V, +3.3V, VCore, SoC, DRAM).
  * AIO pompa devri, radyatör ve kasa fan devirleri (RPM).
  * NVMe / SSD disk sağlık durumu, kalan boş alan ve okuma/yazma hızları.
* **Canlı Win32 Düşük Seviye Metrikler:**
  * Win32 `GetSystemTimes` ile mikro saniye hassasiyetinde CPU yükü hesaplaması.
  * Win32 `GlobalMemoryStatusEx` ile anlık RAM doluluğu ve boş bellek (GB) takibi.
  * `NetworkInterface` üzerinden Ethernet ve Wi-Fi için anlık indirme/yükleme hızları ve DNS ping gecikmesi.
* **Sistem Tepsisi (Tray), Başlangıç & Akıllı Bellek Yönetimi:**
  * Simge durumuna küçültüldüğünde Windows görev çubuğuna iner; kapatıldığında sistem tepsisinde (tray) sessizce çalışmaya devam eder.
  * **Tekil Çalışma (Single-Instance):** Uygulama zaten arka planda çalışırken kısayola tekrar tıklandığında ikinci kopya açılmaz; mevcut çalışan pencere öne getirilir.
  * **Windows ile Başlat (Varsayılan Açık):** Sistem tepsisi menüsünden açılıp kapatılabilen Görev Zamanlayıcı tabanlı UAC'siz başlangıç desteği.
  * **Arka Plan Veri Toplama & Akıllı Uyku:** Varsayılan olarak pencere gizliyken sensör okuması durur; tepsi menüsünden `📡 Arka Planda Veri Topla` açılırsa grafik geçmişi arka planda birikir.
  * **GitHub Güncelleme Merkezi:** Alt çubuktaki sürüm rozeti (yeşil: güncel, kırmızı: yeni sürüm) tıklanarak tek tıkla MSI otomatik güncelleme veya Portable ZIP indirme başlatılabilir.
  * **Otomatik Standby RAM Temizliği:** Sistem tepsisi menüsünden tek tıkla açılıp kapatılabilen (varsayılan kapalı), boş (Free) RAM toplam belleğin belirlenen yüzdesinin (varsayılan `%5`, manuel olarak `%1–%50` arası özelleştirilebilir ve kalıcı kaydedilir) altına düştüğünde sessizce devreye giren akıllı temizleyici.
* **Duyarlı (Responsive) Modern Tasarım:**
  * Geniş ekranda çok sütunlu zengin kontrol paneli, dar ekranda kompakt HUD.
  * Sabit başlık çubuğu (Sticky Header) ve modern neon/kristal arayüz elemanları.

### 🇬🇧 English
* **Universal Hardware Discovery (Ring 0):**
  * Automatically detects active components across Intel, AMD, NVIDIA, MSI, ASUS, and Gigabyte without proprietary locks.
  * Real-time CPU & GPU core clocks, junction temperatures, hotspot, VRAM usage, and power consumption (Watts).
  * Motherboard sensors (VRM, Chipset, PCIe) and rail voltages (+12V, +5V, +3.3V, VCore, SoC, DRAM).
  * AIO pump speed, radiator, and chassis fan speeds (RPM).
  * NVMe & SSD health status, free capacity, and live read/write transfer rates.
* **Low-Level Native Win32 Telemetry:**
  * High-precision CPU utilization calculated via Win32 `GetSystemTimes`.
  * Real-time physical RAM usage, commit size, and available memory via Win32 `GlobalMemoryStatusEx`.
  * Real-time Ethernet & Wi-Fi throughput and DNS ping latency via `NetworkInterface`.
* **System Tray, Auto-Start & Smart Background Optimization:**
  * Minimizes to taskbar; closes to the system tray for silent, uninterrupted monitoring.
  * **Single-Instance Protection:** Clicking the shortcut while running in the tray activates and focuses the existing window without spawning duplicates.
  * **Start with Windows (On by Default):** One-click toggle in the tray menu using native Task Scheduler COM integration for UAC-free startup directly to the tray.
  * **Background Collector & Smart Sleep:** Pauses sensor polling while hidden in tray by default; toggle `📡 Background Telemetry` in tray menu to record sparkline history continuously.
  * **Built-in GitHub Updater:** Color-coded footer version badge (green: up to date, red: update available) opens the one-click MSI / Portable updater UI.
  * **Automatic Standby RAM Cleaner:** Toggleable on/off right from the tray menu (disabled by default); silently purges Standby RAM whenever true Free RAM drops below a configurable percentage of total RAM (default `5%`, customizable `1%–50%` and persisted across restarts).
* **Responsive Modern UI:**
  * Multi-column widescreen dashboard dynamically adapts to compact vertical HUD on resize.
  * Sticky header navigation and sleek dark-mode glassmorphic aesthetics.

---

## 📁 Proje Mimarisi / Project Architecture

```
CorePulse/
├── build/                        # WiX Toolset v5 Kurulum Paketi tanımları / MSI Configuration
├── docs/images/                  # Dokümantasyon ve README ekran görüntüleri / Screenshots
├── installer/                    # Yerel MSI kurulum çıktısı / Local MSI Output
├── portable/                     # Yerel Portable ZIP ve açık test sürümü / Local Portable Output
├── src/                          # Proje kaynak kodları / Source Code (.NET 8 C# + Pure WPF)
│   ├── CorePulse.App/            # Modern UI, Pencere Yönetimi ve Sistem Tepsisi
│   └── CorePulse.Core/           # Win32 & LibreHardwareMonitor Canlı Telemetri Servisi
├── CorePulse.sln                 # Visual Studio / .NET Solution dosyası
├── tests/                        # xUnit Birim Test Paketi / Unit Test Suite
├── RELEASE_NOTES.md              # Sürüm yayın notları / Bilingual Release Notes
└── README.md                     # Proje Tanıtım ve Dokümantasyonu / Project Documentation
```

---

<p align="center">
  <sub>⚡ CorePulse — Modern, hafif ve tamamen özelleştirilebilir canlı donanım izleme merkezi.</sub><br>
  <sub>⚡ CorePulse — Modern, lightweight, and fully customizable live hardware monitoring center.</sub>
</p>
