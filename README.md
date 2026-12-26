# BerAdmin

**Windows yöneticileri ve destek ekipleri için masaüstü uygulaması.** Hazır komutlar, yerleşik Windows araçları ve uzak bilgisayar desteği tek pencerede. Hedef bilgisayara ajan kurulmaz.

[Tanıtım sayfası](docs/index.html) ([görüntüsü](docs/images/tanitim-sayfasi.png)) · [Doğrulama durumu](docs/0.2.0.md) · [Sürümler](https://github.com/BerkayAtag/BerAdmin/releases)

![Genel bakış](docs/images/genel-bakis.png)

## Neler hazır geliyor

| Sayfa | İçerik |
|---|---|
| Genel bakış | Bu bilgisayarın sürümü, çalışma süresi, bellek, disk ve bekleyen yeniden başlatma uyarıları |
| Uzak bilgisayar | Bilgisayar Yönetimi, Servisler, Olay Görüntüleyicisi, C$/D$, RDP, Uzaktan Yardım; ping, rota, DNS, port ve oturum testleri; 13 bölümlü salt okunur envanter |
| Hazır komutlar | Ağ, sistem, kimlik/GPO, onarım, güvenlik ve SCCM/Intune komutları; 6 sık sorun akışı (uzak testlerle birlikte 37 komut) |
| Windows araçları | 18 yerleşik yönetim aracı |
| Oturum kaydı | Çalıştırılanların destek kaydına eklenebilecek metin raporu |

Türkçe/İngilizce ve açık/koyu tema kenar çubuğundan değişir.

| Hazır komutlar | Uzak bilgisayar |
|---|---|
| ![Hazır komutlar](docs/images/hazir-komutlar.png) | ![Uzak bilgisayar](docs/images/uzak-bilgisayar.png) |
| **Windows araçları** | **Koyu tema** |
| ![Windows araçları](docs/images/windows-araclari.png) | ![Koyu tema](docs/images/hazir-komutlar-koyu.png) |

## Çalıştırma

1. **Actions** sekmesinde son başarılı `Windows CI` çalışmasından `BerAdmin-0.2.0-win-x64-unsigned` paketini indirin.
2. Tüm dosyaları aynı klasöre açın ve `BerAdmin.Desktop.exe` dosyasını çalıştırın. Windows 11 x64 gerekir; .NET kurulumu gerekmez.
3. Paket **imzasızdır**. Uygulama Denetimi (App Control) açık bilgisayarlar onu engeller; güvenlik ilkesini değiştirmeden, izinli bir test bilgisayarında deneyin.

## Güvenlik yaklaşımı

- Serbest komut kutusu yoktur. Yalnız [katalogdaki](src/BerAdmin.Core/Toolbox.cs) sabit komutlar, System32 içindeki tam yoluyla çalışır. İçlerine yalnız doğrulanmış hedef adı yazılır.
- Ayar değiştiren veya yönetici isteyen komutlar önce onay sorar; yönetici yetkisi Windows UAC ile alınır ve sonuç ayrı yönetici penceresinde görünür.
- Uzak işlemler yetki onayı ister ve özel ağ adresleriyle sınırlıdır: girilen ad tek bir özel adrese çözülmezse hiçbir komut çalışmaz. Ping, rota ve port testleri doğrulanan adrese gider; DNS sorgusu, oturum listesi ve konsol geçişleri Windows kimlik doğrulaması için adı kullanır. Parola saklanmaz, güvenlik duvarı kuralı açılmaz.
- Oturum kaydı yalnız bellekte tutulur; siz kaydetmedikçe diske yazılmaz. Rapor, komut çıktılarını içerir: paylaşmadan önce gözden geçirin.

## Ağ ve izin özeti

| Özellik | Gereksinim |
|---|---|
| SMB bağlantı denetimi, C$ / D$ | TCP 445; paylaşımın açık ve hesabın yetkili olması gerekir. TCP sonucu paylaşım iznini doğrulamaz. |
| RDP | Varsayılan TCP 3389, yapılandırmaya göre UDP 3389; hedefte RDP ve oturum açma izni gerekiyor. |
| Bilgisayar Yönetimi / Servisler | Hedefteki MMC eklentisine göre RPC ve ilgili güvenlik duvarı kuralları: TCP 135 + atanmış dinamik RPC portları, bazı iş yüklerinde SMB 445. Tüm port aralığını açmak yerine kapsamı yönetim kaynaklarına ve ilgili servis kurallarına dar tutun. |
| Uzaktan Yardım teklifi | Hedefte "Uzaktan Yardım Sun" grup ilkesi, yardımcı listesinde hesabınız ve ilgili güvenlik duvarı istisnaları. |
| Envanter | TCP 5986; WinRM HTTPS, güvenilen ve adla eşleşen sertifika, Kerberos ve ilgili CIM/RSoP izinleri. |

[Ağ ve izinler (Microsoft)](https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/service-overview-and-network-port-requirements) · [Envanter önkoşulları](docs/Envanter-onkosullari.md) · [Test ve dağıtım durumu](docs/0.1.0-preview.1.md)

## Bu sürümün sınırları

Tek hedef. Toplu dağıtım, uzaktan serbest komut veya otomatik onarım yok. WinRM/Kerberos envanteri ile uzak MMC, SMB, RDP ve Uzaktan Yardım kabulü yetkili bir alan hedefinde ayrıca doğrulanmalıdır.

## Geliştirme

    dotnet build BerAdmin.slnx -c Release
    dotnet run --project tests/BerAdmin.Tests -c Release --no-build
    dotnet run --project tests/BerAdmin.UiChecks -c Release --no-build -- screenshots   # yalnız Windows
    pwsh -NoProfile -File tests/Test-DesktopResources.ps1

GitHub Actions her gönderimde derlemeyi, testleri, pencere denetimlerini ve paketlemeyi Windows üzerinde çalıştırır.
