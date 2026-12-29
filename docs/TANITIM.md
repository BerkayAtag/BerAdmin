<div align="center">

# Destek için gereken her şey tek pencerede

**BerAdmin**, bilgisayarın adını ve yetkili hesabınızı seçince o bilgisayarın araçlarını, hazır komutlarını ve komut satırını açar.<br>
Hedef bilgisayara ajan kurulmaz.

`Windows 11` · `Ajansız` · `Türkçe / English` · `Açık ve koyu tema`

### [⬇ Windows için indir](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-Setup.exe)

[**Özellikler**](#neler-hazır-geliyor) · [**Ekranlar**](#ekranlar) · [**Güvenlik**](#yönetim-ilkeleriniz-değişmez) · [**Kurulum**](#kurulum)

![BerAdmin'in ilk sayfası: bilgisayar adı, yetkili hesap ve Bağlan düğmesi](images/uzak-bilgisayar.png)

</div>

## Neler hazır geliyor

Komutları aramanız ya da ezberlemeniz gerekmez.

| | |
|---|---|
| **Bilgisayarı ve hesabı seçin** | Kısa ad, tam ad ya da özel IP yazın, hesabı verdiğiniz adla seçin, **Bağlan**'a basın. Windows'a yönetici hesabıyla girmeniz gerekmez. |
| **Yetkili hesaplar** | Birden fazla yönetici hesabı tanımlayın. Şifreler Windows'un veri koruma özelliğiyle şifreli saklanır. |
| **24 Windows aracı** | Bilgisayar Yönetimi, Hizmetler, Olay Görüntüleyicisi, C$ ve ötekiler uzak bilgisayara bağlı açılır. Programlar, işlemler, aygıtlar, diskler, görevler, sertifikalar aranabilir listeler hâlinde gelir. |
| **33 hazır komut** | Ağ, sistem, kimlik ve GPO, onarım, güvenlik, SCCM / Intune. Uzak bilgisayarda çalışır, çıktısı uygulamada canlı görünür. |
| **PowerShell ve CMD** | Hedefe bağlı, istediğiniz komutu yazabileceğiniz ayrı pencere. |
| **Genel bakış ve rapor** | Disk, bellek ve bekleyen yeniden başlatma uyarıları, 6 sık sorun akışı. Oturumda yaptıklarınız destek kaydına eklenecek rapora dönüşür. |

## Sık karşılaşılan sorunlar

Bir sorun seçin, adımlar sırayla gelsin.

`Ağa erişemiyor` `Bilgisayar yavaş` `Yazıcı kuyruğu takıldı` `Grup ilkesi uygulanmıyor` `Windows dosyaları bozuk` `SCCM / Intune istemcisi`

## Ekranlar

Görüntüler uygulamanın kendisinden, GitHub'ın Windows test makinesinde alındı. Bilgisayar, hesap ve liste kayıtları örnektir.

| Genel bakış | Windows araçları |
|:---:|:---:|
| ![Uzak bilgisayarın durumu, uyarılar, diskler ve sık sorun kısayolları](images/genel-bakis.png) | ![Uzak bilgisayar için Windows araçları](images/windows-araclari.png) |
| **Hazır komutlar** | **Yetkili hesaplar** |
| ![Uzak bilgisayarda çalışan komut ve çıktısı](images/hazir-komutlar.png) | ![Yetkili hesap tanımlama ekranı](images/yetkili-hesaplar.png) |
| **Programlar** | **Görev Yöneticisi** |
| ![Uzak bilgisayardaki programlar: ad, sürüm, yayımcı, kurulum tarihi, boyut](images/uygulama-listesi.png) | ![Uzak bilgisayardaki işlemler: bellek, işlemci süresi, hesap](images/islemler.png) |

## Yönetim ilkeleriniz değişmez

- **Hangi bilgisayarda olduğunuz hep görünür:** Üstteki çubuk bilgisayarı, adresini ve hesabı gösterir. Ayar değiştiren her komut önce sorar.
- **Şifre açıkta durmaz:** Şifreli dosyayı yalnız sizin Windows hesabınız, yalnız o bilgisayarda açabilir. Şifre hiçbir komut satırına yazılmaz.
- **Yalnız Microsoft imzalı PsExec:** Uzak işler Microsoft'un PsExec aracıyla yapılır. Dosyayı kendiniz ekler veya BerAdmin'e indirtirsiniz; yalnız Microsoft imzalı olan çalışır.
- **Kurumun kuralları aşılmaz:** Güvenlik duvarı kuralı açılmaz; uzak işlemler özel ağ adresleriyle sınırlıdır.

## Kurulum

1. [**BerAdmin-Setup.exe**](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-Setup.exe) dosyasını indirip çalıştırın. .NET kurmanız gerekmez.
2. Başlat menüsünden **BerAdmin**'i açın.
3. **Hesap ekle** ile yönetici hesabınızı tanımlayın, bilgisayarın adını yazın ve **Bağlan**'a basın.

Kurulum istemiyorsanız [taşınabilir paketi](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-portable-x64.zip) kullanın.

> [!NOTE]
> Paket henüz dijital olarak imzalı değildir. SmartScreen uyarı gösterebilir; Akıllı Uygulama Denetimi ya da kurumsal Uygulama Denetimi (App Control) açık bilgisayarlar uygulamayı engeller. Ayrıntılar ve uzak bilgisayarda gereken ayarlar [proje sayfasında](../README.md#kurulum).

---

<div align="center">

BerAdmin 1.3.0 · Berkay Atağ · [MIT lisansı](../LICENSE) · [Proje sayfasına dön](../README.md)

</div>
