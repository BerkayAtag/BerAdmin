# Uzaktan çalışma

Bağlandığınız bilgisayarda bir şeyin nasıl çalıştığı, neye ihtiyaç duyduğu ve hata alınca nereye bakılacağı.

## Yetkili hesaplar

Windows'a normal hesabınızla girer, yönetici hesabını yalnız BerAdmin'de tanımlarsınız. Uzak bir bilgisayara bağlanırken bilgisayarınızda o hesapla oturum açılmaz ve profil oluşmaz: BerAdmin'in başlattığı programlar sizin oturumunuzda çalışır, ağda ise seçtiğiniz hesapla kimlik gösterir (`runas /netonly` ile aynı yöntem). "Farklı kullanıcı olarak çalıştır" sırasında yaşanan ağ sürücüsü, profil ve izin sorunları bu yüzden oluşmaz.

Bunun iki istisnası vardır. İlki [bu bilgisayarda çalışmaktır](#bu-bilgisayarda-çalışma); orada her şey bütünüyle seçtiğiniz hesapla yapılır. İkincisi: Grup ilkesi bir Windows aracını (örneğin `mmc.exe` veya `regedit.exe`) size yasaklıyor, yönetici hesabınıza izin veriyorsa BerAdmin o aracı "Farklı kullanıcı olarak çalıştır" gibi bütünüyle seçtiğiniz hesapla açar. Windows o zaman hesap için bu bilgisayarda bir profil oluşturur. İlke hesaba da izin vermiyorsa araç açılmaz ve engelleyen ilke olduğu yazar.

| Hesap türü | Etki alanı kutusu | Kullanıcı kutusu |
|---|---|---|
| Etki alanı hesabı | `KURUM` veya `kurum.local` | `adm.ayse` |
| Aynı şey, tek kutuda | boş | `KURUM\adm.ayse` veya `adm.ayse@kurum.local` |
| Uzak bilgisayarın veya bu bilgisayarın yerel yöneticisi | boş | `Administrator` |

- Şifre kaydedilirken denenmez; yanlışsa ilk bağlantıda söylenir. Etki alanınız hatalı denemede hesabı kilitliyorsa buna dikkat edin.
- Şifreniz değişince hesabı **Düzenle** ile açıp yenisini yazın.
- Dosya başka bir Windows hesabına veya bilgisayara taşınamaz. Açılamayan dosya silinmez, `accounts.dat.unreadable` adıyla kenara alınır.
- Yerel hesapla bağlanırken Windows, uzaktan gelen yerel yöneticilerin yetkisini [UAC uzak kısıtlamalarıyla](https://learn.microsoft.com/troubleshoot/windows-server/windows-security/user-account-control-and-remote-restriction) düşürebilir. O zaman "Hedef erişimi reddetti" iletisini görürsünüz; etki alanı hesabı kullanın.

## Bağlanma

**Bağlan** sırayla şunları yapar: adı tek bir özel adrese çözer, TCP 445'i dener, seçtiğiniz hesapla `ADMIN$` paylaşımını açar, PsExec'i hazırlar ve bilgisayarın durumunu okur. Bir adım başarısız olursa hangisi olduğunu ve Windows'un hata numarasını yazar.

| İleti | Ne yapmalı |
|---|---|
| Hedef kullanıcı adını veya şifreyi kabul etmedi (1326, 86) | Hesabı Yetkili hesaplar sayfasında düzeltin. |
| Hedef erişimi reddetti (5) | Hesabı hedefte yerel Administrators grubuna alın veya başka hesap seçin. |
| Hesap kilitli, devre dışı veya şifresinin süresi dolmuş | Hesabı etki alanında düzeltin. |
| Bilgisayara başka bir hesapla zaten bağlı (1219) | Ağ sürücüsünü kesin veya bilgisayarı IP adresiyle yazın. |
| TCP 445 kapalı, WinRM de yanıt vermiyor | Bilgisayarın açık olduğuna bakın; hedefin güvenlik duvarında ikisinden biri açılmalı. |

Bağlıyken üstteki çubuk ve ayrılan her pencere bilgisayarı, adresini, hesabı ve kullanılan yolu gösterir. Her işlemden önce adın hâlâ aynı adrese gittiği denetlenir.

## Bu bilgisayarda çalışma

Önünüzdeki bilgisayarı yönetici hesabınızla açmak için **Hangi hesapla?** kutusundan hesabı seçin ve **Bu bilgisayarda çalış** düğmesine basın. Bilgisayar kutusuna bu bilgisayarın kendi adını veya adresini yazıp **Bağlan** demek de aynı işi yapar.

1. Windows, hesabın adını ve şifresini denetler.
2. Yönetici hesabında Windows'un izin penceresi (UAC) açılır. **Evet**'i seçin. Pencere görünmüyorsa görev çubuğunda yanıp sönen simgeye tıklayın.
3. Sayfalar açılır. PowerShell, betikler, CMD, Dosyalar, Kayıt Defteri, bütün araçlar ve hazır komutlar o hesabın tam yetkisiyle çalışır; siz **Kapat** diyene kadar yeniden sorulmaz.

- Windows'a girdiğiniz hesap değişmez. PowerShell size yasak ama yönetici hesabınıza serbestse burada çalışır; o hesaba da yasaksa açılmaz ve nedeni yazar.
- Uzak bağlantı kurulmadığı için PsExec, WinRM ve açık bir güvenlik duvarı kapısı gerekmez. Windows'un "İkincil Oturum Açma" (seclogon) hizmeti gerekir.
- Hesap bu bilgisayarda yönetici değilse izin penceresi açılmaz; üstteki çubukta "burada yönetici değil" yazar ve her şey o hesabın yettiği kadar çalışır.
- Windows, hesap için bu bilgisayarda bir profil oluşturur.
- Hesap seçmezseniz BerAdmin'i açan Windows hesabı kullanılır ve izin istenmez.

| İleti | Ne yapmalı |
|---|---|
| Windows bu kullanıcı adını veya şifreyi kabul etmedi | Hesabı Yetkili hesaplar sayfasında düzeltin. |
| İzin penceresinde "Evet" seçilmedi | Düğmeye yeniden basıp **Evet**'i seçin. Kurumunuz bu pencereyi kapattıysa yönetici yetkisi verilemez. |
| Hesabın bu bilgisayarda oturum açmasına izin verilmiyor | "Yerel olarak oturum açmayı reddet" ilkesi hesabı kapsıyor olabilir; etki alanı yöneticinize sorun. |
| İzin penceresinde başka bir hesap kullanıldı | Windows sizden ad ve şifre istiyorsa oraya da seçtiğiniz hesabı yazın. |
| Hesap BerAdmin'in klasörünü okuyamıyor | BerAdmin'i "Tüm kullanıcılar için" kurun; o zaman Program Files altında durur. |

## Komutlar ve listeler

Hazır komutlar ve listeler PsExec ile hedefte, seçtiğiniz hesabın yetkisiyle çalışır. Çıktı, komut listesinin yanında görünür. Başka bir komut başlatmak öncekini durdurmaz; birden fazla çıktı varsa üstlerindeki kutudan seçersiniz. Sayfadan çıkınca da çalışan komut sürer. BerAdmin önce hedefin `Windows\Temp` klasöründe bir dosya açar, komut çıktısını oraya yazar, BerAdmin çalışırken okuyup gösterir ve sonunda siler. **Durdur** düğmesi, PsExec yolunda da WinRM yolunda da hedefteki komutu ve başlattıklarını sonlandırır.

- Bazı komutlar uzakta bilgisayarın kendisi için çalışır, çünkü orada sizin oturumunuz yoktur: `gpresult` ve `gpupdate` bilgisayar ilkesini, `klist` bilgisayarın kendi biletlerini kullanır. Bu biletler hedefin SYSTEM hesabına aittir; yönetici hesabınız onlara erişemiyorsa komut PsExec ile SYSTEM olarak yinelenir.
- Aynı bilgisayara birkaç saniye içinde iki farklı adla (örneğin önce adı, sonra IP'siyle) bağlanırsanız PsExec ilk denemede "The data is invalid" der. BerAdmin 15 saniye arayla kendiliğinden iki kez daha dener.
- Defender'ın [PsExec ve WMI kaynaklı işlemleri engelleyen kuralı](https://learn.microsoft.com/defender-endpoint/attack-surface-reduction-rules-reference#block-process-creations-originating-from-psexec-and-wmi-commands) açıksa PsExec çalışmaz. BerAdmin bunu aşmaz, WinRM'i dener.
- WinRM yolunda hedefi adıyla yazın. Etki alanı dışında Windows, hedefin sizin tarafınızdan `TrustedHosts` listesine eklenmesini ister.

### Disk denetimi (Chkdsk)

**Disk** başlığındaki komutlar şu sırayla kullanılır:

1. **C: diskini tara** veya **Bütün diskleri tara** bilgisayar kullanılırken çalışır, onarmaz.
2. Hata varsa **C: diskini onar (CHKDSK /F)** onarımı bir sonraki açılışa planlar, çünkü Windows kullandığı diski çalışırken onaramaz. Bilgisayar kendiliğinden yeniden başlamaz. **Bozuk kesimleri ara (CHKDSK /R)** bütün yüzeyi okur ve saatler sürebilir; kullanıcı bu sürede Windows'u açamaz.
3. **Yeniden başlatma bekliyor mu?** planlanan denetimi gösterir, **Planlanan CHKDSK onarımını iptal et** geri alır.
4. Açılıştan sonra **Son CHKDSK sonuçları** raporu okur.

Önce **Disk sağlığı (SMART)** sonucuna bakın. Disk arızalı görünüyorsa onarımdan önce verileri yedekleyin.

### PsExec dosyası

PsExec bu bilgisayarda yoksa ilk bağlantıda aşağıdaki pencere açılır. Dosyayı **Dosyadan ekle** ile seçebilir, pencereye sürükleyebilir, gösterilen klasöre koyabilir veya **İndir** ile Microsoft'tan indirebilirsiniz.

- `PsExec64.exe`, `PsExec.exe`, tarayıcının adını değiştirdiği kopyalar (`PsExec64 (1).exe`), açılmış `PSTools` klasörü ve açılmamış `PSTools.zip` tanınır.
- Aynı dosyalar `BerAdmin.Desktop.exe` dosyasının yanında da aranır. Kurumunuz kullanıcı klasörlerinden program çalıştırmaya izin vermiyorsa `PsExec64.exe` dosyasını yönetici izniyle yalnız BerAdmin'in Program Files altındaki klasörüne koyun.
- Dosya kabul edilmezse nedeni yazılır: PsExec değil, Microsoft imzası geçersiz, sürüm 2.2'den eski veya dosya okunamıyor. Koyduğunuz dosya kendiliğinden kayboluyorsa antivirüs silmiş olabilir.

![PsExec penceresi: dosyadan ekleme, klasör yolu ve indirme seçenekleri](images/psexec.png)

## Windows araçları

Her araç, bulunduğunuz sayfanın yerine açılır. Görünen her şey hedefte, seçtiğiniz hesapla okunur ve değiştirilir.

- **Geri** (veya Alt + Sol ok, farenin geri düğmesi) bir önceki ekrana döndürür. Soldaki sayfa adına yeniden basmak o sayfanın başına götürür.
- Sağ üstteki kare simge, **Ayrı pencereye al**, ekranı olduğu gibi kendi penceresine taşır; liste yeniden okunmaz, oturum kopmaz. Aynı simge onu geri getirir. Birkaç aracı böyle yan yana kullanabilirsiniz.
- Geri ile çıkınca biten işler kapanır. Süren bir iş (açık PowerShell, CMD veya Uzak Masaüstü, çalışan komut veya betik, dosya kopyalama) arkada devam eder; üstteki çubukta düğmesinin yanında yeşil ışık yanar ve düğme onu geri getirir.
- Bağlantıyı kesince hepsi kapanır; açık bir oturum veya çalışan bir betik varsa önce sorulur. Yalnız ayrı pencereye aldığınız PowerShell, CMD ve Uzak Masaüstü siz kapatana kadar açık kalır.

| Araç | İçinde ne var |
|---|---|
| Bilgisayar Yönetimi | Görev Zamanlayıcı, Olay Görüntüleyicisi, paylaşımlar, oturumlar, açık dosyalar, kullanıcılar, gruplar, Kaynak İzleyicisi, aygıtlar, diskler ve hizmetler; bölümler solda |
| Hizmetler | Bütün hizmetler; başlat, durdur, yeniden başlat, başlangıç türü |
| Olay Görüntüleyicisi | Kaydı olan bütün günlükler; düzeye ve zamana göre süzülür |
| Görev Zamanlayıcı | Bütün görevler; çalıştır, bitir, etkinleştir, devre dışı bırak |
| Kayıt Defteri | Anahtar ağacı ve değerler; ekle, düzenle, sil, bul, `.reg` olarak kaydet. [Ayrıntılar](#kayıt-defteri) |
| Yerel kullanıcılar ve gruplar | Parola belirle, etkinleştir, devre dışı bırak, kilidini aç; gruba üye ekle ve çıkar |
| Dosyalar (C$, D$) | Hedefin sürücüleri. [Ayrıntılar](#dosyalar) |
| PowerShell ISE | Betik yaz, aç, kaydet, çalıştır. [Ayrıntılar](#powershell-betikleri-ise) |
| Kaynak İzleyicisi | Canlı grafikler. [Ayrıntılar](#kaynak-izleyicisi) |
| Görev Yöneticisi | İşlemler ve hesapları; işlemi sonlandır |
| Aygıt Yöneticisi | Aygıtlar ve sürücüleri; etkinleştir, devre dışı bırak, donanımı tara |
| Gelişmiş güvenlik duvarı | Kurallar; etkinleştir, devre dışı bırak |
| Grup İlkesi | Bilgisayar ilkeleri, kullanıcı ilkeleri ve GPO'lar; ilkeleri şimdi güncelle |
| Sistem Bilgisi | Özet, bellek, ekran kartları, diskler, ağ, yazıcılar, aygıtlar, sürücüler, hizmetler, işlemler, başlangıç programları, ortam değişkenleri, güncellemeler |
| Programlar ve Özellikler, Disk Yönetimi, Ağ Bağlantıları, Sertifikalar, Sistem (Hakkında) | Aranabilir, sıralanabilir ve Excel'e kopyalanabilir liste |
| Disk Temizleme | Bileşen deposu temizliği (`dism /StartComponentCleanup`) |
| Uzaktan Yardım | Windows'un kendi penceresi. Windows bunu başka bir programın içinde göstermez. |

- Bir şeyi durduran, silen veya kapatan düğmeler önce sorar ve soruda bilgisayarın adını yazar. BerAdmin'in kullandığı bağlantıyı da kesecek bir işlemde (örneğin Sunucu hizmetini durdurmak) soru bunu ayrıca söyler.
- Bir işlem başarısız olursa Windows'un kendi açıklaması ekranda yazar ve oturum kaydına girer.
- Kullanıcı parolası hedefe Windows'un kendi arabirimiyle gider; komut satırına veya oturum kaydına yazılmaz. Başka biri için parola belirlemek, o kullanıcının şifrelediği dosyalara (EFS) erişimini bozabilir.
- **Windows'un kendi penceresinde aç** düğmesi, başka bilgisayara yönlendirilebilen Windows konsolu olan araçlarda bulunur. Program kaldırma, kullanıcı oluşturma, disk bölümleme gibi BerAdmin'in yapmadığı işler için kullanın. Bu konsollar hedefin güvenlik duvarında uzaktan yönetim kurallarını ister.

Görev Yöneticisi listesinde seçtiğiniz işlemi **İşlemi sonlandır** ile, sağ tıklayarak veya Delete tuşuyla kapatabilirsiniz.

- Tarayıcı ve Office gibi programlar aynı oturumda birçok işlemle çalışır. O zaman BerAdmin programı bütün işlemleriyle mi, yalnız seçtiğiniz işlemi mi sonlandıracağını sorar.
- Birçok kurum, yöneticilerden "Programların hatalarını ayıkla" (SeDebugPrivilege) hakkını kaldırır. O zaman yönetici hesabı bile başka bir kullanıcının işlemini sonlandıramaz ("Access is denied") ve işlemin hangi hesaba ait olduğunu göremez. BerAdmin bu durumda aynı işi PsExec ile hedefin SYSTEM hesabı üzerinden yapar ve bunu listenin üstünde yazar. WinRM yolunda bu olanak yoktur.
- `lsass`, `csrss`, `winlogon` gibi, sonlanınca Windows'u kapatan işlemler sonlandırılmaz. Windows'un koruduğu işlemler (Defender gibi) SYSTEM ile de kapanmaz; nedeni yazar.

Listede bir satıra çift tıklayınca (veya Enter'a basınca) o kaydın bütün değerleri ayrı bir tabloda açılır; listede yer almayanlar da oradadır. Bir değerin tamamını veya bir parçasını seçip Ctrl+C ile kopyalayabilir, yanındaki düğmeyle tek değeri, **Tümünü kopyala** ile tabloyu alabilirsiniz. Birkaç kaydı yan yana açık tutabilirsiniz. Listede sağ tıklama tek hücreyi veya satırı kopyalar.

### Dosyalar

BerAdmin hedefin yönetim paylaşımlarını (`C$`, `D$`) seçtiğiniz hesapla kendisi açar. Dosya Gezgini kullanılmaz, bu yüzden Windows şifre sormaz ve bağlantı bittikten sonra geriye açık paylaşım kalmaz.

- Klasöre çift tıklayınca açılır. Adres kutusuna `C:\Kurulum` veya `\\PC-0142\C$\Kurulum` yazabilirsiniz; sunucu adı ne olursa olsun bağlı olduğunuz bilgisayar açılır.
- **Bu bilgisayara kopyala** seçtiklerinizi alır, **Dosya gönder** ve **Klasör gönder** açık klasöre koyar. Klasörler içindekilerle birlikte kopyalanır. Dosyaları listeye sürükleyip bırakabilirsiniz. Yarıda kalan kopya, hedefteki eski dosyaya dokunmaz. Virüs taraması yeni gelen dosyayı birkaç saniye kilitlerse BerAdmin bekler ve yeniden dener.
- Bir belgeye çift tıklayınca salt okunur bir kopyası bu bilgisayarda açılır. Değiştirmek için dosyayı bu bilgisayara kopyalayın, düzenleyin, geri gönderin. `.exe`, `.bat`, `.ps1` gibi programlar açılmaz, yalnız kopyalanır.
- Silinenler Geri Dönüşüm Kutusu'na gitmez; bu yüzden her silme sorulur. Windows'un kendi klasörleri (`Windows`, `Program Files`, `Users` ve benzeri) silinmez.
- Yönetici hesabının bile giremediği klasörler vardır (`System Volume Information` gibi). O zaman erişimin reddedildiği yazar.

### Kayıt Defteri

Bu ekran hedefin `HKEY_LOCAL_MACHINE` ve `HKEY_USERS` anahtarlarını gösterir; Windows ötekileri başka bilgisayara açmaz. Açılırken hedefte **Uzak Kayıt Defteri** (Remote Registry) hizmeti başlatılır. Windows 11'de bu hizmet kapalı gelir; başlatmak için kısa süreliğine "El ile" yapılır ve başlangıç türü hemen eski hâline döner. Windows hizmeti on dakika kullanılmayınca kapatır; BerAdmin gerekirse onu yeniden başlatır.

- Adres kutusuna `HKLM\SOFTWARE\Microsoft` gibi bir yol yazıp Enter'a basın. Değere çift tıklayınca düzenleme penceresi açılır.
- **Bul**, seçili anahtarın altında anahtar adlarını, değer adlarını ve verileri arar. Aramayı durdurabilirsiniz.
- **.reg dosyasına kaydet** anahtarı içindekilerle bu bilgisayara kaydeder. Silmeden önce kullanın: kayıt defterinde silinenler geri alınamaz.
- `HKLM\SYSTEM` gibi Windows'un çalışması için gereken anahtarlar buradan silinmez.

**Windows'un kendi penceresinde aç** düğmesi Regedit'i açar, kendi **Ağ Kayıt Defterine Bağlan** komutuyla hedefe bağlar ve gösterdiği adın seçtiğiniz bilgisayara ait olduğunu DNS'ten denetler. Bağlanırken birkaç saniye pencereye dokunmayın.

| İleti | Ne yapmalı |
|---|---|
| Uzak Kayıt Defteri hizmeti başlatılamadı | Hizmet hedefte ilkeyle kapatılmış olabilir. **Hizmetler** aracından bakın. |
| Bu bilgisayarda Kayıt Defteri Düzenleyicisi açılamadı | Yalnız Windows'un kendi penceresi için geçerlidir: "Kayıt defteri düzenleme araçlarına erişimi engelle" ilkesi hem size hem seçtiğiniz hesaba uygulanıyor olabilir. |
| Regedit bilgisayarı kendiliğinden bulamadı | Regedit'in sorduğu pencere hedefin adıyla açık kalır; adı denetleyin veya IP adresini yazıp **Tamam**'a basın. |
| Regedit bu ad için başka bir bilgisayar açtı | Pencere kapatılmıştır. Bağlantıyı kesip bilgisayarın IP adresiyle yeniden bağlanın. |

### İlkeler ve GPO'lar

**Grup İlkesi** aracının üç bölümü vardır.

- **Bilgisayar ilkeleri** ve **Kullanıcı ilkeleri** uygulanan her ayarı durumu, değeri, kategorisi ve geldiği GPO ile listeler. Kullanıcı ilkeleri hedefte oturumu açık kullanıcılar içindir; kimse yoksa son üç kullanıcının kayıtlı sonuçları okunur. Başka bir GPO'nun geçersiz kıldığı ayarlar ayrı kutuyla açılır.
- **Grup ilkesi nesneleri (GPO)** hem uygulanan hem uygulanmayan GPO'ları, bağlı oldukları yeri, sırayı, güvenlik filtresini ve uygulanmadıysa nedenini gösterir.
- Bilgi Windows'un kendi `gpresult` raporundan gelir. Hedef raporu vermezse (Windows 11'de uzaktan "Access Denied" görülebiliyor) BerAdmin aynı sonuçları Windows'un ilke kayıtlarından (RSoP) okur ve ayarların adlarını bu bilgisayardaki ilke şablonlarından bulur. Şablonu olmayan ayarlar kayıt defteri adlarıyla görünür.
- Listeler uygulananı gösterir, GPO düzenlemez. Yeni ilkeler ancak `gpupdate` sonrasında görünür; **İlkeleri şimdi güncelle** düğmesi bunu yapar.

### Kaynak İzleyicisi

İşlemci, bellek, disk ve ağ iki saniyede bir okunur ve son 5 dakikası grafikte kalır. Fareyi grafiğin üzerinde gezdirince o anın değeri yazar. Altta çekirdekler, en çok işlemci ve bellek kullanan işlemler, diskler ve ağ bağdaştırıcıları görünür.

- Ölçüm yalnız ekranda görünürken hedefte küçük bir PowerShell işlemiyle yapılır. Başka sayfaya geçince veya **Duraklat**'a basınca durur; ayrı pencerede sürer.
- **Ölçümleri kopyala** grafiklerdeki değerleri Excel'e yapıştırılabilir biçimde alır.
- İşlemlerin "okuma/yazma" değeri yalnız diski değil, ağ dahil bütün giriş çıkışı kapsar.

## Uzak Masaüstü

Hedefin ekranı BerAdmin'in içinde, seçtiğiniz hesapla açılır. Görüntüyü Windows'un kendi Uzak Masaüstü bileşeni sağlar. Pencerenin boyutunu değiştirince hedefin ekranı da uyar. **Tam ekran** düğmesi vardır; ayrı pencereye alırken bağlantı kesilmez.

- Hedefin sertifikasını Windows tanımıyorsa bağlanmadan önce sorar. Adın doğru olduğuna bakıp devam edin.
- Windows 11 ekranını aynı anda tek kişiye verir; oturumu açık bir kullanıcı varsa Windows ona sorar veya oturumunu kilitler. Onunla birlikte bakmak için Uzaktan Yardım'ı kullanın.
- Bağlantı kapanırsa nedeni ekranda yazar, **Yeniden bağlan** düğmesi görünür.
- **Windows'un kendi penceresinde aç** aynı bilgisayarı `mstsc` ile açar. Seçtiğiniz hesap o zaman Windows'un Kimlik Bilgisi Yöneticisi'ne yalnız pencere açıkken yazılır ve kapanınca silinir.

## PowerShell ve CMD

**PowerShell** ve **CMD** düğmeleri, hedefe bağlı bir komut satırı açar. Uzak bir hedefte kendi bilgisayarınızda PowerShell veya CMD çalışmaz, bu yüzden size yasaklanmış olmaları önemli değildir. Yazdığınız komutlar hedefte, seçtiğiniz hesabın yetkisiyle çalışır ve oturum kaydına yazılmaz; kayda yalnız oturumun açıldığı ve kapandığı eklenir.

- İstemde hedefin adı görünür: `[PC-0142] PS C:\>` ve `[PC-0142] C:\>`.
- Fareyle seçip Ctrl+C veya sağ tıklama kopyalar; Ctrl+V veya sağ tıklama yapıştırır. Yukarı ok önceki komutları getirir.
- Oturumu `exit` yazarak bitirin. **Geri** yalnız ekrandan kaldırır, oturum açık kalır; aynı düğme onu geri getirir. Ayrı pencereyi kapatmak oturumu da bitirir.
- İkinci bir komut satırı için ilkini ayrı pencereye alın ve düğmeye yeniden basın.
- Oturum bitince yerel bir komut satırına dönülmez; böylece hedef için yazdığınız komut kendi bilgisayarınızda çalışmaz.
- Oturum kendiliğinden biterse nedeni ekranda yazar ve **Yeniden bağlan** düğmesi görünür. Geçici PsExec hatalarında kendiliğinden yeniden dener.
- BerAdmin'i kapatırken açık bir komut satırı veya Uzak Masaüstü varsa önce sorulur.
- WinRM yolunda PowerShell ekranı Windows PowerShell'in kendi uzak oturumudur. PowerShell bu bilgisayarda yasaksa yerine Windows'un `winrs` programı kullanılır.
- Buradan hedefin eriştiği ağ paylaşımlarına ulaşamazsınız: PsExec kimliğinizi ikinci bir bilgisayara taşımaz.
- Seçili metin yokken Ctrl+C çalışan komutu değil oturumu bitirir. Ekranı kendisi yöneten programlar için Uzak Masaüstü'nü kullanın.
- **Windows'un kendi penceresinde aç** aynı oturumu Windows'un konsolunda açar.

## PowerShell betikleri (ISE)

Üstteki çubukta **ISE**, Windows araçlarında **PowerShell ISE** bir betik ekranı açar. Üstte düzenleyici, altta çıktı vardır; aradaki sınırı sürükleyebilirsiniz. Bu, Windows'un `powershell_ise.exe` programı değil, BerAdmin'in kendi ekranıdır: betik bağlı olduğunuz bilgisayarda, seçtiğiniz hesapla çalışır. Uzak bir hedefte PsExec yolu bu bilgisayarın PowerShell'ini kullanmaz, yasaklı olması önemli değildir.

| Tuş | Ne yapar |
|---|---|
| F5 | Bütün betiği çalıştırır. Kaydetmeniz gerekmez. |
| F8 | Seçili bölümü, seçim yoksa imlecin satırını çalıştırır |
| Ctrl + Break veya **Durdur** | Betiği ve başlattığı programları hedefte de sonlandırır. O ana kadar yapılanlar geri alınmaz. |
| Ctrl + N, Ctrl + O, Ctrl + S, Ctrl + Shift + S | Yeni, aç, kaydet, farklı kaydet. Dosyalar bu bilgisayardadır; `.ps1` dosyasını ekrana sürükleyebilirsiniz. |

- **Betik, PowerShell penceresine yazılmış gibi çalışır.** Hedefteki betik dosyası yasağı (execution policy) bu yüzden uygulanmaz; AppLocker, virüs taraması ve PowerShell kayıtları uygulanır. `$PSScriptRoot` ve `$PSCommandPath` boştur.
- **Her çalıştırma baştan başlar.** Önceki çalıştırmanın değişkenleri ve yüklediği modüller kalmaz. F8 ile çalıştırdığınız bölüm, ihtiyaç duyduğu değişkenleri kendisi tanımlamalıdır.
- **Soru soramaz.** `Read-Host`, `Get-Credential` ve onay soruları hata verir; değerleri betiğin başında değişken olarak yazın, onaylar için `-Confirm:$false` kullanın. Soru soran işler için **PowerShell** ekranını açın.
- Süre sınırı yoktur. **Geri** ile çıkınca betik arkada sürer, **ISE** düğmesinin yanında yeşil ışık yanar.
- Çıktının son 20.000 satırı ekranda kalır. PsExec yolunda 50 MB'tan uzun çıktının gerisi alınmaz, betik çalışmayı sürdürür. `[Console]::WriteLine` ile 64 MB'tan fazla yazan betik ise durdurulur, yoksa hedefin diskini doldururdu.
- WinRM yolunda `[Console]::WriteLine` ile yazılanlar görünmez, çünkü orada bir konsol yoktur. `Write-Host` ve düz çıktı her yolda görünür.
- Betikten başka bir bilgisayarın paylaşımına ulaşamazsınız: kimliğiniz ikinci bir bilgisayara taşınmaz. Gereken dosyaları önce **Dosyalar** ile gönderin.
- **Metin siz silene kadar kalır.** Ekranı kapatıp açsanız veya başka bir bilgisayara bağlansanız da aynı betik oradadır; böylece onu sırayla birkaç bilgisayarda çalıştırabilirsiniz. Kendiliğinden diske yazılmaz. BerAdmin'i kapatırken kaydedilmemiş betik varsa sorulur.
- Açtığınız dosya aynı kodlamayla geri yazılır. Türkçe harf içeren yeni dosya, Windows PowerShell'in doğru okuması için UTF-8 (BOM) olarak kaydedilir.
- Oturum kaydına betiğin adı ve çıktısı girer. Metni girmez, çünkü içinde parola olabilir.

## Kurulu uygulamalar

**Programlar ve Özellikler** listesi, hedefin kayıt defterindeki kaldırma kayıtlarını (HKLM 64 bit, HKLM 32 bit ve oturumu açık kullanıcıların HKCU kayıtları) okur.

- Yalnız listeler. Kaldırma komutunu gösterir, çalıştırmaz.
- Windows'un kendi listesinde göstermediği sistem bileşenleri ve güncellemeler ayrı bir kutuyla açılır.
- Kurulum tarihi ve boyut, programın kendi yazdığı bilgidir; bazı programlar bunları boş bırakır.
- Microsoft Store uygulamaları ve o anda oturumu açık olmayan kullanıcıların kendine kurdukları listede yer almaz.
