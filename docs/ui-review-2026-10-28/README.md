# Arayüz ve kasa ergonomisi · 2026-10-28

> Tarihsel kayıt: aşağıdaki sonuçlar 28 Ekim turuna aittir. 29 Ekim'de tarihli iade modeli ve 63/63 doğrulama eklendi; [güncel D10 durumu](../refund-history-2026-10-29/README.md).


Kullanıcı arayüz kararlarını ve uygulamasını asistana bıraktı. Bu tur, doğruluk düzeltmelerinin üstüne uygulanır; açık D10 tarihli iade modeli çözülmüş sayılmaz.

## Uygulanan düzen

- Ortak düğme, form, tablo, odak ve seçim stilleri yenilendi. Yeşil ana işlem, açık ikincil işlem, kırmızı silme/iade anlamı korunur. Düğme şablonu artık hizalama ve padding değerlerini gerçekten kullanır; menü metinleri sola hizalanır.
- Sol menü görev grupları, simgeler ve belirgin etkin ekranla düzenlendi; mevcut rol bazlı menü kapsamı korunur. Giriş ekranı aynı görsel dili kullanır; kasa kullanıcısına gereksiz parola algoritması metni gösterilmez.
- Satışta ürünler ve sepet/ödeme alanı dengelendi. Ödeme yöntemleri kaydırılan bölümün dışında, toplam ve tamamlama düğmesi altta kalır. Küçük pencerede ödeme ayrıntıları kaydırılabilir.
- Nakit/kart/veresiye/karma seçimleri büyük seçim yüzeyleri oldu. Miktar ve indirim düzenlemesi açılır bölümdedir; uygulanmış indirim toplamın altında görünür. Para üstü tutarı sağa hizalanır.
- F2 barkod alanına, F3 ürün aramasına, F4 açık kasanın ödeme alanına odaklanır. Bu kısayollar satış kaydetmez. Enter barkod okutma davranışını korur.
- Boş sepet, ürün bulunamaması ve barkod hatası açıklamaları eklendi. Boş sepet veya kapalı kasa durumunda tamamlama düğmesi devre dışıdır. Kapalı kasa uyarısı doğrudan Kasa ekranına götürür.
- Ürün tablosunda ürün adı, satış fiyatı, stok ve işlemler öne alındı. Ürün adı sabit sütundur. İncelenen tablolarda sabit sütunların minimum genişlikleri açıklandı; dar pencerede ad/fiyat/işlem alanları ezilmek yerine yatay kaydırılır.
- Müşteri listesinde ad/telefon/bakiye öne çıktı; e-posta ayrıntıda durur. Uzun müşteri/ürün adları listede kısalır ve üzerine gelince tam metin görülebilir. Müşteri ayrıntısındaki işlemler başlığın altındadır.
- Rapor tarih özeti ayrı satıra alındı; birbirine yapışan bölüm başlıkları düzeltildi. Kasa geçmişinin tarih sütunları genişletildi; uzun terazi ayarı açıklaması sarılabilir.

## Doğrulama ve yeniden üretim

Son çalıştırmada Release derlemesi **0 hata / 0 uyarı**, iş kuralları **45/45**, görsel çalıştırıcı **27 çıktı / 0 yerleşim ihlali** verdi. Bu sayılar aşağıdaki kontrollerin kapsamıyla sınırlıdır.

```powershell
.\scripts\verify.ps1
dotnet run --project docs\ui-review-2026-10-28\UiReview.csproj --configuration Release --artifacts-path .artifacts -- .artifacts\ui-review
```

İlk komut kaynak çözümünü derler ve 45 iş kuralı kontrolünü çalıştırır. İkinci komut ayrı ve benzersiz bir deneme SQLite veritabanında örnek ürün/müşteri/kasa oluşturur; uygulamanın normal açılışını, girişini ve otomatik yedek görevini çalıştırmadan WPF kaynaklarıyla ekranları bellekte çizer.

Görsel koşullar: dört ödeme yöntemi × üç içerik boyutu (810×460, 810×600, 1170×680); boş liste/sepet; ürün, müşteri, kasa ve rapor ekranları; boş ve dolu ana pencere/giriş; seçili müşteri; ayarlar; indirimli satışın normal ve küçük boyutu; açık miktar/indirim; hatalı barkod; kapalı kasa. Toplam **27 PNG** üretilir. Bunlar `.artifacts/ui-review` altında, Git dışında kalır.

Satış alt düğmeleri ve ürün satırı düzenle/sil düğmelerinin görünüm ve ata kırpma alanları içindeki konumu otomatik kontrol edilir. Boş/kapalı kasa durumunda satış tamamlama düğmesinin devre dışı olması da kontrol edilir. Başarısızlık sıfırdan farklı çıkış kodu üretir. Seçili çıktılar ayrıca görsel olarak incelendi; bu, her kontrolün tüm etkileşimlerinin test edildiği anlamına gelmez.

## Açık kabul

- Bunlar gerçek WPF ekranlarının bellek çıktılarıdır; etkileşimli Windows/dokunmatik/klavye odak kabulü değildir. Özellikle kısayol odağı, sekmeyle gezinme, ekran okuyucu, yüksek DPI ve farklı Windows temaları ayrıca sınanmalı.
- Terazi, barkod okuyucu, yazıcı ve banka POS cihazı kabulü yapılmadı. Gerçek işletme verisi kullanılmadı.
- Açık eski uygulama kapatılmadı. Doğrulanan yeni derleme `.artifacts/bin/KasapPOS.WPF/release/KasapPOS.WPF.exe` altındadır. `dist/` eski kurulumdur.
- D10 tarihli iade/rapor sorunu ve saha kabulü devam eder. Görsel yenileme işletme kullanımına kabul anlamına gelmez.

Güncel krem/bordo/antrasit tema, 76/76 kontrol ve genişletilmiş 46 çıktı için [son çalışma kaydı](../theme-checkout-2026-10-30.md). Eski 27 çıktı sayısı bu belgenin ilk turuna aittir.
