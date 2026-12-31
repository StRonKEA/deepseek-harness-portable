DeepSeek Harness – Taşınabilir Yönetici (DSH-Portable.exe)
===========================================================
Bu tek dosya (yaklaşık 0,6 MB), DeepSeek Harness'in resmî Windows sürümünü (0.4.0-rc.1)
taşınabilir bir klasöre kurar, günceller, geri alır ve başlatır. Uygulama dosyaları
(1,2 GB) artık paketle gelmez; yalnızca ilk kurulumda ve güncellemelerde resmî DeepSeek
sunucusundan indirilir, imzası; kaynak erişilebilirse ayrıca SHA-512 özeti doğrulanır.

KULLANIM
--------
1. DSH-Portable.exe dosyasını istediğiniz boş bir klasöre koyun (ör. D:\DeepSeek-Harness).
   Klasör yolunu kısa tutun; Türkçe karakter, boşluk ve özel işaretler de çalışır.
2. Çift tıklayın. Pencere açılınca sürüm durumu görünür:
   - "Kur": resmî sürümü indirir, doğrular, klasöre kurar (internet gerekir, ~313 MB).
   - "Güncelle": yeni resmî sürüm varsa indirir, doğrular, verilerinizi yedekleyip değiştirir.
   - "Yedekten Yükle": istediğiniz yedek noktasını seçmenizi sağlar. Uygulama dosyalarını,
     o noktadaki veri yedeğini ya da ikisini birlikte geri yükleyebilirsiniz. Değiştirdiğiniz
     mevcut sürüm ve geri yüklenecekse mevcut veriler önce yeni bir yedeğe alınır.
   - "Başlat": uygulamayı açar.
   - "Kısayol": (kurulumdan sonra) masaüstüne ve Başlat menüsüne "DeepSeek Harness" kısayolu
     ekler; kısayol yönetici penceresini açmadan uygulamayı doğrudan başlatır. Klasörü
     taşıdıysanız kısayolu yeni yerden "Kısayol" düğmesiyle yenileyin (yönetici eski yolu
     gösteren kısayolu ilk açılışta kendiliğinden de düzeltir).
   - "EN / TR": sağ üstteki bu düğme arayüzü, yönetici çıktılarını ve hata mesajlarını
     anında İngilizceye ya da Türkçeye çevirir. Tercih Tools\portable-settings.ini içine yazılır;
     ilk açılışta sistemin arayüz dili Türkçe değilse İngilizce başlar.
   - "Kontrol Et": resmî güncelleme kaynağını hemen, arka planda denetler.
   - "Teşhis": uygulama dosyalarını, önbelleği, yedekleri ve diski gösteren salt okunur
     sağlık raporunu açar; isterseniz raporu panoya kopyalayabilirsiniz.
   - Sürüm kontrolü pencerenin açılışını bekletmez: son başarılı kontrol 15 dakikadan yeniyse
     sonuç önbellekten anında gösterilir; değilse resmî kaynak arka planda denetlenir. Bu
     sırada Başlat kullanılabilir; işlem düğmeleri kontrol bitince açılır.
3. Yönetici izni gerekmez. Bilgisayarda Node.js, Python vb. kurulu olması gerekmez.
4. Uygulamayı tamamen kapatmak için sağ alttaki sistem tepsisindeki (saat yanı) simgeye
   sağ tıklayıp "Quit DeepSeek Harness" seçin. Penceredeki çarpı sadece gizler; görevler
   arka planda çalışmaya devam eder.

KOMUT SATIRI
------------
DSH-Portable.exe --install            Kurulu değilse kurar, kuruluysa günceller
DSH-Portable.exe --update             (aynısı)
DSH-Portable.exe --install-file X     Önceden indirilmiş resmî kurulum dosyasıyla kurar/günceller
DSH-Portable.exe --check              Yalnızca sürüm kontrolü yapar
DSH-Portable.exe --lang tr|en         Arayüz dilini bu çalıştırma için geçici olarak seçer
DSH-Portable.exe --rollback           Önceki sürüme döner
    --restore-data                    veri yedeğini de geri yükler
    --no-data                         veri geri yüklemeyi atlar
DSH-Portable.exe --diagnose           Sağlık raporunu yazdırır (hiçbir dosyayı değiştirmez)
DSH-Portable.exe --launch             Uygulamayı pencere açmadan başlatır
DSH-Portable.exe --shortcut [desktop|startmenu]
                                      Kısayol oluşturur (kurulumdan sonra; varsayılan: masaüstü + Başlat menüsü)
-y / --yes                            Onay sorularına evet sayar (elle kullanımda önerilmez)

İşlem günlüğü Data\manager.log dosyasına yazılır.

