# Uzaktan çalışma

Bağlandığınız bilgisayarda bir şeyin nasıl çalıştığı, neye ihtiyaç duyduğu ve hata alınca nereye bakılacağı.

## Yetkili hesaplar

Windows'a normal hesabınızla girer, yönetici hesabını yalnız BerAdmin'de tanımlarsınız. Bilgisayarınızda o hesapla oturum açılmaz ve profil oluşmaz: BerAdmin'in başlattığı programlar sizin oturumunuzda çalışır, ağda ise seçtiğiniz hesapla kimlik gösterir (`runas /netonly` ile aynı yöntem). "Farklı kullanıcı olarak çalıştır" sırasında yaşanan ağ sürücüsü, profil ve izin sorunları bu yüzden oluşmaz.

Bunun bir istisnası vardır: Grup ilkesi bir Windows aracını (örneğin `mmc.exe` veya `regedit.exe`) size yasaklıyor, yönetici hesabınıza izin veriyorsa BerAdmin o aracı "Farklı kullanıcı olarak çalıştır" gibi bütünüyle seçtiğiniz hesapla açar. Windows o zaman hesap için bu bilgisayarda bir profil oluşturur. İlke hesaba da izin vermiyorsa araç açılmaz ve engelleyen ilke olduğu yazar.

| Hesap türü | Etki alanı kutusu | Kullanıcı kutusu |
|---|---|---|
| Etki alanı hesabı | `KURUM` veya `kurum.local` | `adm.ayse` |
| Aynı şey, tek kutuda | boş | `KURUM\adm.ayse` veya `adm.ayse@kurum.local` |
| Uzak bilgisayarın yerel yöneticisi | boş | `Administrator` |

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

Bağlıyken üstteki çubuk bilgisayarı, adresini, hesabı ve kullanılan yolu gösterir. Her işlemden önce adın hâlâ aynı adrese gittiği denetlenir.

## Komutlar ve listeler

Hazır komutlar ve listeler PsExec ile hedefte, seçtiğiniz hesabın yetkisiyle çalışır. BerAdmin önce hedefin `Windows\Temp` klasöründe bir dosya açar, komut çıktısını oraya yazar, BerAdmin çalışırken okuyup gösterir ve sonunda siler. **Durdur** düğmesi, hedefteki komutu ve başlattıklarını da sonlandırır.

