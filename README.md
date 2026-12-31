# DeepSeek Harness — Taşınabilir Yönetici

**DSH-Portable.exe** — DeepSeek Harness Desktop'ı (Windows x64) tek bir klasörde, kurulum ve yönetici izni
gerekmeden çalıştıran tek dosyalık yönetici (≈ 650 KB). Resmî uygulamayı resmî kaynaktan indirir, imzasını
ve özetini doğrular, taşınabilir klasöre kurar; sonraki açılışlarda sürüm kontrolü, güncelleme, geri alma,
başlatma, kısayol ve `dsh://` bağlantılarını yönetir. Bütün kullanıcı verileri (oturumlar, API anahtarları,
ayarlar, MCP sunucuları, Skills, eklentiler, profil, Python çalışma zamanı) uygulamayla aynı klasördeki
`Data` içinde kalır.

> Resmî DeepSeek ürünü değildir; DeepSeek Harness'in resmî kurulum paketini kullanan bağımsız bir başlatıcıdır.

![İlk açılış](docs/screenshots/1-first-run.png)

## Özellikler

- **Tek dosya, ek bağımlılık yok** — Windows'un kendi C# derleyicisiyle derlenir; .NET Framework 4 (Windows 11'de hazır)
  dışında hiçbir şey gerektirmez. Yönetici izni istemez.
- **Resmî kaynaktan kurulum** — resmî güncelleme akışından (`download.deepseek.com`) indirir; dijital imza
  (DeepSeek), dosya boyutu ve SHA-512 özetini doğrulamadan hiçbir dosyayı değiştirmez.
- **Güncelleme ve seçmeli geri yükleme** — yeni sürümü verileri yedekleyerek değiştirir. **Yedekten Yükle**
  penceresinde istediğiniz yedek noktasını seçip yalnız uygulamayı, yalnız veriyi ya da ikisini birlikte geri
  yükleyebilirsiniz. Mevcut sürüm ve veri önce yeni bir yedeğe alınır; bozuk uygulama yedeği değişiklik
  yapılmadan reddedilir.
- **Sınırlı yedekleme** — her güncelleme ve geri alma bir zaman damgalı yedek noktası oluşturur (uygulama +
  veri); en yeni **5** nokta saklanır, daha eski noktalar işlem başarıyla bitince otomatik silinir. `Backup`
  klasörüne elle koyduğunuz klasörlere dokunulmaz.
- **Hızlı ve kesintilere dayanıklı sürüm kontrolü** — son başarılı kontrol 15 dakikadan yeniyse sonuç açılışta
  önbellekten anında gösterilir; **Kontrol Et** canlı denetimi zorlar. Resmî akış geçici olarak yanıt vermezse
  son başarılı kontrol zamanı ve bilinen son sürüm gösterilir; `Updates` içinde imzası doğrulanmış daha yeni
  bir resmî paket varsa o kullanılabilir. Canlı kontrolde aynı resmî adrese beş eşzamanlı istek gönderilir ve
  ilk geçerli yanıt kullanılır; böylece tek bir sorunlu CDN kenarı kontrolü bozamaz.
- **Uzun yollar** — yedekleme ve geri yükleme 260 karakter sınırının ötesindeki dosya yollarını destekleyen
  Windows `robocopy` aracıyla yapılır.
- **Taşınabilir veri** — Electron kullanıcı verisi (`--user-data-dir`), `DSH_HOME`, paket yöneticisi deposu
  (`PNPM_CONFIG_*`) ve profil yolları hep klasör içine yönlendirilir; klasör başka diske/bilgisayara taşınınca
  yollar otomatik onarılır.
- **Kısayol** — kurulumdan sonra masaüstü ve Başlat menüsüne, yönetici penceresini açmadan uygulamayı başlatan
  kısayol ekler; klasör taşınınca eski yolu gösteren kısayollar kendiliğinden düzeltilir.
- **`dsh://` bağlantıları** — uygulama kaydı her açılışta kendi exe'sine çevirse de yönetici birkaç saniye
  boyunca kaydı kendine alır; bağlantılar yine taşınabilir ortamla açılır.
