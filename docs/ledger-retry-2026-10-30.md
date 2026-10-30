# Cari, alış ve karkas kayıtları — 2026-10-30

Bu turdaki sonraki fatura–karkas bağlantısı tamamlandı; güncel 131 kontrol ve kullanım [bağlantı kaydında](invoice-carcass-2026-10-30.md). Aşağıdaki 107 kontrol ve açık kapsam bu önceki turun snapshot'ıdır.

## Sonuç

Release derlemesi: **0 hata / 0 uyarı**. **107/107** kabul kontrolü (önceki 76'ya 31 koşul eklendi). Denemeler yalnızca yeni, ayrı SQLite dosyalarında yapıldı. İşletmenin veritabanı kullanılmadı.

## Doğrulanan ve düzeltilen açıklar

- Cari tahsilat ve müşteri alacağı ödemesinde bakiye işlemden önce okunuyordu. Tedarikçi ödemesinde de aynı durum vardı. Kontrol ve güncelleme aynı işlem içinde, kart veritabanından yeniden yüklenerek yapılıyor. Aynı anda farklı tahsilatlar borcu aşamıyor.
- Tedarikçi ödeme denetim kaydı para hareketinden sonra ayrı kaydediliyordu. Geç hata kullanıcıya başarısız görünen, gerçekte tamamlanmış ödeme bırakabiliyordu. Para, cari hareket, denetim ve tekrar makbuzu birlikte tamamlanıyor veya geri alınıyor.
- Manuel borç, tahsilat, alacak ödemesi, tedarikçi ödemesi, alış faturası ve karkas girişi için GUID ve içerik özetiyle kalıcı işlem makbuzu eklendi. Aynı kimlik ve içerik mevcut sonucu döndürür. Değişen bilgiler veya başka işlem türünde aynı kimlik reddedilir. İptal edilmiş belge yeniden stoğa alınmaz. Eski kayıtlara tahmini kimlik atanmaz.
- Alış/karkas kayıtlarının stok, maliyet ve tedarikçi okumaları işlem içine taşındı. Fatura/parti iptalinde de durum ve stok aynı işlem içinde yeniden okunuyor; eşzamanlı iki iptal ikinci stok çıkışı üretmiyor.
- Sadece stok miktarının eski miktara eşit olmasına bakarak eski maliyetin geri yazılması düzeltildi. Aradaki hareketler ve mevcut maliyet kontrol edilir; sonraki alımların maliyeti ezilmez. Sıfır maliyetli fatura girişi de stok değerini koruyacak ağırlıklı ortalamaya katılır. **0 ₺ gerçek sıfır maliyet anlamındadır; bilinmeyen maliyet değildir.** Alan ipucunda açıklandı.
- Dört ondalığı aşan miktar/maliyet girişleri sessiz yuvarlanmaz. Sıfıra dönüşebilen küçük fiziksel girişler reddedilir.

## Ekran davranışı

Beş yazma akışında kayıt sürerken form kilitlenir. Aynı form, sonucu belirsiz hatada aynı işlem kimliğini korur. Yeniden deneme mevcut kaydı bulur; değiştirilmiş form eski işlemle karıştırılıp temizlenmez. Başarı doğrulandıktan sonra form, bildirim ve liste yenilemeden önce temizlenir. Alış ve karkas kaydından sonra otomatik dolu bir sonraki satır oluşturulmaz. Müşteri/tedarikçi ekranlarında açık bir yeni ödeme/temizle düğmesi vardır; geçmiş kontrol edilmeden belirsiz bir işlemin yerine yeni işlem açılmamalıdır.

Müşteri detayında yatay ölçüm nedeniyle uzun adın taşması, kaydırma alanının genişliği sınırlandırılarak düzeltildi. Güncel bellek çizimleri `.artifacts/ledger-ui-review/` altında: **49 PNG**, kontrol edilen düğmelerde **0 yerleşim ihlali**. Yeni borç/alacak/tedarikçi durumları eklendi. Bu çıktı canlı klavye, yüksek DPI veya cihaz testi değildir.

## Kanıt

- Beş gerçek ekran modelinde bekletilen kayıt sırasında çift tıklama; veritabanı tamamlandıktan sonra yapay yanıt kaybı; aynı kimlikle tekrar ve tamamlanan formun temizlenmesi.
- Ayrı bağlamdan tekrar, değişen tutar/yöntem, işlem türleri arasında kimlik çakışması, eski takip edilen bakiye, eşzamanlı aynı/farklı tahsilat.
- Beş akışta son denetim kaydına hata enjekte edilince tam geri alma; makbuzun son yazımında hata olunca fatura/denetim/stok geri alma.
- Fatura ve karkas iptalinde eşzamanlılık, iptal sonrası eski isteğin tekrarı, aradaki satış/yeni alım sonrası maliyetin korunması ve sıfır maliyetin iptali.
- Eski şemaya makbuz tablosunun tekrarlanabilir eklenmesi; kaydedilmiş makbuzun değiştirilememesi/silinememesi.

Yeniden çalıştırma: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1`. Görseller: `dotnet run --project docs/ui-review-2026-10-28/UiReview.csproj --configuration Release --artifacts-path .artifacts -- .artifacts/ledger-ui-review`. Günlükler `.artifacts/ledger-retry-tests.txt` ve `.artifacts/ledger-layout-results.txt`.

## Açık kapsam ve sonraki sıra

1. **Fatura–karkas bağlantısı:** karkas tedarikçisi serbest metin; fatura ve karkas ayrı ayrı stok artırır. Aynı fiziksel alım iki ekrandan bağımsız girilirse çift stok oluşmasını modüller arası bağla engellemek gerekiyor. Önce alım/parçalama modelini ve mevcut stok geçişini tanımla.
2. **Parti/lot ve STT:** parti bazında kalan miktar, son tüketim, çıkış/iade izlenebilirliği ve eski stoka tahmini tarih uydurmadan geçiş eksik.
3. **Kapanma/kesinti:** makbuz veritabanında kalıcıdır; bekleyen form ve kimliği pencere kapanınca geri yükleyen taslak günlüğü henüz yok. Yeni uygulama açılışında aynı bilgileri yeni kimlikle elle girmek için tekrar engeli garantisi verilmez. Null kimlikle eski servis çağrıları işlem bütünlüğünden yararlanır, kalıcı tekrar koruması için kimlik göndermelidir.
4. **Saha/kurulum:** gerçek terazi/etiket/barkod/yazıcı, eski işletme yedeği, güç kesintisi, yüksek hacim, yüksek DPI ve ikinci bilgisayar kurulumu kabulü açık. `dist/` önceki pakettir; bu kaynak değişikliklerini içermez. Güncel geliştirme EXE'si `.artifacts/bin/KasapPOS.WPF/release/KasapPOS.WPF.exe`.
