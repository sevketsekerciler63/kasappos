# Kalıcı form ve istek kurtarma · 2026-10-30

Satış, müşteri tahsilatı/alacak ödemesi, tedarikçi ödemesi, alış faturası, karkas parçalama, hızlı stok girişi ve parti fire formu artık kapanma sonrasında aynı veritabanından geri yüklenir. Taslağın açılması hiçbir ticari işlem yürütmez. Kullanıcı bilgileri kontrol edip kaydetmeyi seçer; servis güncel bakiye, stok, ürün ve kaynak kurallarını yeniden uygular.

## Davranış

- Kullanıcı ve form başına bir taslak tutulur. Satırlar, seçili hesap/kaynak, parti tarihleri, hatalı veya yarım yazılmış metinler ve orijinal istek kimliği korunur. Katalogda artık bulunmayan ürün/kaynak varsayılan başka bir ürüne dönüşmez; eski kimliğiyle görünür kalır ve servis kuralları geçerlidir.
- Ticari kayıttan önce tam form ve gönderim kanıtı diske yazılır. Taslak yazılamazsa kayıt servisine gönderilmez. Taslaklar işletme veritabanının içinde olduğundan yedek/geri yükleme ile birlikte taşınır; ayrı bir JSON klasöründen yanlış işletmeye yüklenmez.
- Yeniden açılışta kalıcı işlem makbuzu aranır. Aynı gönderimin zaten tamamlandığı doğrulanırsa tekrar uygulanmaz, kayıt referansı gösterilir ve yeni form açılır. Satışta önceki fiş kısayolu korunur.
- Sonucu belirsiz işlem sonradan değiştirilmişse eski kaydın başarılı olması yeni bilgileri silmez. Değiştirilmiş taslak görünür tutulur, yeni gönderim durur; kullanıcı geçmişi inceleyip açıkça temizleyebilir.
- Aynı kullanıcının eski penceresi yeni taslağın üzerine yazamaz veya onu temizleyemez. Her yazma beklenen revizyonu kontrol eder; boşaltılan satır da revizyonuyla kalır. Hesap ve veritabanı, form açıldığı anda sabitlenir.
- Ana pencerenin üstündeki alan kurtarma durumunu ve yeniden kontrol/temizleme düğmelerini gösterir. Kurtarma düğmeleri kayıt sürerken kullanılamaz. Bozuk veya farklı sürümlü taslak sessizce silinmez. Açık temizleme eski ham içeriği arşivler.
- Hızlı stok girişi de kalıcı istek makbuzuna ve stok giriş belgesine bağlandı. Aynı kimlikle tekrar, stok/lot/maliyet/denetim kaydını ikinci kez üretmez; değişmiş içerik reddedilir. Pasif ürüne yeni hızlı stok girişi engellendi. Tamamlanan işlemde taslak temizliği hata verse bile satılmış sepet yeniden satılabilir biçimde bırakılmaz.

## Doğrulama

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -ArtifactsPath .artifacts/recovery
dotnet run --project docs/ui-review-2026-10-28/UiReview.csproj --configuration Release --artifacts-path .artifacts/recovery -- .artifacts/recovery-ui-final
```

Release **0 uyarı / 0 hata**, **187/187 kabul kontrolü** (önceki 165'e 22 yeni koşul). Ayrı süreç açılıp çıktıktan sonra taslağın SQLite'tan yüklenmesi; tüm form türlerinin geri yüklenmesi; kayıp yanıt; değişmiş belirsiz satış; disk yazma/temizleme hatası; pasif ürün; eski pencere çakışması; ham bozuk veri; bilinmeyen şema/eksik istek kimliği; kullanıcı/veritabanı ayrımı; yedek/ayrı geri yükleme ve hızlı stok tekrarı sınandı. Önceki satış, lot, finans ve iptal kontrolleri de geçti.

WPF çalıştırıcısı **70 PNG / 0 kontrol edilen yerleşim ihlali** üretti. Önizlemeler bağımsız kullanıcı kapsamlarıyla oluşturulur; taslakların sahneler arasında istemeden birleşmesi engellendi. Geri yüklenmiş ve bozuk taslak ana pencere durumları 1080×520 ve 1360×740 boyutlarında çizdirildi. Dar durumlar ayrıca görsel olarak incelendi. Bu sayılar fiziksel cihaz veya bütün etkileşimlerin kabulü değildir.

Güncel geliştirme EXE'si: `.artifacts/recovery/bin/KasapPOS.WPF/release/KasapPOS.WPF.exe`. Önceki açık uygulama kapatılmadı; test ve önizlemeler ayrı SQLite dosyaları kullandı. `dist/` yeniden üretilmedi.

## Açık sınırlar ve sonraki adım

- Kalıcılık, işlenip modele ulaşmış form değişikliklerini ve gönderimden önceki kaydı kapsar. Gerçek elektrik kesintisi, dolu disk, büyük taslaklarda yazma gecikmesi ve yüksek hacim kabulü ayrıca yapılmalıdır. Testte kapanan ayrı süreç kullanıldı; fiziksel güç kesme testi yapılmadı.
- Taslaklar ve arşivler aynı yerel işletme veritabanındadır. Yöneticiye toplu taslak/arşiv tarama ekranı ve saklama süresi politikası henüz yoktur. Hesap başına/form başına bir etkin taslak vardır; çoklu bekletilmiş sepet listesi yoktur.
- Ürün/kategori düzenleme pencereleri, manuel finans hareketleri ve kasa açılış/kapanış notları bu form kurtarma kapsamına alınmadı.
- Eski lotlara doğrulanmış tarih ekleme/revizyon ve stok/lot farkı inceleme/onarım akışı sıradaki yazılım açığıdır. Eski bilinmeyen tarih tahmin edilmez. Gerçek terazi/yazıcı, banka POS, yüksek DPI, eski işletme yedeği, güncel kurulum paketi ve saha kabulü açık kalır.