- **Güvenli çalışma** — aynı klasör için tek yönetici penceresi, tek seferde tek değişiklik; işlem sürerken
  pencere kapatılamaz; uygulama açıkken güncelleme reddedilir.
- **İki dil** — Türkçe ve İngilizce arayüz, komut satırı çıktıları ve hata mesajları. Sağ üstteki **EN / TR**
  düğmesiyle anında değişir ve tercih `Tools\portable-settings.ini` dosyasına yazılır.
- **Takılmayan sürüm kontrolü** — pencere açılır açılmaz kurulu sürüm gösterilir; önbellek taze değilse resmî
  kaynak arka planda denetlenir, bu sırada Başlat kullanılabilir kalır. İşlem düğmeleri ancak kontrol bitince açılır.
- **Koyu temalı sade arayüz** ve tam komut satırı desteği.

## Kullanım

1. `DSH-Portable.exe` dosyasını istediğiniz boş bir klasöre koyun (ör. `D:\DeepSeek-Harness`).
   Yolu kısa tutun; Türkçe karakter, boşluk ve özel işaretler çalışır.
2. Çift tıklayın. Pencere sürüm durumunu gösterir:
   - **Kur** — resmî sürümü indirir (~313 MB), doğrular, klasöre kurar.
   - **Güncelle** — yeni resmî sürüm varsa indirir, doğrular, verileri yedekleyip değiştirir.
   - **Yedekten Yükle** — yedek noktasını ve uygulama/veri seçimini siz seçersiniz.
   - **Kontrol Et** — resmî sürüm kaynağını hemen denetler.
   - **Başlat** — uygulamayı açar.
   - **Kısayol** — kurulumdan sonra masaüstü + Başlat menüsü kısayollarını oluşturur.
3. Uygulamayı tamamen kapatmak için sağ alttaki sistem tepsisindeki simgeye sağ tıklayıp
   *Quit DeepSeek Harness* seçin. Penceredeki çarpı yalnızca gizler.

İlk kullanım (oturum açma / API anahtarı) ve eklenti kurulumu için internet gerekir.

## Komut satırı

| Komut | İş |
|---|---|
| `DSH-Portable.exe` | Yönetici penceresini açar |
| `DSH-Portable.exe --install` / `--update` | Kurulu değilse kurar, kuruluysa en son sürüme günceller |
| `DSH-Portable.exe --install-file <dosya>` | Önceden indirilmiş resmî kurulum dosyasıyla kurar/günceller |
| `DSH-Portable.exe --check` | Yalnızca kurulu ve resmî kaynaktaki sürümü raporlar |
| `DSH-Portable.exe --lang tr\|en` | Arayüz dilini bu çalıştırma için geçici olarak seçer (kaydetmez) |
| `DSH-Portable.exe --rollback` | Önceki sürüme döner (`--restore-data` veri yedeğini de geri yükler, `--no-data` atlar) |
| `DSH-Portable.exe --diagnose` | İsteğe bağlı komut satırı teşhis raporunu yazdırır; hiçbir dosyayı değiştirmez |
| `DSH-Portable.exe --launch` | Uygulamayı pencere açmadan başlatır |
| `DSH-Portable.exe --shortcut [desktop\|startmenu]` | Kısayol oluşturur (kurulumdan sonra; varsayılan ikisi) |
| `-y` / `--yes` | Onay sorularına evet sayar |

İşlem günlüğü `Data\manager.log` dosyasına yazılır.

## Klasör düzeni (ilk kurulumda oluşur)

```
DSH-Portable.exe      Yönetici (tek dosya)
App\                  Resmî uygulama dosyaları — resmî paketten çıkarılır, değiştirilmez
Data\                 Bütün kullanıcı verileri: dsh-home (profil, oturumlar, ayarlar, MCP, Skills,
                      eklentiler, çalışma zamanları), electron-userdata, pnpm-store / cache / state
Tools\                Resmî paketten alınan 7-Zip açıcı + lisans metinleri, kurulum durumu
Backup\               Güncelleme / geri alma yedekleri (App-*, Data-before-*, Data-after-*)
Updates\              İndirilen kurulum dosyası ve çıkarma günlüğü (kurulum sonrası silinir)
README.txt            Kısa kullanım notu (uygulama tarafından yazılır)
```

