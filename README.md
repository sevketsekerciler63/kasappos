# KasapPOS

[![CI](https://github.com/sevketsekerciler63/kasappos/actions/workflows/ci.yml/badge.svg)](https://github.com/sevketsekerciler63/kasappos/actions/workflows/ci.yml)

Kasap dükkânı için Windows masaüstü satış ve stok uygulaması. C#, WPF ve SQLite ile yazıldı.

> **Durum:** Portföy projesi. Gerçek bir dükkânda kullanıma kabul edilmedi. Terazi, barkod okuyucu, yazıcı ve banka POS cihazıyla denenmedi. **Tüm hakları saklıdır:** kod yalnızca incelemek için açıktır, kullanım lisansı verilmemiştir.

<p>
  <img src="docs/screenshots/satis.png" alt="Satış ekranı" width="260">
  <img src="docs/screenshots/karkas-parcalama.png" alt="Karkas parçalama ekranı" width="260">
  <img src="docs/screenshots/raporlar.png" alt="Raporlar ekranı" width="260">
</p>

## Ne işe yarar?

Et satışında işler birbirine bağlıdır: karkas parçalanıp stoğa girer, ürün kiloyla satılır, ödeme nakit, kart, veresiye ya da karışık olabilir, müşteri borcu ve iadeler tutarlı kalmalıdır. KasapPOS bu zinciri tek uygulamada tutar.

Uygulamadaki bölümler:

- Satış: barkod veya ürün arama, kilo ya da adet, nakit, kart, veresiye ve karma ödeme, iade
- Kasa açılış ve kapanışı, gün sonu sayımı
- Ürün, kategori, stok girişi, parti ve son tüketim tarihi takibi
- Karkas parçalama, alış faturası, tedarikçi ve müşteri cari hesabı
- Terazi etiketi okuma ve etiket basma (gerçek cihazla denenmedi)
- Kullanıcılar (yönetici ve kasiyer), işlem geçmişi, yedekleme
- Yarım kalan formların taslak olarak geri yüklenmesi

## Nasıl çalıştırılır?

Gerekenler: Windows 10 veya 11 ve [.NET 10 SDK](https://dotnet.microsoft.com/download).

Proje klasöründe şu komut uygulamayı derler ve bütün kontrolleri çalıştırır:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -ArtifactsPath .artifacts/build
```

Derlenen uygulama: `.artifacts/build/bin/KasapPOS.WPF/release/KasapPOS.WPF.exe`

**Veriler nerede durur?** Uygulama verileri tek bir dosyada tutar: `%LOCALAPPDATA%\KasapPOS\kasappos.db`. Gerçek verinize dokunmadan denemek isterseniz uygulamayı açmadan önce `KASAPPOS_DB_PATH` ortam değişkenine başka bir dosya yolu verin:

```powershell
$denemeKlasoru = Join-Path $env:TEMP ('KasapPOS-deneme-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $denemeKlasoru | Out-Null
$env:KASAPPOS_DB_PATH = Join-Path $denemeKlasoru 'kasappos.db'
& ".artifacts\build\bin\KasapPOS.WPF\release\KasapPOS.WPF.exe"
```

İlk açılışta bir yönetici hesabı oluşturmanız istenir. Hazır kullanıcı adı ya da parola yoktur. Uygulama aynı anda yalnızca bir kez açılabilir.

## Neler test edildi, neler edilmedi?

**Test edilenler:** 187 otomatik kabul kontrolü. Kontroller gerçek veritabanına dokunmaz; veritabanı gereken her kontrol kendi boş SQLite dosyasını oluşturur. Kapsadıkları:

- satış ve ödeme tutarlarının kuruşu kuruşuna tutması
- hatalı bir satışta stok ve borcun geri alınması
- iadelerin raporda kendi gününde görünmesi
- terazi barkodunun doğru okunması
- karkas parçalama ve alış faturası
- parti ve son tüketim tarihi takibi
- aynı işlemin iki kez kaydedilmemesi
- uygulama yarıda kapanınca taslağın geri gelmesi

Kontroller her değişiklikte GitHub Actions üzerinde otomatik çalışır. Bu bir konsol programıdır, `dotnet test` ile değil yukarıdaki komutla çalışır. Bir kontrol başarısız olursa komut hata koduyla biter.

**Test edilmeyenler:**

- Gerçek terazi, barkod okuyucu, etiket ve fiş yazıcısı, banka POS cihazı. Uygulamada "Kart" seçmek yalnızca kayıttır, POS cihazına bağlanmaz.
- Ekranların elle kullanımı, klavye ve dokunmatik kullanım, çok büyük veriyle hız.
- Eski sürümden veri aktarma, yedekten geri yükleme ve kurulum paketi.

## Nasıl geliştirdim?

Uygulamayı yapay zekâ asistanlarıyla birlikte yazdım. Ne yapılacağına ve neyin kapsam dışı kalacağına ben karar verdim, kodun çoğunu asistan yazdı. GitHub Actions yukarıdaki otomatik kontrolleri çalıştırır. Çalışma kayıtları `docs/` klasöründe.
