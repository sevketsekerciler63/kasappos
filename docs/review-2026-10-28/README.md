# KasapPOS — sektör araştırması ve derin proje denetimi

**Tarih:** 2026-10-28 · **İncelenen kaynak:** `8a7310d6b8251ca5688afe205d2c7d0211104504` · **Karar:** işletme kullanımı kabulü verilmedi.

**Sonraki düzeltme turu:** bu belge ilk denetimin tarihsel kaydıdır. Bulguların güncel durumu ve 45 kontrollü doğrulama için [düzeltme kaydına](../correctness-pass-2026-10-28.md) bakın. 28 Ekim turunda D10 açık kalmıştı; 29 Ekim tarihli kayıt modeli ve 63/63 doğrulama [D10 kaydındadır](../refund-history-2026-10-29/README.md). Aşağıdaki 23/36 sonucu ilk kaynak sürümüne aittir.

Bu turda uygulama davranışı değiştirilmedi. Araştırma, izole kaynak kopyasında test ve bellek içinde ekran çizimi yapıldı. Gerçek işletme veritabanı, kullanıcı hesabı, açık uygulama ve kurulu sürüm değiştirilmedi. Bulgular, geliştirmenin önüne konulacak iş listesidir.

## 1. Sonuç

Projede gerçek satış, stok, cari hesap, kasa, karkas, tedarikçi ve yedek kodu var. Başlıca sorun, bu modüllerin bütün sınır durumlarında aynı iş gerçeğini korumaması. Menü sayısı ve başarılı derleme, bu bağlantıların doğruluğunu göstermiyor.

Önceki **20 kontrolün tamamı yeniden geçti**. Bu incelemede eklenen **16 kabul senaryosunun 13'ü beklenen koşulu sağlamadı**. Toplam **36 senaryo: 23 geçti, 13 koşul sağlanmadı**. Bunlar rastgele seçilmiş başarı oranlarıdır; ürünün yüzde kaçının bittiği anlamına gelmez. Özellikle tarihsel rapor ve kapalı kasa değişikliği senaryoları önerilen muhasebe/ürün politikalarını sınar; mevcut politikanın yazılı olmaması da bulgudur.

En ağır örnek: başka bir terazi düzeninde üretilmiş 1,250 kg etiketi, uygulamada farklı ürüne **12,500 kg** olarak eklenebildi. Bu davranış gerçek `SaleViewModel.AddByBarcodeAsync` çağrısıyla, iki ürünlü test veritabanında yeniden üretildi.

**Yön:** mevcut C#/WPF/SQLite temeli korunabilir. Önce işlem doğruluğu, sonra iş akışları arasındaki veri bağları, ardından kasa ergonomisi ve donanım kabulü tamamlanmalı. Baştan yazma veya yeni teknolojiye geçme için bu denetimde gerekçe bulunmadı.

Sektör kapsamındaki bütün özellikler V1 için zorunlu ilan edilmedi. Aşağıdaki öneriler, işletmenin gerçek akışıyla seçilecek bir backlog'dur; kullanıcının değişebilir kapsam kararını dondurmaz.

## 2. Piyasadaki sistemler nasıl ele alıyor?

### İşletme iş akışı

AktifPOS'un kendi kasap sayfası; karkasın parçalara ayrılıp stoka eklenmesi, terazi fiyat güncellemesi, etiket, hızlı satış, cari hesap ve raporlamayı birlikte sunuyor. Bu, ürünün hedef kapsamını anlamak için referanstır; üreticinin “tüm teraziler” beyanı bizim uyumluluk kanıtımız değildir. Bizim kabulümüz belirli marka/model, protokol ve gerçek etiket örneğine dayanmalıdır. [AktifPOS kasap çözümü](https://aktifbarkod.com/kasap-barkod-sistemi/)

### Terazi bağlantısı ve etiket

