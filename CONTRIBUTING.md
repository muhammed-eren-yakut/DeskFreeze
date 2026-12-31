# DeskFreeze Katkı Rehberi

DeskFreeze'e katkıda bulunmak istediğiniz için teşekkürler! Bu proje sade, hızlı, tamamen yerel ve bakımı kolay kalmayı hedefler.

## Hata Bildirimi ve Özellik Önerisi
- **Hata Bildirimi (Bug Report):** Windows sürümünüzü, ekran ölçekleme (DPI) oranını, hatayı yeniden üretme adımlarını ve varsa `%AppData%\DeskFreeze\deskfreeze.log` içindeki ilgili satırları (kişisel dosya/klasör yollarını temizleyerek) paylaşın.
- **Özellik Önerisi (Feature Request):** Önerdiğiniz özelliğin aşağıdaki **Kapsam Sınırları** ile uyumlu olduğundan emin olun ve kullanım senaryosunu kısaca açıklayın.

## Kapsam Sınırları
DeskFreeze bilinçli olarak minimalist ve yerel odaklıdır. Aşağıdaki özellikleri ekleyen değişiklikler kabul edilmez:
- Veritabanı bağımlılıkları (SQLite vb.) veya dış bulut senkronizasyonu
- Windows Kayıt Defteri (Registry) kalıcı ayar değişiklikleri
- Tarayıcı eklentisi gerektiren yaklaşımlar
- Zorla süreç sonlandırma (`Process.Kill`), `Ctrl+Tab` / `SendKeys` veya pano (clipboard) ele geçirme
- Kullanıcı arayüzünde teknik/geliştirici jargonu (`CDP`, `UIAutomation`, `debug port` vb.)

## Yerel Geliştirme Ortamı
- **İşletim Sistemi:** Windows 10 veya Windows 11 (x64)
- **SDK:** `.NET 8 SDK` (veya üstü; proje `RollForward=Major` ile yapılandırılmıştır)

```powershell
# Depoyu klonlayın
git clone https://github.com/muhammed-eren-yakut/DeskFreeze.git
cd DeskFreeze

# Derleme
dotnet build DeskFreeze.csproj

# Birim testleri
dotnet test DeskFreeze.Tests\DeskFreeze.Tests.csproj
```

## Pull Request (PR) Kuralları
1. Değişikliklerinizi küçük, odaklı ve okunaklı tutun; ilgisiz dosyalarda biçimlendirme/refactor yapmayın.
2. Yeni davranış veya hata düzeltmeleri için ilgili xUnit birim testlerini `DeskFreeze.Tests/` altına ekleyin (testler gerçek `%AppData%\DeskFreeze\` dosyalarını kirletmemelidir).
3. PR açmadan önce aşağıdaki komutların **0 uyarı, 0 hata** ve **tüm testler yeşil** olarak geçtiğini doğrulayın:
   ```powershell
   dotnet build DeskFreeze.csproj
   dotnet test DeskFreeze.Tests\DeskFreeze.Tests.csproj
   ```
4. Commit ve PR açıklamalarında kişisel dosya yolları, kullanıcı adları veya geçici çıktılar (`bin/`, `obj/`, `publish/`, `release/`) bulunmadığından emin olun.
