# Fatura–karkas bağlantısı — 2026-10-30

Sonraki parti/STT turu tamamlandı; güncel 165 kontrol, EXE yolu ve kullanım [parti stok kaydında](stock-lots-2026-10-30.md). Aşağıdaki 131 kontrol bu önceki turun snapshot'ıdır.

## Tamamlanan akış

Alış faturası ham karkası stoğa alır ve tedarikçi borcunu kaydeder. Karkas parçalama, seçilen fatura satırındaki ham stoktan brüt miktarı düşürüp çıkan ürünleri stoğa ekler. Yeni bir tedarikçi borcu veya ödeme oluşturmaz.

Örnek: stokta başlangıçta başka ürün yokken **10 kg ham karkas × 300 ₺**, faturada **3.000 ₺** alım oluşturur. **8 kg parça** çıkan bağlı parçalamada ham stok **0 kg**, parça stoğu **8 kg**, fire **2 kg** olur. Girdi maliyeti parçalara dağıtılır: **375 ₺/kg**. Fatura ve parça stoğu birlikte 18 kg yeni stok sayılmaz.

Kaynak ürün ve parça ürünleri ayrı kg kartlarıdır. Bir fatura satırı birden fazla kısmi partide kullanılabilir; iptal edilmemiş partilerin toplam brüt miktarı fatura miktarını aşamaz. Kullanılabilir miktar hem işlenmemiş fatura miktarı hem mevcut ham stokla sınırlanır. Başka faturayla stok artırmak, eski fatura satırının kapasitesini artırmaz.

## Kullanım

1. Ürünlerde kg birimli **Ham Dana Karkas** ve ayrı **Dana Kıyma / Kuşbaşı / diğer parça** kartlarını oluşturun.
2. **Alış Faturası** ekranında tedarikçiyi ve ham karkas ürününü seçip alımı kaydedin.
3. **Karkas Parçalama** ekranında varsayılan açık olan **Alış faturasındaki stoktan parçala** seçeneğini kullanın. Kaynak fatura satırını, kullanılacak brüt kg ve çıkan parçaları seçin. Tedarikçi ve birim maliyet kaynaktan gelir; bu modda elle değiştirilemez.
4. Kaydedin. Ham stok çıkışı, parça girişleri, maliyet dağılımı, parti, denetim kaydı ve tekrar makbuzu aynı veritabanı işleminde tamamlanır.

Ek parti no/tür/tarih/tedarikçi alanları **Parti bilgileri** bölümündedir. Kayıt ve toplamlar görünür kalır; form kendi alanında kayar. Geçmiş detayında kaynak fatura ve ham ürün adı görünür. Dar tablolarda kolonlar okunabilir asgari genişliklerle yatay kayar.

**Faturasız doğrudan giriş** için kutu açıkça kapatılır. Bu mod yeni parça stoğu oluşturur, tedarikçi borcu oluşturmaz. Aynı fiziksel alımın ayrıca faturasını girip doğrudan stok girişiyle tekrar kaydetmek otomatik olarak teşhis edilemez; bu nedenle uyarı formda görünür. Kaynak eksik/iptal edilmiş olduğunda sistem kendiliğinden bu moda geçmez.

## Maliyet ve iptal

Maliyet, kaynak ürünün **kayıt anındaki ağırlıklı ortalama stok maliyetidir**. Farklı alımlar aynı ham ürün kartında birleşmişse eski fatura satırının birim fiyatı zorla kullanılmaz. Fire maliyeti çıkan parçalara dağıtılır. Tedarikçi borcu ve KDV hesabı faturada kalır.

Bağlı parçalama varken kaynak fatura iptal edilemez; önce parçalama iptal edilir. Parti iptalinde parça stokları geri alınır ve kullanılan brüt ham stok, kaydedilmiş girdi maliyetiyle geri eklenir. Sonraki ham alımların ortalama maliyeti ezilmez. Parça stoğu yetersizse tüm iptal geri alınır. Bu kontrol henüz lot bazında hangi fiziksel paketin satıldığını kanıtlamaz; mevcut ürün stoğunu esas alır.