CAS CL-Works PRO; PLU, mağaza ve klavye bilgilerinin yönetimini ve ağ üzerinden veri aktarımını ayrı işlevler olarak tanımlıyor; desteklediği modelleri ve TCP/IP/RS-232C iletişimini listeliyor. Dolayısıyla barkod çözebilmek, cihazın ürün/fiyat verisini güncelleyebilmekten farklı bir kabul maddesidir. [CAS CL-Works PRO](https://www.cas.co.kr/integration/read.jsp?no=75)

Dibal Wind; PLU başına fiyat ve metin, dara, etiket düzenleri, cihaz-PC iletişimi ve et izlenebilirliği gibi alanlar içeriyor. Bizim için çıkarım: fiziksel ölçüm, ürün kartı, etiket ve satış aynı miktar/fiyat bilgisini korumalı; özellik adının ekranda bulunması yeterli değildir. Dibal'ın başka ülke mevzuatıyla ilgili uygunluk beyanı Türkiye uygunluğu yerine kullanılmadı. [Dibal Wind özellikleri](https://www.dibal.com/en/retail-scales-wind-series)

GS1 Türkiye'nin değişken ağırlıklı ürün yapısı `28 + ürün numarası(5) + gram(5) + kontrol hanesi` olarak açıklanıyor. Sayfa bu yapının Türkiye kapsamını ve 28 önekinin tahsis koşulunu da belirtiyor. Bütün mağaza içi etiketleri aynı düzene zorlamak veya rastgele 28 numarası üretmek doğru bir ürün kararı olmaz; cihaz profili ve numara kullanım koşulu ayrı doğrulanmalıdır. [GS1 Türkiye — değişken ağırlıklı ürün](https://www.gs1tr.org/view/menu/goster.php?Guid=31f6e0e0-696b-11ed-b754-288023aba07e)

### Kasa, iade ve bozulabilir stok

Odoo'nun resmî iş akışında iade, satışa referansla ürün/miktar seçimi ve ödeme adımı içeriyor. Kasa kapanışında beklenen tutar ile sayılan tutar karşılaştırılıyor; fark için yönetici eşiği tanımlanabiliyor. Buradan önerimiz: iade, para hareketi ve kasa kapanışı birbirine bağlı ve izlenebilir olaylar olmalı. [Odoo 19 POS iş akışı](https://www.odoo.com/documentation/19.0/applications/sales/point_of_sale.html)

Odoo'nun stok belgeleri parti takibini ürünün girişinden çıkışına izlenebilirlik için kullanıyor. Son tüketim tarihi partiyle ilişkilendiriliyor; son kullanımı önce gelen stok için FEFO akışı tanımlanıyor. Bizim etiketimizde tarih yazması, hangi partiden satış yapıldığının saklandığını göstermez. [Odoo parti takibi](https://www.odoo.com/documentation/19.0/applications/inventory_and_mrp/inventory/product_management/product_tracking/lots.html), [Odoo son tüketim tarihleri](https://www.odoo.com/documentation/19.0/applications/inventory_and_mrp/inventory/product_management/product_tracking/expiration_dates.html)

### Veri kurtarma ve mali cihaz

SQLite'ın resmî belgeleri çalışan veritabanının tutarlı yedeği için Backup API veya `VACUUM INTO` yöntemlerini tanımlıyor. Projedeki yedek oluşturma yolu `VACUUM INTO` kullanıyor; bu uygun bir temel. Ancak fiziksel bütünlük, uygulamanın o dosyayla açılabileceğini tek başına ispatlamıyor. [SQLite Backup API](https://www.sqlite.org/backup.html)

GİB'in YN ÖKC SSS sayfası harici satış yazılımlarıyla bağlantı için GMP-3 düzenlemelerini anlatıyor. Standart Windows yazıcısından çıkan KasapPOS fişinin mali belge kabul edildiği varsayılmamalı. İşletmenin kapsamı ve cihaz entegrasyonu, kendi muhasebecisi ve yetkili ÖKC servisiyle netleştirilmeden bir uygunluk iddiası yapılmamalı. [GİB YN ÖKC SSS](https://ynokc.gib.gov.tr/Home/SSS)

## 3. Bizdeki kapsam haritası

| Alan | Mevcut kanıt | Eksik / kabul engeli |
|---|---|---|
| Ürün/PLU/fiyat | Kalıcı ürün kartı, fiyat, birim, kategori, barkod ve PLU var | Birim değişikliği eski stoku dönüştürmeden kabul ediliyor; açılış stoğu ve sonraki hareketlerin mutabakatı tanımlanmalı |
| Barkodlu satış | EAN kontrolü, ağırlık/fiyat adayları ve sepet var | Çakışan format yanlış ürün ve miktarla sessizce eşleşiyor |
| Teraziye gönderim | Ayarlanabilir barkod metni ve yerel etiket var | Gerçek cihaza PLU/fiyat gönderimi, gönderim sonucu, yeniden deneme ve cihaz matrisi yok |
| Canlı tartım | Doğrudan cihazdan kararlı ağırlık alma yolu bulunmadı | Dara, birim, kararlı/kararsız ağırlık, kopma ve tekrar bağlantı kabulü yok |
| Ödeme | Nakit, kart kaydı, karma ve veresiye servisleri var | Banka terminalinden gerçek onay/iptal/yeniden sorgulama yok; tahsilat hassasiyeti tüm servislerde aynı değil |
| İade | Tam ve satır bazlı iade var; stok/ödeme/cari güncelleniyor | Silinmiş ürün iadesi duruyor; adetli iade kesir kabul ediyor; iade sonrası raporlar tutarsız |
| Veresiye | Borç, kısmi tahsilat ve müşteri alacağı var | Kuruş altı giriş hesap özeti ile hareketi ayrıştırabiliyor; risk limiti/açılış bakiyesi ve kullanıcı yetkileri yazılı değil |
| Stok | Satış düşümü, stok girişi ve düzeltme var | Birim doğrulaması her girişte yok; toplu sayım, fire/zayi nedenleri, parti bazında eldeki miktar eksik |
| Karkas | Brüt/parça/fire farkı, randıman ve maliyet dağıtımı var | Alınan karkasın tedarikçi faturasıyla kalıcı bağı ve lot tüketim zinciri yok; tedarikçi adı metin. Parçalar eşit kg maliyetiyle değerleniyor; işletmenin yöntemi doğrulanmalı |
| Fatura/tedarikçi | Alış faturası, borç ve ödeme modeli var | Karkas ile alış girişinin iki kez stok artırmaması için ortak akış gerekli; gerçek belge aktarımı/ÖKC yok |
| Kasa | Açılış, beklenen nakit, sayım ve kapanış var | Kapalı dönemin dayanak kayıtları sonradan değiştirilebiliyor; düzeltme ve yönetici onayı politikası açık |
| Rapor | Ciro, vergi, maliyet, ödeme dağılımı ve ürün listeleri var | Kısmi iade, indirim, tarih ve tahsilat kaynakları aynı tanımı kullanmıyor |
| Parti/son tüketim | Karkas parti no ve etikette tarih var | Satış kalemi ile stok lotu/son tüketim arasında uçtan uca bağ yok; FEFO/geri çağırma yapılamıyor |
| Yetki/denetim | İlk yönetici, parola hash'i, Admin/Kasiyer, işlem kaydı ve tek örnek mutex'i var | Bazı servislerde yalnız ekran gizleme koruması var; işlem bazlı rol matrisi ve testler eksik |
| Yedek/kurulum | Yedek alma, kopya, doğrulama, restore ve kurulum EXE'si var | Şema uyumu doğrulaması zayıf; gerçek eski sürüm, kesinti, ikinci PC ve güncelleme/geri dönüş kabulü yok |
| Hızlı kullanım | Ürün arama, Enter ile barkod, tutarlı renkler var | Dar yerleşim, sıkışan satır eylemleri, ödeme alanında kaydırma, askıya alınmış sepet ve rol bazında sadeleştirme eksikleri var |

## 4. Testle yeniden üretilen bulgular

P1: yanlış para/ürün/stok, veri kullanılabilirliği veya temel güvenilirlik etkisi. P2: sınırlı sınır senaryosu, yetki katmanı veya açıklığa kavuşturulması gereken iş kuralı. Bunlar mevcut kanıta göre göreli önceliklerdir.

### D01 · P1 · Barkod başka ürüne ve on kat ağırlığa dönüşebiliyor

- Kurulum: PLU `12345` ve `123450` iki ayrı ürün; her birinde yeterli stok.
- Etiket: `2 + PLU5 + WEIGHT5 + FILLER1` düzeninde, PLU 12345 ve 1,250 kg.
- Gözlenen: uygulamanın mevcut varsayılan aday düzeni önce PLU 123450'yi buluyor ve **12,500 kg** ekliyor.
- Kanıt: gerçek `AddByBarcodeAsync` çağrısında amaçlanan ürün 1, sepetteki ürün 2 oldu.
- Kaynak: `SaleViewModel.cs:513–527`, `BarcodeService.cs:165` ve takip eden adaylar.
- Kabul: tek bir açık cihaz profili veya doğrulanmış deterministik yönlendirme; birden fazla geçerli yorum varsa satış durmalı. Fiyat/miktar tahmin edilmemeli.

### D02 · P1 · Ürün silinince eski satışın iadesi yapılamıyor

- Bir satış yapıldı; ürün `DeleteProductAsync` ile yumuşak silindi; tam iade çağrıldı.
- Gözlenen: “ürünü bulunamadı, stok iadesi yapılamadı” hatası. Kayıt dosyada duruyor fakat repository `IsDeleted` kayıtları gizliyor.
- Kaynak: `ProductService.cs:259`, `Repository.cs:20`, `SaleService.cs:546`.
- Kabul: geçmiş satışın ürünü ve miktarı korunmalı; pasifleştirme yeni satışı durdurmalı, geçmiş iade yolunu kesmemeli. Para iadesi ile satılabilir stoka dönüş ayrı karar olmalı.

### D03 · P2 · Adetli ürünün yarısı iade edilebiliyor

- Bir adetlik ürün satıldı; 0,5 adet iade kabul edildi.
- Kaynak: `SaleService.cs:286–418`; `SaleRefundLineRow.IsValid` da birim kontrolü yapmıyor.
- Kabul: satış, stok girişi, düzenleme ve iade aynı birim/hassasiyet kuralını kullanmalı.

### D04 · P2 · Adetli ürüne kesirli stok girişi yapılabiliyor

- `StockService.ReceiveStockAsync` ile 0,5 adet kabul edildi.
- Kaynak: `StockService.cs:14–83`.
- Kabul: geçersiz birim/miktar işlemi ve bütün stok/maliyet etkileri atomik olarak reddedilmeli. Alış faturası ve başlangıç stoğunda da aynı kural ayrıca sınanmalı.

### D05 · P1 · Borç bakiyesi ile hareket toplamı ayrışabiliyor

- 0,001 TL borç kaydı kabul edildi.
- Gözlenen: müşteri bakiyesi 0,00; cari hareket 0,001. Bir ekranda yuvarlamak veri tutarlılığını sağlamıyor.
- Kaynak: `CustomerService.cs:104–131`.
- Kabul: para girişinin hassasiyeti tek merkezde doğrulanmalı; bakiye ile hareket toplamı eşit kalmalı.

### D06 · P2 · Kuruş altı tahsilat kabul ediliyor

- 600 TL borca 0,001 TL tahsilat kabul edildi.
- Kaynak: `CustomerService.cs:140–207`.
- Kabul: borç, tahsilat, alacak ödemesi, fatura ve manuel gelir/giderde aynı para kuralı; pozitif ama temsil edilemeyen değer sessizce işlenmemeli.

### D07 · P1 · Mevcut stok kilogramdan adede dönüştürülmeden değişebiliyor

- 10 kg stoğu olan ürünün birimi Adet yapıldı; stok sayısı 10 kaldı ve işlem kabul edildi.
- Kaynak: `ProductService.cs:197` ve `:201`.
- Kabul: hareketi/stoğu bulunan kartta birim değişikliği engellenmeli veya açık dönüşüm işlemi ve geçmiş bağı kurulmalı. Sadece etiketi değiştirmek stok gerçeğini değiştiriyor.

### D08 · P2 · Yöneticiye ait finans işlemi servis katmanında kasiyere açık

- Kasiyer bağlamıyla `FinanceService.AddTransactionAsync` çağrıldı ve gider kaydı oluşturuldu.
- Kaynak: `FinanceService.cs:28`, `MainViewModel.cs` yöneticiye özel menüleri.
- Sınır: normal arayüz kasiyere Ön Muhasebe menüsünü göstermiyor. Bu test servis sınırındaki eksikliği kanıtlar; uzaktan saldırı veya normal menüden erişim kanıtı değildir.
- Kabul: rol matrisi hem komutta hem veri değiştiren serviste doğrulanmalı; test/bakım için oturumsuz yetki de açık bir bağlam olmalı.

### D09 · P1 · Kısmi iade sonrası rapor kendi içinde tutarsız

- 1 kg/600 TL satışın 0,5 kg'ı iade edildi.
- Gözlenen: dönem ciro başlığı **300 TL**, aynı ürünün raporlanan cirosu **600 TL**. Ürün miktarı da brüt miktardan toplanıyor.
- Kaynak: `DashboardViewModel.cs:192`, `:212–241`.
- Kabul: ürün, ödeme, indirim, vergi ve üst toplamlar aynı satış/iade olaylarını kullanmalı; brüt ve net açık etiketlenmeli.

### D10 · P2 · Sonraki gün iade, önceki günün satışını rapordan çıkarıyor

- Dün 600 TL satış, bugün tam iade. Dün için net satış sorgusu 0 döndü.
- Kaynak: `FinanceService.cs:103–109`; rapor ekranı da güncel satış durumuyla filtreliyor.
- Bu bir **rapor politikası bulgusu**: raporun “o gün yapılan işlemler” mi yoksa “bugünkü duruma göre eski satışların neti” mi olduğu tanımlanmamış. Kapalı günün değişmez raporu bekleniyorsa mevcut sonuç kabul edilmez.
- Kabul: satış tarihi, iade tarihi ve tahsilat tarihi ayrı olaylar; geçmişi yeniden ifade eden rapor varsa adı bunu söylemeli.

### D11 · P2 · Müşteriye bağlı nakit satışın iadesi para üstünü borca çevirebiliyor

- Serviste müşteri ilişkilendirilerek 600 TL nakit satış ve 800 TL alınan para verildi; tam iade sonrası müşteri borcu **200 TL** oldu.
- Kaynak: `SaleService.cs:604–621`, `debtAmount = TotalAmount - PaidAmount`.
- Sınır: mevcut normal satış ekranı müşteri kimliğini veresiye akışında gönderiyor. Bu, servis sözleşmesinde kabul edilen başka bir senaryonun hatasıdır; standart nakit arayüzünde aynı etkiyi gösterdiğimiz iddia edilmiyor.
- Kabul: cari düzeltme satışın gerçek borç hareketinden türetilmeli; nakitte alınan para ve para üstü borç değildir.

### D12 · P1 · Kapanmış kasanın dayanak gelir/gider kaydı silinebiliyor

- Kasa 100 TL ile açıldı; 50 TL manuel gelir eklendi; 150 TL ile kapandı. Sonra 50 TL kaydı silmek kabul edildi.
- Kaynak: `FinanceService.cs:61`, `CashRegisterService.cs` kapanış özeti.
- Bu bir **kapalı dönem politikası bulgusu**: sessiz değişiklik yerine ters hareket/düzeltme ve eski-yeni açıklaması gerekir. Kapanış rakamı ile alttaki hareketler farklı gerçekleri göstermemeli.
- Kabul: kapanmış döneme etki eden değiştirme/silme açık yetki ve düzeltme akışına bağlanmalı; yeni kayıtta gerekçe ve ilişki korunmalı.

### D14 · P1 · Kolonları uyumsuz dosya geçerli yedek sayılıyor

- Yalnız `Products`, `Sales`, `SaleItems`, `Users`, `AppSettings` adlı beş tablo ve her birinde sadece `Id` kolonu olan yapay SQLite dosyası üretildi.
- Gözlenen: `VerifyAsync` dosyayı geçerli KasapPOS yedeği kabul etti.
- Kaynak: `BackupService.cs:230–251`.
- Kabul: uygulama/şema sürümü, gerekli kolonlar/ilişkiler, bütünlük ve uyumluluk kontrolü. Restore önce geçici veritabanında açılmalı; başarısızlıkta eski veriye otomatik geri dönüş denenmeli. Gerçek eski yedekler ayrıca gerekli.

### Geçen yeni senaryolar

- **D13:** güncel gerçek yedek ayrı bir veritabanına geri yüklendi; ürün ve stok korundu.
- **D15:** taze veritabanında başlatıcı iki kez çalıştırıldı; ürün korundu.
- **D16:** veresiye sonradan tamamen tahsil edilip kısmi iade yapılınca müşterinin 300 TL alacağı negatif bakiyede korundu.

Bu sonuçlar, gerçek eski sürümden geçişin, elektrik kesintisinin veya başka bilgisayara kurulumun geçtiği anlamına gelmez.

Ek salt okuma ölçümü: izole test veritabanında `sqlite_version()` **3.53.3**, `journal_mode` **wal** döndü. Bu, kullanılan motoru doğrular; açık bağlantıyla geri yükleme/kesinti kabulünün yerine geçmez.

## 5. Test dışı ama kaynakta görülen tasarım riskleri

1. **Yalnız fiyatlı etiketten ağırlık kaybı:** 600 TL etiket, bugün 800 TL/kg olan üründe 0,750 kg'a çevriliyor. Etiket basıldığında fiyat 600 TL/kg idiyse gerçek paket 1 kg olabilir. Barkodda ağırlık veya eski fiyat yoksa gerçek kilo yeniden oluşturulamaz. Çözüm tahmin yerine etiket politikasını, orijinal ağırlığı veya fiyat sürümünü tanımlamak.
2. **İade edilen et her zaman normal stoka ekleniyor:** `RefundItemsAsync` ve tam iade doğrudan `StockQuantity` artırıyor. Bozulabilir üründe para iadesi ile yeniden satılabilir stok aynı karar değildir. İade nedeni, stok geri alma tercihi ve zayi/karantina yolu gerekir.
3. **Karkas/alış/cari zinciri kopuk:** karkasın tedarikçisi serbest metin; fatura/tedarikçi hareket kimliği yok. Kullanıcı aynı alımı farklı ekranlarda girerse iki kez stok veya eksik borç riski, iş akışıyla önlenmeli.
4. **Lot ve son tüketim zinciri yok:** `SaleItem` ürün kimliğini tutuyor, stok lotunu tutmuyor. Etikette tarih bulunması geri çağırma, son tüketimden satış engeli veya FEFO sağlamıyor.
5. **Maliyet ve kârın kapsamı:** karkas maliyeti parçalara kg başına eşit dağıtılıyor. Bu bir basitleştirme; işletme tarafından seçilmeli. Fire/zayi, finansman, komisyon ve giderleri kapsamayan rakama açıklamasız kesin net kâr denmemeli.
6. **Her barkodda geniş veri okuma:** `ProductService.GetProductByBarcodeAsync`, ürünleri kategoriyle tümden alıp bellekte arıyor. Terazi adayları için bu tekrar edebiliyor. Sorguyu barkod/PLU'ya daraltma, indeks ve ölçülmüş veri hacmi gerekir. Bu turda süre benchmark'ı yapılmadı; darboğaz kaynakta görüldü.
7. **Yeniden deneme sözleşmesi her işlemde yok:** satışta eklediğimiz korumalar var, fakat genel `RelayCommand` async işlemleri kendi başına kilitlemiyor. Cari tahsilat ve başka formlarda ikinci tıklama/kayıt sonrası yenileme hatası ayrı sınanmalı. Bu turda çift tahsilat yeniden üretildi denmiyor.
8. **Ayar grubu atomik değil:** ayarlar döngüde tek tek `SetAsync` ile kaydediliyor. Kesinti yarım barkod/yazıcı ayarı bırakabilir. Profilin tamamı tek kayıt/işlem olmalı ve önce doğrulanmalı.
9. **Şema geçişi:** `DatabaseInitializer` kolon ekleme ve tablo yeniden oluşturma SQL'i kullanıyor; açık bir sürüm/migration/kurtarma sözleşmesi görünmüyor. Taze veride iki kez çalışması kesintili eski tablo dönüşümünün güvenli olduğunu kanıtlamaz.
10. **Yedek ile yan dosyalar:** restore, bağlantı havuzunu temizleyip yan dosyaları kaldırıyor. Açık bağlantı/yarım işlem için kabul testi gerekli. SQLite, WAL'in veritabanının kalıcı durumunun parçası olabileceğini açıklar; burada kanıtlanmış veri kaybı iddiası yapılmıyor. [SQLite WAL](https://www.sqlite.org/wal.html)
11. **Destek paketi gizliliği:** ana veritabanı ZIP'e alınmıyor; ancak şirket iletişim alanları ve son denetim açıklamaları pakete girebiliyor. Dışarı gönderme öncesi içerik önizleme/maskeleme ve kullanıcı seçimi tasarlanmalı. Bu incelemede gerçek destek paketi hazırlanmadı veya gönderilmedi.
12. **Kurulum sürümü:** `dist/` paketleri önceki derlemeler; kaynakta yapılan düzeltmelerle aynı oldukları varsayılamaz. Paket sürümü/commit/şema kaydı ve temiz bilgisayarda güncelleme-geri dönüş testi gerekir.

## 6. Arayüz incelemesi

Bu oturumda çağrılabilir Windows `node_repl`/Computer Use çalışma aracı bulunmadı. Açık kullanıcı penceresine otomatik giriş yapılmadı. Bunun yerine altı WPF görünümü, uygulamanın kendi kaynakları ve ayrı veritabanıyla **bellekte** çizdirildi: Satış, Ürünler, Müşteriler, Kasa, Karkas ve Raporlar; 790×600 ve 1150×600 içerik alanları. Toplam 12 PNG `images/` altında.

Bu görseller canlı pencere ekran görüntüsü veya donanım kabulü değildir. Boş veri durumu kullanıldı; DataGrid sanallaştırması ve Loaded/odak davranışı, gerçek gösterilen pencereyle aynı kabul edilmez.

Görülen düzen sorunları:

- Satışta sağ sütun geniş ekranlarda da 380 birimle sınırlı. Miktar düzenleme ve kaldırma eylemleri sıkışıyor; ödeme alanı kısa yükseklikte kaydırmaya ihtiyaç duyuyor.
- 790 içerik genişliğinde karkas toplam/maliyet alanı ile kaydet düğmesi çakışıyor. 1150 genişliğinde aynı alan daha okunaklı.
- Rapor ekranında toplam/dönem rakamları birlikte sunuluyor; filtrelenmiş ve tüm zamanlar ölçüleri daha açık gruplanmalı.
- Ürün ve cari tablolarında dar alan için öncelikli kolon, ayrıntı paneli ve yatay kaydırma kabulü gerekli. Bellekte görülen kolon yerleşimi canlı pencerede ayrıca doğrulanmalı.
- Kasa ekranı açılış/kapanış ayrımını anlaşılır veriyor; bu, rol bazında sade ana akış için kullanılabilir bir temel.

Önerilen satış düzeni: üstte sürekli erişilen barkod ve ürün araması; ortada geniş sepet; altta sabit toplam/ödeme; ürün yönetimi ve ayrıntılı raporlar yönetici alanında. Tartılan miktarın kaynağı, birimi ve etiket tutarı görünür olmalı. Hata mesajı kaydın gerçekten yapılıp yapılmadığını söylemeli; kullanıcıyı tahminle tekrar kaydetmeye yöneltmemeli.

## 7. Devam sırası ve kabul kapıları

### A — İş doğruluğu: önce bu kapı kapanmalı

İşler: D01 barkod; D02 silinmiş ürün iadesi; D03/D04/D07 birim; D05/D06 para hassasiyeti; D09 rapor; D14 yedek. D11 servis sözleşmesi aynı iade turuna alınmalı.

Kabul: çakışan barkod satış oluşturmaz; etiket-kilo-tutar eşit; adet tüm yazma yollarında tam sayı; her cari bakiye hareket toplamıyla eşit; iade ve indirimden sonra ürün/ödeme/üst raporlar uzlaşır; yanlış şemalı yedek mevcut verinin yerini alamaz. Her bulgunun başarısız testi düzeltmeden önce korunmalı.

### B — Modülleri bir iş akışına bağla

İşler: alım/fatura → karkas → parça lotu → fire/zayi → etiket → satış → iade. Kasa kapama ve geçmiş düzeltme politikaları (D10/D12), servis rol matrisi (D08) yazılmalı. Kayıtlar işlem kimliğiyle izlenmeli; yeniden deneme aynı işlemi ikinci kez üretmemeli.

Kabul: örnek bir günün satın alma, parçalama, satış, veresiye, tahsilat, iade ve fire hareketleri kilogram, TL, müşteri ve tedarikçi hesaplarıyla baştan sona uzlaşmalı. Basit işletme için gerekmeyen gelişmiş akışlar açıkça ertelenebilir.

### C — Kasiyer ergonomisi ve görünüm

İşler: sabit ödeme/toplam, daha geniş sepet, klavye/okuyucu odağı, tutarlı ondalıklar, dar ekran, boş/dolu/hata durumları, askıya alınan sepet ihtiyacının doğrulanması.

Kabul: hedef PC çözünürlüğü ve ölçeğinde kritik alan görünür; klavyeyle normal satış yapılır; yanlış tarama anlaşılır durur; başarılı kayıt sonrası yazıcı/yenileme hatasında tekrar satış/tahsilat oluşmaz. Bellek çizimi yanında gerçek pencereyle etkileşimli kabul gerekir.

### D — Donanım ve mali kapsam

İşler: belirli model ve etiketler; net/dara/kararlı ağırlık; PLU/fiyat gönderimi; okuyucu Enter/fokus; yazıcı ölçüsü/okunabilirlik; gerekiyorsa ÖKC ve terminal entegrasyonu.

Kabul: desteklenen marka/model/sürüm matrisi; karşı tarafın gönderimi kabul ettiğine dair kanıt; gerçek basılmış etiketin gerçek okuyucuyla doğru ürüne ve ağırlığa dönüşmesi. Mali cihaz/işletme kapsamı yetkili taraflarla netleştirilir.

### E — Arkadaşınla kontrollü saha denemesi

İşler: ayrı test verisi, gerçek eski yedek örneği, temiz Windows kurulum/güncelleme, kesinti/geri dönüş, bir günlük gölge kullanım, denetim çıktısı.

Kabul: her satışın sonucu açık; açıklanamayan stok/para/borç farkı yok; yedek ikinci ortamda açılıyor; önceki sürümün veri yükseltme ve geri dönüş yolu denenmiş. Her kapının sonucu nota yazılır; özellik listesine bakılarak “bitti” işaretlenmez.

## 8. Sonradan toplanacak saha bilgileri

Bu bilgileri beklemek mevcut denetimi engellemedi:

1. Terazi, okuyucu, etiket/fiş yazıcı ve varsa ÖKC/terminal marka-modeli; bağlantı türü.
2. Aynı üründen farklı gramajlı en az dört gerçek etiket: 13 hane, ağırlık, birim fiyat, toplam ve tarih okunur olsun.
3. Kasa sayısı, kullanılan Windows sürümü, ekran çözünürlüğü ve ölçeği.
4. Karkas mı parçalı et mi alınıyor; fire, kıyma/dönüşüm ve stok sayımı nasıl yapılıyor?
5. Veresiye, iadede para/stok politikası, vardiya ve kapalı gün düzeltmesi nasıl yönetiliyor?
6. Örnek ürün listesi ve ayrı test için kullanılabilecek gerçek eski yedek; kişisel veriler aktarılmadan önce kapsam seçilir.

## 9. Kanıt dosyaları ve yeniden çalıştırma

- `test-results.txt`: izole kaynak kopyasındaki ham 36 senaryo sonucu.
- `probes/Program.cs`: çalıştırılan koşullar; `probes/DeepReview.csproj` güncel projeye bağlanarak yeniden çalıştırılabilir. Kaynak sürüm değişirse sonuçların da değişmesi beklenir.
- `images/`: altı görünümün iki boyuttaki bellek çizimleri.
- `layout-probe/`: bellek çizimlerini üreten kaynak ve yeniden çalıştırılabilir proje. Pencere göstermeden, yeni test veritabanıyla çalışır.

```powershell
dotnet run --project docs/review-2026-10-28/probes/DeepReview.csproj --no-launch-profile
```

Beklenen mevcut sonuç: 23 geçen, 13 sağlanmayan koşul ve sıfırdan farklı çıkış kodu. Bu, araştırmanın bulgularını saklayan teşhis çalıştırıcısıdır; normal 20 kontrollü doğrulama komutunun yerine geçmez. Her senaryo yeni test veritabanı oluşturur. Fiziksel cihaz, kullanıcı hesabı ve gerçek işletme verisi kullanılmaz.

**Tek sonraki fiziksel adım:** D01'deki iki ürünlü barkod çakışması testini normal regresyon paketine alıp, seçilecek açık cihaz profili/çakışma reddi davranışını bu kanıtla uygulamak. Ardından bu sırayı izlemek; bütün sistemi bir kerede yeniden yazmamak.
