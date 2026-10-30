# Tema, iç ekranlar ve tekrar kayıt koruması

Kullanıcı önceki temayı beğenmedi ve iç eksiklerin de giderilmesini istedi. Krem/bordo/antrasit tasarım tercihi sektör standardı olarak sunulmaz. Çalışma başında bulunan tema, bildirim ve paketleme taslakları `.artifacts/resume-baseline-20261029` altında korunarak incelendi; uygulama değişiklikleri bu taslağın üzerinden tamamlandı.

## Görünüm ve akış

- Krem zemin, bordo ana işlem, antrasit menü; sıcak nötr yüzeyler. Başarı/uyarı/hata renkleri ayrı anlam taşır. Ortak düğme, giriş, tablo, menü, kullanıcı ve ayar ekranları aynı kaynakları kullanır.
- Uygulama içi bildirimler ve yıkıcı işlemler için özel onay pencereleri tamamlandı. Onay penceresinde başlangıç odağı Vazgeç'tedir. Klavye/dokunmatik kabulü henüz yapılmış sayılmaz.
- Satışta sepet ve ödeme alanının oranları küçük pencere için düzeltildi. Toplam ve tamamlama altta kalır; ödeme ayrıntıları gerektiğinde kaydırılır.
- Satış geçmişi filtreleri sarılır ve özet ayrı satırdadır. Alış faturası ürünü tam satırdan seçilir; miktar/fiyat/KDV/tutar altında görünür. Tarih filtreleri ayrı alanlardadır.
- Karkas ekranında toplamlar, açıklama ve kaydet düğmesi ayrıldı. Hızlı Stok Girişi'nin tedarikçi borcu oluşturan Alış Faturası'ndan farklı olduğu açıklandı. Kg ve adet tek toplam diye gösterilmez.

## Ödeme ve stok güvenilirliği

Her yeni UI satış sepeti benzersiz `ClientRequestId` alır. Veritabanında bu alanın dolu değerleri benzersizdir. İstek içeriğinin hash'i saklanır; aynı istek yeniden gelirse mevcut satış döner, ikinci stok/ödeme hareketi oluşturulmaz. Aynı kimlikle değişmiş sepet reddedilir. Alanlar eski dosyalara boş olarak eklenir; eski satışlara kimlik uydurulmaz. Bu koruma kimlik gönderen yeni satış akışına aittir; bütün diğer modüllerin kalıcı tekrar koruması olduğu iddia edilmez.

Satış kaydı, otomatik yazdırma ayarı ve yazıcı sınırları ayrıldı. Kayıt döndüğü anda sepet temizlenir. Sonraki ayar/fiş/liste hatası kaydedilmiş sepeti yeniden satılabilir bırakmaz. Kayıt onayı kaybolursa işlem kimliğiyle kayıt sorgulanır. Sorgu da başarısızsa sepet ve kimlik korunur. Bu sırada değiştirilen sepetin eski kayıtla karıştırılmaması ayrıca sınandı; çakışmada değişmiş sepet korunur ve önceki fiş numarası gösterilir.

Stok girişinde kayıt sırasında form kilitlenir. Başarıdan sonra otomatik doldurulmuş yeni satır oluşturulmaz; sıradaki tıklama stok girişini tekrar edemez. Ürün yenileme hatası, kaydedilmiş stok girişini başarısız kayıt diye sunmaz. Stok servisine kalıcı istek kimliği eklenmiş sayılmaz.

## Doğrulama

- `scripts/verify.ps1`: Release **0 hata / 0 uyarı**, ayrı SQLite dosyalarında **76/76**. Önceki 63'e satış tekrarları, içerik çakışması, eşzamanlı istek, eski şema, gerçek SaleViewModel üzerinden ayar/yazıcı/liste/yanıt/sorgu hatası ve çift tıklama, değiştirilmiş belirsiz sepet, stok tekrar tıklaması ve birim özeti koşulları eklendi.
- `docs/ui-review-2026-10-28/UiReview.csproj`: **46 WPF bellek çıktısı / 0 kontrol edilen düğme yerleşim ihlali**. Ana ekranlar, sekiz iç modülün iki genişliği ve üç onay tonu dahil. Seçili görüntüler görsel incelendi. Tüm alanların ve etkileşimlerin otomatik görsel kabulü değildir.
- Mevcut `dist` 1.1.0 paketinde `verify-release.ps1`: **34 kontrol / 0 başarısız**. Açılmış yayın klasörü yokken EXE sürümü ve SURUM.txt artık ZIP'ten geçici inceleme dosyalarına alınarak kontrol edilir; çalıştırılmaz. Bu test paket bütünlüğünü doğrular, güncel kaynak kapsamını veya kurulumu doğrulamaz.
- `build-release.ps1`, `publish.ps1`, `verify-release.ps1` PowerShell sözdizimi kontrolünden geçti. Yayın klasörünü temizlemeden önce çıktı kökü içinde kalması doğrulanır ve bağlantı/junction hedefi reddedilir. Yeni tam yayın/kurulum çalıştırılmadı.

Yeniden üretim:

```powershell
.\scripts\verify.ps1
dotnet run --project docs\ui-review-2026-10-28\UiReview.csproj --configuration Release --artifacts-path .artifacts -- .artifacts\theme-review
.\scripts\verify-release.ps1
```

Güncel geliştirme EXE'si `.artifacts/bin/KasapPOS.WPF/release/KasapPOS.WPF.exe` altındadır. Mevcut `dist` ZIP'indeki Core DLL'de `ClientRequestId` alanı yoktur; bu son ödeme korumalarını içermez. Paket imzası `NotSigned` olarak doğrulandı. Eski paket işletme kabulü veya son kaynak sürümü diye sunulmaz. Gerçek veri testte kullanılmadı ve kullanıcı uygulaması bu çalışma tarafından kapatılmadı.

## Açık işler

1. Cari tahsilat, alış ve karkas işlemlerinde de commit sonrası hata/yeniden denemeyi sınamak ve gerekli kalıcı tekrar korumasını uygulamak.
2. Parti/lot ve son tüketim takibi ile alış faturası–karkas–parça stok bağını iş akışına göre tamamlamak. Bunlar bu turun tema düzeltmesiyle bitmiş sayılmaz.
3. Gerçek etiket, terazi modeli/protokolü, okuyucu/yazıcı ve gerekiyorsa mali cihaz bağlantısıyla kontrollü kabul. Kart seçimi banka cihazına tahsilat yaptırmış sayılmaz.
4. Güncel kaynaktan yeni paket üretmek; ikinci bilgisayarda kurulum, eski gerçek yedek ve yüksek DPI/klavye kabulü yapmak. Paket arşivi kontrolünün geçmesi bu kabulün yerine geçmez.
