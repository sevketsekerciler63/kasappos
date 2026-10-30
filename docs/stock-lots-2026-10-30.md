# Parti, STT, satış/iade ve etiket — 2026-10-30

## Sonuç ve kullanım

**165/165 kabul kontrolü**, Release **0 hata / 0 uyarı**. Önceki 131'e 34 koşul eklendi. **66 WPF bellek çıktısı** incelendi; kontrol edilen düğmelerde ve seçili ilk karkas detay satırında 0 yerleşim ihlali var. Kontrol/satışa açma ve fire düğmeleri ayrıca kaydırılmış görünümde sınandı. Etiket belgesi hazırlanması sınandı; gerçek yazıcıya çıktı gönderilmedi.

- **Alış Faturası:** satırdaki “Parti / son tüketim bilgisi” bölümüne tedarikçi parti no, biliniyorsa üretim tarihi ve STT girilir.
- **Hızlı Stok Girişi:** her satır kendi parti/tarih bilgisini tutar. Aynı üründeki farklı partiler birleştirilmez.
- **Karkas Parçalama:** “Parti bilgileri” içinde çıktı parti numarası ve tarihleri girilir. Boş STT, kaynağın bilinen STT'sini devralır; kaynağın tarihi uzatılamaz. Bilinmeyen tarihe raf ömründen değer üretilmez.
- **Parti / Son Tüketim:** yönetici menüsünde ürün, parti, tarih, kalan miktar ve hareketler görünür. Etiketteki `#parti kimliği` ile arama yapılabilir. Seçilen parti, kontrol/fire alanı kayarken de görünür kalır.
- **Satış:** ürün kartı fiziksel toplam yerine satılabilir parti miktarını gösterir. Tarihi bilinmeyen veya kontrol/STT kısıtı olan stok ayrıca belirtilir. Kaydetmede uygun miktar yeniden denetlenir.
- **İade ve fire:** müşteri iadesi kontrol bekleyen stoktur. Yönetici açıklamayla kontrole alır veya satışa açar; geçmiş STT bu yolla aşılamaz. Fire miktarı seçilen partiden düşer. Aynı fire isteğinin tekrarında ikinci düşüm oluşmaz.

## Ortak stok defteri

`StockLots`, kalan fiziksel miktarı ve kayıtlı tarih/kaynağı; değiştirilemeyen `StockLotEntries`, işaretli miktarı ve ilgili stok hareketi/fiş satırını tutar. Defter yalnızca ekranlardan tek tek çağrılan yardımcı bir özellik değildir: stok kaydı EF tarafından kaydedilmeden önce aynı veritabanı işlemi içinde hazırlanır. Satış, alış, hızlı giriş, parçalama, iptal, iade, ürün kartı düzeltmesi ve fire bu sınırdan geçer. Eski tek-Save yazıcılarında da stok ve parti defteri birlikte kaydedilir.

Hareket miktarı stok farkına, parti toplamı ürün stoğuna eşit olmalıdır. Uyumsuzlukta işlem durur; bilinen kaynağın yerine başka partiden stok uydurulmaz. Aynı üründen birden fazla fiş satırı aynı kayıtta işlenirken hareketler oluşturulma sırasını korur. Doğrudan sahte parti/hareket ekleme, geçmiş satırı değiştirme, tarih/kaynak değiştirme veya partinin miktarını doğrudan düzenleme uygulama kayıt yolunda reddedilir.

Yeni ürünün başlangıç stoğu ve eski stoklar **tarihi bilinmeyen açılış partisi** olarak tutulur. Eski şemada ilk açılış, mevcut miktarı değiştirmeden bir defa başlangıç defteri oluşturur; tekrar açılış ikinci giriş üretmez. Kayıt zamanı üretim/alım tarihi sayılmaz. Tarih, eski satışın parti dağılımı veya üretim geçmişi tahmin edilmez. Ürün raf ömrü mevcut stoğun STT'sine otomatik uygulanmaz.

## Satış ve kaynağa dönüş

Satış ve ham karkas tüketimi, kontrol bekleyen/süresi geçmiş partileri kullanmaz. Bilinen en yakın STT önce, tarihsiz stok sonra kullanılır (FEFO); eşitlikte kayıt sırası korunur. STT gününün sonuna kadar geçerli kabul edilir; ertesi gün satışa kapanır. Bu uygulama kuralı, fiili ürün/etiket kontrolünün yerini almaz. Tarihi bilinmeyen stok mevcut geçiş politikasında satılabilir, fakat açıkça işaretlenir.

Satış fişinin her satırının hangi parti miktarlarını kullandığı tutulur. Fiş iptali kendi dağılımını geri alır. Müşteri iadesi, yeniden satışa kendiliğinden açılmayan ayrı kontrol partisi oluşturur. Tek kaynak varsa kayıtlı tarih ve kaynak bağlantısı korunur. Bir satır birkaç partiden satılmışsa miktar girilerek yapılan kısmi iadede hangi fiziksel paketin döndüğü bilinemez: kaynak ve STT uydurulmadan **teyit bekleyen iade** kaydı oluşturulur. Eski satışta parti kaydı yoksa aynı şekilde bilinmeyen kaynaklı kontrol stoğu oluşturulur.