KLASÖRLER (ilk kurulumda oluşur)
--------------------------------
App\      Resmî uygulama dosyaları (resmî kurulum paketinden çıkarılır, değiştirilmez).
Data\     Bütün kullanıcı verileriniz: oturumlar ve sohbet geçmişi, taslaklar, API anahtarları,
          sağlayıcı/model ayarları, MCP sunucuları, Skills, eklentiler, profil, çalışma alanı
          listesi, uygulama ayarları, paketli Python çalışma zamanı.
Tools\    Resmî paketten alınmış 7-Zip açıcı ve lisans dosyaları; kurulum durumu.
Backup\   Güncelleme ve geri alma sırasında alınan yedekler. En yeni 5 zaman damgalı nokta
          (App-* + Data-before-* / Data-after-*) saklanır; eski noktalar başarılı işlem sonunda
          otomatik silinir. Buraya elle koyduğunuz klasörler silinmez.
Updates\  İndirilen kurulum dosyası ve çıkarma günlüğü (güncelleme sonrası kurulum dosyası silinir).

GÜVENLİK
--------
- Kurulum dosyası yalnızca resmî kaynaktan (download.deepseek.com) indirilir (veya sizin
  verdiğiniz dosya); her seferinde dijital imza (DeepSeek), kaynak erişilebilirse boyut ve SHA-512 özeti doğrulanır.
  Resmî güncelleme akışı geçici olarak yanıt vermezse son başarılı akış bilgisi ya da Updates klasöründe
  duran, geçerli DeepSeek imzası taşıyan daha yeni resmî kurulum paketi kullanılabilir.
- Veriler yalnızca bu klasördeki Data içinde tutulur. Paket dışına yazılan tek şey Windows
  geçici klasöründeki geçici dosyalar, "dsh://" bağlantı kaydı ve kısayollardır.
- API anahtarlarınız resmî uygulamadaki gibi düz metin olarak Data\dsh-home\.credentials.yaml
  içindedir; bu klasörü ve yedeklerini yalnızca güvendiğiniz yerlerde saklayın.

TAŞIMA VE YEDEKLEME
-------------------
Uygulamayı kapatın, bütün klasörü (DSH-Portable.exe, App, Data) istediğiniz diske ya da
bilgisayara kopyalayın, yeni yerden DSH-Portable.exe'yi çalıştırın. Kısayol oluşturduysanız
yeni yoldan "Kısayol" düğmesiyle yenileyin. Çalışan bir klasörün kopyası da açılabilir.

BİLİNEN SINIRLAR
----------------
- Varsayılan çalışma alanı (Default workspace) resmî uygulamadaki gibi
  Belgeler\deepseek-harness\default-workspace klasörüdür ve bu paketin dışındadır.
  Kendi eklediğiniz çalışma alanı klasörleri de diskte aynı yolda bulunmalıdır.
- Sohbetler çalışma alanının yoluna bağlıdır; farklı kullanıcı adlı bir bilgisayarda eski
  çalışma alanı yolu yoksa o çalışma alanının sohbetleri listelenmez.
- ~/.agents/skills içindeki paylaşılan Skills (diğer yapay zekâ araçlarınızın) yalnızca okunur.
  Harness'e eklediğiniz Skills Data\dsh-home\skills içinde saklanır.
- "dsh://" bağlantısı Yönetici (DSH-Portable.exe) üzerinden açılır; uygulama her açılışta bu
  kaydı kendi exe'sine çevirir, Yönetici açılıştan birkaç saniye sonra tekrar kendine alır.
  Uygulama doğrudan App\DeepSeek Harness.exe'den açılırsa bağlantı o örneği kullanır ve o an
  veriler varsayılan kullanıcı profiline yazılır; her zaman DSH-Portable.exe kullanın.
- API anahtarı ya da hesap girişi olmadan "Set up later" ile girilirse her açılışta karşılama
  ekranı gelir (resmî davranış).
- DeepSeek zorunlu bir güncelleme yayınlarsa uygulama bloke olur; bu durumda Yönetici'den
  "Güncelle" deyin.
- Uygulamanın içinde çıkan "güncelle ve yeniden başlat" seçeneğini kullanmayın; o seçim normal
  (taşınabilir olmayan) bir kurulum yapar. Taşınabilir sürümü yalnızca bu Yönetici günceller.

DOĞRULANAMAYANLAR
-----------------
- Gerçek bir temiz Windows 11 kurulumu ve gerçek API anahtarıyla sohbet/araç çağrıları
  bu makinede test edilemedi.
- Hesap ile oturum açma (Sign in) ve bulut bağlayıcılarının (Feishu, Notion vb.) hesap
  bağlama adımları hesap gerektirdiğinden test edilemedi.
