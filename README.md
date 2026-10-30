# KasapPOS

[![CI](https://github.com/sevketsekerciler63/kasappos/actions/workflows/ci.yml/badge.svg)](https://github.com/sevketsekerciler63/kasappos/actions/workflows/ci.yml)

Kasap dükkânı için Windows masaüstü satış ve stok uygulaması. C#, WPF ve SQLite ile yazıldı. Ana akış: ürün veya terazi etiketi, barkod okuma, ödeme, stok ve cari hesap, gün sonu.

> **Bu, portföy sürümüdür.** Eski kurulumlara özgü bir veri göç kodu bu depodan çıkarıldı ve geçmiş sıfırdan başlıyor. Terazi, barkod okuyucu, yazıcı ve banka POS cihazı kabulü yapılmadı; ayrıntı aşağıdaki "Açık kabul ve sınırlar" bölümünde. **Tüm hakları saklıdır:** kaynak kod yalnızca inceleme amacıyla herkese açıktır, kullanım lisansı verilmemiştir.

## Neyi çözüyor?

Et satışında birim farkı ve stok takibi işi zorlaştırır: karkas parçalara ayrılıp stoğa girer, fire ve randıman hesaplanır, ürün kiloyla satılır, ödeme nakit, kart, veresiye veya karışık olabilir, müşteri borcu ve iade defterle tutarlı kalmalıdır. Uygulama bu zinciri tek yerde tutar ve para hesaplarını kuruş düzeyinde doğrular.

<p>
  <img src="docs/screenshots/satis.png" alt="Satış ekranı: barkod, sepet, ödeme yöntemi" width="260">
  <img src="docs/screenshots/karkas-parcalama.png" alt="Karkas parçalama: parti, parça ağırlıkları, fire ve randıman" width="260">
  <img src="docs/screenshots/raporlar.png" alt="Raporlar ve kontrol paneli" width="260">
</p>

Görüntüler boş durumdur (veri yok) ve WPF pencerelerinin bellek içinde alınmış görüntüleridir.

## Nasıl geliştirdim

Bu uygulamayı yapay zekâ asistanlarıyla birlikte yazdım. Neyin yapılacağına ve neyin kapsam dışı kalacağına ben karar verdim, kodun çoğunu asistan yazdı. Değişiklikler 187 maddelik bir kabul kontrol paketiyle doğrulanıyor; paket hem satış, stok ve cari hesap kurallarını hem de yarıda kesilme ve yeniden açılma senaryolarını sınıyor. Gerçek cihaz kabulünün yerini tutmaz, bu yüzden yukarıdaki not var.

## Geliştirme ve kontrol

.NET 10 SDK ile proje kökünde:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -ArtifactsPath .artifacts/recovery
```

Komut çözümü Release olarak `.artifacts/recovery/` altında derler ve 187 kabul kontrolünü çalıştırır. Bu tur açık uygulamayı etkilememek için ayrı derleme klasörü kullanıldı. Bu klasördeki EXE de açıksa farklı bir `-ArtifactsPath` seçin. Kontroller yalnızca bu derleme klasöründeki yeni SQLite test veritabanlarını kullanır. Sepet kontrolü için veritabanı yolu geçici olarak test dosyasına yönlendirilir ve sonra geri alınır. İşletmenin mevcut veritabanı testlerde kullanılmaz.

Güncel geliştirme EXE'si: `.artifacts/recovery/bin/KasapPOS.WPF/release/KasapPOS.WPF.exe`. Aynı veritabanıyla zaten açık olan önceki pencere kapandıktan sonra kullanılabilir. `dist/` kurulum paketleri ayrı yayın ve kabul gerektirir.

Test projesi ek test paketi gerektirmeyen bir konsol kabul çalıştırıcısıdır. Başarısızlıkta sıfırdan farklı çıkış kodu üretir; `dotnet test` yerine yukarıdaki komut kullanılmalıdır.

## Doğrulanan düzeltmeler · 2026-10-28

- Karma ödeme toplamı kuruş düzeyinde satış toplamıyla eşleşir; negatif, sıfır ve kuruş altı kalemler reddedilir. Ekrandaki yeterlilik açıklaması aynı kuralı kullanır.
- Adet ürünü kesirli satılamaz. Pasif müşteriye yeni veresiye açılamaz. Hatalı satışın stok, borç ve satış kayıtları işlem içinde geri alınır.
- Tamsayı ağırlık alanına sığmayan kesirli kilogram etiketi yuvarlanmaz; açıklama ile reddedilir. `g` ayarında 1,250 kg → 1250 g → 1,250 kg korunur. `kg` ayarının mevcut barkod anlamı değiştirilmedi.
- Tartılı etiket için PLU gerekir. Barkod üretilemezse miktarsız sabit barkoda dönülmez; önizleme temizlenir ve yazdırma engellenir.
- Aynı ürünün farklı birim fiyatları sepette ayrı tutulur; stok bütün satırlar üzerinden kontrol edilir.
- Satış sırasında sepet kilitlenir. Kaydedilmiş satış, sonraki ayar okuma/ekran yenileme hatasında yeniden satılabilecek bir sepet bırakmaz. Bu son iki korumanın etkileşimli hata enjeksiyonu kabulü hâlâ açık.

### Derin denetim sonrası düzeltme turu

- D01: farklı ürün/miktar yorumları çakışırsa barkod sepete eklenmez. Ayarlar'da otomatik biçim denemesini kapatıp doğrulanmış tek terazi biçimi seçilebilir. Terazi alanı yalnız PLU ile eşleşir; başka kartın genel ürün kodu PLU'yu gölgeleyemez.
- Yalnız tutar içeren etiketten güncel fiyatla ağırlık tahmin edilmez. Gerçek ağırlığı taşımayan etiketler bu sürümde satışa veya tartılı etiket baskısına alınmaz.
- D02–D07: geçmiş iadeler silinmiş kartlara ulaşabilir; geri gelen ürün/cari kartı pasif biçimde görünür tutulur. Adet ve para kuralları iade, stok, alış ve cari girişlerde ortaklaştırıldı; hareketli/stoğu olan ürünün birimi değiştirilmez.
- D08/D12: finans yazma servisleri yönetici yetkisi ister. Kapanmış kasaya ait manuel nakit hareketinin düzenlenmesi/silinmesi engellenir; yeni düzeltme kaydı gerekir.
- D09/D11: indirim/iade sonrası ürün, yöntem ve ciro tutarları uzlaştırılır; nakit satışın para üstü iade sırasında müşteri borcuna dönüşmez. Sıfır kuruş kalan indirimli satırın fiziksel stoğu da geri alınabilir.
- D14: yedekte temel kolonlar ve kayıt ilişkileri kontrol edilir. Restore öncesi ayrı aday kopya yükseltilir, tam model kolonları ve temel açılış sorguları sınanır. Aday başarısızsa mevcut veriye geçilmez. Gerçek eski sürüm ve kesinti kabulü ayrıca gerekir.

## Açık kabul ve sınırlar

2026-10-28 tarihli ilk derin denetimde 23/36 koşul sağlanmıştı. Takip eden düzeltme turunda o 13 açığın 12'sine karşılık gelen kontroller normal regresyon paketine alındı; genişletilmiş paket 45/45 geçti. **2026-10-29 turunda D10 için tarihli iade kayıtları eklendi; paket 63/63 geçti.** Yeni iadeler kendi günlerinde raporlanır. Eksik eski tarihler uydurulmaz; tarihsiz toplamlar ve mutabakat gerektiren kayıtlar açıkça gösterilir. [Tarihli iade kaydı ve kabul sınırları](docs/refund-history-2026-10-29/README.md). İlk araştırma ve sürüm kanıtları [ayrıntılı incelemede](docs/review-2026-10-28/README.md), güncel farklar [düzeltme kaydında](docs/correctness-pass-2026-10-28.md). Ürün işletme kullanımına kabul edilmiş sayılmaz.

- Otomatik barkod çakışması artık durdurulur; seçilen manuel biçimin gerçek cihaz/etiketlerle uygunluğu ayrıca doğrulanmalı.
- Yalnız fiyat içeren terazi etiketleri desteklenmiş sayılmaz; bu etiketlerde gerçek ağırlığı güvenilir saklama akışı ayrıca tasarlanmalı.
- Gerçek teraziye ürün/fiyat gönderimi, banka POS bağlantısı, okuyucu ve yazıcı uyumluluğu doğrulanmadı. Kart seçimi ödeme kaydıdır.
- Yedek oluşturma ve bütünlük kontrolü sınandı; eski sürümden geçiş, geri yükleme, kesinti ve ikinci cihaz kabulü ayrıca yapılmalı.
- İlk yönetici, kullanıcı yetkileri, iadeler/kısmi iadeler, çoklu uygulama örneği, kasa kapanışı ve büyük veri performansı için daha geniş kabul turu gerekiyor.
- `dist/` içindeki önceki kurulum paketi bu kaynak değişikliklerini içermez. Donanım/etkileşimli kabul tamamlanmadan işletme sürümü sayılmaz.

## Sonraki çalışma

Arayüz turunda ana menü/giriş ve satış ergonomisi yenilendi; ürün/müşteri tablolarındaki dar pencere sorunları düzeltildi. F2 barkod, F3 arama, F4 ödeme alanına odaklanır. Kaynaklar ve 27 görsel koşulun yeniden üretimi [arayüz inceleme kaydında](docs/ui-review-2026-10-28/README.md). Yeni derleme `.artifacts/recovery/bin/KasapPOS.WPF/release/KasapPOS.WPF.exe` altında; açık eski pencere otomatik yenilenmez.

Tarihli iade/rapor turu tamamlandı: dün 600 ₺ satış ve bugün 300 ₺ iade, dün +600 / bugün −300 / tüm zamanlar 300 ₺ olarak ayrılır. Satışa ek olarak cari/alış/karkas tekrar, eşzamanlılık ve iptal kontrolleri tamamlandı: 107/107 kontrol. Ayrıntılar [cari/alış/karkas çalışma kaydında](docs/ledger-retry-2026-10-30.md). Krem–bordo–antrasit tema ve iç ekran düzenleri için [son çalışma kaydı](docs/theme-checkout-2026-10-30.md). Fatura–karkas bağlantısı da tamamlandı: bağlı parçalama ham stoğu tüketip parçaları oluşturur, tedarikçi borcunu tekrar yazmaz; toplam 131/131 kontrol. [Kullanım ve geçiş kaydı](docs/invoice-carcass-2026-10-30.md). Parti/STT defteri, FEFO satış, kontrollü iade/fire ve partiden etiket tarihi de tamamlandı: o turda **165/165**. [Parti/STT kullanım ve sınırlar](docs/stock-lots-2026-10-30.md). Kalıcı form/istek kurtarma da tamamlandı: sekiz işlem akışında taslak ve orijinal kimlik geri yüklenir, tamamlanmış işlem tekrar uygulanmaz; güncel toplam **187/187**. [Taslak kurtarma kullanımı ve sınırlar](docs/draft-recovery-2026-10-30.md). Sırada eski parti tarih doğrulaması ve gerçek cihaz/kurulum kabulü var. Mevcut dist paketi son kaynak değişikliklerini içermez; geliştirme EXE yolunu kullanın.
