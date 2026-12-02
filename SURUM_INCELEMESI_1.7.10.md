# Notasyon Yazdırıcı 1.7.10 değişiklikleri ve doğrulama

Bu kayıt, 1.7.8’den sonraki değişiklikleri kapsar. Karşılaştırma için yayımlanan 1.7.8 sürümü esas alındı. [1.7.8 sürümü](https://github.com/TunahanDilercan/chess-scoresheet-printer/releases/tag/v1.7.8)

## Swiss-Manager dosyaları

- Bireysel İsviçre turnuvalarının `.TUNx` dosyalarından sporcu listesi, ELO ve ulusal rating ayrı ayrı okunur. Başhakem, yardımcı ve diğer hakemler, turnuva yeri, tempo ve tur programı dosyada bulunuyorsa alınır. Boş veya tanınmayan isteğe bağlı alanlar boş kalır.
- Sonuç sütunu galibiyet, beraberlik ve hükmen sonuçları gösterir. Eşleşme bölümü yarım kaydedilmişse son sağlam veri korunur. Okuyucunun dosya boyutu sınırı 32 MB, klasör taramasında eşzamanlı dosya okuma sınırı dörttür.
- Dosyalar salt okunur açılır. Kategori ve tur düğmeleri arayüz iş parçacığında güncellenir. Kategori dosyası yeniden adlandırılırsa seçim mümkün olduğunda yeni ada taşınır. Düğmeye klavyeyle odaklanmak tek başına kategoriyi değiştirmez.
- Swiss-Manager klasörü, dosyadan açılan turnuva ve çevrimiçi turnuva kendi başlık ve tarih bilgilerini kullanır. Önceki seçim için geç gelen çevrimiçi yanıt yeni turnuvanın verilerini değiştirmez. Çevrimiçi bir baskı hazırlanırken kaynak değişirse bekleyen işlem çıktı üretmeden sonlanır.

## Turnuva çıktıları

- Hakem yaka kartları yerel görevli listesini açar. Aynı kişi birden fazla kategorideyse tek satıra indirilir. Boş görevli listesi elle doldurulabilir.
- Sporcu kartları ve masa isimlikleri yerel başlangıç listesi, kategori, ELO ve UKD ile hazırlanır. Sporcu listesi değişmişse yeni dosya okunur. Oyuncu listesi aynı kaldığında kaydedilen kart düzenlemeleri korunur.
- Masa kartı sayısı son eşlenen turdaki masalardan alınır. Eşleştirme öncesinde sporcu sayısına göre hesaplanır. Sıfır masa için otomatik kart adedi sıfırdır.
- Pano eşleştirme ve sonuç listeleri, hakem eşleştirme kâğıtları ve ceza veya itiraz kayıtları yerel veriyi kullanır. Ceza veya itiraz formunda kategori, tur ve masa seçimiyle eşleşen oyuncular önerilir. Seçim değiştiğinde eski otomatik öneri temizlenir ve elle yazılmış ad korunur.
- Toplu notasyon baskısı işlem başında seçilen turu sabitler. İlgili turda basılacak masası bulunan kategoriler hazırlanır. Dosya veya tur eksikse kalan kategorilerle devam etmek için baskı öncesinde onay istenir.
- Yönerge, rapor, teknik toplantı tutanağı ve görev çizelgesi ayrı bir çevrimiçi turnuva seçmeden hazırlanabilir. Yerel dosyadaki mevcut bilgiler, katılım sayıları ve desteklenen tablolar doldurulur. Resmî sıralama ve derece Word çıktısına eklenebilir. Yerel pano sonuç listesinde resmî sıralama bölümü bulunmaz. Kategorilerin farklı tur saatleri varsa ortak programda o tur için saat önerilmez.

## Yazdırma ve PDF

- Ağ yazıcısına ilk bağlantı arka planda hazırlanır. Yazıcının bağlantısı bekleniyorsa bekleme penceresinden vazgeçilebilir. İletişim kutuları işlemi başlatan pencereye bağlı açılır. Aynı yazıcıya eşzamanlı istekler tek bağlantı işini paylaşır. Bağlantının bittiği bildirimi iş tamamlanınca gönderilir.
- Notasyon, liste ve hakem kâğıtları arka plandaki yazdırma iş parçacığından gönderilir. Uzun gönderimlerde ilerleme ve Durdur düğmesi görünür. Durdur yalnız gönderilen belgeyi hedefler. Sürücü yanıtı gecikirse bu durum pencerede gösterilir. Gönderim bittiğinde ilgili belge için yazdırma kuyruğu yeniden denetlenir.
- Notasyon baskısı işaretli satırları kullanır. Aynı masa numarası birden çok işaretli satırda varsa uygulama baskıdan önce uyarır.
- Ana pencerenin otomatik PDF adı kategori bilgisini içerir. Aynı anda aynı ada kayıt yapılırsa her iş ayrı bir dosya adı alır. Geçici dosyada üretilen PDF ancak işlem başarıyla tamamlanınca hedefe taşınır. PDF önizlemesi en çok altı sayfa görselini bellekte tutar.
- Yazdırma testlerindeki JIT hatasını önlemek için testler yalnız kendi pencerelerine bağlı iletişim kutularını izler.

## Chess-Results

- Berger turnuvasının turları, kaynağın bütün eşleşmeleri sunduğu durumda tek sayfadan okunur. Yenileme önbelleği temizler. Hakem kâğıdında eksik turlar gösterilir ve çıktıdan önce onay istenir.
- Bir sayfa 404 döndürdüğünde aynı isteği otomatik olarak tekrarlamaz. Çevrimiçi turnuva işlemleri ve yerel klasör işlemleri kendi kapsamlarında kalır.

## Dağıtım

- Kurulum, taşınabilir ZIP, tam ve fark paketleri ile eski güncelleyicinin kullandığı köprü ZIP’i 1.7.10 olarak hazırlanır. Paket denetimi ayar, çıktı, günlük, sporcu kartı taslağı ve yerel Swiss-Manager dosyalarının dağıtıma girmesini engeller.
- Yerel kaynak, bireysel İsviçre `.TUNx` dosyalarını kapsar. Berger ve takım dosyaları bu sürümde yerel kaynak olarak desteklenmez.

## Doğrulama

- İlk yayın adayının GitHub testinde yazıcı bağlantısı sayısı beklenenden fazla çıktı. Eşzamanlı başlatma tekilleştirildi ve aynı yazıcıya 16 istek gönderen regresyon testi eklendi. İlk aday taslak olarak bırakıldı.
- Release yapılandırmasında 270 çekirdek ve 712 Windows uygulama testi geçti. Yerel çıktı pencereleri, önceki çevrimiçi seçim açık kalmışken dosyadan veri alma, dosya kilidi, eşzamanlı PDF, geciken ağ yanıtı, sporcu listesi yenileme, masa seçimi ve ilk sayfadan önce bekleyen yazıcı sürücüsü senaryoları sınandı.
- Üç mevcut turnuva dosyasında görevli alanları, başlangıç listesi ve iki güne dağılan tur programı okundu. Dosya içerikleri ve son yazma zamanları korundu. Kişisel dosya denetimi sekiz sentetik girdiyi reddetti.
- Fiziksel yazıcı provası ve Swiss-Manager’da açık dosyaya canlı kayıt denemesi bu doğrulamanın kapsamı dışındadır.