## Güvenlik

- Kurulum dosyası yalnızca resmî kaynaktan (`download.deepseek.com`) indirilir; her seferinde **Authenticode
  imzası (DeepSeek), boyut ve SHA-512** doğrulanır. Kurcalanmış ya da yabancı imzalı dosya reddedilir.
  Resmî akışa ulaşılamadığında daha önce indirilmiş yerel paket yalnızca geçerli DeepSeek imzası taşıyorsa kullanılır.
- Çıkarma işi resmî kurulum paketinin içindeki DeepSeek imzalı 7-Zip aracıyla yapılır; bu araç yönetici exe'sine
  gömülüdür.
- Veriler yalnızca klasördeki `Data` içinde tutulur. Paket dışına yazılanlar: Windows geçici klasöründeki geçici
  dosyalar, `HKCU\Software\Classes\dsh` bağlantı kaydı ve istenirse kısayollar.
- API anahtarları resmî uygulamadaki gibi düz metin olarak `Data\dsh-home\.credentials.yaml` içindedir; `Data`
  klasörünü ve yedeklerini yalnızca güvendiğiniz yerlerde saklayın.

## Ekran görüntüleri

| İlk açılış | Kuruluyor | Kuruldu |
|---|---|---|
| ![İlk açılış](docs/screenshots/1-first-run.png) | ![Kuruluyor](docs/screenshots/2-installing.png) | ![Kuruldu](docs/screenshots/3-installed.png) |

Exe'nin simgesi (resmî uygulamanın simgesi): `docs/screenshots/4-exe-icon.png`

## Derleme

Gereken: Windows 10/11 x64 + Windows'un içindeki .NET Framework 4.x (`csc.exe`). Ek araç veya SDK gerekmez.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\build-portable.ps1
```

Çıktı: `dist\DSH-Portable.exe` (≈ 650 KB). Betik gömülecek kaynakları (resmî 7-Zip aracı, lisans metinleri,
`README.txt`, `tray.ico`) sıkıştırıp Windows'un `csc.exe`'siyle derler.

Repo düzeni:

```
build\build-portable.ps1   Derleme betiği
src\DshPortable.cs         Yönetici kaynağı (C# 5, tek dosya ≈ 2.700 satır)
src\app.manifest           DPI / asInvoker bildirimi
src\README.txt             Kurulumda yazılan kullanım notu
src\res\                   Gömülen kaynaklar: dsh-7za.exe, 7-Zip lisans metinleri, tray.ico
docs\screenshots\          Ekran görüntüleri
```

## Nasıl çalışır (özet)

- **Veri yerleşimi**: Paketlenmiş Electron uygulamasında `DSH_DESKTOP_USER_DATA_DIR` yalnızca geliştirme
  başlatıcısında okunur; yönetici Electron'un `--user-data-dir` anahtarını ve `DSH_HOME` ortam değişkenini kullanır.
  Ayrıca `DSH_SESSIONS_DIR`, `MNEMON_DATA_DIR`, `MNEMON_CLI_PATH`, `AGENT_COMPARE_HOME`, `BILI_CONFIG_FILE`,
  `BILI_SESSIONS_DIR` ve `CRAFT_ANYTHING_ROOT` değişkenlerini `DSH_HOME` altına göre hesaplar; eklentiler sabit
  dizin kullanmaz ve klasör taşındığında verilerini bulmaya devam eder.
  Paket yöneticisi pnpm 11 ayarları `PNPM_CONFIG_*` değişkenlerinden okur; taşınma sonrası profil içindeki
  `node_modules\.modules.yaml` dosyasındaki mutlak `storeDir`/`virtualStoreDir` yolları başlatmadan önce onarılır.
- **Güncelleme**: resmî akış (`https://download.deepseek.com/dsh-desk/feeds/win-x64/<stable|develop>.yml` — uygulama
  ayarlarındaki kanal tercihi dikkate alınır) sürüm, adres, boyut ve SHA-512 verir. Kurulum dosyası resmî
  paketten gömülü 7-Zip ile `App.new` klasörüne çıkarılır, doğrulanır, `App` ile yer değiştirir; hata olursa
  önceki sürüm geri konur.
