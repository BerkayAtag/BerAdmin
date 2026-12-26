# BerAdmin

**Windows yöneticileri ve destek ekipleri için masaüstü uygulaması.** Hazır komutlar, yerleşik Windows araçları ve uzak bilgisayar desteği tek pencerede. Hedef bilgisayara ajan kurulmaz.

### [⬇ BerAdmin'i indir (Windows 11, x64)](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-Setup.exe)

[Kurulumsuz paket (ZIP)](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-portable-x64.zip) · [Tanıtım sayfası](docs/TANITIM.md) · [Tüm sürümler](https://github.com/BerkayAtag/BerAdmin/releases) · [Neler doğrulandı](docs/1.1.0.md)

![Genel bakış](docs/images/genel-bakis.png)

## Kurulum

1. `BerAdmin-Setup.exe` dosyasını indirip çalıştırın. .NET kurmanız gerekmez.
2. "Tüm kullanıcılar için" kurulum yönetici izni ister. Yönetici izniniz yoksa "Yalnız benim için" seçeneğini kullanın.
3. Başlat menüsünden **BerAdmin**'i açın.

**Kurulum dosyası henüz dijital olarak imzalı değildir.**

- Microsoft Defender SmartScreen "Windows kişisel bilgisayarınızı korudu" uyarısını gösterebilir. Dosyayı buradan indirdiğinizden eminseniz **Ek bilgi → Yine de çalıştır** ile devam edin. Dosyanın özetini sürüm sayfasındaki `SHA256SUMS.txt` ile karşılaştırabilirsiniz.
- Akıllı Uygulama Denetimi veya kurumunuzun Uygulama Denetimi (App Control) açıksa Windows imzasız uygulamayı engeller. BerAdmin bunu aşmaz; güvenlik ayarınızı kapatmak yerine imzalı sürümü bekleyin.
- Kurulumsuz paketi kullanacaksanız ZIP'i açmadan önce **Özellikler → Engellemeyi kaldır** seçeneğini işaretleyin. Yoksa Windows, envanterin PowerShell betiğini durdurur.

## Uzak bilgisayara destek verme

1. **Uzak bilgisayar** sayfasını açın.
2. Bilgisayarın kısa adını (`PC-0142`), tam adını (`pc-0142.kurum.local`) veya özel IP adresini yazın ve yetki kutusunu işaretleyin.
3. Konsolu, PowerShell veya CMD penceresini, hızlı testi ya da envanter bölümünü seçin.

BerAdmin, onu açan Windows hesabının yetkilerini kullanır ve parola sormaz. Ayrı bir yönetici hesabınız varsa BerAdmin simgesine **Shift + sağ tık** yapıp **Farklı kullanıcı olarak çalıştır**'ı seçin.

Hedef, bulunduğunuz yerel ağda veya VPN üzerinden erişilen bir özel ağda olmalıdır. İnternetteki genel IP adresleri kabul edilmez.

| Ne açmak istiyorsunuz | Hedef bilgisayarda gereken |
|---|---|
| Uzak Masaüstü | Uzak Masaüstü açık, hesabınızın oturum açma izni var; TCP 3389 |
| C$ / D$ | Yönetim paylaşımları açık, hesabınız yerel yönetici; TCP 445 |
| Bilgisayar Yönetimi, Servisler, Olay Görüntüleyicisi | Hesabınız yerel yönetici; [Remote Event Log Management ve Remote Service Management](https://learn.microsoft.com/windows-server/administration/server-core/server-core-manage#managing-with-microsoft-management-console) güvenlik duvarı kural grupları açık |
| PowerShell, CMD | WinRM açık (Windows Server'da açık gelir; Windows 11'de `Enable-PSRemoting` veya Grup İlkesi ile açılır), hesabınız yerel yönetici; TCP 5986 (HTTPS) veya 5985. Hedefi IP yerine adıyla yazın. |
| Uzaktan Yardım | "Uzaktan Yardım Sun" grup ilkesi ve yardımcı listesinde hesabınız |
| Salt okunur envanter | Etki alanı üyesi bilgisayar, WinRM açık; TCP 5986 (HTTPS) veya 5985. Hedefi tam adıyla yazın. |

Envanter önce 5986'yı dener. Orada dinleyen yoksa Windows'un varsayılan yönetim portu 5985'i kullanır. İki portta da kimlik doğrulama ve trafik şifrelemesi Kerberos'ladır. Ayrıntılar [envanter önkoşullarında](docs/Envanter-onkosullari.md).

## Neler hazır geliyor

| Sayfa | İçerik |
|---|---|
| Genel bakış | Bu bilgisayarın sürümü, çalışma süresi, bellek, disk ve bekleyen yeniden başlatma uyarıları |
| Uzak bilgisayar | Bilgisayar Yönetimi, Servisler, Olay Görüntüleyicisi, C$ / D$, Uzak Masaüstü, Uzaktan Yardım; hedefte istediğiniz komutu yazabileceğiniz PowerShell ve CMD penceresi; ping, rota, DNS, port ve oturum testleri; 13 bölümlü salt okunur envanter |
| Hazır komutlar | Ağ, sistem, kimlik ve GPO, onarım, güvenlik, SCCM / Intune komutları; 6 sık sorun akışı (uzak testlerle birlikte 37 komut) |
| Windows araçları | 18 yerleşik yönetim aracı |
| Oturum kaydı | Çalıştırılanların destek kaydına eklenebilecek metin raporu |

Türkçe/İngilizce ve açık/koyu tema kenar çubuğundan değişir.

| Hazır komutlar | Uzak bilgisayar |
|---|---|
| ![Hazır komutlar](docs/images/hazir-komutlar.png) | ![Uzak bilgisayar](docs/images/uzak-bilgisayar.png) |
| **Windows araçları** | **Koyu tema** |
| ![Windows araçları](docs/images/windows-araclari.png) | ![Koyu tema](docs/images/hazir-komutlar-koyu.png) |

## Güvenlik yaklaşımı

- **BerAdmin'in kendisi yalnız sabit komut çalıştırır.** [Katalogdaki](src/BerAdmin.Core/Toolbox.cs) komutlar System32 içindeki tam yoluyla çalışır; içlerine yalnız doğrulanmış hedef adı veya adresi yazılır.
- **Serbest komut ayrı pencerededir.** PowerShell ve CMD düğmeleri Windows'un kendi uzak oturumunu (`Enter-PSSession`, `winrs`) açar. Yazdıklarınız hedefte sizin yetkinizle çalışır; BerAdmin bunları görmez ve kaydetmez. Bağlantı yoksa pencere bunu söyler ve kapanır, komutunuz yanlışlıkla kendi bilgisayarınızda çalışmaz.
- **Önce onay ister.** Ayar değiştiren veya yönetici isteyen komutlar sorar. Yönetici yetkisi Windows UAC ile alınır ve sonuç ayrı yönetici penceresinde görünür.
- **Uzak işlemler özel ağla sınırlıdır.** Girilen ad tek bir özel adrese çözülmezse hiçbir şey çalışmaz.
- **Parola saklanmaz.** Güvenlik duvarı kuralı açılmaz, kurumun PowerShell ilkesi aşılmaz.
- **Oturum kaydı yalnız bellekte tutulur.** Siz kaydetmedikçe diske yazılmaz. Rapor komut çıktılarını içerir; paylaşmadan önce gözden geçirin.

## Bu sürümün sınırları

Aynı anda tek hedefle çalışır. Toplu dağıtım veya otomatik onarım yoktur. Hangi işlevlerin nerede denendiği ve hangilerinin gerçek bir etki alanında denenmediği [sürüm notlarında](docs/1.1.0.md) yazar.

## Geliştirme

    dotnet build BerAdmin.slnx -c Release
    dotnet run --project tests/BerAdmin.Tests -c Release --no-build
    dotnet run --project tests/BerAdmin.UiChecks -c Release --no-build -- screenshots   # yalnız Windows
    pwsh -NoProfile -File tools/Build-Release.ps1                                       # Windows ve Inno Setup 6

GitHub Actions her değişiklikte derlemeyi, testleri ve kurulum paketini Windows Server ile Windows 11 üzerinde dener. `BerAdmin.Desktop.csproj` içindeki sürüm numarası artırılıp `main` dalına birleştirildiğinde yeni sürüm kendiliğinden yayımlanır; notları `docs/<sürüm>.md` dosyasından gelir.

## Lisans

BerAdmin [MIT lisansıyla](LICENSE) dağıtılır. Paketle gelen .NET çalışma zamanının lisansları kurulum klasöründeki `licenses` dizinindedir.
