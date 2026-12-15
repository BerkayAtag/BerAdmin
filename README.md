# BerAdmin

[Tanıtım sayfası (HTML)](docs/index.html) · [Sürümler](https://github.com/BerkayAtag/BerAdmin/releases) · [Doğrulama durumu](docs/0.1.0-preview.1.md)


**Windows sistem yönetimi için tek hedefli çalışma alanı.**  
Yetkili olduğunuz cihaz için yerleşik Windows konsollarına geçin, bağlantıyı ayırt edin ve salt okunur envanteri tek yerden inceleyin. Hedefte BerAdmin ajanı gerekmez; işlemler Windows kimliğiniz ve kurum politikalarınızla sınırlandırılır.

| Windows konsolları | Salt okunur teşhis | Yerel PowerShell |
|---|---|---|
| Bilgisayar Yönetimi, Servisler, C$/D$, RDP | TCP 445 kontrolü, donanım/işletim sistemi, servisler, süreçler, uygulamalar, oturumlar ve seçili tanılama görünümleri | İşletim sistemi, bellek, disk, Windows Update / ConfigMgr / BigFix servis durumlarını özetleyen bağımsız sağlık betiği |

## Başlayın

1. Windows 11 x64 ve **.NET 10 Desktop Runtime** kullanın. Kaynaktan derlemek için .NET 10 SDK gerekir.
2. Taşınabilir x64 ön sürümü yalnızca izinli test ortamında değerlendirin. ZIP, .NET Desktop Runtime içeren imzasız bir adaydır.
3. Kendi yönetim kapsamınızdaki cihazın FQDN’ini girin. Okumalar ve konsol geçişlerinde IP girerseniz doğrulanabilir DNS adı gerekir. Hedef onayını verin.
4. Bir Windows konsolu seçin ya da salt okunur envanteri isteyin. Konsolun açılması, hedef erişiminin başarılı olduğu anlamına gelmez.

**Windows PowerShell politikaları değişmez.** Yönetilen cihazınız betik veya uygulama çalıştırmayı engelliyorsa BT onaylı dağıtım/imza kanalını kullanın. BerAdmin ayrıcalık yükseltmez, parola saklamaz ve erişim kuralı açmaz.

### Yerel sağlık betiği

Windows'ta kurum tarafından izin verilen PowerShell 7 oturumundan çalıştırın:

    pwsh -NoProfile -File scripts/Get-EndpointHealth.ps1 -AsJson

Bu betik **çalıştığı cihazı** okur, bağlantı kurmaz ve ayar değiştirmez. Kapalı veya eksik bir servis tek başına arıza kanıtı değildir.

## Ağ ve izin özeti

| Özellik | Gereksinim |
|---|---|
| SMB bağlantı denetimi, C$ / D$ | TCP 445; paylaşımın açık ve hesabın yetkili olması gerekir. TCP sonucu paylaşım iznini doğrulamaz. |
| RDP | Varsayılan TCP 3389, yapılandırmaya göre UDP 3389; hedefte RDP ve oturum açma izni gerekiyor. |
| Bilgisayar Yönetimi / Servisler | Hedefteki MMC eklentisine göre RPC ve ilgili güvenlik duvarı kuralları: TCP 135 + atanmış dinamik RPC portları, bazı iş yüklerinde SMB 445. Tüm port aralığını açmak yerine kapsamı yönetim kaynaklarına ve ilgili servis kurallarına dar tutun. |
| Envanter | TCP 5986; WinRM HTTPS, güvenilen ve adla eşleşen sertifika, Kerberos ve ilgili CIM/RSoP izinleri. |

[Ağ ve izinler (Microsoft)](https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/service-overview-and-network-port-requirements) · [Envanter önkoşulları](docs/Envanter-onkosullari.md) · [Test ve dağıtım durumu](docs/0.1.0-preview.1.md)

## Bu sürümün sınırları

Tek hedef, işletim sisteminin yerleşik araçları ve salt okunur betikler. Toplu dağıtım, uzaktan serbest komut yürütme veya otomatik onarım yok. WinRM/Kerberos ve MMC kabulü ayrıca yetkili bir hedefte doğrulanmalıdır.

## Geliştirme

    dotnet build BerAdmin.slnx -c Release
    dotnet run --project tests/BerAdmin.Tests -c Release --no-build
    pwsh -NoProfile -File tests/Test-EndpointHealth.ps1

Açık/koyu tema ve Türkçe/İngilizce seçenekleri oturum boyunca geçerlidir.
