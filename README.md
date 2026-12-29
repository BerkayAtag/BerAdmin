# BerAdmin

**Windows yöneticileri ve destek ekipleri için masaüstü uygulaması.** Hazır komutlar, yerleşik Windows araçları ve uzak bilgisayar desteği tek pencerede. Hedef bilgisayara ajan kurulmaz.

### [⬇ BerAdmin'i indir (Windows 11, x64)](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-Setup.exe)

[Kurulumsuz paket (ZIP)](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-portable-x64.zip) · [Tanıtım sayfası](docs/TANITIM.md) · [Tüm sürümler](https://github.com/BerkayAtag/BerAdmin/releases) · [Neler doğrulandı](docs/1.4.1.md)

![Uzak bilgisayar](docs/images/uzak-bilgisayar.png)

## Kurulum

1. `BerAdmin-Setup.exe` dosyasını indirip çalıştırın. .NET kurmanız gerekmez.
2. "Tüm kullanıcılar için" kurulum yönetici izni ister. Yönetici izniniz yoksa "Yalnız benim için" seçeneğini kullanın.
3. Başlat menüsünden **BerAdmin**'i açın.

**Kurulum dosyası henüz dijital olarak imzalı değildir.**

- Microsoft Defender SmartScreen "Windows kişisel bilgisayarınızı korudu" uyarısını gösterebilir. Dosyayı buradan indirdiğinizden eminseniz **Ek bilgi → Yine de çalıştır** ile devam edin. Dosyanın özetini sürüm sayfasındaki `SHA256SUMS.txt` ile karşılaştırabilirsiniz.
- Akıllı Uygulama Denetimi veya kurumunuzun Uygulama Denetimi (App Control) açıksa Windows imzasız uygulamayı engeller. BerAdmin bunu aşmaz; güvenlik ayarınızı kapatmak yerine imzalı sürümü bekleyin.
- Kurulumsuz paketi kullanacaksanız ZIP'i açmadan önce **Özellikler → Engellemeyi kaldır** seçeneğini işaretleyin.

## Uzak bilgisayara destek verme

1. Windows'ta her gün kullandığınız hesapla oturum açın ve BerAdmin'i normal şekilde başlatın. "Farklı kullanıcı olarak çalıştır" gerekmez.
2. **Yetkili hesaplar** sayfasında yönetici hesabınızı bir kez tanımlayın: ona vereceğiniz ad, etki alanı, kullanıcı adı ve şifre. İstediğiniz kadar hesap ekleyebilirsiniz.
3. **Uzak bilgisayar** sayfasında bilgisayarın kısa adını (`PC-0142`), tam adını (`pc-0142.kurum.local`) veya özel IP adresini yazın, hesabı adıyla seçin ve **Bağlan**'a basın.
4. O bilgisayarın sayfaları açılır: **Genel bakış**, **Windows araçları**, **Hazır komutlar**; üstteki çubukta **PowerShell**, **CMD**, **Dosyalar** ve **Uzak Masaüstü**. Hepsi uzak bilgisayarda, seçtiğiniz hesapla çalışır.

Hesap seçmezseniz BerAdmin, onu açan Windows hesabının yetkilerini kullanır. Kendi bilgisayarınız için aynı sayfadaki **Bu bilgisayarda çalış** düğmesini kullanın.

Hedef, bulunduğunuz yerel ağda veya VPN üzerinden erişilen bir özel ağda olmalıdır. İnternetteki genel IP adresleri kabul edilmez.

| Ne yapmak istiyorsunuz | Hedef bilgisayarda gereken |
|---|---|
| Bağlanma, genel bakış, hazır komutlar, listeler, ilkeler, kaynak izleyicisi, dosyalar (C$, D$), Kayıt Defteri, PowerShell, CMD | Hesap yerel yönetici, yönetim paylaşımları açık; TCP 445. WinRM gerekmez. |
| Bilgisayar Yönetimi, Hizmetler, Olay Görüntüleyicisi, Yerel Kullanıcılar, Grup İlkesi, Sistem Bilgisi | Hesap yerel yönetici; [uzaktan yönetim](https://learn.microsoft.com/windows-server/administration/server-core/server-core-manage#managing-with-microsoft-management-console) güvenlik duvarı kural grupları açık (olay günlüğü, hizmet, WMI) |
| Uzak Masaüstü | Uzak Masaüstü açık, hesabın oturum açma izni var; TCP 3389 |
| Uzaktan Yardım | "Uzaktan Yardım Sun" grup ilkesi ve yardımcı listesinde hesabınız |

TCP 445 kapalıysa veya PsExec engelleniyorsa BerAdmin kendiliğinden WinRM'i (5986, sonra 5985) dener. Ayrıntılar: [uzaktan çalışma](docs/Oturum-ve-gecis.md).

### Yetkili hesaplar nerede durur

Hesaplar `%LOCALAPPDATA%\BerAdmin\accounts.dat` dosyasında, Windows'un [veri koruma özelliğiyle (DPAPI)](https://learn.microsoft.com/dotnet/standard/security/how-to-use-data-protection) şifreli saklanır. Dosyayı yalnız sizin Windows hesabınız, yalnız bu bilgisayarda açabilir; başka bilgisayara kopyalanırsa açılmaz. Şifre ekranda, komut satırında veya oturum kaydında görünmez. Sizin Windows oturumunuzla çalışan bir program aynı şifreyi açabilir; bu yüzden bilgisayarınızı kilitlemeden bırakmayın ve ortak bir Windows hesabında yetkili hesap tanımlamayın.

### PsExec

Uzak bilgisayardaki işler Microsoft'un ücretsiz [PsExec](https://learn.microsoft.com/sysinternals/downloads/psexec) aracıyla yapılır. [Lisansı](https://learn.microsoft.com/sysinternals/license-terms) dağıtılmasına izin vermediği için BerAdmin paketinde yer almaz. Dosyayı bir kez hazırlarsınız; sonraki bağlantılarda bir şey sorulmaz. İlk bağlantıda veya **Uzak bilgisayar** sayfasındaki **Ekle veya indir** düğmesiyle açılan pencerede iki yol vardır:

- **Dosyadan ekle:** Elinizdeki `PsExec64.exe` veya [PSTools.zip](https://download.sysinternals.com/files/PSTools.zip) dosyasını seçin ya da pencereye sürükleyin. ZIP'i açmanız gerekmez, internet kullanılmaz.
- **İndir:** BerAdmin dosyayı Microsoft'tan indirir.

Dosyayı `%LOCALAPPDATA%\BerAdmin` klasörüne veya `BerAdmin.Desktop.exe` dosyasının yanına kendiniz de koyabilirsiniz. BerAdmin onu orada tanır ve indirme istemez; yalnız Microsoft'un lisans koşullarını daha önce kabul etmediyseniz bir kez onay sorar. Bir dosya kabul edilmezse pencere hangi dosya olduğunu ve nedenini yazar. 2.2'den eski PsExec sürümleri kullanılamaz.

PsExec, çalıştığı sürece hedefte `PSEXESVC` adlı geçici bir hizmet çalıştırır. Bazı antivirüs ve güvenlik ürünleri bunu engeller veya alarm üretir. Kurumunuz PsExec'i engelliyorsa BerAdmin bunu aşmaz; güvenlik ekibinizden izin isteyin.

## Neler hazır geliyor

| Sayfa | İçerik |
|---|---|
| Uzak bilgisayar | Bilgisayar ve hesap seçimi; bağlanmadan önce kullanabileceğiniz ping, rota, DNS ve port testleri |
| Genel bakış | Bağlı bilgisayarın Windows sürümü, oturumu açık kullanıcısı, çalışma süresi, belleği, diskleri, modeli ve seri numarası; dikkat isteyenler ve 6 sık sorun akışı |
| Windows araçları | 26 araç: uzak bilgisayarın sürücülerini gösteren **Dosyalar**, grafikli **Kaynak İzleyicisi**, bilgisayar ve kullanıcı ilkeleri ile GPO'lar dahil 15 liste, uzak bilgisayara bağlı açılan 8 Windows penceresi (Kayıt Defteri dahil) ve disk temizleme. Listede bir satıra çift tıklayınca bütün değerleri seçilip kopyalanabilen bir tablo açılır. |
| Hazır komutlar | Ağ, sistem, kimlik ve GPO, onarım, güvenlik, SCCM / Intune için 33 komut |
| Yetkili hesaplar | Şifreli saklanan, adını sizin verdiğiniz yönetici hesapları |
| Oturum kaydı | Çalıştırılanların destek kaydına eklenebilecek metin raporu |

Türkçe/İngilizce ve açık/koyu tema kenar çubuğundan değişir.

| Genel bakış | Windows araçları |
|---|---|
| ![Uzak bilgisayarın genel bakışı](docs/images/genel-bakis.png) | ![Windows araçları](docs/images/windows-araclari.png) |
| **Hazır komutlar** | **Yetkili hesaplar** |
| ![Hazır komutlar](docs/images/hazir-komutlar.png) | ![Yetkili hesaplar](docs/images/yetkili-hesaplar.png) |
| **Dosyalar** | **Kaynak İzleyicisi** |
| ![Uzak bilgisayarın C sürücüsü](docs/images/dosyalar.png) | ![İşlemci, bellek, disk ve ağ grafikleri](docs/images/kaynak-izleyicisi.png) |
| **Bilgisayar ilkeleri** | **Çift tıklayınca açılan ayrıntılar** |
| ![Uzak bilgisayara uygulanan ilkeler](docs/images/ilkeler.png) | ![Bir aygıtın bütün değerleri, seçilip kopyalanabilir](docs/images/ayrintilar.png) |
| **Programlar** | **Görev yöneticisi** |
| ![Uzak bilgisayardaki programlar](docs/images/uygulama-listesi.png) | ![Uzak bilgisayardaki işlemler](docs/images/islemler.png) |

## Güvenlik yaklaşımı

- **BerAdmin'in kendisi yalnız sabit komut çalıştırır.** [Katalogdaki](src/BerAdmin.Core/Toolbox.cs) komutlar System32 içindeki tam yoluyla çalışır; içlerine yalnız doğrulanmış hedef adı veya adresi yazılır.
- **Hangi bilgisayarda olduğunuz hep görünür.** Bağlıyken üstteki çubuk bilgisayarı, adresini ve hesabı gösterir. Ayar değiştiren her komut, hangi bilgisayarda ve hangi hesapla çalışacağını yazarak sorar.
- **Serbest komut ayrı pencerededir.** PowerShell ve CMD düğmeleri hedefe bağlı bir pencere açar; BerAdmin yazdıklarınızı görmez ve kaydetmez. Oturum bitince pencere de kapanır; komutunuz yanlışlıkla kendi bilgisayarınızda çalışmaz.
- **Şifreler şifreli saklanır** ve yalnız Windows'un oturum açma işlevlerine verilir; PsExec'in veya başka bir programın komut satırına yazılmaz.
- **Uzak işlemler özel ağla sınırlıdır.** Girilen ad tek bir özel adrese çözülmezse bağlanılmaz. Ad sonradan başka bir adrese dönerse yeni komut çalışmaz.
- **PsExec yalnız Microsoft imzasıyla çalışır.** Dosya her bağlantıdan önce denetlenir; değiştirilmiş veya başka bir program çalıştırılmaz.
- **Dosyalarda silme ve üzerine yazma sorulur.** `Windows`, `Program Files`, `Users` gibi klasörlerin kendisi silinmez ve yeniden adlandırılmaz. Bir belgeyi açınca salt okunur bir kopyası açılır; programlar çalıştırılmaz.
- **Hedefte dosya bırakmaz.** Yanıt için `Windows\Temp` klasörüne yazılan dosya okunduktan sonra silinir. Durdurduğunuz komut hedefte de sonlandırılır.
- **Uzak Kayıt Defteri hizmeti istenince başlar.** Kayıt Defteri'ni açtığınızda hedefte bu Windows hizmeti (Remote Registry) başlatılır; başlangıç türü eskisi gibi kalır. Hizmet, Windows onu durdurana veya hedef yeniden başlatılana kadar çalışır.
- **İşlemlerde gerekirse hedefin SYSTEM hesabı kullanılır.** Seçtiğiniz yönetici hesabının başka kullanıcıların işlemlerine erişme hakkı kaldırılmışsa BerAdmin işlem listesini okumak ve seçtiğiniz işlemi sonlandırmak için PsExec'in `-s` seçeneğini kullanır ve bunu sayfada yazar. Bilgisayarın kendi Kerberos biletlerini gösteren ve temizleyen iki hazır komut da hesap yetmezse aynı yolu kullanır. Başka hiçbir işlev SYSTEM ile çalışmaz.
- **Kurumun kuralları aşılmaz.** Güvenlik duvarı kuralı açılmaz, ilke veya antivirüs atlatılmaz. Bir Windows aracı bu bilgisayarda size yasaksa seçtiğiniz hesapla açılması denenir; ilke o hesaba da izin vermiyorsa açılmaz ve nedeni yazar.
- **Oturum kaydı yalnız bellekte tutulur.** Siz kaydetmedikçe diske yazılmaz. Rapor komut çıktılarını içerir; paylaşmadan önce gözden geçirin.

## Bu sürümün sınırları

Aynı anda tek hedefle çalışır. Aygıt Yöneticisi, Disk Yönetimi, Görev Zamanlayıcı ve Güvenlik Duvarı'nın Windows'taki kendi pencereleri başka bilgisayara yönlendirilemez; BerAdmin onların yerine uzak bilgisayardan okunan listeleri gösterir ve bu listelerden ayar değiştirilmez. İlke listeleri uygulanan ilkeleri gösterir; GPO düzenlemez. Toplu dağıtım veya otomatik onarım yoktur. Hangi işlevlerin nerede denendiği ve hangilerinin gerçek bir etki alanında denenmediği [sürüm notlarında](docs/1.4.1.md) yazar.

## Geliştirme

    dotnet build BerAdmin.slnx -c Release
    dotnet run --project tests/BerAdmin.Tests -c Release --no-build
    dotnet run --project tests/BerAdmin.UiChecks -c Release --no-build -- screenshots   # yalnız Windows
    pwsh -NoProfile -File tools/Build-Release.ps1                                       # Windows ve Inno Setup 6

GitHub Actions her değişiklikte derlemeyi, testleri ve kurulum paketini Windows Server ile Windows 11 üzerinde dener. `BerAdmin.Desktop.csproj` içindeki sürüm numarası artırılıp `main` dalına birleştirildiğinde yeni sürüm kendiliğinden yayımlanır; notları `docs/<sürüm>.md` dosyasından gelir.

## Lisans

BerAdmin [MIT lisansıyla](LICENSE) dağıtılır. Paketle gelen .NET çalışma zamanının lisansları kurulum klasöründeki `licenses` dizinindedir.