- Bazı komutlar uzakta bilgisayarın kendisi için çalışır, çünkü orada sizin oturumunuz yoktur: `gpresult` ve `gpupdate` bilgisayar ilkesini, `klist` bilgisayarın kendi biletlerini kullanır. Bu biletler hedefin SYSTEM hesabına aittir; yönetici hesabınız onlara erişemiyorsa komut PsExec ile SYSTEM olarak yinelenir.
- Aynı bilgisayara birkaç saniye içinde iki farklı adla (örneğin önce adı, sonra IP'siyle) bağlanırsanız PsExec ilk denemede "The data is invalid" der. BerAdmin 15 saniye sonra kendiliğinden bir kez daha dener.
- Defender'ın [PsExec ve WMI kaynaklı işlemleri engelleyen kuralı](https://learn.microsoft.com/defender-endpoint/attack-surface-reduction-rules-reference#block-process-creations-originating-from-psexec-and-wmi-commands) açıksa PsExec çalışmaz. BerAdmin bunu aşmaz, WinRM'i dener.
- WinRM yolunda hedefi adıyla yazın. Etki alanı dışında Windows, hedefin sizin tarafınızdan `TrustedHosts` listesine eklenmesini ister.

### PsExec dosyası

PsExec bu bilgisayarda yoksa ilk bağlantıda aşağıdaki pencere açılır. Dosyayı **Dosyadan ekle** ile seçebilir, pencereye sürükleyebilir, gösterilen klasöre koyabilir veya **İndir** ile Microsoft'tan indirebilirsiniz.

- `PsExec64.exe`, `PsExec.exe`, tarayıcının adını değiştirdiği kopyalar (`PsExec64 (1).exe`), açılmış `PSTools` klasörü ve açılmamış `PSTools.zip` tanınır.
- Aynı dosyalar `BerAdmin.Desktop.exe` dosyasının yanında da aranır. Kurumunuz kullanıcı klasörlerinden program çalıştırmaya izin vermiyorsa `PsExec64.exe` dosyasını yönetici izniyle yalnız BerAdmin'in Program Files altındaki klasörüne koyun.
- Dosya kabul edilmezse nedeni yazılır: PsExec değil, Microsoft imzası geçersiz, sürüm 2.2'den eski veya dosya okunamıyor. Koyduğunuz dosya kendiliğinden kayboluyorsa antivirüs silmiş olabilir.

![PsExec penceresi: dosyadan ekleme, klasör yolu ve indirme seçenekleri](images/psexec.png)

## Windows araçları

Windows'un bazı konsolları başka bilgisayara yönlendirilebilir, bazıları verilen adı dikkate almadan sizin bilgisayarınızı gösterir. BerAdmin yalnız birincileri kendi penceresinde açar; ötekilerin yerine uzak bilgisayardan okunan bir liste gösterir.

| Araç | Uzakta nasıl açılır |
|---|---|
| Bilgisayar Yönetimi, Hizmetler, Olay Görüntüleyicisi, Yerel Kullanıcılar, Grup İlkesi, Sistem Bilgisi, Uzaktan Yardım | Windows'un kendi penceresi, uzak bilgisayara bağlı |
| Kayıt Defteri | Windows'un kendi Kayıt Defteri Düzenleyicisi, uzak bilgisayara bağlı. [Ayrıntılar](#kayıt-defteri) |
| Dosyalar (C$, D$) | Uygulama penceresinde. [Ayrıntılar](#dosyalar) |
| Kaynak İzleyicisi | Uygulama penceresinde, canlı grafiklerle. [Ayrıntılar](#kaynak-izleyicisi) |
| Programlar ve Özellikler, Görev Yöneticisi, Aygıt Yöneticisi, Disk Yönetimi, Görev Zamanlayıcı, Ağ Bağlantıları, Sistem, Bilgisayar ilkeleri, Kullanıcı ilkeleri, Grup ilkesi nesneleri, Güvenlik duvarı, Sertifikalar, Hizmet listesi, Sistem ve Uygulama olayları | Aranabilir, sıralanabilir ve Excel'e kopyalanabilir liste |
| Disk Temizleme | Bileşen deposu temizliği (`dism /StartComponentCleanup`), Hazır komutlar sayfasında |

Görev Yöneticisi listesinde seçtiğiniz işlemi **İşlemi sonlandır** ile, sağ tıklayarak veya Delete tuşuyla kapatabilirsiniz. Öteki listeler yalnız okur.

- Tarayıcı ve Office gibi programlar aynı oturumda birçok işlemle çalışır. O zaman BerAdmin programı bütün işlemleriyle mi, yalnız seçtiğiniz işlemi mi sonlandıracağını sorar.
- Birçok kurum, yöneticilerden "Programların hatalarını ayıkla" (SeDebugPrivilege) hakkını kaldırır. O zaman yönetici hesabı bile başka bir kullanıcının işlemini sonlandıramaz ("Access is denied") ve işlemin hangi hesaba ait olduğunu göremez. BerAdmin bu durumda aynı işi PsExec ile hedefin SYSTEM hesabı üzerinden yapar ve bunu listenin üstünde yazar. WinRM yolunda bu olanak yoktur.
- `lsass`, `csrss`, `winlogon` gibi, sonlanınca Windows'u kapatan işlemler sonlandırılmaz. Windows'un koruduğu işlemler (Defender gibi) SYSTEM ile de kapanmaz; nedeni yazar.

Listede bir satıra çift tıklayınca (veya Enter'a basınca) o kaydın bütün değerleri ayrı bir tabloda açılır; listede yer almayanlar da oradadır. Bir değerin tamamını veya bir parçasını seçip Ctrl+C ile kopyalayabilir, yanındaki düğmeyle tek değeri, **Tümünü kopyala** ile tabloyu alabilirsiniz. Birkaç kaydı yan yana açık tutabilirsiniz. Listede sağ tıklama tek hücreyi veya satırı kopyalar.

### Dosyalar

BerAdmin hedefin yönetim paylaşımlarını (`C$`, `D$`) seçtiğiniz hesapla kendisi açar. Dosya Gezgini kullanılmaz, bu yüzden Windows şifre sormaz ve bağlantı bittikten sonra geriye açık paylaşım kalmaz.

- Klasöre çift tıklayınca açılır. Adres kutusuna `C:\Kurulum` veya `\\PC-0142\C$\Kurulum` yazabilirsiniz; sunucu adı ne olursa olsun bağlı olduğunuz bilgisayar açılır.
- **Bu bilgisayara kopyala** seçtiklerinizi alır, **Dosya gönder** ve **Klasör gönder** açık klasöre koyar. Klasörler içindekilerle birlikte kopyalanır. Dosyaları pencereye sürükleyip bırakabilirsiniz. Yarıda kalan kopya, hedefteki eski dosyaya dokunmaz. Virüs taraması yeni gelen dosyayı birkaç saniye kilitlerse BerAdmin bekler ve yeniden dener.
- Bir belgeye çift tıklayınca salt okunur bir kopyası bu bilgisayarda açılır. Değiştirmek için dosyayı bu bilgisayara kopyalayın, düzenleyin, geri gönderin. `.exe`, `.bat`, `.ps1` gibi programlar açılmaz, yalnız kopyalanır.
- Silinenler Geri Dönüşüm Kutusu'na gitmez; bu yüzden her silme sorulur. Windows'un kendi klasörleri (`Windows`, `Program Files`, `Users` ve benzeri) silinmez.
- Yönetici hesabının bile giremediği klasörler vardır (`System Volume Information` gibi). O zaman erişimin reddedildiği yazar.

### Kayıt Defteri

Regedit açılışta başka bilgisayar adı almaz. BerAdmin bunun yerine sırayla şunları yapar:

1. Hedefte **Uzak Kayıt Defteri** (Remote Registry) hizmetini başlatır. Windows 11'de bu hizmet kapalı gelir; başlatmak için kısa süreliğine "El ile" yapılır ve başlangıç türü hemen eski hâline döner. Hizmet, Windows onu durdurana veya hedef yeniden başlatılana kadar çalışır.
2. Regedit'i seçtiğiniz hesapla açar ve kendi **Ağ Kayıt Defterine Bağlan** komutuyla hedefe bağlar. Bağlanırken birkaç saniye pencereye dokunmayın.
3. Regedit'in gösterdiği adın seçtiğiniz bilgisayara ait olduğunu DNS'ten denetler. Aynı adı taşıyan başka bir bilgisayar açıldıysa pencereyi kapatır ve IP adresiyle yeniden bağlanır.

Sonunda pencerede uzak bilgisayarın adı açık durur. Listede kendi bilgisayarınız da görünür; üstteki adres çubuğundan hangisinde olduğunuza bakın. Regedit başka bir bilgisayarda yalnız `HKEY_LOCAL_MACHINE` ve `HKEY_USERS` anahtarlarını gösterir.

| İleti | Ne yapmalı |
|---|---|
| Uzak Kayıt Defteri hizmeti başlatılamadı | Hizmet hedefte ilkeyle kapatılmış olabilir. **Hizmetler** penceresinden bakın. |
| Bu bilgisayarda Kayıt Defteri Düzenleyicisi açılamadı | "Kayıt defteri düzenleme araçlarına erişimi engelle" ilkesi hem size hem seçtiğiniz hesaba uygulanıyor olabilir. |
| Regedit bilgisayarı kendiliğinden bulamadı | Regedit'in sorduğu pencere hedefin adıyla açık kalır; adı denetleyin veya IP adresini yazıp **Tamam**'a basın. |
| Regedit bu ad için başka bir bilgisayar açtı | Pencere kapatılmıştır. Bağlantıyı kesip bilgisayarın IP adresiyle yeniden bağlanın. |

### İlkeler ve GPO'lar

- **Bilgisayar ilkeleri** ve **Kullanıcı ilkeleri** uygulanan her ayarı durumu, değeri, kategorisi ve geldiği GPO ile listeler. Kullanıcı ilkeleri hedefte oturumu açık kullanıcılar içindir; kimse yoksa son üç kullanıcının kayıtlı sonuçları okunur. Başka bir GPO'nun geçersiz kıldığı ayarlar ayrı kutuyla açılır.
- **Grup ilkesi nesneleri (GPO)** hem uygulanan hem uygulanmayan GPO'ları, bağlı oldukları yeri, sırayı, güvenlik filtresini ve uygulanmadıysa nedenini gösterir.
- Bilgi Windows'un kendi `gpresult` raporundan gelir. Hedef raporu vermezse (Windows 11'de uzaktan "Access Denied" görülebiliyor) BerAdmin aynı sonuçları Windows'un ilke kayıtlarından (RSoP) okur ve ayarların adlarını bu bilgisayardaki ilke şablonlarından bulur. Şablonu olmayan ayarlar kayıt defteri adlarıyla görünür.
- Listeler uygulananı gösterir, GPO düzenlemez. Yeni ilkeler ancak `gpupdate` sonrasında görünür; **Hazır komutlar** sayfasında hazırdır.

### Kaynak İzleyicisi

İşlemci, bellek, disk ve ağ iki saniyede bir okunur ve son 5 dakikası grafikte kalır. Fareyi grafiğin üzerinde gezdirince o anın değeri yazar. Altta çekirdekler, en çok işlemci ve bellek kullanan işlemler, diskler ve ağ bağdaştırıcıları görünür.

- Ölçüm yalnız sayfa açıkken hedefte küçük bir PowerShell işlemiyle yapılır. Başka sayfaya geçince veya **Duraklat**'a basınca biter.
- **Ölçümleri kopyala** grafiklerdeki değerleri Excel'e yapıştırılabilir biçimde alır.
- İşlemlerin "okuma/yazma" değeri yalnız diski değil, ağ dahil bütün giriş çıkışı kapsar.

Uzak Masaüstü'nde seçtiğiniz hesap, Windows'un Kimlik Bilgisi Yöneticisi'ne yalnız pencere açıkken yazılır ve kapanınca silinir. Kurumunuz kayıtlı kimlik bilgisiyle bağlanmayı yasakladıysa Windows şifreyi yine sorar.

## PowerShell ve CMD

**PowerShell** ve **CMD** düğmeleri, hedefe bağlı ayrı bir pencere açar. Pencere doğrudan PsExec'e aittir; bu bilgisayarda PowerShell veya CMD çalışmaz, bu yüzden size yasaklanmış olmaları önemli değildir. Yazdığınız komutlar hedefte, seçtiğiniz hesabın yetkisiyle çalışır. BerAdmin bunları görmez ve oturum kaydına yazmaz; kayda yalnız pencerenin açıldığı eklenir.

- İstemde hedefin adı görünür: `[PC-0142] PS C:\>` ve `[PC-0142] C:\>`.
- Oturumu `exit` yazarak bitirin. PsExec hedefteki geçici `PSEXESVC` hizmetini oturum sonunda kaldırır. Pencereyi çarpıyla kapatırsanız hedefteki komut satırı yine kapanır, ama hizmet PsExec o hedefte bir daha kullanılana kadar kalır.
- Oturum bitince pencere de kapanır. Yerel bir komut satırına dönmez; böylece hedef için yazdığınız komut kendi bilgisayarınızda çalışmaz.
- Pencere hemen kapanırsa nedenini BerAdmin yazar: "Pencere kapandı (kod …)". Geçici PsExec hatalarında bir kez daha kendiliğinden dener.
- WinRM yolunda PowerShell penceresi Windows PowerShell'in kendi uzak oturumudur. PowerShell bu bilgisayarda yasaksa yerine Windows'un `winrs` programı kullanılır.
- Pencereden hedefin eriştiği ağ paylaşımlarına ulaşamazsınız: PsExec kimliğinizi ikinci bir bilgisayara taşımaz.
- Ctrl+C çalışan komutu değil oturumu bitirir. Ekranı kendisi yöneten programlar için Uzak Masaüstü'nü kullanın.

## Kurulu uygulamalar

**Programlar ve Özellikler** listesi, hedefin kayıt defterindeki kaldırma kayıtlarını (HKLM 64 bit, HKLM 32 bit ve oturumu açık kullanıcıların HKCU kayıtları) okur.

- Yalnız listeler. Kaldırma komutunu gösterir, çalıştırmaz.
- Windows'un kendi listesinde göstermediği sistem bileşenleri ve güncellemeler ayrı bir kutuyla açılır.
- Kurulum tarihi ve boyut, programın kendi yazdığı bilgidir; bazı programlar bunları boş bırakır.
- Microsoft Store uygulamaları ve o anda oturumu açık olmayan kullanıcıların kendine kurdukları listede yer almaz.