Silinmiş kaynak/parça kartı geçmiş stok iptalinde gerekiyorsa görünür ama pasif geri getirilir; yeni satışa kendiliğinden açılmaz. Birimi değişmiş veya kaynağı fiziksel olarak eksik kayıt tahminle düzeltilmez.

## Şema ve tekrar koruması

`CarcassBatches` tablosuna nullable kaynak fatura satırı/ürün kimlikleri ve kaynak ad/numara snapshot'ları eklendi; kısıtlar ve indekslerle ilişkilendirildi. Eski partiler kayıpsız açılır ve bağlantısız kalır. Ad, tarih, tutar benzerliğinden fatura bağı uydurulmaz; eski olası çift stoklar da kendiliğinden düzeltilmiş sayılmaz.

Bağlı isteğin özeti fatura satırı, brüt miktar ve çıktıları kapsar; servisin belirlediği tedarikçi/maliyet kullanıcı girdisi sayılmaz. Eski doğrudan girişlerin işlem özeti algoritması korundu. Kaynak tükenmiş veya parti sonradan iptal edilmiş olsa da aynı kimlikle tekrar mevcut sonucu döndürür. İptal edilmiş sonuç ekranda yeni stok girişi gibi gösterilmez. Belirsiz kayıt sonrası liste yenilenirse seçili tükenmiş kaynak ve parça seçimleri korunur.

## Doğrulama

- **Release: 0 hata / 0 uyarı; 131/131 kabul kontrolü** (önceki 107'ye 24 koşul).
- Ham stok/parça/fire/tedarikçi borcu mutabakatı; kısmi işleme ve iptalle kapasite iadesi; başka alımdan sonra eski kapasitenin aşılmaması.
- Eksik/iptal edilmiş/adet kaynak, aynı ürünü çıktı seçme, yetersiz ham stok ve aşırı parça ağırlığının reddi.
- Kaynak bitince tekrar, değişmiş isteğin reddi ve eski doğrudan kayıt hash uyumu.
- Eşzamanlı iki parçalama; fatura iptali–parçalama yarışı; geç denetim hatasında girdi/çıktı/kapasite rollback'i.
- Maliyet aktarımı, sonraki alımlardan sonra iptal, silinmiş kart ve yetersiz parça stoğu.
- Gerçek ekran modelinde kayıp yanıt → liste yenileme → aynı kimlikle tekrar; kaynaksız formun doğrudan girişe düşmemesi; kaynak ürünün Parça Ekle ile önerilmemesi; iptal edilmiş isteğin doğru bildirilmesi.
- Eski karkas şemasının iki kez yükseltilmesi: eski stok ve parçalar korunur, sahte kaynak oluşmaz.
- **55 WPF bellek çıktısı**, kontrol edilen düğmelerde **0 yerleşim ihlali**; seçili partinin ilk detay satırının görünürlüğü de sınanır. 810 ve 1170 genişlikte bağlı/doğrudan/geçmiş durumları incelendi. Canlı cihaz veya yüksek DPI kabulü değildir.

Testler yalnızca ayrı SQLite dosyalarında çalıştı. İşletme veritabanı kullanılmadı. Yeniden üretim: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1`; görseller `dotnet run --project docs/ui-review-2026-10-28/UiReview.csproj --configuration Release --artifacts-path .artifacts -- .artifacts/invoice-carcass-ui`. Günlükler `.artifacts/invoice-carcass-tests.txt` ve `.artifacts/invoice-carcass-layout.txt`.

## Açık kalan işler

- **Lot/STT:** fiziksel parti bazında kalan stok, son tüketim, satış/iade çıkış sırası ve eski stoka geçiş. Mevcut bağ fatura miktar kapasitesi ve ürün bazlı stok dönüşümüdür; tam fiziksel lot izlenebilirliği değildir.
- Bekleyen form/işlem kimliğini uygulama kapanınca geri yükleyen taslak günlüğü.
- Gerçek eski işletme yedeğiyle geçiş, güç kesintisi, terazi/etiket/barkod/yazıcı, yüksek hacim ve yüksek DPI kabulü.
- Yeni dağıtım/ikinci bilgisayar kurulumu. `dist/` önceki pakettir; güncel kaynak değişikliklerini içermez. Geliştirme EXE'si `.artifacts/bin/KasapPOS.WPF/release/KasapPOS.WPF.exe`.
