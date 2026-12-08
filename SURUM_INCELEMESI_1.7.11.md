# Notasyon Yazdırıcı 1.7.11 değişiklikleri ve doğrulama

Bu kayıt, 1.7.10’dan sonraki değişiklikleri kapsar. [1.7.10 sürümü](https://github.com/TunahanDilercan/chess-scoresheet-printer/releases/tag/v1.7.10)

## Masa kartları ve salon levhaları

- Numaralı masa kartları: üstte turnuva afişi, altta "MASA 1" … "MASA N". N, bütün kategorilerin masa toplamından ya da seçilen tek kategoriden hesaplanır ve elle değiştirilebilir (en çok 500). Bütün numaralar aynı puntoda basılır. Satır varsayılan olarak işaretsizdir.
- Yeni seçilebilir levhalar: Hakem Masası, Eşleştirme / Sonuç Panosu, Sporcu Bekleme Alanı, Veli Bekleme Alanı, Sessiz Olunuz, İlk Yardım. İşaretsiz gelir; eski ayarlara bir kez eklenir. WC, İnceleme Masası ve diğer levhalar korunur.

## Madalya etiketleri

- Masa Kartları penceresinin ikinci sekmesi. Hazır GSB logolu yapışkanlı A4 kağıt taramadan ölçüldü: 4×6 = 24 etiket, 40 mm kesim. Izgara, kesim çemberi ve amblem kayması milimetre olarak `MedalSheet` içindedir.
- Amblemin içinde logoya ve kırmızıya değmeyen yazı alanı yoktur. Yazılar amblemle kesim arasındaki beyaz şeride yay olarak yazılır: üstte turnuva adı, altta "kategori · derece". Amblem baskısı kesime göre yaklaşık 1,7 mm sola kaymış olduğundan yaylar şeridin geniş olan sağ tarafına döndürülür. Dar Oswald yazı tipi varsayılandır; büyük harf yüksekliği en çok 1,7 mm, en küçük punto 5'tir. Sığmayan yazı kırmızı kesikli çerçeveyle gösterilir.
- Dereceler kategori başına: ilk N, kız kategorisi değilse kızlardan ilk M ve ek ödüller. "Yönergeden oku" PDF ya da Word yönergedeki ödül cümlesini bulur ("ilk üç", "1., 2. ve 3.", "kız sporculardan ilk 3", "en iyi kadın sporcu"). Program tablosundaki tur numaraları ve "kız ve erkek kategorilerinde" ifadesi ayrı derece sayılmaz.
- Yarım kullanılmış kağıtta dolu yuvalar işaretlenir ve hatırlanır. Etiketler sürüklenip boş yuvaya bırakılır ya da dolu yuvayla yer değiştirir. Klavyeyle de taşınabilir.
- Taranmış kağıt yalnız ekranda kılavuzdur. Baskı ve PDF'te yalnız siyah yazılar vardır. Yazıcı kayması için X/Y mm ayarı ve düz kağıda basılan hizalama sayfası vardır. Logosuz boş etiket için orta yerleşim seçilebilir.
- Elle kısaltılan turnuva yazısı aynı turnuvada, kategori yazısı kategori adıyla hatırlanır.

## Doğrulama

- Release yapılandırmasında 285 çekirdek ve 723 Windows uygulama testi geçti. Yeni testler: halka yazısının 300 dpi çizimde amblemin halatından ve kesimden uzak kaldığı, baskıda renkli piksel olmadığı, X/Y kaydırmanın yazıyı milimetre doğrulukla taşıdığı, PDF'in her kağıt için bir A4 sayfa olduğu, yönerge cümleleri, yuva yerleşimi ve masa kartı adetleri.
- Üç gerçek Isparta yönergesinde (iki PDF, bir Word) ödül kuralı doğru okundu; dosyalar depoya alınmadı.
- Gerçek pencere taramasında Masa Kartları penceresinin iki sekmesinde geometri ve erişilebilirlik sorunu çıkmadı.
- Etiket kağıdına fiziksel deneme baskısı bu doğrulamanın kapsamı dışındadır; ilk kullanımda hizalama sayfasıyla yazıcı kayması ölçülmelidir.