Fatura ve karkas iptali kendi giriş partileri ve doğrulanabilir alt partileriyle sınırlıdır. Satılan partinin yerine başka alımdan stok getirerek kaynak iptali yapılamaz. Karkas iptalinde ham tüketimin kaydedilmiş dağılımı geri alınır. Eski kimliği bilinmeyen stok havuzundan yapılan işlemler açıkça anonim başlangıç kaynağında kalır.

## Etiket değişikliği

Önceki etiket penceresi raf ömrü yoksa **bugün + 3 gün**, varsa ürün raf ömrüyle STT dolduruyordu. Bu kaldırıldı. Etiket artık seçilen stok partisinin kayıtlı STT'sini kullanır; tarih alanı salt okunurdur. Tarihi bilinmeyen, kontrol bekleyen veya süresi geçmiş parti için baskı engellenir. Miktar × kopya, seçilen partinin kalan miktarını aşamaz. Baskıdan hemen önce parti yeniden okunur. Baskı belgesi katmanı da parti kimliği ve geçerli STT ister; varsayılan tarih üretilmez. Önizlemede bilinmeyen tarih “Bilinmiyor” görünür.

Etikette kısa iç parti kimliği `Parti: #...` yazılır; tam tedarikçi parti bilgisi defterdedir. **Mevcut EAN-13 hâlâ ürün/miktar/fiyat formatıdır; parti kimliğini barkoda kodlamaz.** Baskı stok ayırmaz ve paket rezervasyonu oluşturmaz. Kasadaki otomatik FEFO tahsisi fiili paketi tarayarak doğrulama anlamına gelmez. Gerçek paket/lot barkodu ve cihaz kabulü açık kalır.

## Kanıt

34 yeni koşul: bilinmeyen başlangıç ve raf ömründen tarih uydurmama; FEFO; geçmiş/sınır günündeki STT; kısmi iade ve yönetici kontrolü; kasiyer yetkisi; fiş iptali; başka stokla kaynak iptalinin engellenmesi; karkasta doğru kaynak, tarih devri/uzatmama/geri alma; farklı hızlı giriş partileri; geçersiz tarih; istek özeti ve tekrar; değişmez kayıtlar; geç denetim/defter yazım hatasında geri alma; eşzamanlı satış; doğrudan stok sapmasının tespiti; eski şema başlangıcı ve eski iadenin bilinmeyen kaynağı; seçili partiden fire ve rollback; miras alınan tarihle tekrar; kasa kartındaki satılabilir miktar; firede çift tıklama/kayıp yanıt ve aynı kimlikle tekrar; sahte defter eklemenin reddi; çok partili kısmi iadede kaynak tahmin edilmemesi; hatalı yazılan tarihin boş tarih gibi kaydedilmemesi; etiket tarih/parti/baskı belgesi koşulları; hızlı girişte sıfır maliyetin stok değerini koruması ve maliyet hassasiyeti.

Tüm testler yeni ayrı SQLite dosyalarında çalıştı. İşletme veritabanı testte kullanılmadı. Açık uygulama dosyaları kilitlendiği için son doğrulama ayrı `.artifacts/lots` klasöründedir; açık pencere kapatılmadı veya yeniden başlatılmadı.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -ArtifactsPath .artifacts/lots
dotnet run --project docs/ui-review-2026-10-28/UiReview.csproj --configuration Release --artifacts-path .artifacts/lots -- .artifacts/lot-ui
```

Günlükler `.artifacts/lot-tests.txt`, `.artifacts/lot-layout.txt`; görüntüler `.artifacts/lot-ui/`. Güncel geliştirme EXE'si **`.artifacts/lots/bin/KasapPOS.WPF/release/KasapPOS.WPF.exe`**. Eski açık pencere yeni kodu otomatik almaz. `dist/` bu değişiklikleri içermez; yeni dağıtım kurulumu sınanmadı.

## Açık kalan işler

- **Kalıcı bekleyen işlem taslakları:** istek kimlikleri aynı açık formda korunur; uygulama kapanınca form/kimlik geri yükleme henüz yok. Para/stok yazımında yeniden açılış kabulü sıradaki öncelik.
- Bilinmeyen eski parti için belge/etiketle tarih doğrulama ve düzeltme revizyonu ekranı yoktur; mevcut tarih/kaynak bilgileri doğrudan değiştirilemez. STT'si bilinmeyen eski stoktan etiket basımı bu yüzden engellenir. Stok/parti farkı varsa otomatik onarım yapılmaz.
- Çok kaynaklı kısmi iadede fiziksel parti teyidi/ataması ve gerçek paket kimliği taraması eksiktir. Kontrol onayı tarih veya kaynak uydurmaz.
- Fire stok defterini düşürür; otomatik mali gider/fatura/ödeme kaydı oluşturmaz. Stok değerlemesi mevcut ağırlıklı ortalama modelinde kalır.
- Gerçek eski işletme yedeği, güç kesintisi, terazi/etiket/yazıcı/barkod, yüksek DPI, yüksek hacim ve ikinci bilgisayar/kurulum kabulü açık. Bu tur saha veya mevzuat kabulü değildir.
