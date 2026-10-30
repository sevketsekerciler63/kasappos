# Derin denetim sonrası doğruluk turu · 2026-10-28

> Tarihsel kayıt: aşağıdaki sonuçlar 28 Ekim turuna aittir. 29 Ekim'de tarihli iade modeli ve 63/63 doğrulama eklendi; [güncel D10 durumu](refund-history-2026-10-29/README.md).


Başlangıç: `b54ce2f`. Bu tur, araştırma raporunun yerine geçmez; sonradan değişen davranışları kaydeder.

## Sonuç

İlk denetimdeki 13 açık koşulun 12'sine yönelik düzeltmeler normal kabul paketine taşındı. Paket ek sınır durumlarıyla 45 kontrole çıktı. Release derlemesi 0 hata/0 uyarı ve 45/45 kontrol geçti. Açık uygulama kapatılmadı; yeni derleme `.artifacts/` altında. Gerçek işletme veritabanı ve kurulu EXE değiştirilmedi.

## Bulguların durumu

| Kod | Değişiklik | Kanıt / sınır |
|---|---|---|
| D01 | Çakışan ürün/ağırlık yorumunda dur; manuel doğrulanmış biçim seçimi; yalnız PLU eşleştirme | Otomatik çakışma boş sepet bırakıyor; manuel doğru biçim 1,250 kg'ı doğru ürüne ekliyor. Başka ürünün SKU kodu PLU'yu gölgelemiyor. Gerçek cihaz kabulü açık |
| D02 | Tarihsel ürünü iade için bul; kartı pasif olarak görünür koru | Silinmiş ürünün tam iadesinde stok dönüyor; ürün yeni satışa açılmıyor |
| D03/D04 | Adet doğrulaması satış, iade, stok, alış ve ürün girişinde ortak | Kesirli iade, stok ve alış reddi; geçerli miktarlar korunuyor |
| D05/D06 | Borç, tahsilat ve alacak ödemesinde kuruş hassasiyeti | 0,001 TL işlem kabul edilmiyor; mevcut veri için ayrıca bakiye mutabakatı gerekli |
| D07 | Stoğu/hareketi bulunan ürünün birimini değiştirme | 10 kg → 10 adet değişikliği reddediliyor |
| D08 | Finans yazmalarında servis seviyesinde yönetici kontrolü | Kasiyer bağlamında finans ekleme reddi. Oturumsuz test/bakım bağlamı mevcut tasarımdaki gibi ayrı kalıyor |
| D09 | İndirim kuruşlarını ve iade sonrası satır tutarlarını ortak hesapla | 600 TL satış/yarım iade: üst ve ürün toplamı 300 TL. Çok sayıda küçük satırda kuruşlar korunuyor; sıfır kuruş kalan satırın stoğu iade edilebiliyor |
| D10 | **Açık** | Geçmiş rapor, satışın güncel durumuna göre hâlâ yeniden ifade edilebiliyor. İşlem tarihli iade olayları ve tüm raporlarda ortak zaman ekseni gerekiyor. Bu koşul geçmiş teşhis programında tutuluyor; yeşil pakete tamamlandı diye dahil edilmedi |
| D11 | Cari geri alma yalnız gerçek veresiye borcuna uygulanır | Müşterili nakit 600 TL/800 TL alınan para/tam iade: sahte 200 TL borç oluşmuyor |
| D12 | Kapalı kasaya bağlı manuel nakit kaydını düzenleme/silme | Kapanış sonrası silme reddi; düzeltme için yeni kayıt gerekir. Diğer iş akışlarının kapalı dönem politikası ayrıca genişletilmeli |
| D14 | Kolon/ilişki önkontrolü ve ayrı kopyada açılış | Sahte beş tablo reddi; temel önkontrolü geçen ama tam modelde eksik aday canlı veriyi değiştirmeden reddediliyor |

## Ek doğruluk korumaları

- Yalnız fiyatlı barkod, etiket basımındaki kilo fiyatını taşımadığından güncel fiyattan miktara çevrilmiyor. Scanner açıklama gösteriyor; tartılı etiket baskısı gerçek ağırlığı kodlamayı gerektiriyor.
- İade nedeniyle eski silinmiş müşteride alacak oluşursa kart pasif olarak cari listesine geri geliyor ve olay kaydediliyor. Böylece alacak kaybolmuyor, yeni veresiye satışa izin verilmiyor.
- İade miktarında epsilon ile tamamlama kaldırıldı. 0,9999 kg iade, 1 kg satışı tam iade saymıyor; kalan 0,0001 kg ayrıca dönebiliyor.
- İndirim kuruşu dağıtımı iade önizlemesi, servis ve raporda ortak; kısmi iade fişte ayrı etiketleniyor.
- Ayar grubu tek veritabanı işleminde yazılıyor; barkod biçimi ve otomatik deneme seçimi yarım kayda bırakılmıyor.
- Restore adayının eksik isteğe bağlı kolonu ayrı kopyada tamamlanabiliyor. Orijinal yedek dosyası değişmiyor. Değiştirme sonrası denetim hatasında güvenlik kopyasına dönüş kodu var; elektrik kesintisi/açık bağlantı hata enjeksiyonu kabulü henüz yapılmadı.

## Doğrulama

```powershell
./scripts/verify.ps1
```

Yeni derleme `.artifacts/bin/KasapPOS.WPF/release/KasapPOS.WPF.exe` altında. Açık eski süreç aynı veritabanına bağlı olduğu için deneme sırasında kendiliğinden kapatılmadı veya değiştirilmedi.

Testler yeni SQLite dosyaları kullanır. Eski kolon kabulü sentetik bir örnektir; gerçek kullanıcıdan gelen eski sürüm yedeğinin kabulü sayılmaz. Canlı terazi, yazıcı, ÖKC/terminal, ikinci bilgisayar, kesinti ve kullanıcıyla ekran kabulü açık kalır.

## Sonraki fiziksel adım

D10: tarihli iade olaylarının veri modelini ekle; dün satış/bugün iade, kısmi iade ve karma/veresiye ödeme örneklerinde günlük rapor, ürün raporu ve para hareketlerini aynı zaman ekseninde doğrula. Geçmiş veri için bilinmeyen iade tarihleri uydurulmadan geçiş tasarlanmalı.
