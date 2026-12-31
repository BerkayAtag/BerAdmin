# BerAdmin

**Windows yöneticileri ve destek ekipleri için masaüstü uygulaması.** Hazır komutlar, Windows'un yönetim araçları ve uzak bilgisayar desteği tek pencerede; isterseniz her aracı ayrı pencereye alırsınız. Hedef bilgisayara ajan kurulmaz.

### [⬇ BerAdmin'i indir (Windows 11, x64)](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-Setup.exe)

[Kurulumsuz paket (ZIP)](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-portable-x64.zip) · [Tanıtım sayfası](docs/TANITIM.md) · [Tüm sürümler](https://github.com/BerkayAtag/BerAdmin/releases) · [Neler doğrulandı](docs/1.8.0.md)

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
4. O bilgisayarın sayfaları açılır: **Genel bakış**, **Windows araçları**, **Hazır komutlar**; üstteki çubukta **PowerShell**, **ISE** (betik ekranı), **CMD**, **Dosyalar** ve **Uzak Masaüstü**. Hepsi uzak bilgisayarda, seçtiğiniz hesapla çalışır.
5. Her şey aynı pencerede açılır, **Geri** düğmesi önceki sayfaya döndürür. Açılan ekranın sağ üstündeki kare simge (**Ayrı pencereye al**) onu kendi penceresine taşır; böylece birkaçını yan yana kullanabilirsiniz.

Önünüzdeki bilgisayar için hesabı seçip aynı sayfadaki **Bu bilgisayarda çalış** düğmesine basın. PowerShell, CMD, Dosyalar ve bütün araçlar bu bilgisayarda da seçtiğiniz hesapla çalışır. Yönetici hesabında Windows bir kez izin penceresi açar; **Evet**'i seçin. PsExec gerekmez. [Ayrıntılar](docs/Oturum-ve-gecis.md#bu-bilgisayarda-çalışma)

Hesap seçmezseniz BerAdmin, onu açan Windows hesabının yetkilerini kullanır.

Hedef, bulunduğunuz yerel ağda veya VPN üzerinden erişilen bir özel ağda olmalıdır. İnternetteki genel IP adresleri kabul edilmez.

| Ne yapmak istiyorsunuz | Hedef bilgisayarda gereken |
|---|---|
| Bağlanma, genel bakış, hazır komutlar, Uzak Masaüstü ve Uzaktan Yardım dışındaki bütün araçlar, PowerShell, CMD | Hesap yerel yönetici, yönetim paylaşımları açık; TCP 445. WinRM gerekmez. |
| Bir araçta **Windows'un kendi penceresinde aç** düğmesi (isteğe bağlı) | Hesap yerel yönetici; [uzaktan yönetim](https://learn.microsoft.com/windows-server/administration/server-core/server-core-manage#managing-with-microsoft-management-console) güvenlik duvarı kural grupları açık (olay günlüğü, hizmet, WMI) |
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
| Genel bakış | Bağlı bilgisayarın Windows sürümü, oturumu açık kullanıcısı, çalışma süresi, belleği, diskleri, modeli ve seri numarası; dikkat isteyenler ve 9 sık sorun akışı |
| Windows araçları | 21 araç, sayfanın içinde veya ayrı pencerede: **Bilgisayar Yönetimi**, **Hizmetler**, **Olay Görüntüleyicisi**, **Kayıt Defteri**, **Yerel kullanıcılar ve gruplar**, **Dosyalar**, grafikli **Kaynak İzleyicisi**, **Grup İlkesi** ve ötekiler. Hizmetleri, görevleri, kullanıcıları ve kayıt defterini buradan değiştirebilirsiniz. Listede bir satıra çift tıklayınca bütün değerleri seçilip kopyalanabilen bir tablo açılır. |
| PowerShell ISE | Betik ekranı: renkli düzenleyicide yazın, `.ps1` açın, kaydedin; **F5** ile bağlı bilgisayarda, seçtiğiniz hesapla çalıştırın. Çıktı, betik çalışırken renkleriyle gelir. [Ayrıntılar](docs/Oturum-ve-gecis.md#powershell-betikleri-ise) |
| Hazır komutlar | Ağ, sistem, disk, kimlik ve GPO, onarım, güvenlik, SCCM / Intune için 62 komut: Chkdsk ile tarama ve onarım, disk sağlığı, mavi ekran kayıtları, güncelleme sıfırlama, SFC, DISM ve ötekiler. Çıktı listenin yanında görünür. |
| Yetkili hesaplar | Şifreli saklanan, adını sizin verdiğiniz yönetici hesapları |
| Oturum kaydı | Çalıştırılanların destek kaydına eklenebilecek metin raporu |

Dil ve açık/koyu tema, kenar çubuğunun altındaki iki düğmeyle değişir.

| Genel bakış | Windows araçları |
|---|---|
| ![Uzak bilgisayarın genel bakışı](docs/images/genel-bakis.png) | ![Windows araçları](docs/images/windows-araclari.png) |
| **Bilgisayar Yönetimi** | **Kayıt Defteri** |
| ![Uzak bilgisayarın Bilgisayar Yönetimi ekranı](docs/images/bilgisayar-yonetimi.png) | ![Uzak bilgisayarın kayıt defteri](docs/images/kayit-defteri.png) |
| **Hizmetler** | **Olay Görüntüleyicisi** |
| ![Uzak bilgisayarın hizmetleri ve düğmeleri](docs/images/hizmetler.png) | ![Uzak bilgisayarın olay günlükleri](docs/images/olaylar.png) |
| **PowerShell** | **Hazır komut** |
| ![Uzak bilgisayara bağlı PowerShell](docs/images/powershell.png) | ![Uzak bilgisayarda çalışan komut ve çıktısı](docs/images/hazir-komut.png) |
| **PowerShell ISE** | **PowerShell ISE, koyu tema** |
| ![Uzak bilgisayarda çalışan betik ve çıktısı](docs/images/powershell-ise.png) | ![Betik ekranı koyu temada](docs/images/powershell-ise-koyu.png) |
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
- **Hangi bilgisayarda olduğunuz hep görünür.** Sayfaların ve ayrı pencerelerin üstünde bilgisayarın adı, adresi ve hesap yazar. Ayar değiştiren her komut ve bir şeyi durduran, silen veya kapatan her düğme hangi bilgisayarda çalışacağını yazarak sorar.
- **Serbest komut yalnız PowerShell, CMD ve betik (ISE) ekranındadır.** Bu ekranlar hedefe bağlıdır; yazdıklarınız hedefe iletilir, kaydedilmez. Oturum bitince ekran da kapanır; komutunuz yanlışlıkla kendi bilgisayarınızda çalışmaz. Oturum kaydına betiğin adı ve çıktısı girer, metni girmez.
- **Şifreler şifreli saklanır** ve yalnız Windows'un oturum açma işlevlerine verilir; PsExec'in veya başka bir programın komut satırına yazılmaz. Yerel bir kullanıcıya verdiğiniz yeni parola da doğrudan Windows'a iletilir, oturum kaydına yazılmaz.
- **Uzak işlemler özel ağla sınırlıdır.** Girilen ad tek bir özel adrese çözülmezse bağlanılmaz. Ad sonradan başka bir adrese dönerse yeni komut çalışmaz.
- **PsExec yalnız Microsoft imzasıyla çalışır.** Dosya her bağlantıdan önce denetlenir; değiştirilmiş veya başka bir program çalıştırılmaz.
- **Dosyalarda silme ve üzerine yazma sorulur.** `Windows`, `Program Files`, `Users` gibi klasörlerin kendisi silinmez ve yeniden adlandırılmaz. Bir belgeyi açınca salt okunur bir kopyası açılır; programlar çalıştırılmaz.
- **Hedefte dosya bırakmaz.** Yanıt için `Windows\Temp` klasörüne yazılan dosya okunduktan sonra silinir. Betiğiniz de oraya yazılır ve çalışmaya başlamadan önce silinir. Durdurduğunuz komut hedefte de sonlandırılır.
- **Uzak Kayıt Defteri hizmeti istenince başlar.** Kayıt Defteri'ni açtığınızda hedefte bu Windows hizmeti (Remote Registry) başlatılır; başlangıç türü eskisi gibi kalır. Hizmet, Windows onu durdurana veya hedef yeniden başlatılana kadar çalışır.
- **İşlemlerde gerekirse hedefin SYSTEM hesabı kullanılır.** Seçtiğiniz yönetici hesabının başka kullanıcıların işlemlerine erişme hakkı kaldırılmışsa BerAdmin işlem listesini okumak ve seçtiğiniz işlemi sonlandırmak için PsExec'in `-s` seçeneğini kullanır ve bunu sayfada yazar. Bilgisayarın kendi Kerberos biletlerini gösteren ve temizleyen iki hazır komut da hesap yetmezse aynı yolu kullanır. Bu bilgisayarda aynı iş, Windows'un görev zamanlayıcısında bir kez çalışıp silinen bir görevle yapılır. Başka hiçbir işlev SYSTEM ile çalışmaz.
- **Bu bilgisayarda da yetkiyi Windows verir.** Seçtiğiniz hesabın yönetici yetkisi yalnız Windows'un kendi izin penceresinden (UAC) alınır; pencere atlanmaz. O hesapla çalışan gizli parça yalnız sizin açtığınız BerAdmin'le konuşur ve onunla birlikte kapanır.
- **Kurumun kuralları aşılmaz.** Güvenlik duvarı kuralı açılmaz, ilke veya antivirüs atlatılmaz. Bir Windows aracı bu bilgisayarda size yasaksa seçtiğiniz hesapla açılması denenir; ilke o hesaba da izin vermiyorsa açılmaz ve nedeni yazar.
- **Oturum kaydı yalnız bellekte tutulur.** Siz kaydetmedikçe diske yazılmaz. Rapor komut çıktılarını içerir; paylaşmadan önce gözden geçirin.

## Bu sürümün sınırları

Aynı anda tek hedefe bağlanır; ayrı pencereye aldığınız PowerShell, CMD ve Uzak Masaüstü siz kapatana kadar eski hedefte açık kalır. BerAdmin destek işlerinde en çok gerekenleri yapar, Windows'un konsollarının yaptığı her şeyi değil: program kaldırmaz, kullanıcı oluşturmaz veya silmez, disk bölümlemez, GPO düzenlemez. Windows'un başka bilgisayara bağlanabilen bir konsolu varsa araçta **Windows'un kendi penceresinde aç** düğmesi bulunur. Uzaktan Yardım yalnız Windows'un kendi penceresinde açılır. Toplu dağıtım veya otomatik onarım yoktur. Hangi işlevlerin nerede denendiği ve hangilerinin gerçek bir etki alanında denenmediği [sürüm notlarında](docs/1.8.0.md) yazar.

## Geliştirme

    dotnet build BerAdmin.slnx -c Release
    dotnet run --project tests/BerAdmin.Tests -c Release --no-build
    dotnet run --project tests/BerAdmin.UiChecks -c Release --no-build -- screenshots   # yalnız Windows
    pwsh -NoProfile -File tools/Build-Release.ps1                                       # Windows ve Inno Setup 6

GitHub Actions her değişiklikte derlemeyi, testleri ve kurulum paketini Windows Server ile Windows 11 üzerinde dener. `BerAdmin.Desktop.csproj` içindeki sürüm numarası artırılıp `main` dalına birleştirildiğinde yeni sürüm kendiliğinden yayımlanır; notları `docs/<sürüm>.md` dosyasından gelir.

## Lisans

BerAdmin [MIT lisansıyla](LICENSE) dağıtılır. Paketle gelen .NET çalışma zamanının ve [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) düzenleyicisinin lisansları kurulum klasöründeki `licenses` dizinindedir.