- **Yedekler**: güncellemeden önce `Data\dsh-home` (önbellek ve çalışma zamanları hariç) ve Electron ayarları
  `Backup\Data-before-*` içine kopyalanır. Geri almada güncel veri silinmez, `Backup\Data-after-*` içine
  alınır. Kopyalama `robocopy /E` ile yapılır; yarım kalan yedek temizlenir. Başarılı işlem sonunda aynı
  zaman damgasına ait `App-*` / `Data-*` klasörleri tek bir nokta sayılır; en yeni 5 nokta tutulur. Bu
  yöneticinin oluşturmadığı klasörler (ör. elle aldığınız kopya) silinmez.
- **Kaynak kesintisi ve önbellek**: başarıyla okunan son akış zaman damgasıyla `Tools\feed-*.yml` olarak
  saklanır. Açılışta 15 dakikadan yeni önbellek anında gösterilir; eski önbellek canlı denetim için bekletilmez.
  Canlı denetim başarısızsa son başarılı kontrol zamanı ve bilinen son sürüm gösterilir; önce `Updates` içindeki
  imzası doğrulanmış daha yeni paket, o da yoksa önbellekteki sürüm bilgisi değerlendirilir. Güncellik
  doğrulanamadığında arayüz bunu açıkça söyler, yeşil "Güncel" durumu göstermez.
- **Seçmeli geri yükleme**: her zaman damgası bir yedek noktasıdır (`App-*`, `Data-before-*`, `Data-after-*`).
  Uygulama seçimi başka bir noktaya, veri seçimi başka bir noktaya ait olabilir. Uygulama değiştirilirken mevcut
  sürüm `App-*` olarak kenara alınır; veri geri yüklenirken mevcut veri `Data-after-*` olarak saklanır. İki işlem
  aynı saniyede çalışsa bile yeni yedek damgası çakışmayacak şekilde ilerletilir.
- **Komut satırı teşhisi**: yalnızca `--diagnose` ile çalışır; arayüzde düğmesi veya penceresi yoktur. Rapor
  salt okunurdur; uygulama ağacını `AssertAppTree` ile doğrular, önbellek zamanını, yedek noktası sayısını, boş
  disk alanını ve seçili dili listeler.

## Test kapsamı

Bu depodaki sürüm geliştirme sırasında ayrıntılı senaryolarla sınandı (yaklaşık 100 senaryo):

- Temiz kurulum (arayüz ve komut satırı), kurulum öncesi kısayol/başlatma reddi, açılışta kendiliğinden
  kurulum yapılmaması
- Gerçek sürümler arası güncelleme (0.3.0-rc.5 → 0.4.0-rc.1) ve veri geri yüklemeli geri alma
- Bozuk yedek, kurcalanmış kurulum dosyası, erişilemeyen kaynak, uygulama açıkken güncelleme reddi
- Klasörü başka diske/ Türkçe-boşluklu yola taşıma, çalışırken kopyalama, kısayol onarımı, `dsh://` yönlendirmesi
- `app.asar` silinmiş bozuk kurulumun tespiti ve üzerine temiz kurulum
- Paket dışına veri taşma denetimi (Belgeler, AppData, kayıt defteri, başlangıç öğeleri karşılaştırmalı tarama)
- 1.2.0: yedek saklama (6 zaman damgalı noktadan eskisi silinir, elle konan klasör korunur), TR/EN arayüz
  geçişi ve kayıtlı dil tercihi, İngilizce komut satırı çıktıları, açılışta kontrol sürerken Başlat düğmesinin
  kullanılabilir kalması
- 1.3.0: 15 dakikalık sürüm önbelleği ve canlı **Kontrol Et**, zaman damgalı önbellek yedeği; bozuk yedek
  reddi dahil uygulama-yalnız, veri-yalnız ve birlikte seçmeli geri yükleme; TR/EN salt okunur sağlık raporu ve
  `--diagnose`; aynı saniyede çakışmayan benzersiz yedek damgası
