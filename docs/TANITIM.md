<div align="center">

# Destek için gereken her şey tek pencerede

**BerAdmin**, Windows yöneticilerine hazır komutlar, yerleşik yönetim araçları ve uzak bilgisayar desteğini bir arada sunar.<br>
Hedef bilgisayara ajan kurulmaz.

`Windows 11` · `Ajansız` · `Türkçe / English` · `Açık ve koyu tema`

### [⬇ Windows için indir](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-Setup.exe)

[**Özellikler**](#neler-hazır-geliyor) · [**Ekranlar**](#ekranlar) · [**Güvenlik**](#yönetim-ilkeleriniz-değişmez) · [**Kurulum**](#kurulum)

![BerAdmin genel bakış ekranı: bilgisayar bilgisi, uyarılar, diskler ve sık sorun kısayolları](images/genel-bakis.png)

</div>

## Neler hazır geliyor

Komutları aramanız ya da ezberlemeniz gerekmez.

| | |
|---|---|
| **37 hazır komut** | Ağ, sistem, kimlik ve GPO, onarım, güvenlik, SCCM / Intune. Çıktı uygulamada görünür, tek tıkla kopyalanır. |
| **6 hazır çözüm akışı** | Ağ yok, bilgisayar yavaş, yazıcı kuyruğu, grup ilkesi, bozuk Windows dosyaları, yönetim istemcisi. |
| **18 Windows aracı** | Olay Görüntüleyicisi, Aygıt ve Disk Yönetimi, Hizmetler, Kayıt Defteri ve diğerleri. |
| **Uzak bilgisayar** | Bilgisayar Yönetimi, Servisler, Olay Görüntüleyicisi, C$ / D$, Uzak Masaüstü, Uzaktan Yardım, **uzak PowerShell ve CMD**, hedefteki **kurulu uygulamaların listesi**; ping, rota, DNS, port testleri. Kısa ad, tam ad ya da özel IP yazmanız yeter. |
| **Salt okunur envanter** | 13 bölüm: donanım, servisler, süreçler, uygulamalar, oturumlar, olaylar, BitLocker, güncellemeler, görevler, GPO. |
| **Genel bakış ve rapor** | Disk, bellek ve bekleyen yeniden başlatma uyarıları. Oturumda yaptıklarınız destek kaydına eklenecek rapora dönüşür. |

## Sık karşılaşılan sorunlar

Bir sorun seçin, adımlar sırayla gelsin.

`Ağa erişemiyor` `Bilgisayar yavaş` `Yazıcı kuyruğu takıldı` `Grup ilkesi uygulanmıyor` `Windows dosyaları bozuk` `SCCM / Intune istemcisi`

## Ekranlar

Görüntüler uygulamanın kendisinden, GitHub'ın Windows test makinesinde alındı. Uygulama listesindeki kayıtlar örnektir.

| Hazır komutlar | Uzak bilgisayar |
|:---:|:---:|
| ![Hazır komutlar ve komut çıktısı](images/hazir-komutlar.png) | ![Uzak bilgisayar ekranı: hedef, konsollar ve hızlı testler](images/uzak-bilgisayar.png) |
| **Hedefteki kurulu uygulamalar** | **Windows araçları** |
| ![Hedefteki kurulu uygulamalar: ad, sürüm, yayımcı, kurulum tarihi, boyut](images/uygulama-listesi.png) | ![Windows araçları ekranı](images/windows-araclari.png) |

## Yönetim ilkeleriniz değişmez

- **Serbest komut ayrı pencerede:** BerAdmin'in kendisi yalnız sabit komut çalıştırır. İstediğiniz komutu, hedefe bağlı PowerShell ya da CMD penceresine yazarsınız; BerAdmin onu görmez ve kaydetmez.
- **PsExec Microsoft'tan gelir:** Uzak komut pencereleri ve uygulama listesi Microsoft'un PsExec aracını kullanır. BerAdmin onu ilk kullanımda onayınızla indirir ve her seferinde Microsoft imzasını denetler.
- **Önce onay:** Ayar değiştiren ya da yönetici isteyen komutlar sorar. Yönetici yetkisi Windows'un UAC penceresinden alınır.
- **Parola saklanmaz:** Mevcut Windows kimliğiniz kullanılır. Güvenlik duvarı kuralı açılmaz; uzak işlemler özel ağ adresleriyle sınırlıdır.

## Kurulum

1. [**BerAdmin-Setup.exe**](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-Setup.exe) dosyasını indirip çalıştırın. .NET kurmanız gerekmez.
2. Başlat menüsünden **BerAdmin**'i açın.
3. **Uzak bilgisayar** sayfasında bilgisayarın adını yazın, yetki kutusunu işaretleyin ve açmak istediğiniz konsolu ya da komut penceresini seçin.

Kurulum istemiyorsanız [taşınabilir paketi](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-portable-x64.zip) kullanın.

> [!NOTE]
> Paket henüz dijital olarak imzalı değildir. SmartScreen uyarı gösterebilir; Akıllı Uygulama Denetimi ya da kurumsal Uygulama Denetimi (App Control) açık bilgisayarlar uygulamayı engeller. Ayrıntılar ve uzak bilgisayarda gereken ayarlar [proje sayfasında](../README.md#kurulum).

---

<div align="center">

BerAdmin 1.1.0 · Berkay Atağ · [MIT lisansı](../LICENSE) · [Proje sayfasına dön](../README.md)

</div>
