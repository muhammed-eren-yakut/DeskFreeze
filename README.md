<div align="center">

<img src="Assets/deskfreeze-logo.png" alt="DeskFreeze Logo" width="96" height="96" />

# DeskFreeze

**Windows 10 / Windows 11 sistem tepsisinde çalışan, tamamen yerel ve çevrimdışı çalışma bağlamı dondurucu.**

[![License: MIT](https://img.shields.io/badge/License-MIT-38BDF8.svg)](LICENSE)
[![Release](https://img.shields.io/github/v/release/muhammed-eren-yakut/DeskFreeze?label=Release&color=0284C7)](https://github.com/muhammed-eren-yakut/DeskFreeze/releases)
[![Build & Test](https://github.com/muhammed-eren-yakut/DeskFreeze/actions/workflows/ci.yml/badge.svg)](https://github.com/muhammed-eren-yakut/DeskFreeze/actions/workflows/ci.yml)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0F172A.svg)](https://github.com/muhammed-eren-yakut/DeskFreeze)

</div>

---

<table>
  <tr>
    <td align="center">
      <strong>Karanlık Mod</strong><br />
      <img src="docs/screenshots/apps-tab.png" alt="DeskFreeze Karanlık Mod" width="100%" />
    </td>
    <td align="center">
      <strong>Açık Mod</strong><br />
      <img src="docs/screenshots/apps-tab-light.png" alt="DeskFreeze Açık Mod" width="100%" />
    </td>
  </tr>
</table>

<details>
<summary><strong>Diğer Arayüzler: Kayıtlı Snapshotlar · Klasörler · Web Siteleri · Not &amp; Dosyalar · Sistem Tepsisi Paneli</strong></summary>
<br />
<table>
  <tr>
    <td align="center">
      <strong>Kayıtlı Snapshotlar</strong><br />
      <img src="docs/screenshots/saved-snapshots.png" alt="DeskFreeze Kayıtlı Snapshotlar" width="100%" />
    </td>
    <td align="center">
      <strong>Klasörler</strong><br />
      <img src="docs/screenshots/folders-tab.png" alt="DeskFreeze Klasörler" width="100%" />
    </td>
  </tr>
  <tr>
    <td align="center">
      <strong>Web Siteleri</strong><br />
      <img src="docs/screenshots/websites-tab.png" alt="DeskFreeze Web Siteleri" width="100%" />
    </td>
    <td align="center">
      <strong>Not &amp; Dosyalar</strong><br />
      <img src="docs/screenshots/notes-files-tab.png" alt="DeskFreeze Not ve Dosyalar" width="100%" />
    </td>
  </tr>
</table>
<p align="center">
  <strong>Sistem Tepsisi Açılır Paneli (Tray Flyout)</strong><br />
  <img src="docs/screenshots/tray-flyout.png" alt="DeskFreeze Sistem Tepsisi Açılır Paneli" width="380" />
</p>
</details>

---

Tek tıkla veya global kısayolla açık masaüstü uygulamalarını, yüklü web uygulamalarını (PWA), açık Dosya Gezgini klasörlerini, normal tarayıcı sekmelerini/pencerelerini, manuel dosyaları ve *"Nerede kaldım?"* notunuzu JSON snapshot olarak kaydeder; tek tıkla veya snapshot'a özel kısayolla zaten açık olanları çoğaltmadan, birebir aynı konum/boyut ve ön-arka katman sırasıyla geri yükler.

## Özellikler
- **Birebir Z-Order & 0 px Konum Hizalama:** Uygulamalar, PWA'lar, Explorer klasörleri ve normal tarayıcı pencereleri dondurma anındaki ön-arka katman sırası (Z-Order) ve piksel-tam konum/boyut ile geri yüklenir; simge durumundakiler odak çalmadan simge durumunda kalır. Bağlantısı kesilmiş ikinci monitör koordinatları otomatik olarak görünür ekrana çekilir.
- **`Shift + Kısayol` ile Temiz Geçiş (Workspace Switch):** Snapshot'a atanan her kısayol (ör. `Ctrl+Alt+2`) iki modda çalışır:
  - **Normal Kısayol (`Ctrl+Alt+2`):** Açık diğer pencerelere dokunmadan hedef düzeni yükler.
  - **`Shift` + Aynı Kısayol (`Ctrl+Alt+Shift+2`):** Hedef düzende yer almayan fazla uygulamaları, klasörleri ve eski normal tarayıcı pencerelerini nazikçe (`WM_CLOSE`, asla `Process.Kill` kullanmadan) kapatır; hedef düzende zaten bulunan uygulama/PWA pencerelerini kapatmadan korur ve yeni düzeni 0 px konum + doğru Z-Order ile yükler. Kaydedilmemiş belgesi olan uygulamalar kaydetme uyarısını gösterebilir ve işlem donmadan devam eder.
  - Hem **Kayıtlı Snapshotlar** kartlarından hem sistem tepsisi açılır panelinden (**Temiz Geçiş** butonu) fareyle de tek tıkla kullanılabilir.
- **Kesin PWA vs. Tarayıcı Ayrımı:** Yüklü Chromium PWA pencereleri (YouTube, YouTube Music, GitHub vb.) kendi adı, çoklu profil destekli `.ico` ikonu ve profil/uygulama argümanlarıyla yalnızca **Uygulamalar** sekmesinde; normal tarayıcı sekmeleri yalnızca **Web Siteleri** sekmesinde yönetilir.
- **3 Katmanlı Explorer Yakalama:** Türkçe karakterli klasörler ve bilinen sistem klasörleri (`Masaüstü`, `Belgeler`, `İndirilenler` vb.) güvenle yakalanır.
- **Akıllı Geri Yükleme (`AlreadyOpen`) & Sessiz Mod:** Zaten açık olan klasör, uygulama, PWA veya sekmeler ikinci kez açılmaz; konumu değişmişse hizalanır. Ayarlar'dan özet penceresi ve bildirimler kapatılarak tamamen sessiz geri yükleme yapılabilir.
- **Karanlık & Açık Mod (Anında Geçiş):** Windows 11 başlık çubuğu, ana pencere, sistem tepsisi açılır paneli ve tüm diyaloglar yüksek DPI (`PerMonitorV2`) keskinliğiyle yeniden başlatmadan anında tema değiştirir.
- **Düşük Kaynak Tüketimi:** Boşta sistem tepsisinde ~7–14 MB bellek kullanımı, 64 öğeli ikon önbelleği, pencere kapandığında bellek kırpma ve 1 MB sınırlı hata günlüğü.

## İndirme ve Kurulum
[GitHub Releases](https://github.com/muhammed-eren-yakut/DeskFreeze/releases) sayfasından iki dağıtım seçeneğinden birini indirebilirsiniz (ikisi de **.NET kurulu olmayan** Windows 10/11 x64 bilgisayarlarda doğrudan çalışır):

- **Kurulum Sihirbazı (`DeskFreeze-Setup-1.0.0-x64.exe`) — Önerilen:** Standart kurulum/kaldırma, çalışan sürümden temiz yükseltme ve isteğe bağlı masaüstü / Windows başlangıç (`--minimized`) kısayolları sunar.
- **Taşınabilir Sürüm (`DeskFreeze-Portable-1.0.0-x64.zip`):** Kurulum gerektirmez; ZIP arşivini bir klasöre çıkarıp `DeskFreeze.exe` dosyasını çalıştırmanız yeterlidir.
- İndirme sonrası bütünlük doğrulaması için `SHA256SUMS.txt` dosyasını kullanabilirsiniz:
  ```powershell
  Get-FileHash .\DeskFreeze-Setup-1.0.0-x64.exe -Algorithm SHA256
  Get-FileHash .\DeskFreeze-Portable-1.0.0-x64.zip -Algorithm SHA256
  ```

## Kısayollar ve Tarayıcı İpucu
- **Hızlı Dondur (Varsayılan):** `Ctrl+Alt+Shift+D` *(Ayarlar'dan değiştirilebilir)*
- **Snapshot Kısayolları:** Her snapshot için `Shift` içermeyen bir kısayol atanır (ör. `Ctrl+Alt+1`). Aynı kısayolun `Shift+` karşılığı (`Ctrl+Alt+Shift+1`) otomatik olarak **Temiz Geçiş** için ayrılır ve çakışmalara karşı korunur.
- **Tarayıcı İpucu (Temiz Geçiş İçin):** Tarayıcınızda *"Kaldığım yerden devam et" (Continue where you left off)* ayarı açıksa ve arka planda başka bir tarayıcı/PWA penceresi kalmadığında normal tarayıcı kapatılıp yeniden açılırsa, tarayıcı kendi oturum politikası gereği önceki sekmeleri de geri getirebilir. Temiz Geçiş sırasında yalnızca hedef snapshot'taki sekmelerin açılması için tarayıcı başlangıç ayarını *"Yeni Sekme sayfasını aç"* olarak kullanmanız önerilir. DeskFreeze tarayıcı ayar veya oturum dosyalarına asla müdahale etmez.

## Gizlilik ve Güvenlik
- **%100 Yerel ve Çevrimdışı:** Bulut senkronizasyonu, telemetri, veritabanı veya tarayıcı eklentisi yoktur.
- **Kayıt Defteri Değişikliği Yok:** Tüm veriler `%AppData%\DeskFreeze\` altında BOM'suz UTF-8 atomic JSON olarak saklanır; *Windows ile Başlat* yalnızca standart `Startup\DeskFreeze.lnk` kısayolunu kullanır.
- **Güvenli Geri Yükleme:** Yalnızca `.exe` uygulamaları, güvenli argümanlar ve `http`/`https` bağlantıları açılır; tehlikeli betik uzantıları (`.bat`, `.cmd`, `.ps1`, `.vbs`, `.msi` vb.) ve path traversal girişimleri engellenir.

## Kaynaktan Derleme ve Test
Gereksinimler: Windows 10/11 (x64) ve `.NET 8 SDK` (veya üstü). Katkı kuralları için [CONTRIBUTING.md](CONTRIBUTING.md) dosyasına göz atabilirsiniz.

```powershell
# Derleme (0 uyarı, 0 hata)
dotnet build DeskFreeze.csproj

# Birim testleri (88 test)
dotnet test DeskFreeze.Tests\DeskFreeze.Tests.csproj

# Bağımsız (self-contained) tek-EXE yayınlama
dotnet publish DeskFreeze.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish-standalone
```

## Lisans
Bu proje [MIT Lisansı](LICENSE) altında açık kaynak olarak sunulmaktadır.