- 1.3.1: gereksiz görülen **Teşhis** düğmesi ve teşhis penceresi arayüzden kaldırıldı; pencere eski sıkı boyutuna
  döndü. `--diagnose` komut satırı desteği isteğe bağlı olarak korundu.
- 1.3.2: resmî güncelleme uç noktasının aralıklı `522` yanıtlarına karşı canlı kontrol beş eşzamanlı resmî
  istek yarıştırır; ilk geçerli akış kullanılır. Beşi de başarısız olursa uyarı/önbellek davranışı korunur.
- 1.3.3: başlatıcı `DSH_SESSIONS_DIR`, `MNEMON_DATA_DIR`, `BILI_CONFIG_FILE` ve `BILI_SESSIONS_DIR` değişkenlerini
  `DSH_HOME` altına göre otomatik hesaplar; portable klasör taşındığında eklenti veri yolları korunur.
- 1.3.4: `MNEMON_CLI_PATH` ve `AGENT_COMPARE_HOME` de `DSH_HOME` altına göre hesaplanır; Mnemon CLI yolu ve
  AgentCompare veri klasörü `!!js` config ifadesi gerektirmez (dsh-mnemon şema doğrulamasıyla uyumlu).
- 1.3.5: `CRAFT_ANYTHING_ROOT` `DSH_HOME\craft-anything` olarak ayarlanır; Craft Anything CLI ve durum dosyaları
  kullanıcı ana dizini yerine portable veri klasöründe kalır.
- Uygulama tarafı ayrıca sahte model ve sahte MCP sunucularıyla sınandı: araç çağrıları, hata kodları, akış
  kopması, onay/ret, ekler, eklenti kur/kaldır, MCP (stdio + HTTP), Skills

**Test edilemeyenler**: gerçek API anahtarıyla sohbet (uygulama dosyaları değiştirilmediği için risk düşük),
hesap girişi ve bulut bağlayıcılarının hesap bağlama adımları, farklı kullanıcı adlı ikinci bir Windows hesabı.

## Bilinen sınırlamalar

- **Varsayılan çalışma alanı Belgeler'de**: resmî uygulama gibi `Belgeler\deepseek-harness\default-workspace`
  kullanılır (paket dışında). Sohbetler çalışma alanı yoluna bağlıdır; farklı kullanıcı adlı bir bilgisayarda o
  eski yol yoksa eski sohbetlerin çalışma alanı kaydı bulunamaz (yeni çalışma alanı eklenebilir).
- `~\.agents\skills` paylaşılan klasörü diğer araçlarla ortak olduğu için salt okunur kullanılır; Harness'e
  eklenen Skills `Data\dsh-home\skills` içindedir.
- Uygulamanın içindeki "güncelle ve yeniden başlat" seçeneği normal (taşınabilir olmayan) kurulum yapar;
  taşınabilir sürümü yalnızca bu yönetici günceller.
- Yönetici exe'si kod imzalı değildir: internetten indirilen kopyalarda SmartScreen "bilinmeyen yayımcı" uyarısı
  çıkarabilir (Özellikler → Engellemeyi kaldır ya da `Unblock-File` yeterlidir).
- API anahtarı ya da hesap girişi olmadan "Set up later" ile girilirse her açılışta karşılama ekranı gelir
  (resmî davranış). DeepSeek zorunlu bir güncelleme yayınlarsa uygulama bloke olur; yöneticiden **Güncelle**
  denmelidir.

## Lisans ve üçüncü taraf

- Bu depodaki yönetici kaynağı **MIT** lisanslıdır (`LICENSE`).
- `src/res/dsh-7za.exe` resmî DeepSeek Harness kurulum paketinde bulunan 7-Zip aracıdır; lisans metinleri
  `src/res/7zip-installer-COPYING.txt` ve `src/res/7zip-installer-LICENSE.txt` dosyalarındadır.
- `src/res/tray.ico` resmî DeepSeek Harness uygulamasının simgesidir; yalnızca uygulamayı başlatan bu aracın
  simgesi olarak kullanılır. DeepSeek adı ve simgesi DeepSeek'e aittir.
- DeepSeek Harness uygulamasının kendisi bu depoya dahil değildir; yönetici onu yalnızca resmî kaynaktan indirir.
