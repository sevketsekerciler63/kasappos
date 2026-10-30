# Tarihli iade kayıtları ve D10 · 2026-10-29

Yeni satış/iade akışında sonraki günün iadesi artık önceki günün satış tutarını değiştirmez. Örnek: 28 Ekim'deki 600 ₺ satış ve 29 Ekim'deki yarım iade için 28 Ekim **+600 ₺**, 29 Ekim **−300 ₺**, tüm zamanlar **300 ₺** gösterir. Yalnız iade olan günde satış adedi 0 olabilir; iade, ürün miktarı, KDV ve maliyet hareketleri negatif gösterilir.

## Veri modeli ve işlem sınırı

- `SaleRefunds`, her iade satırının miktar, indirim sonrası tutar, KDV ve maliyet farkını; işlem tarihi, kullanıcı, sebep ve türüyle saklar. Aynı iadenin satırları `OperationId` ile gruplanır. Bedelsiz kalan satırın stok/maliyet dönüşü de kaydedilir.
- Fiş/ürün üzerindeki iade toplamları güncel durumu ve kalan iade hakkını tutar. Dönem raporları bu değişken toplamları geçmiş günlerden düşmez.
- İade olayı, stok, ödeme, cari hesap, fiş toplamı ve denetim kaydı aynı SQLite işlemi içindedir. Son denetim kaydına bilerek hata enjekte edilen testte hepsi geri alınır.
- EF üzerinden kaydedilmiş iade satırını değiştirme/silme ve soft delete reddedilir. Bu, dışarıdan SQL müdahalesine karşı bir veritabanı güvenlik sınırı değildir.
- İade hareket/ödeme/cari zaman damgası bir kez alınır. Testlerde `TimeProvider` ile gün ilerletilir; gerçek kullanım Windows'un yerel saatini kullanır.

## Ortak rapor hesabı

`SalePeriodReport`, dönemin asıl satışlarını ve kendi tarihinde gerçekleşen iadeleri bir araya getirir. Rapor ekranı, yöntem/ürün dökümleri, günlük toplam servisi, ön muhasebe satış/KDV/maliyet hesabı ve CSV aynı kaynağı kullanır. Tahsilat ve kasa bakiyesi ödeme kayıtlarından hesaplanır: veresiye satış tutarı nakit tahsilat değildir.

KDV ve maliyet iadesi, iade öncesi/sonrası kalan satır değerlerinin farkıdır. Tekrarlı iadelerin kuruşları toplamda asıl tutarı tam kapatır. Sonradan değişen ürün alış fiyatı tarihsel maliyet yerine kullanılmaz. Eski satışta maliyet kaydı yoksa tarihsel maliyet tahmin edilmez; bu fişlerin kâr/maliyet kabulü ayrıca incelenmelidir.

Rapor kartları seçili dönemi gösterir. Hareket tablosunda tarih, tür ve tutar ilk sütunlardadır. Yalnız negatif hareket bulunan veya yöntemlerden birinin neti negatif olan dönemde yüzde dağılımı gizlenir. Zarar kırmızı kartla gösterilir. Satış Geçmişi fişlerin **güncel kalanını** gösterir; dönem hareketleri Raporlar'dadır. Arka arkaya filtre taleplerinde eski sonuç yeni seçimi ezmez.

## Eski veri politikası

- Eksik tarih uydurulmaz. İade sayaçlarının tarihli kayıtlarda bulunmayan kısmı `OccurredAt = NULL`, `IsLegacy = true` ile korunur. `CreatedAt` veya son `CancelledAt`, bütün iade geçmişinin tarihi kabul edilmez.
- Bu toplamlar tarihli dönemlerden çıkarılmaz; **Tümü** seçildiğinde net toplamın içindedir. Hem ekranda hem CSV'de uyarı bulunur. Eski toplam gerçek iade işlem sayısı diye sayılmaz.
- Satır dağılımı eksik tutar ayrı satırda görünür; ürün/KDV/maliyet kırılımının eksik olabileceği belirtilir. Böyle bir fişte tahmine dayalı yeni iade engellenir.
- Eski EXE tarihli kayıt oluşturmadan sayaçları artırırsa fark okuma sırasında da saptanır. Başlatmada yalnız eksik kısım tarihsiz eklenir; tekrarlı başlatma çift kayıt üretmez. Bu, eski EXE'yi güncel sürüm yerine kullanma kabulü değildir.
- Sayaçlar kayıtlı geçmişten geriye giderse iade kayıtları silinmez; uyuşmazlık gösterilir ve yeni iade mutabakat öncesinde durdurulur.
- Geçiş mevcut stok, ödeme, müşteri bakiyesi veya fiş toplamını yeniden yazmaz. Geri yüklemede ayrı aday kopya yükseltilir; orijinal yedek korunur.

## Kanıt ve yeniden üretim

Proje kökünde:

```powershell
.\scripts\verify.ps1
dotnet run --project docs\refund-history-2026-10-29\ReportReview.csproj --configuration Release --artifacts-path .artifacts -- .artifacts\refund-history-review
```

Release **0 hata / 0 uyarı**. Ayrı yeni SQLite dosyalarında **63/63 kabul kontrolü** geçti: önceki 45 ve 18 tarihli iade koşulu. Kısmi/tam iade, iptal, tekrarlı iade, karma/veresiye, KDV/maliyet kuruşları, gece yarısı, rollback, değişmez kayıtlar, eski şema, tekrarlı geçiş, yedek aday yükseltmesi, CSV ve DashboardViewModel tarih filtreleri kapsanır.

Görsel program ayrı örnek veriyle **8 PNG** üretir: dün/bugün raporları iki genişlikte, yalnız iadeli ön muhasebe, eski kayıt uyarısı, tüm zamanlar ve ön muhasebe uyarısı. Çıktılar `.artifacts/refund-history-review` altındadır. Seçili çıktılar görsel olarak incelendi; otomatik görsel kıyas veya canlı Windows etkileşim kabulü değildir.

## Açık kabul ve sonraki adım

Gerçek işletme verisi ve açık uygulama kullanılmadı/değiştirilmedi. Gerçek eski yedekler, yüksek hacim, kesinti, yazıcı/okuyucu/terazi ve işletme kabulü hâlâ gerekir. `dist/` bu geliştirme derlemesi değildir.

Sıradaki iş: satış commit edildikten sonra fiş/ayar/ekran yenilemesi hatası ve çift tıklama/yeniden denemede ikinci satış oluşmamasını uçtan uca hata enjeksiyonuyla kanıtlamak; gerekirse aynı işlem kimliğiyle yeniden denemeyi güvenceye almak. Sonrasında gerçek cihazlı kontrollü kabul.
